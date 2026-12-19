using Iris_MediaPlayer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Iris_MediaPlayer.Views.Controls;

/// <summary>
/// A card per theme, each painted in its own colours; the chosen one has an accent ring. "Your
/// colour" adds a slider around the colour wheel. Used in Settings and the first-run steps.
/// </summary>
public sealed partial class ThemePicker : StackPanel
{
    private const int Columns = 3;

    private readonly List<(Button Button, string Id)> _cards = [];
    private readonly StackPanel _colorRow = new() { Spacing = 2, Margin = new Thickness(6, 0, 6, 0) };
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private double _hue = Themes.CustomHue;

    public ThemePicker()
    {
        Spacing = 14;
        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 12 };
        for (var column = 0; column < Columns; column++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foreach (var theme in Themes.All)
        {
            if (_cards.Count % Columns == 0)
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var card = CreateCard(theme);
            Grid.SetColumn(card, _cards.Count % Columns);
            Grid.SetRow(card, _cards.Count / Columns);
            grid.Children.Add(card);
            _cards.Add((card, theme.Id));
        }
        Children.Add(grid);

        BuildColorRow();
        Children.Add(_colorRow);

        _saveTimer.Tick += (_, _) => SaveHue();
        // Settings and the first-run steps each have a picker, and Windows can change the colours too.
        Loaded += (_, _) =>
        {
            ShowCurrent();
            Themes.Changed -= ShowCurrent;
            Themes.Changed += ShowCurrent;
        };
        Unloaded += (_, _) => Themes.Changed -= ShowCurrent;
        ShowCurrent();
    }

    private Button CreateCard(IrisTheme theme)
    {
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(CreatePreview(theme));
        content.Children.Add(new TextBlock { Text = theme.Name, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(2, 0, 0, 0) });

        var button = new Button
        {
            Content = content,
            Padding = new Thickness(6, 6, 6, 8),
            CornerRadius = new CornerRadius(14),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent)
        };
        ToolTipService.SetToolTip(button, theme.Description);
        AutomationProperties.SetName(button, $"{theme.Name} theme");
        button.Click += (_, _) => Themes.Apply(theme.Id == Themes.CustomId ? Themes.Custom(_hue) : Themes.All.First(current => current.Id == theme.Id));
        return button;
    }

    /// <summary>A tiny Iris window: the background, a card with a title line and an accent button.</summary>
    private static Grid CreatePreview(IrisTheme theme)
    {
        var card = new StackPanel
        {
            Spacing = 6,
            Padding = new Thickness(10),
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(theme.Surface)
        };
        void Line(double height, double width, Windows.UI.Color color) => card.Children.Add(new Border
        {
            Height = height, Width = width, CornerRadius = new CornerRadius(height / 2),
            HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(color)
        });
        Line(6, 56, theme.Text);
        Line(5, 38, theme.TextTertiary);
        Line(12, 34, theme.Accent);
        return new Grid
        {
            Height = 78,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(theme.Background),
            Padding = new Thickness(10),
            Children = { card }
        };
    }

    private void BuildColorRow()
    {
        var wheel = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 0) };
        for (var step = 0; step <= 24; step++)
            wheel.GradientStops.Add(new GradientStop { Color = Themes.Custom(step / 24d).Accent, Offset = step / 24d });
        _colorRow.Children.Add(new Border { Height = 10, CornerRadius = new CornerRadius(5), Background = wheel });

        var slider = new Slider { Minimum = 0, Maximum = 360, StepFrequency = 1, Value = _hue * 360, IsThumbToolTipEnabled = false };
        AutomationProperties.SetName(slider, "Theme colour");
        slider.ValueChanged += (_, args) =>
        {
            _hue = args.NewValue / 360;
            Themes.Apply(Themes.Custom(_hue), save: false);
            _saveTimer.Stop();
            _saveTimer.Start();
        };
        // Closing Iris or leaving the page straight after dragging still keeps the colour.
        slider.Unloaded += (_, _) =>
        {
            if (_saveTimer.IsEnabled)
                SaveHue();
        };
        _colorRow.Children.Add(slider);
    }

    private void SaveHue()
    {
        _saveTimer.Stop();
        Themes.CustomHue = _hue;
    }

    private void ShowCurrent()
    {
        foreach (var (button, id) in _cards)
        {
            var isCurrent = id == Themes.Current.Id;
            button.BorderBrush = (Brush)Application.Current.Resources[isCurrent ? "IrisAccentBrush" : "IrisStrokeBrush"];
            button.BorderThickness = new Thickness(isCurrent ? 2 : 1);
            AutomationProperties.SetItemStatus(button, isCurrent ? "Current theme" : string.Empty);
            // These two change colour, so their small picture does too.
            if (isCurrent && id is Themes.CustomId or Themes.WindowsId && button.Content is StackPanel content)
                content.Children[0] = CreatePreview(id == Themes.Current.Id ? Themes.Current : Themes.All.First(theme => theme.Id == id));
        }
        _colorRow.Visibility = Themes.Current.Id == Themes.CustomId ? Visibility.Visible : Visibility.Collapsed;
    }
}
