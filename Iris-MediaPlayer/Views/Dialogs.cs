using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Threading.Tasks;

namespace Iris_MediaPlayer.Views;

/// <summary>Dialogs in Iris's look.</summary>
internal static class Dialogs
{
    public static ContentDialog Create(XamlRoot root, string title, object content) => new()
    {
        Title = title,
        Content = content,
        XamlRoot = root,
        Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
        RequestedTheme = ElementTheme.Dark
    };

    /// <summary>Shows a dialog; None when another one is already open (Windows allows one at a time).</summary>
    public static async Task<ContentDialogResult> TryShowAsync(ContentDialog dialog)
    {
        try
        {
            return await dialog.ShowAsync();
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return ContentDialogResult.None;
        }
    }

    /// <summary>Asks before something that can't be undone. Cancel is the default button.</summary>
    public static async Task<bool> ConfirmAsync(XamlRoot root, string title, string message, string confirm, UIElement? extra = null)
    {
        var content = new StackPanel { Spacing = 14, MaxWidth = 460 };
        content.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        if (extra is not null)
            content.Children.Add(extra);
        var dialog = Create(root, title, content);
        dialog.PrimaryButtonText = confirm;
        dialog.CloseButtonText = "Cancel";
        dialog.DefaultButton = ContentDialogButton.Close;
        return await TryShowAsync(dialog) == ContentDialogResult.Primary;
    }

    public static async Task ShowMessageAsync(XamlRoot root, string title, string message)
    {
        var dialog = Create(root, title, new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 });
        dialog.CloseButtonText = "OK";
        await TryShowAsync(dialog);
    }
}
