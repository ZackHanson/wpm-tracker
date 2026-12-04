namespace WpmTracker.Core.Models;

public sealed class TrackerSettings
{
    /// <summary>Minimum number of words in a burst to be recorded (default: 3).</summary>
    public int MinWords { get; set; } = 3;

    /// <summary>When true, any mouse click immediately ends the current burst so click times are filtered out.</summary>
    public bool FilterOnClick { get; set; } = true;

    /// <summary>When true (and FilterOnClick is true), discards even 3+ word bursts if they end with a mouse click instead of a typing pause.</summary>
    public bool DiscardBurstOnClick { get; set; } = false;

    /// <summary>Seconds of inactivity before a typing burst automatically finishes.</summary>
    public double PauseTimeoutSeconds { get; set; } = 2.5;

    /// <summary>Minimum burst duration in seconds to prevent accidental key-mash spikes.</summary>
    public double MinimumBurstSeconds { get; set; } = 0.5;

    /// <summary>Upper WPM sanity threshold to filter out synthetic pastes or key-mashing noise.</summary>
    public double MaxPlausibleWpm { get; set; } = 280.0;

    /// <summary>Minimize to the Windows system tray when closing the main window.</summary>
    public bool MinimizeToTrayOnClose { get; set; } = true;

    public TrackerSettings Clone() => new()
    {
        MinWords = Math.Clamp(MinWords, 1, 50),
        FilterOnClick = FilterOnClick,
        DiscardBurstOnClick = DiscardBurstOnClick,
        PauseTimeoutSeconds = Math.Clamp(PauseTimeoutSeconds, 0.8, 15.0),
        MinimumBurstSeconds = Math.Clamp(MinimumBurstSeconds, 0.2, 5.0),
        MaxPlausibleWpm = Math.Clamp(MaxPlausibleWpm, 100.0, 450.0),
        MinimizeToTrayOnClose = MinimizeToTrayOnClose
    };
}
