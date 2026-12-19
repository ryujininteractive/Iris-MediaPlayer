using System;

namespace Iris_MediaPlayer.Services.Stash;

/// <summary>
/// The Stash server the Stash pages show, and connecting one. The saved servers are in
/// <see cref="MediaServers"/>; an API key is in Windows Credential Manager (under "Iris/Stash…"),
/// never in Iris's own files. Use on the UI thread.
/// </summary>
internal static class StashSession
{
    public static SavedServer? Current => MediaServers.Current(MediaServerKind.Stash);

    /// <summary>What the server chip shows: the name given when connecting, or "Stash".</summary>
    public static string ServerName => Current?.Name ?? "Stash";

    public static string IdFor(string host) => "stash/" + host;

    /// <summary>A client for the current server, or null when not connected.</summary>
    public static StashClient? CreateClient() => Current is { } server ? CreateClient(server) : null;

    public static StashClient CreateClient(SavedServer server)
        => new(server.Address, server.Credential is { } credential ? CredentialStore.Read(credential) : null);

    public static void Save(StashClient client, string? name)
    {
        var host = new Uri(client.Address).Authority;
        string? credential = null;
        if (client.ApiKey is { } key)
        {
            credential = "Iris/Stash/" + host;
            CredentialStore.Write(credential, "Stash", key);
        }
        MediaServers.Save(new SavedServer
        {
            Id = IdFor(host), Kind = MediaServerKind.Stash, Address = client.Address,
            Name = string.IsNullOrWhiteSpace(name) ? "Stash" : name.Trim(), ServerId = host, Credential = credential
        });
    }
}
