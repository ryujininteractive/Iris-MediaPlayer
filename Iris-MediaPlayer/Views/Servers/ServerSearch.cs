using Iris_MediaPlayer.Models;
using Iris_MediaPlayer.Services;
using Iris_MediaPlayer.Services.Jellyfin;
using Iris_MediaPlayer.Services.Stash;
using Iris_MediaPlayer.Views.Jellyfin;
using Iris_MediaPlayer.Views.Stash;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Iris_MediaPlayer.Views.Servers;

/// <summary>One line under the main search box: a video to play, or a server title to open.</summary>
/// <param name="Media">Plays when chosen.</param>
/// <param name="Server">With <paramref name="Item"/> (a Jellyfin or Stash title): opens its page on that server.</param>
public sealed record SearchHit(string Title, string Subtitle, MediaItem? Media, SavedServer? Server = null, object? Item = null)
{
    public override string ToString() => Title;
}

/// <summary>The main search's server half: asks every Jellyfin and Stash server at once.</summary>
internal static class ServerSearch
{
    private const int PerServer = 6;

    public static async Task<IReadOnlyList<SearchHit>> FindAsync(string text, CancellationToken cancel)
    {
        var servers = MediaServers.WithoutExtraUsers(MediaServerKind.Jellyfin).Concat(MediaServers.WithoutExtraUsers(MediaServerKind.Stash));
        var found = await Task.WhenAll(servers.Select(server => FindOnAsync(server, text, cancel)));
        return found.SelectMany(hits => hits).ToList();
    }

    private static async Task<IReadOnlyList<SearchHit>> FindOnAsync(SavedServer server, string text, CancellationToken cancel)
    {
        try
        {
            if (server.Kind == MediaServerKind.Stash)
            {
                var page = await StashSession.CreateClient(server)
                    .FindScenesAsync(StashSceneFilter.All, StashSceneSort.RecentlyAdded, text, null, 1, PerServer, cancel);
                return page.Items.Select(scene => new SearchHit(scene.Name,
                    Join(scene.Studio?.Name, scene.DateText, server.Name), null, server, scene)).ToList();
            }

            if (JellyfinSession.CreateClient(server) is not { } client)
                return [];
            var items = await client.SearchAsync(text, PerServer, cancel);
            return items.Select(item => item.Type switch
            {
                "Movie" => new SearchHit(item.Name, Join("Film", item.YearText, server.Name), null, server, item),
                "Series" => new SearchHit(item.Name, Join("Show", item.YearText, server.Name), null, server, item),
                _ => new SearchHit(item.Name, Join(item.SeriesName, item.EpisodeCode, server.Name), ToMedia(client, item))
            }).ToList();
        }
        catch (Exception exception) when (exception is JellyfinException or StashException or OperationCanceledException)
        {
            // A server that's off just has no results.
            return [];
        }
    }

    private static MediaItem ToMedia(JellyfinClient client, JellyfinItem item)
    {
        JellyfinUi.LoadCardImages(client, [item], wide: true);
        return JellyfinUi.ToMediaItem(client, item);
    }

    private static string Join(params string?[] parts) => string.Join("  ·  ", parts.Where(part => !string.IsNullOrEmpty(part)));
}
