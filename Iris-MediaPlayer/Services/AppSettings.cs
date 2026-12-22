using System;
using System.Collections.Generic;
using System.Linq;

namespace Iris_MediaPlayer.Services;

/// <summary>How a video that was stopped part-way starts the next time.</summary>
internal enum ResumeMode
{
    /// <summary>Pick up where it stopped, with a "Start over" button for a few seconds.</summary>
    Always,
    /// <summary>Start from the beginning and offer a "Resume" button for a few seconds.</summary>
    Ask,
    /// <summary>Always start from the beginning.</summary>
    Never
}

/// <summary>What the player does at an intro, recap or end credits.</summary>
internal enum SkipMode
{
    /// <summary>Show a "Skip intro" button while it plays.</summary>
    Button,
    /// <summary>Jump past it without asking.</summary>
    Automatic,
    /// <summary>Play it like the rest of the video.</summary>
    Off
}

/// <summary>
/// App-wide preferences that aren't about the player itself (library and Home). Like
/// <see cref="PlayerSettings"/> they live in settings.json through <see cref="AppStorage"/>.
/// Setters raise <see cref="Changed"/> so open pages (Home) can update without a restart.
/// </summary>
internal static class AppSettings
{
    private const string HideContinueWatchingKey = "HideContinueWatching";
    private const string HideRecentlyPlayedKey = "HideRecentlyPlayed";
    private const string WatchFoldersKey = "WatchLibraryFolders";
    private const string AutoUpdateKey = "AutoUpdate";
    private const string StashEnabledKey = "StashEnabled";
    private const string HideRecentlyAddedKey = "HideRecentlyAdded";
    private const string HomeRowsKey = "HomeRows";
    private const string HomePageKey = "HomePage";
    private const string JellyfinOnHomeKey = "JellyfinOnHome";
    private const string StashOnHomeKey = "StashOnHome";
    private const string FirstRunDoneKey = "WelcomeDone";

    private static readonly string[] DefaultHomeRows = ["Continue", "Added", "Recent"];

    /// <summary>Raised on the thread that changed a setting (the UI thread for the Settings page).</summary>
    public static event Action? Changed;

    /// <summary>Hides the Continue watching row on Home (progress is still remembered).</summary>
    public static bool HideContinueWatching
    {
        get => AppStorage.GetBool(HideContinueWatchingKey) ?? false;
        set => Set(HideContinueWatchingKey, value);
    }

    /// <summary>Hides the Recently played row on Home and its slides (the list is still kept).</summary>
    public static bool HideRecentlyPlayed
    {
        get => AppStorage.GetBool(HideRecentlyPlayedKey) ?? false;
        set => Set(HideRecentlyPlayedKey, value);
    }

    /// <summary>Hides the Recently added row on Home and its slides.</summary>
    public static bool HideRecentlyAdded
    {
        get => AppStorage.GetBool(HideRecentlyAddedKey) ?? false;
        set => Set(HideRecentlyAddedKey, value);
    }

    /// <summary>Home's rows from top to bottom: "Continue", "Added" and "Recent", always all three.</summary>
    public static IReadOnlyList<string> HomeRows
    {
        get => (AppStorage.GetString(HomeRowsKey) ?? string.Empty).Split(',').Intersect(DefaultHomeRows).Union(DefaultHomeRows).ToList();
        set
        {
            AppStorage.SetString(HomeRowsKey, string.Join(',', value));
            Changed?.Invoke();
        }
    }

    /// <summary>What Home opens: empty for Iris's own Home, "server:" and a saved server's id, or "folder:" and a library folder.</summary>
    public static string HomePage
    {
        get => AppStorage.GetString(HomePageKey) ?? string.Empty;
        set => AppStorage.SetString(HomePageKey, value);
    }

    /// <summary>Mixes videos from Jellyfin into Home's rows.</summary>
    public static bool JellyfinOnHome
    {
        get => AppStorage.GetBool(JellyfinOnHomeKey) ?? true;
        set => Set(JellyfinOnHomeKey, value);
    }

    /// <summary>The same for Stash; off until asked for, since anyone at the PC sees Home.</summary>
    public static bool StashOnHome
    {
        get => AppStorage.GetBool(StashOnHomeKey) ?? false;
        set => Set(StashOnHomeKey, value);
    }

    /// <summary>The first-run steps were finished or skipped. They're new after 1.4.0, so people who update see them once too.</summary>
    public static bool FirstRunDone
    {
        get => AppStorage.GetBool(FirstRunDoneKey) ?? false;
        set => AppStorage.SetBool(FirstRunDoneKey, value);
    }

    /// <summary>Rescans library folders on their own when files are added, removed or renamed.</summary>
    public static bool WatchFolders
    {
        get => AppStorage.GetBool(WatchFoldersKey) ?? true;
        set => Set(WatchFoldersKey, value);
    }

    /// <summary>Looks for and downloads new versions in the background after startup.</summary>
    public static bool AutoUpdate
    {
        get => AppStorage.GetBool(AutoUpdateKey) ?? true;
        set => Set(AutoUpdateKey, value);
    }

    /// <summary>
    /// Shows Stash among the servers. Off until someone turns it on and confirms they're 18 or older;
    /// turning it off hides saved Stash servers without forgetting them.
    /// </summary>
    public static bool StashEnabled
    {
        get => AppStorage.GetBool(StashEnabledKey) ?? false;
        set => Set(StashEnabledKey, value);
    }

    private static void Set(string key, bool value)
    {
        AppStorage.SetBool(key, value);
        Changed?.Invoke();
    }
}
