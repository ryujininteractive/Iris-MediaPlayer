using Iris_MediaPlayer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Linq;

namespace Iris_MediaPlayer.Views;

/// <summary>The steps shown once to new people and after updating from 1.4.0: pick a theme, add videos, connect a server.</summary>
public sealed partial class FirstRunView : UserControl
{
    private const int Steps = 3;

    private LibraryStore? _store;
    private int _step;

    public FirstRunView()
    {
        InitializeComponent();
        Loaded += (_, _) => NextButton.Focus(FocusState.Programmatic);
    }

    /// <summary>Done or skipped.</summary>
    public event EventHandler? Finished;

    public event EventHandler? AddFolderRequested;

    /// <summary>A server was picked in the last step: Iris opens its connect screen.</summary>
    internal event EventHandler<MediaServerKind>? ConnectRequested;

    internal void Initialize(LibraryStore store)
    {
        _store = store;
        store.LibraryChanged += ShowFolders;
        ShowStep(0);
    }

    private void ShowStep(int step)
    {
        _step = step;
        StepText.Text = $"STEP {step + 1} OF {Steps}";
        (TitleText.Text, DescriptionText.Text) = step switch
        {
            0 => ("Welcome to Iris", "Pick a look you like. You can change it any time in Settings."),
            1 => ("Where are your videos?", "Add a folder and Iris finds the videos in it. They stay where they are."),
            _ when MediaServers.All is { Count: > 0 } servers => ("Your media servers",
                $"Connected: {string.Join(", ", servers.Select(server => server.Name).Distinct())}. You can add another one, or you’re done."),
            _ => ("Got a media server?", "Connect one to watch from it here too. If you don’t have one, you’re done.")
        };
        ThemeStep.Visibility = step == 0 ? Visibility.Visible : Visibility.Collapsed;
        VideosStep.Visibility = step == 1 ? Visibility.Visible : Visibility.Collapsed;
        ServerStep.Visibility = step == 2 ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = step > 0 ? Visibility.Visible : Visibility.Collapsed;
        SkipButton.Visibility = step < Steps - 1 ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Content = step < Steps - 1 ? "Next" : "Start watching";
        ShowFolders();
    }

    private void ShowFolders()
        => FoldersText.Text = _store?.FolderPaths.Count switch
        {
            null or 0 => "No folders yet",
            1 => "1 folder added",
            var count => $"{count} folders added"
        };

    private void AddFolder_Click(object sender, RoutedEventArgs e) => AddFolderRequested?.Invoke(this, EventArgs.Empty);

    private void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string kind })
            ConnectRequested?.Invoke(this, Enum.Parse<MediaServerKind>(kind));
    }

    private void Back_Click(object sender, RoutedEventArgs e) => ShowStep(_step - 1);

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_step < Steps - 1)
            ShowStep(_step + 1);
        else
            Finished?.Invoke(this, EventArgs.Empty);
    }

    private void Skip_Click(object sender, RoutedEventArgs e) => Finished?.Invoke(this, EventArgs.Empty);
}
