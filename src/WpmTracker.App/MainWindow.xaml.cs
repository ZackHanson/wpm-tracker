using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using WpmTracker.App.Controls;
using WpmTracker.App.Native;
using WpmTracker.App.Services;
using WpmTracker.Core.Analytics;
using WpmTracker.Core.Engine;
using WpmTracker.Core.Models;
using WpmTracker.Core.Storage;

namespace WpmTracker.App;

public partial class MainWindow : Window
{
    private readonly ArchiveStore _archiveStore;
    private readonly TypingBurstEngine _engine;
    private readonly GlobalInputHook _inputHook;
    private readonly TrayIconService _trayIcon;
    private readonly DispatcherTimer _tickTimer;

    private readonly List<TypingBurst> _allBursts = new();
    private bool _suppressSettingsEvents;
    private bool _isExplicitExit;
    private bool _shownTrayHint;

    public MainWindow()
    {
        InitializeComponent();

        _archiveStore = new ArchiveStore();
        var settings = _archiveStore.LoadSettings();

        _engine = new TypingBurstEngine(settings);
        _engine.BurstRecorded += OnBurstRecorded;
        _engine.BurstFiltered += OnBurstFiltered;
        _engine.LiveStateChanged += OnLiveStateChanged;

        _inputHook = new GlobalInputHook();
        _inputHook.KeyPressed += (kind, ts) => _engine.OnKeyDown(kind, ts);
        _inputHook.MouseClicked += ts => _engine.OnMouseClick(ts);

        _trayIcon = new TrayIconService();
        _trayIcon.OpenRequested += () => Dispatcher.Invoke(ShowAndActivate);
        _trayIcon.TogglePauseRequested += () => Dispatcher.Invoke(TogglePause);
        _trayIcon.OpenArchiveRequested += () => Dispatcher.Invoke(OpenArchiveFolder);
        _trayIcon.ExitRequested += () => Dispatcher.Invoke(ExitApplication);
        Icon = _trayIcon.CreateWindowIcon();

        _tickTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _tickTimer.Tick += (_, _) => _engine.OnTick(DateTimeOffset.UtcNow);

        LoadInitialData(settings);

        try
        {
            _inputHook.Start();
            _tickTimer.Start();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Could not start global typing monitor:\n{ex.Message}",
                "WPM Tracker",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void LoadInitialData(TrackerSettings settings)
    {
        _allBursts.Clear();
        _allBursts.AddRange(_archiveStore.LoadAllBursts());

        _suppressSettingsEvents = true;
        MinWordsSlider.Value = settings.MinWords;
        MinWordsValueText.Text = $"{settings.MinWords} {(settings.MinWords == 1 ? "word" : "words")}";
        FilterOnClickCheckBox.IsChecked = settings.FilterOnClick;
        DiscardOnClickCheckBox.IsChecked = settings.DiscardBurstOnClick;
        DiscardOnClickCheckBox.IsEnabled = settings.FilterOnClick;
        PauseTimeoutSlider.Value = settings.PauseTimeoutSeconds;
        PauseTimeoutValueText.Text = $"{settings.PauseTimeoutSeconds:F1}s";
        MinimizeToTrayCheckBox.IsChecked = settings.MinimizeToTrayOnClose;
        ArchivePathText.Text = _archiveStore.BurstsFilePath;
        _suppressSettingsEvents = false;

        RefreshDashboard();
        UpdateFilterCounterText();
        UpdateIdlePrompt();
    }

    private void OnBurstRecorded(TypingBurst burst)
    {
        _archiveStore.AppendBurst(burst);

        Dispatcher.BeginInvoke(() =>
        {
            _allBursts.Add(burst);
            RefreshDashboard();
            UpdateFilterCounterText();
        });
    }

    private void OnBurstFiltered(FilteredBurstEvent filtered)
    {
        Dispatcher.BeginInvoke(UpdateFilterCounterText);
    }

    private void OnLiveStateChanged(LiveTypingState state)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_engine.IsPaused)
            {
                LiveActivityText.Text = "Tracking is paused — press Resume to continue measuring typing speed.";
                return;
            }

            if (!state.IsTyping)
            {
                UpdateIdlePrompt();
                SetStatusVisual(isPaused: false, isTyping: false);
                return;
            }

            SetStatusVisual(isPaused: false, isTyping: true);

            if (state.CurrentWordCount < state.MinWordsRequired)
            {
                LiveActivityText.Text =
                    $"Typing... {state.CurrentWordCount} / {state.MinWordsRequired} words (under {state.MinWordsRequired}-word minimum — won't be recorded yet)";
            }
            else if (state.LiveWpm > 0)
            {
                LiveActivityText.Text =
                    $"Recording burst: {state.LiveWpm:F1} WPM · {state.CurrentWordCount} words · {state.ElapsedSeconds:F1}s";
            }
            else
            {
                LiveActivityText.Text =
                    $"Recording burst: {state.CurrentWordCount} words · {state.ElapsedSeconds:F1}s";
            }
        });
    }

    private void UpdateIdlePrompt()
    {
        var s = _engine.Settings;
        var clickNote = s.FilterOnClick ? " without clicking" : "";
        LiveActivityText.Text =
            $"Listening across all apps — type {s.MinWords}+ continuous words{clickNote} to record a burst.";
    }

    private void UpdateFilterCounterText()
    {
        var st = _engine.Stats;
        var minW = _engine.Settings.MinWords;
        FilterCounterText.Text =
            $"Filtered this session: {st.TotalFiltered} (<{minW} words: {st.FilteredShortCount} · Clicks: {st.FilteredClickCount})";
    }

    private void RefreshDashboard()
    {
        var range = GetSelectedRange();
        var mode = ModeDailyRadio.IsChecked == true ? ChartDisplayMode.DailyAverage : ChartDisplayMode.Bursts;
        var showTrend = ShowTrendCheckBox.IsChecked == true;
        var nowLocal = DateTimeOffset.Now;

        var filtered = TypingAnalytics.FilterByRange(_allBursts, range, nowLocal);
        var summary = TypingAnalytics.Summarize(filtered);
        var settings = _engine.Settings;

        // KPI cards
        if (summary.BurstCount > 0)
        {
            AvgWpmValue.Text = $"{summary.AverageWpm:F1}";
            if (summary.TrendDeltaWpm is double delta)
            {
                var sign = delta >= 0 ? "+" : "";
                AvgWpmSub.Text = $"{sign}{delta:F1} WPM vs earlier in range";
                AvgWpmSub.Foreground = delta >= 0
                    ? new SolidColorBrush(Color.FromRgb(110, 231, 183))
                    : new SolidColorBrush(Color.FromRgb(252, 165, 165));
            }
            else
            {
                AvgWpmSub.Text = $"{FormatRangeLabel(range)} weighted average";
                AvgWpmSub.Foreground = (Brush)FindResource("TextSecondaryBrush");
            }

            PeakWpmValue.Text = $"{summary.PeakWpm:F1}";
            PeakWpmSub.Text = $"Latest burst: {summary.LatestWpm:F1} WPM";
        }
        else
        {
            AvgWpmValue.Text = "--";
            AvgWpmSub.Text = $"No bursts in {FormatRangeLabel(range).ToLowerInvariant()}";
            AvgWpmSub.Foreground = (Brush)FindResource("TextSecondaryBrush");
            PeakWpmValue.Text = "--";
            PeakWpmSub.Text = "Latest: --";
        }

        WordsValue.Text = summary.TotalWords.ToString("N0", CultureInfo.CurrentCulture);
        WordsSub.Text = $"{FormatDuration(summary.TotalActiveSeconds)} active typing";

        BurstsValue.Text = summary.BurstCount.ToString("N0", CultureInfo.CurrentCulture);
        var clickStatus = settings.FilterOnClick
            ? (settings.DiscardBurstOnClick ? "Strict click filter" : "Click filter ON")
            : "Click filter OFF";
        BurstsSub.Text = $"Min {settings.MinWords} words · {clickStatus}";

        // Chart
        SpeedChart.SetData(filtered, mode, showTrend, range);

        // Archive table (newest first)
        var rows = filtered
            .OrderByDescending(b => b.EndUtc)
            .Select(b => new BurstGridRow(b))
            .ToList();

        ArchiveGrid.ItemsSource = rows;
        ArchiveSummaryText.Text =
            $"Showing {rows.Count:N0} burst{(rows.Count == 1 ? "" : "s")} in {FormatRangeLabel(range)} ({_allBursts.Count:N0} total archived)";

        // Update tray tooltip with today's summary
        var todayBursts = TypingAnalytics.FilterByRange(_allBursts, TimeRangeFilter.Today, nowLocal);
        var todaySummary = TypingAnalytics.Summarize(todayBursts);
        _trayIcon.UpdateStatus(_engine.IsPaused, todaySummary.AverageWpm, todaySummary.BurstCount);
    }

    private void SetStatusVisual(bool isPaused, bool isTyping)
    {
        if (isPaused)
        {
            StatusPillBorder.Background = new SolidColorBrush(Color.FromRgb(42, 31, 18));
            StatusPillBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(92, 66, 28));
            StatusDot.Fill = (Brush)FindResource("WarningBrush");
            StatusText.Text = "Paused";
            StatusText.Foreground = new SolidColorBrush(Color.FromRgb(252, 211, 77));
            PauseResumeButton.Content = "Resume";
        }
        else if (isTyping)
        {
            StatusPillBorder.Background = new SolidColorBrush(Color.FromRgb(28, 32, 68));
            StatusPillBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(67, 56, 202));
            StatusDot.Fill = (Brush)FindResource("PrimaryLightBrush");
            StatusText.Text = "Typing...";
            StatusText.Foreground = new SolidColorBrush(Color.FromRgb(199, 210, 254));
            PauseResumeButton.Content = "Pause";
        }
        else
        {
            StatusPillBorder.Background = new SolidColorBrush(Color.FromRgb(18, 39, 35));
            StatusPillBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(26, 68, 57));
            StatusDot.Fill = (Brush)FindResource("SuccessBrush");
            StatusText.Text = "Tracking Active";
            StatusText.Foreground = new SolidColorBrush(Color.FromRgb(110, 231, 183));
            PauseResumeButton.Content = "Pause";
        }
    }

    private TimeRangeFilter GetSelectedRange()
    {
        if (Range7DRadio.IsChecked == true) return TimeRangeFilter.Last7Days;
        if (Range30DRadio.IsChecked == true) return TimeRangeFilter.Last30Days;
        if (RangeAllRadio.IsChecked == true) return TimeRangeFilter.AllTime;
        return TimeRangeFilter.Today;
    }

    private void ChartOptionsChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        RefreshDashboard();
    }

    private void PauseResumeButton_Click(object sender, RoutedEventArgs e) => TogglePause();

    private void TogglePause()
    {
        var nextPaused = !_engine.IsPaused;
        _engine.SetPaused(nextPaused, DateTimeOffset.UtcNow);
        SetStatusVisual(isPaused: nextPaused, isTyping: false);
        RefreshDashboard();
    }

    private void SettingsControl_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressSettingsEvents || !IsLoaded)
        {
            return;
        }

        var minWords = (int)Math.Round(MinWordsSlider.Value);
        var filterOnClick = FilterOnClickCheckBox.IsChecked == true;
        var discardOnClick = DiscardOnClickCheckBox.IsChecked == true;
        var pauseTimeout = Math.Round(PauseTimeoutSlider.Value, 1);
        var minimizeToTray = MinimizeToTrayCheckBox.IsChecked == true;

        MinWordsValueText.Text = $"{minWords} {(minWords == 1 ? "word" : "words")}";
        PauseTimeoutValueText.Text = $"{pauseTimeout:F1}s";
        DiscardOnClickCheckBox.IsEnabled = filterOnClick;

        var updated = new TrackerSettings
        {
            MinWords = minWords,
            FilterOnClick = filterOnClick,
            DiscardBurstOnClick = discardOnClick,
            PauseTimeoutSeconds = pauseTimeout,
            MinimizeToTrayOnClose = minimizeToTray
        };

        _engine.UpdateSettings(updated);
        _archiveStore.SaveSettings(updated);
        UpdateFilterCounterText();
        UpdateIdlePrompt();
        RefreshDashboard();
    }

    private void ExportCsvButton_Click(object sender, RoutedEventArgs e)
    {
        if (_allBursts.Count == 0)
        {
            MessageBox.Show("There are no archived typing bursts to export yet.", "Export CSV", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Export Typing Speed Archive",
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"wpm-archive-{DateTime.Now:yyyy-MM-dd}.csv"
        };

        if (dialog.ShowDialog() == true)
        {
            _archiveStore.ExportCsv(dialog.FileName, _allBursts);
            MessageBox.Show($"Exported {_allBursts.Count:N0} archived bursts to:\n{dialog.FileName}", "Export Complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OpenArchiveFolderButton_Click(object sender, RoutedEventArgs e) => OpenArchiveFolder();

    private void OpenArchiveFolder()
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = _archiveStore.ArchiveDirectory,
            UseShellExecute = true
        });
    }

    private void DeleteSelectedButton_Click(object sender, RoutedEventArgs e)
    {
        if (ArchiveGrid.SelectedItem is not BurstGridRow row)
        {
            return;
        }

        if (_archiveStore.DeleteBurst(row.Burst.Id))
        {
            _allBursts.RemoveAll(b => b.Id == row.Burst.Id);
            RefreshDashboard();
        }
    }

    private void ClearArchiveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_allBursts.Count == 0)
        {
            return;
        }

        var confirm = MessageBox.Show(
            $"Delete all {_allBursts.Count:N0} archived typing bursts permanently?\n\nTip: You can export a CSV backup first from the Archive tab.",
            "Clear Archive",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm == MessageBoxResult.Yes)
        {
            _archiveStore.ClearArchive();
            _allBursts.Clear();
            RefreshDashboard();
        }
    }

    private void ShowAndActivate()
    {
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_isExplicitExit && _engine.Settings.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            if (!_shownTrayHint)
            {
                _shownTrayHint = true;
                _trayIcon.ShowBalloon("WPM Tracker is still running", "Tracking continues in the background. Double-click the tray icon to reopen.");
            }
            return;
        }

        CleanupAndExit();
        base.OnClosing(e);
    }

    private void ExitApplication()
    {
        _isExplicitExit = true;
        Close();
    }

    private void CleanupAndExit()
    {
        _tickTimer.Stop();
        _engine.Flush(DateTimeOffset.UtcNow);
        _inputHook.Dispose();
        _trayIcon.Dispose();
    }

    private static string FormatRangeLabel(TimeRangeFilter range) => range switch
    {
        TimeRangeFilter.Today => "Today",
        TimeRangeFilter.Last7Days => "Last 7 Days",
        TimeRangeFilter.Last30Days => "Last 30 Days",
        _ => "All Time"
    };

    private static string FormatDuration(double totalSeconds)
    {
        if (totalSeconds < 60)
        {
            return $"{totalSeconds:F0}s";
        }

        var ts = TimeSpan.FromSeconds(totalSeconds);
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}h {ts.Minutes}m"
            : $"{ts.Minutes}m {ts.Seconds}s";
    }

    private sealed class BurstGridRow
    {
        public TypingBurst Burst { get; }
        public string TimestampDisplay => Burst.EndUtc.ToLocalTime().ToString("MMM d, yyyy  h:mm:ss tt", CultureInfo.CurrentCulture);
        public string WpmDisplay => $"{Burst.Wpm:F1}";
        public string RawWpmDisplay => $"{Burst.RawWpm:F1}";
        public int WordCount => Burst.WordCount;
        public string DurationDisplay => $"{Burst.DurationSeconds:F1}s";
        public int BackspaceCount => Burst.BackspaceCount;
        public string EndReasonDisplay => Burst.EndReason switch
        {
            BurstEndReason.IdlePause => "Natural Pause",
            BurstEndReason.MouseClick => "Mouse Click",
            BurstEndReason.NavigationOrShortcut => "Shortcut / Nav",
            _ => "Paused / Closed"
        };

        public BurstGridRow(TypingBurst burst)
        {
            Burst = burst;
        }
    }
}
