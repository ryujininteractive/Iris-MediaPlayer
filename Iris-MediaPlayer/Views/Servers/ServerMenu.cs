using Iris_MediaPlayer.Services;
using Iris_MediaPlayer.Services.Jellyfin;
using Microsoft.UI.Xaml.Controls;
using System;

namespace Iris_MediaPlayer.Views.Servers;

/// <summary>
/// The server chip's menu, shared by every media-server page: the saved servers and users (tick on the
/// one shown; pick another to switch), another user for Jellyfin, Add server, Refresh, and Sign out
/// (Jellyfin) or Disconnect (the rest).
/// </summary>
internal static class ServerMenu
{
    public static void Fill(MenuFlyout menu, SavedServer? current, Action refresh)
    {
        menu.Items.Clear();
        if (current is null)
            return;

        foreach (var server in MediaServers.All)
        {
            var item = new ToggleMenuFlyoutItem { Text = server.Label, IsChecked = server.Id == current.Id, Icon = Icon(GlyphFor(server.Kind)) };
            item.Click += (_, _) =>
            {
                if (server.Id != current.Id)
                    MediaServers.Active = server;
                else
                    item.IsChecked = true;
            };
            menu.Items.Add(item);
        }

        menu.Items.Add(new MenuFlyoutSeparator());
        if (current.Kind == MediaServerKind.Jellyfin)
            menu.Items.Add(Item("Add another user…", "\uE77B", () => MediaServers.RequestAdd(MediaServerKind.Jellyfin, current.Address)));
        var add = new MenuFlyoutSubItem { Text = "Add server", Icon = Icon("\uE710") };
        add.Items.Add(Item("Jellyfin", GlyphFor(MediaServerKind.Jellyfin), () => MediaServers.RequestAdd(MediaServerKind.Jellyfin)));
        add.Items.Add(Item("WebDAV", GlyphFor(MediaServerKind.WebDav), () => MediaServers.RequestAdd(MediaServerKind.WebDav)));
        if (AppSettings.StashEnabled)
            add.Items.Add(Item("Stash", GlyphFor(MediaServerKind.Stash), () => MediaServers.RequestAdd(MediaServerKind.Stash)));
        var plex = Item("Plex  ·  Coming soon", GlyphFor(MediaServerKind.Plex), () => { });
        plex.IsEnabled = false;
        add.Items.Add(plex);
        menu.Items.Add(add);

        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item("Refresh", "\uE72C", refresh));
        menu.Items.Add(Item(current.Kind == MediaServerKind.Jellyfin ? "Sign out" : "Disconnect", "\uF3B1", async () =>
        {
            if (current.Kind == MediaServerKind.Jellyfin)
                await JellyfinSession.SignOutAsync(current);
            else
                MediaServers.Remove(current);
        }));
    }

    public static string GlyphFor(MediaServerKind kind) => kind switch
    {
        MediaServerKind.Stash => "\uE8F1",
        MediaServerKind.Plex => "\uE768",
        MediaServerKind.WebDav => "\uE8B7",
        _ => "\uE774"
    };

    private static MenuFlyoutItem Item(string text, string glyph, Action click)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = Icon(glyph) };
        item.Click += (_, _) => click();
        return item;
    }

    private static FontIcon Icon(string glyph) => new() { Glyph = glyph };
}
