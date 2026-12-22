using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Iris_MediaPlayer.Services;

/// <summary>What to play for a link: the video's own address, a title, and the page it came from (some sites ask for it).</summary>
internal sealed record FoundVideo(string Url, string Title, string? Referer);

/// <summary>
/// Turns a pasted link into something mpv can play. Links straight to a video or an .m3u8 are used
/// as they are; for a web page, the video the page names in its own tags is used.
/// </summary>
internal static class LinkFinder
{
    private const int MaxRedirects = 5;
    private const int MaxPageBytes = 256 * 1024;

    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };

    private static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".mov", ".mkv", ".webm", ".avi", ".ts", ".m2ts", ".flv", ".wmv", ".m3u8", ".mpd",
        ".mp3", ".m4a", ".aac", ".ogg", ".opus", ".flac", ".wav"
    };

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant;
    // Pages are untrusted, so no pattern may run for long.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(1);
    private static readonly Regex Tags = new(@"<(meta|source|video)\b[^>]{0,4000}>", Options, Limit);
    private static readonly Regex Attributes = new(@"([\w:-]+)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'>]+))", Options, Limit);
    private static readonly Regex ContentUrl = new(@"""contentUrl""\s*:\s*""([^""]+)""", Options, Limit);
    private static readonly Regex DirectLink = new(@"https?:(?:\\?/){2}[^\s""'<>]+?\.(?:m3u8|mpd|mp4|webm)(?:\?[^\s""'<>\\]*)?(?=[\s""'<>\\]|$)", Options, Limit);
    private static readonly Regex PageTitle = new(@"<title[^>]*>(.*?)</title>", Options, Limit);

    /// <summary>A typed or pasted link as a full http(s) address, or null when it isn't one.</summary>
    public static string? Parse(string input)
    {
        var text = input.Trim();
        if (text.Length == 0 || text.Any(char.IsWhiteSpace))
            return null;
        var hasScheme = text.Contains("://", StringComparison.Ordinal);
        text = (hasScheme ? text : "https://" + text).TrimEnd('.', ',', ';', '!', '"', '\'', '>');
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0)
            return null;
        // A bare word isn't a link, unless the person typed http:// in front of it.
        return hasScheme || uri.Host.Contains('.') || uri.IsLoopback || !uri.IsDefaultPort || uri.AbsolutePath.Length > 1
            ? uri.AbsoluteUri : null;
    }

    private static readonly string[] KeyWords = ["token", "apikey", "signature", "password", "passwd", "secret", "credential"];
    private static readonly string[] KeyNames = ["key", "sig", "auth", "authorization", "authkey", "pass", "pwd", "jwt", "session", "sessionid", "sid", "hdnts", "hdnea", "hdntl"];

    /// <summary>
    /// True for a web link with a key, token or password in it ("?api_key=…", "user:password@"). Those
    /// play but are never written to Iris's files. Judged by the name in front of the value, so a link
    /// that hides its key in the path isn't noticed.
    /// </summary>
    public static bool HasKey(string link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return false;
        if (uri.UserInfo.Length > 0)
            return true;
        // Unescaped, so a whole link carried inside another one is looked at too.
        foreach (var part in Uri.UnescapeDataString(uri.Query + uri.Fragment).Split('?', '&', ';', '#'))
        {
            var equals = part.IndexOf('=');
            if (equals <= 0 || equals == part.Length - 1)
                continue;
            var name = string.Concat(part[..equals].Where(char.IsLetterOrDigit)).ToLowerInvariant();
            if (KeyNames.Contains(name) || KeyWords.Any(name.Contains))
                return true;
        }
        return false;
    }

    /// <summary>The file name in a link without its extension, or "Video".</summary>
    public static string TitleFrom(string link)
    {
        var name = Uri.TryCreate(link, UriKind.Absolute, out var uri) ? Uri.UnescapeDataString(uri.Segments[^1].TrimEnd('/')) : string.Empty;
        var title = Path.GetFileNameWithoutExtension(name).Trim();
        return title.Length > 0 ? title : "Video";
    }

    /// <summary>The kind of file a link names, for the detail line: ".mp4", or ".link" when it doesn't say.</summary>
    public static string ExtensionFrom(string url) => MediaExtensionOf(url) ?? ".link";

    /// <summary>
    /// Follows <paramref name="link"/> and finds its video. When the page can't be read the link
    /// itself is returned, so mpv still gets to try it.
    /// </summary>
    public static async Task<FoundVideo> FindAsync(string link, CancellationToken cancel = default)
    {
        var asIs = new FoundVideo(link, TitleFrom(link), null);
        if (MediaExtensionOf(link) is not null)
            return asIs;
        try
        {
            var address = new Uri(link);
            for (var redirects = 0; redirects <= MaxRedirects; redirects++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, address);
                request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Iris");
                request.Headers.TryAddWithoutValidation("Accept", "text/html,video/*,*/*;q=0.8");
                using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);

                if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
                {
                    var next = new Uri(address, location);
                    if (!IsAllowed(next, address))
                        return asIs;
                    address = next;
                    if (MediaExtensionOf(address.AbsoluteUri) is not null)
                        return asIs with { Url = address.AbsoluteUri };
                    continue;
                }
                if (!response.IsSuccessStatusCode)
                    return asIs;

                var type = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
                if (!type.Contains("html", StringComparison.OrdinalIgnoreCase))
                    return asIs with { Url = address.AbsoluteUri };

                var html = await ReadStartAsync(response, cancel);
                return FromHtml(html, address) ?? asIs;
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or UriFormatException or RegexMatchTimeoutException
                                          || (exception is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            // Offline, blocked or too slow: mpv tries the link and reports what's wrong.
        }
        return asIs;
    }

    /// <summary>The best video a page names, or null when it names none.</summary>
    internal static FoundVideo? FromHtml(string html, Uri page)
    {
        var metas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var sources = new List<(int Score, string Url)>();
        var videos = new List<string>();
        foreach (Match tag in Tags.Matches(html))
        {
            var attributes = ReadAttributes(tag.Value);
            switch (tag.Groups[1].Value.ToLowerInvariant())
            {
                case "meta":
                    if ((attributes.GetValueOrDefault("property") ?? attributes.GetValueOrDefault("name")) is { } name
                        && attributes.GetValueOrDefault("content") is { } content)
                        metas.TryAdd(name, content);
                    break;
                case "source" when attributes.GetValueOrDefault("src") is { } src:
                    var kind = attributes.GetValueOrDefault("type") ?? string.Empty;
                    var isStream = kind.Contains("mpegurl", StringComparison.OrdinalIgnoreCase) || src.Contains(".m3u8", StringComparison.OrdinalIgnoreCase);
                    sources.Add((isStream ? 3 : kind.StartsWith("video/", StringComparison.OrdinalIgnoreCase) ? 2 : 1, src));
                    break;
                case "video" when attributes.GetValueOrDefault("src") is { } videoSource:
                    videos.Add(videoSource);
                    break;
            }
        }

        // Many sites put their web player's page in og:video; only a real video is any use here.
        var metaIsVideo = metas.GetValueOrDefault("og:video:type") is { } metaType && !metaType.Contains("html", StringComparison.OrdinalIgnoreCase);
        var named = new[] { "og:video:secure_url", "og:video:url", "og:video", "twitter:player:stream" }
            .Select(name => metas.GetValueOrDefault(name)).OfType<string>()
            .Where(url => metaIsVideo || MediaExtensionOf(url) is not null);
        var candidates = named
            .Concat(sources.OrderByDescending(source => source.Score).Select(source => source.Url))
            .Concat(videos)
            .Concat(ContentUrl.Matches(html).Select(match => match.Groups[1].Value))
            .Concat(DirectLink.Matches(html).Select(match => match.Value));

        foreach (var candidate in candidates)
        {
            var text = WebUtility.HtmlDecode(candidate).Replace("\\/", "/", StringComparison.Ordinal).Trim();
            if (text.Length == 0 || !Uri.TryCreate(page, text, out var url) || !IsAllowed(url, page))
                continue;
            var title = metas.GetValueOrDefault("og:title") ?? metas.GetValueOrDefault("twitter:title")
                        ?? (PageTitle.Match(html) is { Success: true } match ? match.Groups[1].Value : null);
            title = WebUtility.HtmlDecode(title ?? string.Empty).Trim();
            // Like a browser: a secure page's address isn't sent along to an insecure one.
            var referer = page.Scheme == "https" && url.Scheme == "http" ? null : page.GetLeftPart(UriPartial.Query);
            return new FoundVideo(url.AbsoluteUri, title.Length > 0 ? title : TitleFrom(page.AbsoluteUri), referer);
        }
        return null;
    }

    /// <summary>Only web addresses, and never from a site on the internet to something running on this PC.</summary>
    private static bool IsAllowed(Uri target, Uri from)
        => target.Scheme is "http" or "https" && (!target.IsLoopback || from.IsLoopback);

    private static string? MediaExtensionOf(string url)
    {
        if (!Uri.TryCreate(url, UriKind.RelativeOrAbsolute, out var uri))
            return null;
        var path = uri.IsAbsoluteUri ? uri.AbsolutePath : url.Split('?', '#')[0];
        var dot = path.LastIndexOf('.');
        return dot >= 0 && MediaExtensions.Contains(path[dot..]) ? path[dot..].ToLowerInvariant() : null;
    }

    private static Dictionary<string, string> ReadAttributes(string tag)
    {
        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in Attributes.Matches(tag))
            attributes.TryAdd(match.Groups[1].Value, match.Groups[2].Success ? match.Groups[2].Value
                : match.Groups[3].Success ? match.Groups[3].Value : match.Groups[4].Value);
        return attributes;
    }

    private static async Task<string> ReadStartAsync(HttpResponseMessage response, CancellationToken cancel)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancel);
        var buffer = new byte[MaxPageBytes];
        // The client's own time limit stops at the headers; a page that trickles in gets its own.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, limit.Token);
        return Encoding.UTF8.GetString(buffer, 0, length);
    }
}
