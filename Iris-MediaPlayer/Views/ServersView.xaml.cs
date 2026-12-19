using Iris_MediaPlayer.Models;
using Iris_MediaPlayer.Services;
using Iris_MediaPlayer.Services.Jellyfin;
using Iris_MediaPlayer.Services.Stash;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;

namespace Iris_MediaPlayer.Views;

/// <summary>
/// The media-servers section of the rail. Shows the server in front (<see cref="MediaServers.Active"/>):
/// Jellyfin, Stash or WebDAV, each with its own pages and server menu. With nothing connected, or while
/// adding a server from the menu, it shows that server's connect screen (or a chooser).
/// </summary>
public sealed partial class ServersView : UserControl
{
    /// <summary>A server being added from the menu; its connect screen shows until it's connected or cancelled.</summary>
    private MediaServerKind? _adding;
    private bool _isActive;

    public ServersView()
    {
        InitializeComponent();
        JellyfinPage.PlayRequested += (_, request) => PlayRequested?.Invoke(this, request);
        StashPage.PlayRequested += (_, request) => PlayRequested?.Invoke(this, request);
        WebDavPage.PlayRequested += (_, request) => PlayRequested?.Invoke(this, request);
        // A server was added, removed or picked: whatever was being added is done with.
        MediaServers.Changed += () => DispatcherQueue.TryEnqueue(EndAdding);
        MediaServers.AddRequested += (kind, address) => DispatcherQueue.TryEnqueue(() =>
        {
            if (kind == MediaServerKind.None)
            {
                EndAdding();
                return;
            }
            _adding = kind;
            Update();
            switch (kind)
            {
                case MediaServerKind.Jellyfin:
                    JellyfinPage.ShowConnect(address);
                    break;
                case MediaServerKind.Stash:
                    StashPage.ShowConnect();
                    break;
                case MediaServerKind.WebDav:
                    WebDavPage.ShowConnect();
                    break;
            }
        });
    }

    internal void Initialize(LibraryStore store)
    {
        var menu = new VideoMenu(store, this);
        menu.PlayRequested += (_, request) => PlayRequested?.Invoke(this, request);
        JellyfinPage.Menu = StashPage.Menu = WebDavPage.Menu = menu;
    }

    /// <summary>Puts a server in front and opens one of its titles.</summary>
    internal void OpenItem(SavedServer server, object item)
    {
        MediaServers.Active = server;
        if (item is JellyfinItem title)
            JellyfinPage.OpenItem(title);
        else if (item is StashItem scene)
            StashPage.OpenItem(scene);
    }

    /// <summary>Ctrl+F: the search of the server in front, where it has its own.</summary>
    public void FocusSearch()
    {
        if (JellyfinPage.Visibility == Visibility.Visible)
            JellyfinPage.FocusSearch();
    }

    private void EndAdding()
    {
        _adding = null;
        JellyfinPage.EndConnect();
        StashPage.EndConnect();
        WebDavPage.EndConnect();
        Update();
    }

    public event EventHandler<PlayRequest>? PlayRequested;

    public void Activate()
    {
        _isActive = true;
        Update();
    }

    public void Deactivate()
    {
        _isActive = false;
        JellyfinPage.Deactivate();
        StashPage.Deactivate();
    }

    public void RefreshAfterPlayback()
    {
        if (JellyfinPage.Visibility == Visibility.Visible)
            JellyfinPage.RefreshAfterPlayback();
        else if (StashPage.Visibility == Visibility.Visible)
            StashPage.RefreshAfterPlayback();
    }

    private void Update()
    {
        var kind = _adding ?? MediaServers.Active?.Kind ?? MediaServerKind.None;
        JellyfinPage.Visibility = kind == MediaServerKind.Jellyfin ? Visibility.Visible : Visibility.Collapsed;
        StashPage.Visibility = kind == MediaServerKind.Stash ? Visibility.Visible : Visibility.Collapsed;
        WebDavPage.Visibility = kind == MediaServerKind.WebDav ? Visibility.Visible : Visibility.Collapsed;
        Chooser.Visibility = kind == MediaServerKind.None ? Visibility.Visible : Visibility.Collapsed;
        StashCard.Visibility = AppSettings.StashEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (!_isActive)
            return;

        if (kind == MediaServerKind.Jellyfin)
            JellyfinPage.Activate();
        else
            JellyfinPage.Deactivate();
        if (kind == MediaServerKind.Stash)
            StashPage.Activate();
        else
            StashPage.Deactivate();
        if (kind == MediaServerKind.WebDav)
            WebDavPage.Activate();
    }

    private void AddServer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse<MediaServerKind>(tag, out var kind))
            MediaServers.RequestAdd(kind);
    }
}
