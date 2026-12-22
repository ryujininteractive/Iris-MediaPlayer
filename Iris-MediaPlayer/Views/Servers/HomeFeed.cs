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

/// <summary>What the Jellyfin and Stash servers add to Iris's Home: videos part-way through, and the newest ones.</summary>
internal sealed record HomeFeed(IReadOnlyList<(DateTime WatchedUtc, MediaItem Media)> Watching, IReadOnlyList<MediaItem> Added)
{
    private const int PerServer = 16;

    // The first few can be shown across the whole page, the rest only on cards.
    private const int HeroCount = 3;
    private const int HeroWidth = 1600;

    public static HomeFeed Empty { get; } = new([], []);

    /// <summary>True when showing <paramref name="other"/> instead would look the same.</summary>
    public bool IsSameAs(HomeFeed other)
        => Watching.Select(entry => (entry.Media.FilePath, entry.Media.WatchProgress))
               .SequenceEqual(other.Watching.Select(entry => (entry.Media.FilePath, entry.Media.WatchProgress)))
           && Added.Select(media => media.FilePath).SequenceEqual(other.Added.Select(media => media.FilePath));

    /// <summary>
    /// This feed without the kinds of server switched off since it was loaded. A new one can take a
    /// while when a server doesn't answer, and hidden videos mustn't stay on screen until then.
    /// </summary>
    public HomeFeed OnlyShown()
        => new(Watching.Where(entry => IsShown(entry.Media)).ToList(), Added.Where(IsShown).ToList());

    private static bool IsShown(MediaItem media)
        => media.FilePath.StartsWith("stash://", StringComparison.Ordinal)
            ? AppSettings.StashEnabled && AppSettings.StashOnHome
            : AppSettings.JellyfinOnHome;

    public static async Task<HomeFeed> LoadAsync(CancellationToken cancel)
    {
        var servers = new List<SavedServer>();
        if (AppSettings.JellyfinOnHome)
            servers.AddRange(MediaServers.WithoutExtraUsers(MediaServerKind.Jellyfin));
        if (AppSettings.StashOnHome)
            servers.AddRange(MediaServers.WithoutExtraUsers(MediaServerKind.Stash));
        if (servers.Count == 0)
            return Empty;

        // What was just watched counts, so let the last position reach the server first.
        await Task.WhenAll(JellyfinPlaybackReporter.WhenSentAsync(), StashPlaybackReporter.WhenSentAsync());
        var feeds = await Task.WhenAll(servers.Select(server => LoadFromAsync(server, cancel)));
        return new HomeFeed(feeds.SelectMany(feed => feed.Watching).ToList(), feeds.SelectMany(feed => feed.Added).ToList());
    }

    private static async Task<HomeFeed> LoadFromAsync(SavedServer server, CancellationToken cancel)
    {
        try
        {
            if (server.Kind == MediaServerKind.Stash)
            {
                var stash = StashSession.CreateClient(server);
                var started = stash.FindScenesAsync(StashSceneFilter.InProgress, StashSceneSort.RecentlyPlayed, null, null, 1, PerServer, cancel);
                var newest = stash.FindScenesAsync(StashSceneFilter.All, StashSceneSort.RecentlyAdded, null, null, 1, PerServer, cancel);
                await Task.WhenAll(started, newest);
                return new HomeFeed(
                    started.Result.Items.Select((scene, index) => (Utc(scene.LastPlayedAt), FromStash(stash, scene, index))).ToList(),
                    newest.Result.Items.Select((scene, index) => FromStash(stash, scene, index)).ToList());
            }

            if (JellyfinSession.CreateClient(server) is not { } client)
                return Empty;
            var resume = client.GetResumeAsync(PerServer, cancel);
            // A whole season arriving at once counts as one new video, so ask for more than needed.
            var added = client.GetNewestVideosAsync(PerServer * 4, cancel);
            await Task.WhenAll(resume, added);
            return new HomeFeed(
                resume.Result.Select((item, index) => (Utc(item.LastPlayed), FromJellyfin(client, item, index))).ToList(),
                added.Result.DistinctBy(item => item.SeriesId ?? item.Id).Take(PerServer)
                    .Select((item, index) => FromJellyfin(client, item, index)).ToList());
        }
        catch (Exception exception) when (exception is JellyfinException or StashException or OperationCanceledException)
        {
            // A server that's off just adds nothing.
            return Empty;
        }
    }

    private static MediaItem FromJellyfin(JellyfinClient client, JellyfinItem item, int index)
    {
        var media = JellyfinUi.ToMediaItem(client, item);
        var width = index < HeroCount ? HeroWidth : JellyfinUi.WideWidth;
        media.Thumbnail = JellyfinUi.Load(client.GetImageUrl(item, JellyfinImage.Wide, width), decodeWidth: width);
        if (item.ResumeSeconds > 0)
            media.SetWatchProgress(item.ResumeSeconds, item.RunTimeSeconds);
        return media;
    }

    private static MediaItem FromStash(StashClient client, StashItem scene, int index)
    {
        var media = StashUi.ToMediaItem(client, scene);
        media.Thumbnail = JellyfinUi.Load(client.GetImageUrl(scene.ScreenshotPath), decodeWidth: index < HeroCount ? HeroWidth : StashUi.SceneImageWidth);
        if (scene.ResumeSeconds > 0)
            media.SetWatchProgress(scene.ResumeSeconds, scene.DurationSeconds);
        return media;
    }

    private static DateTime Utc(DateTime? time) => time?.ToUniversalTime() ?? DateTime.MinValue;
}
