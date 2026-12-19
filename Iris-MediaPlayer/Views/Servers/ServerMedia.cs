using Iris_MediaPlayer.Models;
using Iris_MediaPlayer.Services;
using Iris_MediaPlayer.Services.Jellyfin;
using Iris_MediaPlayer.Services.Stash;
using Iris_MediaPlayer.Services.WebDav;
using Iris_MediaPlayer.Views.Jellyfin;
using Iris_MediaPlayer.Views.Stash;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Iris_MediaPlayer.Views.Servers;

/// <summary>Gets links and server videos ready to play from the key they're saved under.</summary>
internal static class ServerMedia
{
    private const string NotConnected = "This video’s server isn’t connected any more. Add it again under Servers.";

    /// <summary>
    /// The video for <paramref name="key"/> with an address that works now and the server's latest
    /// resume point. Throws with a message that can be shown when the server is gone or won't answer.
    /// </summary>
    public static async Task<MediaItem> OpenAsync(string key)
    {
        if (RemoteMedia.IsLink(key))
            return FromLink(key, await LinkFinder.FindAsync(key));

        if (key.StartsWith(WebDavSession.KeyPrefix, StringComparison.Ordinal))
            return await OpenWebDavAsync(new Uri(key[WebDavSession.KeyPrefix.Length..]));

        var server = ServerFor(key) ?? throw new InvalidOperationException(NotConnected);
        var id = new Uri(key).AbsolutePath.Trim('/');
        if (server.Kind == MediaServerKind.Stash)
        {
            var stash = StashSession.CreateClient(server);
            var scene = await stash.FindSceneAsync(id);
            StashUi.LoadCardImages(stash, [scene]);
            return StashUi.ToMediaItem(stash, scene);
        }

        var jellyfin = JellyfinSession.CreateClient(server) ?? throw new InvalidOperationException(NotConnected);
        var item = await jellyfin.GetItemAsync(id);
        JellyfinUi.LoadCardImages(jellyfin, [item], wide: true);
        return JellyfinUi.ToMediaItem(jellyfin, item);
    }

    /// <summary>A saved picture's address, with the key Stash needs; null when its server is gone or hidden.</summary>
    public static string? PictureAddress(string key, string address)
        => ServerFor(key) is not { } server ? null
            : server.Kind == MediaServerKind.Stash ? StashSession.CreateClient(server).GetImageUrl(address) : address;

    /// <summary>The saved server a Jellyfin or Stash key belongs to, preferring the one in use.</summary>
    private static SavedServer? ServerFor(string key)
    {
        var kind = key.StartsWith("stash://", StringComparison.Ordinal) ? MediaServerKind.Stash : MediaServerKind.Jellyfin;
        var host = key[(key.IndexOf("://", StringComparison.Ordinal) + 3)..].Split('/')[0];
        return MediaServers.All.Where(server => server.Kind == kind && server.ServerId.Equals(host, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(server => server.Id == MediaServers.Current(kind)?.Id).FirstOrDefault();
    }

    private static MediaItem FromLink(string link, FoundVideo found)
        => new(link, found.Title, string.Empty, RemoteMedia.HostOf(link), LinkFinder.ExtensionFrom(found.Url), DateTime.Now)
        {
            StreamUrl = found.Url,
            HttpHeaders = found.Referer is { } referer ? ["Referer: " + referer] : []
        };

    private static async Task<MediaItem> OpenWebDavAsync(Uri file)
    {
        var server = WebDavSession.ServerFor(file) ?? throw new InvalidOperationException(NotConnected);
        var client = WebDavSession.CreateClient(server);
        // Asking for the folder finds the subtitles next to the video, and says plainly when the server is off.
        var folder = await client.ListAsync(new Uri(file, "."));
        var entry = folder.FirstOrDefault(entry => !entry.IsFolder && entry.Url == file)
                    ?? throw new WebDavException("This video isn’t on the server any more.");
        return ToMediaItem(client, server, entry, folder);
    }

    public static MediaItem ToMediaItem(WebDavClient client, SavedServer server, WebDavEntry entry, IEnumerable<WebDavEntry> folder)
        => new(WebDavSession.KeyPrefix + entry.Url.AbsoluteUri, Path.GetFileNameWithoutExtension(entry.Name), string.Empty, server.Name,
            Path.GetExtension(entry.Name) is { Length: > 0 } extension ? extension.ToLowerInvariant() : ".video", entry.Modified ?? DateTime.MinValue)
        {
            StreamUrl = entry.Url.AbsoluteUri,
            HttpHeaders = client.Authorization is { } authorization ? ["Authorization: " + authorization] : [],
            SubtitleUrls = WebDavClient.SubtitlesFor(folder, entry.Name).Select(subtitle => subtitle.Url.AbsoluteUri).ToList()
        };
}
