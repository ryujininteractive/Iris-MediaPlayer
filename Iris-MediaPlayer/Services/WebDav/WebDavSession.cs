using System;
using System.Linq;

namespace Iris_MediaPlayer.Services.WebDav;

/// <summary>
/// Connecting WebDAV servers. The saved servers are in <see cref="MediaServers"/>; passwords are in
/// Windows Credential Manager (under "Iris/WebDAV/…"), never in Iris's own files. Use on the UI thread.
/// </summary>
internal static class WebDavSession
{
    /// <summary>Video keys are the file's address with this in front, so they never look like a pasted link.</summary>
    public const string KeyPrefix = "dav+";

    public static SavedServer? Current => MediaServers.Current(MediaServerKind.WebDav);

    public static WebDavClient CreateClient(SavedServer server)
        => new(server.Address, server.UserName, server.Credential is { } credential ? CredentialStore.Read(credential) : null);

    /// <summary>The saved server a file belongs to: its sign-in is only ever used inside its own folder.</summary>
    public static SavedServer? ServerFor(Uri file)
        => MediaServers.All.Where(server => server.Kind == MediaServerKind.WebDav && WebDavClient.Contains(new Uri(server.Address), file))
            .OrderByDescending(server => server.Address.Length)
            .ThenByDescending(server => server.Id == Current?.Id)
            .FirstOrDefault();

    public static void Save(string address, string userName, string password, string? name)
    {
        string? credential = null;
        if (userName.Length > 0)
        {
            credential = $"Iris/WebDAV/{userName}@{address}";
            CredentialStore.Write(credential, userName, password);
        }
        MediaServers.Save(new SavedServer
        {
            Id = $"webdav/{userName}@{address}", Kind = MediaServerKind.WebDav, Address = address,
            Name = string.IsNullOrWhiteSpace(name) ? new Uri(address).Host : name.Trim(),
            ServerId = address, UserName = userName.Length > 0 ? userName : null, Credential = credential
        });
    }
}
