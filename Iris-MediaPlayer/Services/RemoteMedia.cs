using Iris_MediaPlayer.Models;
using Iris_MediaPlayer.Views.Servers;
using Microsoft.UI.Xaml.Media.Imaging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Iris_MediaPlayer.Services;

/// <summary>What Iris remembers about a link or server video, enough to show its card without asking the server.</summary>
public sealed class RemoteEntry
{
    public string Title { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public string Extension { get; set; } = string.Empty;

    /// <summary>The picture's address, always without any key in it.</summary>
    public string? Picture { get; set; }

    /// <summary>When it was last played; null for videos that are only here because they're in a collection.</summary>
    public DateTime? PlayedUtc { get; set; }
}

/// <summary>
/// Links and server videos shown outside their server: recent links, and the ones in collections,
/// Recently played or Continue watching. Kept in remote-media.json by the video's key. Playing one
/// asks for a fresh address first (<see cref="MediaItem.Open"/>), so no address with a sign-in in it is saved.
/// </summary>
internal static class RemoteMedia
{
    public const string FileName = "remote-media.json";
    private const int MaxRecentLinks = 20;

    public static bool IsRemoteKey(string key) => key.Contains("://", StringComparison.Ordinal);

    public static bool IsLink(string key)
        => key.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || key.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    /// <summary>A card for a saved link or server video, or null when nothing is known about it.</summary>
    public static MediaItem? Resolve(string key)
    {
        if (!Load().TryGetValue(key, out var entry))
        {
            if (!IsLink(key))
                return null;
            entry = new RemoteEntry { Title = LinkFinder.TitleFrom(key), Detail = HostOf(key), Extension = LinkFinder.ExtensionFrom(key) };
        }
        var picture = entry.Picture is { } address ? ServerMedia.PictureAddress(key, address) : null;
        return new MediaItem(key, entry.Title, string.Empty, entry.Detail, entry.Extension, entry.PlayedUtc?.ToLocalTime() ?? DateTime.Now)
        {
            Open = () => ServerMedia.OpenAsync(key),
            Thumbnail = picture is null ? null : new BitmapImage(new Uri(picture)) { DecodePixelWidth = 600 }
        };
    }

    /// <summary>Saves what's needed to show <paramref name="media"/> again. <paramref name="played"/> puts a link at the top of Recent links.</summary>
    public static void Remember(MediaItem media, bool played = false)
    {
        var entries = Load();
        entries.TryGetValue(media.FilePath, out var old);
        entries[media.FilePath] = new RemoteEntry
        {
            Title = media.Title,
            Detail = media.FolderName,
            Extension = media.FileExtension,
            Picture = (media.Thumbnail as BitmapImage)?.UriSource is { } picture ? WithoutKey(picture.AbsoluteUri) : old?.Picture,
            PlayedUtc = played ? DateTime.UtcNow : old?.PlayedUtc
        };
        Persist(entries);
    }

    /// <summary>The links played last, newest first.</summary>
    public static IReadOnlyList<(string Link, RemoteEntry Entry)> RecentLinks()
        => Load().Where(pair => IsLink(pair.Key) && pair.Value.PlayedUtc is not null)
            .OrderByDescending(pair => pair.Value.PlayedUtc).Take(MaxRecentLinks)
            .Select(pair => (pair.Key, pair.Value)).ToList();

    /// <summary>Takes a link out of Recent links, keeping its card when a collection still shows it.</summary>
    public static void Forget(string key, bool keepCard)
    {
        var entries = Load();
        if (!entries.TryGetValue(key, out var entry))
            return;
        if (keepCard)
            entry.PlayedUtc = null;
        else
            entries.Remove(key);
        Persist(entries);
    }

    public static void Clear() => Persist([]);

    public static string HostOf(string link) => Uri.TryCreate(link, UriKind.Absolute, out var uri) ? uri.Host : "Link";

    /// <summary>Drops the key Stash needs in picture addresses: keys never go in Iris's files.</summary>
    internal static string WithoutKey(string url)
    {
        var parts = url.Split('?', 2);
        if (parts.Length < 2)
            return url;
        var query = string.Join('&', parts[1].Split('&').Where(part =>
            !part.StartsWith("apikey=", StringComparison.OrdinalIgnoreCase) && !part.StartsWith("api_key=", StringComparison.OrdinalIgnoreCase)));
        return query.Length > 0 ? $"{parts[0]}?{query}" : parts[0];
    }

    private static Dictionary<string, RemoteEntry> Load()
    {
        try
        {
            var path = AppStorage.GetFilePath(FileName);
            return File.Exists(path)
                ? JsonSerializer.Deserialize(File.ReadAllText(path), IrisJsonContext.Default.DictionaryStringRemoteEntry) ?? []
                : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    private static void Persist(Dictionary<string, RemoteEntry> entries)
    {
        try
        {
            var path = AppStorage.GetFilePath(FileName);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(entries, IrisJsonContext.Default.DictionaryStringRemoteEntry));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }
}
