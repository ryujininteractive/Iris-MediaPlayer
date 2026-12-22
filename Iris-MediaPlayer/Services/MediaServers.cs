using Iris_MediaPlayer.Services.Jellyfin;
using Iris_MediaPlayer.Services.Stash;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Iris_MediaPlayer.Services;

/// <summary>The kinds of media server Iris can browse. Plex is listed but not built yet.</summary>
public enum MediaServerKind { None, Jellyfin, Stash, Plex }

/// <summary>
/// One server the person added (for Jellyfin: one user on one server). Saved in settings.json, so it
/// never holds a password, token or key: those are in Windows Credential Manager under <see cref="Credential"/>.
/// </summary>
public sealed class SavedServer
{
    public string Id { get; set; } = string.Empty;

    [JsonConverter(typeof(JsonStringEnumConverter<MediaServerKind>))]
    public MediaServerKind Kind { get; set; }

    public string Address { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>The server's own id, as used in video keys (Jellyfin), or its host and port (Stash).</summary>
    public string ServerId { get; set; } = string.Empty;

    public string? UserId { get; set; }
    public string? UserName { get; set; }

    /// <summary>Where the secret is in Credential Manager; null when the server doesn't need one.</summary>
    public string? Credential { get; set; }

    /// <summary>"Living room · Ana" for a Jellyfin user, "Attic · Stash" for the rest.</summary>
    [JsonIgnore]
    public string Label => $"{Name}  ·  {(Kind == MediaServerKind.Jellyfin && !string.IsNullOrEmpty(UserName) ? UserName : Kind)}";
}

/// <summary>
/// The servers Iris knows and which one is in front. One of each kind is "current": that's the one
/// its pages show, and <see cref="Active"/> is the one the Servers section shows. Use on the UI thread.
/// </summary>
internal static class MediaServers
{
    private const string ServersKey = "MediaServers";
    private const string ActiveKey = "ActiveMediaServer";

    private static string? _loadedFrom;
    private static List<SavedServer> _loaded = [];

    /// <summary>Raised when the server in front changes, or a server is added or removed.</summary>
    public static event Action? Changed;

    /// <summary>Raised when another server of this kind became current, or its sign-in changed.</summary>
    public static event Action<MediaServerKind>? CurrentChanged;

    /// <summary>Raised to open the connect screen for a kind, with an address to start from. None cancels adding.</summary>
    public static event Action<MediaServerKind, string?>? AddRequested;

    /// <summary>Every saved server, without Stash while it's switched off in Settings.</summary>
    public static IReadOnlyList<SavedServer> All
        => Load().Where(server => server.Kind != MediaServerKind.Stash || AppSettings.StashEnabled).ToList();

    /// <summary>One per server, as the user in use: two users on one Jellyfin server would give everything twice.</summary>
    public static IReadOnlyList<SavedServer> WithoutExtraUsers(MediaServerKind kind)
        => All.Where(server => server.Kind == kind).OrderByDescending(server => server.Id == Current(kind)?.Id)
            .DistinctBy(server => server.ServerId).ToList();

    public static SavedServer? Find(string? id) => All.FirstOrDefault(server => server.Id == id);

    /// <summary>The server the pages for <paramref name="kind"/> show.</summary>
    public static SavedServer? Current(MediaServerKind kind)
    {
        var servers = All.Where(server => server.Kind == kind).ToList();
        return servers.FirstOrDefault(server => server.Id == AppStorage.GetString(CurrentKey(kind))) ?? servers.FirstOrDefault();
    }

    /// <summary>The server in front, or null when there are none (the section then asks which to add).</summary>
    public static SavedServer? Active
    {
        get
        {
            var saved = AppStorage.GetString(ActiveKey);
            // Up to 1.4.0 this held the kind.
            return Find(saved) ?? All.FirstOrDefault(server => server.Kind.ToString() == saved) ?? All.FirstOrDefault();
        }
        set
        {
            if (value is null)
                return;
            var isNewCurrent = Current(value.Kind)?.Id != value.Id;
            AppStorage.SetString(ActiveKey, value.Id);
            AppStorage.SetString(CurrentKey(value.Kind), value.Id);
            if (isNewCurrent)
                CurrentChanged?.Invoke(value.Kind);
            Changed?.Invoke();
        }
    }

    /// <summary>Adds a server (or replaces the same one after signing in again) and puts it in front.</summary>
    public static void Save(SavedServer server)
    {
        var servers = Load().ToList();
        var index = servers.FindIndex(saved => saved.Id == server.Id);
        if (index >= 0)
        {
            if (servers[index].Credential is { } old && old != server.Credential)
                CredentialStore.Delete(old);
            servers[index] = server;
        }
        else
        {
            servers.Add(server);
        }
        Store(servers);
        AppStorage.SetString(ActiveKey, server.Id);
        AppStorage.SetString(CurrentKey(server.Kind), server.Id);
        CurrentChanged?.Invoke(server.Kind);
        Changed?.Invoke();
    }

    /// <summary>Forgets a server and its secret. Nothing else changes on the server itself.</summary>
    public static void Remove(SavedServer server)
    {
        if (server.Credential is { } credential)
            CredentialStore.Delete(credential);
        Store(Load().Where(saved => saved.Id != server.Id).ToList());
        CurrentChanged?.Invoke(server.Kind);
        Changed?.Invoke();
    }

    /// <summary>Opens the connect screen for <paramref name="kind"/>; None goes back to the server in front.</summary>
    public static void RequestAdd(MediaServerKind kind, string? address = null) => AddRequested?.Invoke(kind, address);

    /// <summary>Stash was switched on or off in Settings.</summary>
    public static void NotifyStashSwitched()
    {
        CurrentChanged?.Invoke(MediaServerKind.Stash);
        Changed?.Invoke();
    }

    private static string CurrentKey(MediaServerKind kind) => $"Current{kind}Server";

    private static List<SavedServer> Load()
    {
        var saved = AppStorage.GetString(ServersKey);
        if (saved is null)
            return MoveFromOneServerEach();
        if (saved == _loadedFrom)
            return _loaded;
        _loaded = [];
        try
        {
            foreach (var entry in JsonNode.Parse(saved) as JsonArray ?? [])
            {
                try
                {
                    if (entry.Deserialize(IrisJsonContext.Default.SavedServer) is { } server)
                        _loaded.Add(server);
                }
                catch (JsonException)
                {
                    // A kind this version doesn't have; the other servers still count.
                }
            }
        }
        catch (JsonException) { }
        _loadedFrom = saved;
        return _loaded;
    }

    private static void Store(List<SavedServer> servers)
        => AppStorage.SetString(ServersKey, JsonSerializer.Serialize(servers, IrisJsonContext.Default.ListSavedServer));

    /// <summary>
    /// Up to 1.4.0 Iris kept one Jellyfin and one Stash sign-in in their own settings. They become the
    /// first saved servers, once; the secrets stay where they are in Credential Manager.
    /// </summary>
    private static List<SavedServer> MoveFromOneServerEach()
    {
        var servers = new List<SavedServer>();
        if (AppStorage.GetString("JellyfinAddress") is { Length: > 0 } jellyfin
            && AppStorage.GetString("JellyfinServerId") is { Length: > 0 } serverId
            && AppStorage.GetString("JellyfinUserId") is { Length: > 0 } userId)
        {
            servers.Add(new SavedServer
            {
                Id = JellyfinSession.IdFor(serverId, userId), Kind = MediaServerKind.Jellyfin, Address = jellyfin,
                Name = AppStorage.GetString("JellyfinServerName") ?? "Jellyfin", ServerId = serverId,
                UserId = userId, UserName = AppStorage.GetString("JellyfinUserName"), Credential = "Iris/Jellyfin/" + serverId
            });
        }
        if (AppStorage.GetString("StashAddress") is { Length: > 0 } stash && Uri.TryCreate(stash, UriKind.Absolute, out var stashUri))
        {
            servers.Add(new SavedServer
            {
                Id = StashSession.IdFor(stashUri.Authority), Kind = MediaServerKind.Stash, Address = stash,
                Name = AppStorage.GetString("StashName") is { Length: > 0 } name ? name : "Stash", ServerId = stashUri.Authority,
                Credential = AppStorage.GetBool("StashHasApiKey") == true ? "Iris/Stash" : null
            });
            // Someone already using Stash keeps it; the new switch starts off for everyone else.
            AppSettings.StashEnabled = true;
        }
        // The old settings stay, so going back to 1.4.0 doesn't mean signing in again.
        Store(servers);
        return servers;
    }
}
