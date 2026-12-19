using System;
using Windows.Media;

namespace Iris_MediaPlayer.Services;

/// <summary>
/// Puts the playing video in Windows' media panel (next to the volume, and on the lock screen) and
/// receives the keyboard's and headset's media keys, also while another app is in front.
/// </summary>
internal sealed class SystemMediaControls
{
    private readonly SystemMediaTransportControls _controls;

    /// <summary><paramref name="pressed"/> is called on a background thread.</summary>
    public SystemMediaControls(IntPtr window, Action<SystemMediaTransportControlsButton> pressed)
    {
        _controls = SystemMediaTransportControlsInterop.GetForWindow(window);
        _controls.IsPlayEnabled = true;
        _controls.IsPauseEnabled = true;
        _controls.ButtonPressed += (_, e) => pressed(e.Button);
    }

    public void Show(string title, string details, bool hasPrevious, bool hasNext, bool paused)
    {
        _controls.IsEnabled = true;
        _controls.IsPreviousEnabled = hasPrevious;
        _controls.IsNextEnabled = hasNext;
        _controls.DisplayUpdater.Type = MediaPlaybackType.Video;
        _controls.DisplayUpdater.VideoProperties.Title = title;
        _controls.DisplayUpdater.VideoProperties.Subtitle = details;
        _controls.DisplayUpdater.Update();
        SetPaused(paused);
    }

    public void SetPaused(bool paused)
        => _controls.PlaybackStatus = paused ? MediaPlaybackStatus.Paused : MediaPlaybackStatus.Playing;

    /// <summary>Takes the video out of the panel and gives the media keys back to other apps.</summary>
    public void Hide()
    {
        _controls.PlaybackStatus = MediaPlaybackStatus.Closed;
        _controls.DisplayUpdater.ClearAll();
        _controls.DisplayUpdater.Update();
        _controls.IsEnabled = false;
    }
}
