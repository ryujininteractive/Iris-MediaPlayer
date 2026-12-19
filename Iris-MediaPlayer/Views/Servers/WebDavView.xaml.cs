using Iris_MediaPlayer.Models;
using Iris_MediaPlayer.Services;
using Iris_MediaPlayer.Services.WebDav;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Iris_MediaPlayer.Views.Servers;

/// <summary>A folder or video in the list.</summary>
public sealed class WebDavRow
{
    internal WebDavRow(WebDavEntry entry)
    {
        Entry = entry;
    }

    internal WebDavEntry Entry { get; }
    public string Name => Entry.Name;
    public string Glyph => Entry.IsFolder ? "\uE8B7" : "\uE8B2";
    public string Detail => string.Join("  ·  ", new[]
    {
        Entry.IsFolder ? "Folder" : null,
        Entry.Size is { } size and > 0 && !Entry.IsFolder ? size >= 1_000_000_000 ? $"{size / 1_000_000_000d:0.0} GB" : $"{size / 1_000_000d:0} MB" : null,
        Entry.Modified?.ToString("d")
    }.OfType<string>());
}

/// <summary>
/// A WebDAV server's folders. Not connected: address, user name and password. Connected: the folders
/// and videos in one folder, with the way back along the top. A video plays with the rest of its
/// folder as the queue, and with the subtitle files next to it.
/// </summary>
public sealed partial class WebDavView : UserControl
{
    private SavedServer? _server;
    private WebDavClient? _client;
    /// <summary>The server's top folder, then the folders opened inside it.</summary>
    private readonly List<(string Name, Uri Url)> _path = [];
    private IReadOnlyList<WebDavEntry> _entries = [];
    private CancellationTokenSource? _loading;
    private bool _hasLoaded;

    public WebDavView()
    {
        InitializeComponent();
        MediaServers.CurrentChanged += kind =>
        {
            if (kind == MediaServerKind.WebDav)
                DispatcherQueue.TryEnqueue(ShowCurrentState);
        };
    }

    public event EventHandler<PlayRequest>? PlayRequested;

    /// <summary>The right-click menu, shared with the rest of Iris.</summary>
    public VideoMenu? Menu { get; set; }

    public void Activate()
    {
        if (!_hasLoaded)
            ShowCurrentState();
    }

    public void ShowConnect()
    {
        _hasLoaded = true;
        ConnectRoot.Visibility = Visibility.Visible;
        BrowseRoot.Visibility = Visibility.Collapsed;
        ErrorBar.IsOpen = false;
        PasswordBox.Password = string.Empty;
        CancelButton.Visibility = MediaServers.All.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        AddressBox.Focus(FocusState.Programmatic);
    }

    /// <summary>Adding was cancelled or finished: back to the folders, when a server is connected.</summary>
    public void EndConnect()
    {
        if (ConnectRoot.Visibility == Visibility.Visible && WebDavSession.Current is not null)
            ShowCurrentState();
    }

    private void ShowCurrentState()
    {
        _hasLoaded = true;
        _server = WebDavSession.Current;
        if (_server is null)
        {
            _client = null;
            ShowConnect();
            return;
        }
        _client = WebDavSession.CreateClient(_server);
        ConnectRoot.Visibility = Visibility.Collapsed;
        BrowseRoot.Visibility = Visibility.Visible;
        ServerNameText.Text = _server.Name;
        _path.Clear();
        _path.Add((_server.Name, _client.Root));
        _ = LoadAsync();
    }

    // ---------- Folders ----------

    private async Task LoadAsync()
    {
        if (_client is null || _path.Count == 0)
            return;
        _loading?.Cancel();
        var cancel = _loading = new CancellationTokenSource();
        Message.Visibility = Visibility.Collapsed;
        Breadcrumb.ItemsSource = _path.Select(folder => folder.Name).ToList();
        Rows.ItemsSource = null;
        LoadingRing.IsActive = true;
        try
        {
            var entries = await _client.ListAsync(_path[^1].Url, cancel.Token);
            if (cancel.IsCancellationRequested)
                return;
            _entries = entries;
            var rows = entries.Where(entry => entry.IsFolder && !entry.Name.StartsWith('.')).OrderBy(entry => entry.Name, NaturalStringComparer.Instance)
                .Concat(Videos()).Select(entry => new WebDavRow(entry)).ToList();
            Rows.ItemsSource = rows;
            RowsScroller.ChangeView(null, 0, null, disableAnimation: true);
            if (rows.Count == 0)
                ShowMessage("No videos here", "This folder has no videos or folders in it.", null);
        }
        catch (WebDavException exception) when (!cancel.IsCancellationRequested)
        {
            ShowMessage("Couldn’t open this folder", exception.Message, "Try again");
        }
        catch (OperationCanceledException)
        {
            // Another folder was opened meanwhile.
        }
        finally
        {
            if (ReferenceEquals(_loading, cancel))
                LoadingRing.IsActive = false;
        }
    }

    private IEnumerable<WebDavEntry> Videos()
        => _entries.Where(entry => WebDavClient.IsVideo(entry) && !entry.Name.StartsWith('.')).OrderBy(entry => entry.Name, NaturalStringComparer.Instance);

    private void ShowMessage(string title, string text, string? action)
    {
        Message.Show("\uE8B7", title, text, action);
        Message.Visibility = Visibility.Visible;
    }

    private async void Row_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: WebDavRow row } || _client is null || _server is null)
            return;
        if (row.Entry.IsFolder)
        {
            _path.Add((row.Name, row.Entry.Url));
            await LoadAsync();
            return;
        }
        var queue = Videos().Select(entry => ServerMedia.ToMediaItem(_client, _server, entry, _entries)).ToList();
        var media = queue.First(item => item.StreamUrl == row.Entry.Url.AbsoluteUri);
        PlayRequested?.Invoke(this, new PlayRequest(media, queue));
    }

    private void Row_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is Button { Tag: WebDavRow { Entry.IsFolder: false } row } button && _client is not null && _server is not null)
            Menu?.Show(button, ServerMedia.ToMediaItem(_client, _server, row.Entry, _entries), args);
    }

    private async void Breadcrumb_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Index < 0 || args.Index >= _path.Count - 1)
            return;
        _path.RemoveRange(args.Index + 1, _path.Count - args.Index - 1);
        await LoadAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void Message_ActionClick(object? sender, EventArgs e) => await LoadAsync();

    private void ServerMenu_Opening(object? sender, object e) => ServerMenu.Fill(ServerMenuFlyout, _server, () => _ = LoadAsync());

    // ---------- Connecting ----------

    private async void Connect_Click(object sender, RoutedEventArgs e) => await ConnectAsync();

    private async void Field_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter && ConnectButton.IsEnabled)
        {
            e.Handled = true;
            await ConnectAsync();
        }
    }

    private async Task ConnectAsync()
    {
        if (WebDavClient.NormalizeAddress(AddressBox.Text) is not { } address)
        {
            ShowError("Type the folder’s address, like https://nas.example.com/dav. The user name and password go in their own boxes.");
            return;
        }

        ErrorBar.IsOpen = false;
        ConnectButton.IsEnabled = false;
        ConnectButton.Content = "Connecting…";
        try
        {
            var userName = UserNameBox.Text.Trim();
            var client = new WebDavClient(address, userName, PasswordBox.Password);
            await client.ListAsync(client.Root);
            WebDavSession.Save(address, userName, PasswordBox.Password, NameBox.Text);
            AddressBox.Text = UserNameBox.Text = NameBox.Text = PasswordBox.Password = string.Empty;
        }
        catch (Exception exception) when (exception is WebDavException or InvalidOperationException)
        {
            ShowError(exception.Message);
        }
        finally
        {
            ConnectButton.IsEnabled = true;
            ConnectButton.Content = "Connect";
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => MediaServers.RequestAdd(MediaServerKind.None);

    private void ShowError(string message)
    {
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
    }
}
