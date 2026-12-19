using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace Iris_MediaPlayer.Services.WebDav;

/// <summary>Something went wrong talking to a WebDAV server, with a message that can be shown as is.</summary>
internal sealed class WebDavException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>One file or folder in a WebDAV folder.</summary>
internal sealed record WebDavEntry(string Name, Uri Url, bool IsFolder, long? Size, DateTime? Modified, string? ContentType);

/// <summary>
/// Lists folders on a WebDAV server. Videos are streamed by mpv with <see cref="Authorization"/>.
/// Redirects aren't followed, so the sign-in never goes to another address.
/// </summary>
internal sealed class WebDavClient
{
    private const int MaxListingCharacters = 8 * 1024 * 1024;
    private const string Body = """
        <?xml version="1.0" encoding="utf-8"?>
        <d:propfind xmlns:d="DAV:"><d:prop><d:resourcetype/><d:getcontentlength/><d:getcontenttype/><d:getlastmodified/></d:prop></d:propfind>
        """;

    private static readonly XNamespace Dav = "DAV:";
    private static readonly string[] SubtitleExtensions = [".srt", ".ass", ".ssa", ".vtt"];
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };

    public WebDavClient(string address, string? userName, string? password)
    {
        Root = new Uri(address);
        if (!string.IsNullOrEmpty(userName))
            Authorization = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{userName}:{password}"));
    }

    /// <summary>The server's top folder, ending in "/".</summary>
    public Uri Root { get; }

    /// <summary>The sign-in header, or null for servers without one.</summary>
    public string? Authorization { get; }

    /// <summary>
    /// "192.168.0.10:8080/dav" → "http://192.168.0.10:8080/dav/". Addresses on the home network get
    /// http when none is typed, others https. Null if it can't be used, or has a user name or
    /// password in it (they have their own boxes, and don't belong in saved settings).
    /// </summary>
    public static string? NormalizeAddress(string address)
    {
        var text = address.Trim();
        if (text.Length == 0)
            return null;
        if (!text.Contains("://", StringComparison.Ordinal))
            text = (Uri.TryCreate("http://" + text, UriKind.Absolute, out var guess) && IsHomeNetwork(guess) ? "http://" : "https://") + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0 || uri.UserInfo.Length > 0)
            return null;
        var folder = uri.GetLeftPart(UriPartial.Path);
        return folder.EndsWith('/') ? folder : folder + "/";
    }

    /// <summary>Whether <paramref name="link"/> is inside the server's own folder, so the sign-in may be sent to it.</summary>
    public static bool Contains(Uri root, Uri link)
        => link.UserInfo.Length == 0
           && Uri.Compare(root, link, UriComponents.SchemeAndServer, UriFormat.SafeUnescaped, StringComparison.OrdinalIgnoreCase) == 0
           && Uri.UnescapeDataString(link.AbsolutePath).StartsWith(Uri.UnescapeDataString(root.AbsolutePath), StringComparison.Ordinal);

    /// <summary>Everything in <paramref name="folder"/>, without the folder itself.</summary>
    public async Task<IReadOnlyList<WebDavEntry>> ListAsync(Uri folder, CancellationToken cancel = default)
    {
        if (!Contains(Root, folder))
            throw new WebDavException("That folder isn’t on this server.");

        using var request = new HttpRequestMessage(new HttpMethod("PROPFIND"), folder)
        {
            Content = new StringContent(Body, Encoding.UTF8, "application/xml")
        };
        request.Headers.TryAddWithoutValidation("Depth", "1");
        if (Authorization is not null)
            request.Headers.TryAddWithoutValidation("Authorization", Authorization);

        try
        {
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
            switch ((int)response.StatusCode)
            {
                case 200 or 207:
                    await using (var stream = await response.Content.ReadAsStreamAsync(cancel))
                        return await Task.Run(() => ReadListing(stream, folder), cancel);
                case 401 or 403:
                    throw new WebDavException(Authorization is null ? "This server asks for a user name and password." : "Wrong user name or password.");
                case 404:
                    throw new WebDavException("There’s no folder at that address.");
                case 405 or 501:
                    throw new WebDavException("That address isn’t a WebDAV folder.");
                case >= 300 and < 400:
                    throw new WebDavException("The server sent Iris somewhere else. Check the address, or try https:// at the start.");
                default:
                    throw new WebDavException("The server couldn’t list this folder. Try again in a moment.");
            }
        }
        catch (XmlException exception)
        {
            throw new WebDavException("That address isn’t a WebDAV folder.", exception);
        }
        catch (HttpRequestException exception) when (exception.HttpRequestError == HttpRequestError.SecureConnectionError)
        {
            throw new WebDavException("Iris couldn’t make a secure connection. Servers with a self-signed certificate aren’t supported yet.", exception);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException
                                          || (exception is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            throw new WebDavException("Iris can’t reach the server. Check the address, and that you’re on the right network.", exception);
        }
    }

    public static bool IsVideo(WebDavEntry entry)
        => !entry.IsFolder && (MediaLibraryService.IsSupportedVideoFile(entry.Name)
                               || entry.ContentType?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true);

    /// <summary>Subtitle files next to a video with its name: "Film.srt" or "Film.en.srt" for "Film.mkv".</summary>
    public static IReadOnlyList<WebDavEntry> SubtitlesFor(IEnumerable<WebDavEntry> folder, string videoName)
    {
        var name = Path.GetFileNameWithoutExtension(videoName);
        return folder.Where(entry => !entry.IsFolder
                && SubtitleExtensions.Contains(Path.GetExtension(entry.Name), StringComparer.OrdinalIgnoreCase)
                && Path.GetFileNameWithoutExtension(entry.Name) is var subtitle
                && (subtitle.Equals(name, StringComparison.OrdinalIgnoreCase) || subtitle.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(entry => entry.Name, NaturalStringComparer.Instance)
            .ToList();
    }

    /// <summary>
    /// Reads the answer to PROPFIND. Links may be full addresses or paths, encoded or not; only the
    /// path is used, under the address that was asked, so an entry can never point at another server.
    /// </summary>
    internal static IReadOnlyList<WebDavEntry> ReadListing(Stream xml, Uri folder)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxListingCharacters };
        using var reader = XmlReader.Create(xml, settings);
        var document = XDocument.Load(reader);
        var folderPath = Uri.UnescapeDataString(folder.AbsolutePath).TrimEnd('/');
        var entries = new List<WebDavEntry>();
        foreach (var response in document.Descendants(Dav + "response"))
        {
            var href = response.Element(Dav + "href")?.Value.Trim();
            if (string.IsNullOrEmpty(href))
                continue;
            string path;
            if (href.Contains("://", StringComparison.Ordinal) && Uri.TryCreate(href, UriKind.Absolute, out var full))
                path = full.AbsolutePath;
            else
                // "./" keeps a colon in a file name from reading as "scheme:", and # and ? belong to the name here.
                path = (href.StartsWith('/') ? href : "./" + href).Replace("#", "%23", StringComparison.Ordinal).Replace("?", "%3F", StringComparison.Ordinal);
            if (!Uri.TryCreate(folder, path, out var url) || !Contains(folder, url))
                continue;
            var plainPath = Uri.UnescapeDataString(url.AbsolutePath).TrimEnd('/');
            if (plainPath == folderPath)
                continue;

            var stats = response.Elements(Dav + "propstat").ToList();
            var prop = (stats.FirstOrDefault(stat => stat.Element(Dav + "status")?.Value.Contains(" 200", StringComparison.Ordinal) == true)
                        ?? stats.FirstOrDefault(stat => stat.Element(Dav + "status") is null))?.Element(Dav + "prop");
            if (prop is null)
                continue;
            var isFolder = prop.Element(Dav + "resourcetype")?.Element(Dav + "collection") is not null;
            if (isFolder && !url.AbsolutePath.EndsWith('/'))
                url = new Uri(url.AbsoluteUri + "/");
            entries.Add(new WebDavEntry(plainPath[(plainPath.LastIndexOf('/') + 1)..], url, isFolder,
                long.TryParse(prop.Element(Dav + "getcontentlength")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var size) ? size : null,
                DateTime.TryParse(prop.Element(Dav + "getlastmodified")?.Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var modified) ? modified : null,
                prop.Element(Dav + "getcontenttype")?.Value.Trim()));
        }
        return entries;
    }

    private static bool IsHomeNetwork(Uri uri)
    {
        if (uri.IsLoopback)
            return true;
        if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var address))
        {
            var bytes = address.GetAddressBytes();
            return bytes.Length == 4
                ? bytes[0] == 10 || (bytes[0] == 192 && bytes[1] == 168) || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) || (bytes[0] == 169 && bytes[1] == 254)
                : address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal;
        }
        return !uri.Host.Contains('.') || new[] { ".local", ".lan", ".home", ".internal", ".home.arpa" }
            .Any(ending => uri.Host.EndsWith(ending, StringComparison.OrdinalIgnoreCase));
    }
}
