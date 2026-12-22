using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Iris_MediaPlayer.Services;

/// <summary>The equaliser's bands and presets, and the FFmpeg filters that change the sound.</summary>
internal static class SoundFilter
{
    /// <summary>The most a band can be turned up or down, in dB.</summary>
    public const int MaximumGain = 12;

    /// <summary>Middle of each band, in Hz.</summary>
    public static readonly int[] Bands = [31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];

    /// <summary>Gains in dB for each of <see cref="Bands"/>. The first one is the same as off.</summary>
    public static readonly (string Name, int[] Gains)[] Presets =
    [
        ("Flat", [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ("Voice boost", [-6, -5, -3, -1, 1, 4, 5, 4, 1, 0]),
        ("Bass boost", [6, 6, 5, 3, 1, 0, 0, 0, 0, 0]),
        ("Treble boost", [0, 0, 0, 0, 0, 1, 2, 4, 6, 6]),
        ("Music", [4, 3, 2, 0, -1, -1, 0, 2, 3, 4])
    ];

    /// <summary>Reads saved gains ("4,3,…"); anything that doesn't fit the bands is flat.</summary>
    public static int[] ParseGains(string? text)
    {
        var parts = (text ?? string.Empty).Split(',');
        var gains = new int[Bands.Length];
        if (parts.Length != gains.Length)
            return gains;
        for (var index = 0; index < gains.Length; index++)
        {
            if (!int.TryParse(parts[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out var gain))
                return new int[Bands.Length];
            gains[index] = Math.Clamp(gain, -MaximumGain, MaximumGain);
        }
        return gains;
    }

    public static string FormatGains(IEnumerable<int> gains)
        => string.Join(',', gains.Select(gain => gain.ToString(CultureInfo.InvariantCulture)));

    /// <summary>The FFmpeg filter chain, or an empty string when the sound is left alone.</summary>
    public static string BuildChain(IReadOnlyList<int> gains, bool levelVolume)
    {
        var filters = new List<string>();
        for (var index = 0; index < Bands.Length; index++)
        {
            if (gains[index] != 0)
                filters.Add(string.Create(CultureInfo.InvariantCulture, $"equalizer=f={Bands[index]}:t=o:w=1:g={gains[index]}"));
        }
        // Loud parts are pressed down and everything is raised, so voices come up and explosions don't.
        if (levelVolume)
            filters.Add("acompressor=threshold=0.06:ratio=6:attack=5:release=300:makeup=4");
        // Last, so turning things up never crackles.
        if (filters.Count > 0)
            filters.Add("alimiter=limit=0.95:level=0");
        return string.Join(',', filters);
    }
}
