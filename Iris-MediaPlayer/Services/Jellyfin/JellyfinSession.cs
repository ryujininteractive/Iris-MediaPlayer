using System;
using System.Threading.Tasks;

namespace Iris_MediaPlayer.Services.Jellyfin;

/// <summary>
/// The Jellyfin server and user the Jellyfin pages show, and signing in and out. The saved servers
/// are in <see cref="MediaServers"/>; access tokens are in Windows Credential Manager (under
/// "Iris/Jellyfin/…"), never in Iris's own files. Use on the UI thread.
/// </summary>
internal static class JellyfinSession
{
    /// <summary>The last address used, offered again after signing out.</summary>
    private const string AddressKey = "JellyfinAddress";
    private const string DeviceIdKey = "JellyfinDeviceId";

    /// <summary>Identifies this PC to the server, so its sign-in shows up as one device.</summary>
    public static string DeviceId
    {
        get
        {
            var id = AppStorage.GetString(DeviceIdKey);
            if (string.IsNullOrEmpty(id))
            {
                id = Guid.NewGuid().ToString("N");
                AppStorage.SetString(DeviceIdKey, id);
            }
            return id;
        }
    }

    public static SavedServer? Current => MediaServers.Current(MediaServerKind.Jellyfin);
    public static string? Address => Current?.Address ?? AppStorage.GetString(AddressKey);
    public static string? ServerName => Current?.Name;
    public static string? UserName => Current?.UserName;

    public static string IdFor(string serverId, string userId) => $"jellyfin/{serverId}/{userId}";

    /// <summary>A client for the current sign-in, or null when not signed in (or the token is gone).</summary>
    public static JellyfinClient? CreateClient() => Current is { } server ? CreateClient(server) : null;

    public static JellyfinClient? CreateClient(SavedServer server)
    {
        var token = server.Credential is { } credential ? CredentialStore.Read(credential) : null;
        return string.IsNullOrEmpty(token) ? null
            : new JellyfinClient(server.Address, token, server.UserId) { ServerId = server.ServerId, ServerName = server.Name };
    }

    public static void Save(JellyfinServerInfo server, JellyfinSignIn signIn)
    {
        var serverId = string.IsNullOrEmpty(signIn.ServerId) ? server.Id : signIn.ServerId;
        var credential = $"Iris/Jellyfin/{serverId}/{signIn.UserId}";
        try
        {
            CredentialStore.Write(credential, signIn.UserName, signIn.AccessToken);
        }
        catch (InvalidOperationException exception)
        {
            throw new JellyfinException(exception.Message, exception);
        }
        AppStorage.SetString(AddressKey, server.Address);
        MediaServers.Save(new SavedServer
        {
            Id = IdFor(serverId, signIn.UserId), Kind = MediaServerKind.Jellyfin, Address = server.Address, Name = server.Name,
            ServerId = serverId, UserId = signIn.UserId, UserName = signIn.UserName, Credential = credential
        });
    }

    /// <summary>Signs out on the server (best effort) and forgets the token.</summary>
    public static async Task SignOutAsync(SavedServer server)
    {
        if (CreateClient(server) is { } client)
            await client.SignOutAsync();
        MediaServers.Remove(server);
    }
}
