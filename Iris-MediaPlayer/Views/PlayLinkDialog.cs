using Iris_MediaPlayer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Threading.Tasks;

namespace Iris_MediaPlayer.Views;

/// <summary>"Play link": a box for a web address, and the links played before.</summary>
internal static class PlayLinkDialog
{
    /// <summary>The link to play, or null when cancelled.</summary>
    public static async Task<string?> ShowAsync(XamlRoot root, LibraryStore store)
    {
        string? chosen = null;
        var box = new TextBox { PlaceholderText = "https://", Header = "Link to a video, or to a web page with one", IsSpellCheckEnabled = false, CornerRadius = new CornerRadius(10) };
        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false, Message = "That doesn’t look like a web link." };
        var recent = new StackPanel { Spacing = 2 };
        var content = new StackPanel { Spacing = 14, Width = 480 };
        content.Children.Add(box);
        content.Children.Add(error);
        content.Children.Add(recent);

        var dialog = Dialogs.Create(root, "Play link", content);
        dialog.PrimaryButtonText = "Play";
        dialog.CloseButtonText = "Cancel";
        dialog.DefaultButton = ContentDialogButton.Primary;
        dialog.Opened += (_, _) => box.Focus(FocusState.Programmatic);
        box.TextChanged += (_, _) => error.IsOpen = false;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            chosen = LinkFinder.Parse(box.Text);
            error.IsOpen = args.Cancel = chosen is null;
        };

        FillRecent();
        await Dialogs.TryShowAsync(dialog);
        return chosen;

        void FillRecent()
        {
            recent.Children.Clear();
            var links = RemoteMedia.RecentLinks();
            if (links.Count == 0)
                return;

            var header = new Grid();
            header.Children.Add(new TextBlock
            {
                Text = "RECENT LINKS", VerticalAlignment = VerticalAlignment.Center,
                Style = (Style)Application.Current.Resources["IrisLabelTextStyle"]
            });
            var clear = new HyperlinkButton { Content = "Clear all", HorizontalAlignment = HorizontalAlignment.Right };
            clear.Click += (_, _) =>
            {
                foreach (var (link, _) in links)
                    Forget(link);
                FillRecent();
            };
            header.Children.Add(clear);
            recent.Children.Add(header);

            var rows = new StackPanel { Padding = new Thickness(0, 0, 14, 0) };
            foreach (var (link, entry) in links)
                rows.Children.Add(CreateRow(link, entry));
            recent.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 280 });
        }

        Grid CreateRow(string link, RemoteEntry entry)
        {
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = entry.Title, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock
            {
                Text = link, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = (Brush)Application.Current.Resources["IrisTextTertiaryBrush"]
            });
            var play = new Button { Content = text, Height = 52, Style = (Style)Application.Current.Resources["IrisSheetRowButtonStyle"] };
            play.Click += (_, _) =>
            {
                chosen = link;
                dialog.Hide();
            };
            var remove = new Button
            {
                Content = new FontIcon { Glyph = "\uE711", FontSize = 12 },
                Style = (Style)Application.Current.Resources["IrisIconButtonStyle"]
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, $"Remove {entry.Title}");
            ToolTipService.SetToolTip(remove, "Remove from recent links");
            remove.Click += (_, _) =>
            {
                Forget(link);
                FillRecent();
            };
            Grid.SetColumn(remove, 1);

            var row = new Grid { ColumnSpacing = 4 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(play);
            row.Children.Add(remove);
            return row;
        }

        void Forget(string link)
        {
            if (store.ResolveMedia(link) is { } media)
                store.ForgetLink(media);
        }
    }
}
