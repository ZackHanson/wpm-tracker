using WpmTracker.Core.Models;

namespace WpmTracker.Core.Engine;

/// <summary>
/// Deterministic, privacy-first typing burst state machine.
/// Tracks word counts, net/raw character counts, mouse-click interruptions,
/// and idle pauses without ever inspecting or storing typed characters.
/// </summary>
public sealed class TypingBurstEngine
{
    private readonly object _sync = new();
    private TrackerSettings _settings;
    private bool _isPaused;

    // Active burst state
    private bool _hasActiveBurst;
    private DateTimeOffset _burstStartUtc;
    private DateTimeOffset _lastKeyUtc;
    private int _completedWords;
    private int _currentWordChars;
    private bool _currentWordHasAlphaNum;
    private int _characterCount;
    private int _effectiveCharacterCount;
    private int _backspaceCount;

    public FilterStats Stats { get; } = new();

    public event Action<TypingBurst>? BurstRecorded;
    public event Action<FilteredBurstEvent>? BurstFiltered;
    public event Action<LiveTypingState>? LiveStateChanged;

    public TypingBurstEngine(TrackerSettings? settings = null)
    {
        _settings = (settings ?? new TrackerSettings()).Clone();
    }

    public TrackerSettings Settings
    {
        get
        {
            lock (_sync)
            {
                return _settings.Clone();
            }
        }
    }

    public bool IsPaused
    {
        get
        {
            lock (_sync)
            {
                return _isPaused;
            }
        }
    }

    public void UpdateSettings(TrackerSettings settings)
    {
        lock (_sync)
        {
            _settings = settings.Clone();
        }
    }

    public void SetPaused(bool paused, DateTimeOffset nowUtc)
    {
        TypingBurst? recorded = null;
        FilteredBurstEvent? filtered = null;
        LiveTypingState? liveState = null;

        lock (_sync)
        {
            if (_isPaused == paused)
            {
                return;
            }

            if (paused && _hasActiveBurst)
            {
                (recorded, filtered) = FinalizeLocked(BurstEndReason.ManualFlush);
            }

            _isPaused = paused;
            liveState = BuildLiveStateLocked(nowUtc);
        }

        EmitEvents(recorded, filtered, liveState);
    }

    public void OnKeyDown(KeyKind kind, DateTimeOffset timestampUtc)
    {
        if (kind == KeyKind.Ignore)
        {
            return;
        }

        TypingBurst? recorded = null;
        FilteredBurstEvent? filtered = null;
        LiveTypingState? liveState = null;

        lock (_sync)
        {
            if (_isPaused)
            {
                return;
            }

            // If an active burst already exceeded the pause timeout before this key arrived,
            // close it cleanly at its last keystroke before handling the new key.
            if (_hasActiveBurst && (timestampUtc - _lastKeyUtc).TotalSeconds >= _settings.PauseTimeoutSeconds)
            {
                (recorded, filtered) = FinalizeLocked(BurstEndReason.IdlePause);
            }

            switch (kind)
            {
                case KeyKind.Alphanumeric:
                    if (!_hasActiveBurst)
                    {
                        StartBurstLocked(timestampUtc);
                    }
                    _currentWordChars++;
                    _currentWordHasAlphaNum = true;
                    _characterCount++;
                    _effectiveCharacterCount++;
                    _lastKeyUtc = timestampUtc;
                    break;

                case KeyKind.Punctuation:
                    if (!_hasActiveBurst)
                    {
                        // Leading punctuation alone does not start a burst.
                        break;
                    }
                    _currentWordChars++;
                    _characterCount++;
                    _effectiveCharacterCount++;
                    _lastKeyUtc = timestampUtc;
                    break;

                case KeyKind.WordSeparator:
                    if (!_hasActiveBurst)
                    {
                        // Leading spaces/Enter/Tab do not start a burst.
                        break;
                    }
                    if (_currentWordHasAlphaNum)
                    {
                        _completedWords++;
                        _currentWordChars = 0;
                        _currentWordHasAlphaNum = false;
                    }
                    else
                    {
                        _currentWordChars = 0;
                    }
                    _characterCount++;
                    _effectiveCharacterCount++;
                    _lastKeyUtc = timestampUtc;
                    break;

                case KeyKind.Backspace:
                    if (!_hasActiveBurst)
                    {
                        break;
                    }
                    _backspaceCount++;
                    if (_currentWordChars > 0)
                    {
                        _currentWordChars--;
                        if (_currentWordChars == 0)
                        {
                            _currentWordHasAlphaNum = false;
                        }
                    }
                    if (_effectiveCharacterCount > 0)
                    {
                        _effectiveCharacterCount--;
                    }
                    _lastKeyUtc = timestampUtc;
                    break;

                case KeyKind.Break:
                    if (_hasActiveBurst)
                    {
                        (recorded, filtered) = FinalizeLocked(BurstEndReason.NavigationOrShortcut);
                    }
                    break;
            }

            liveState = BuildLiveStateLocked(timestampUtc);
        }

        EmitEvents(recorded, filtered, liveState);
    }

    public void OnMouseClick(DateTimeOffset timestampUtc)
    {
        TypingBurst? recorded = null;
        FilteredBurstEvent? filtered = null;
        LiveTypingState? liveState = null;

        lock (_sync)
        {
            if (_isPaused)
            {
                return;
            }

            Stats.TotalClicksObserved++;

            if (!_settings.FilterOnClick || !_hasActiveBurst)
            {
                return;
            }

            // If the burst had already naturally paused before the user clicked, finalize as IdlePause.
            var endReason = (timestampUtc - _lastKeyUtc).TotalSeconds >= _settings.PauseTimeoutSeconds
                ? BurstEndReason.IdlePause
                : BurstEndReason.MouseClick;

            (recorded, filtered) = FinalizeLocked(endReason);
            liveState = BuildLiveStateLocked(timestampUtc);
        }

        EmitEvents(recorded, filtered, liveState);
    }

    public void OnTick(DateTimeOffset nowUtc)
    {
        TypingBurst? recorded = null;
        FilteredBurstEvent? filtered = null;
        LiveTypingState? liveState = null;

        lock (_sync)
        {
            if (_isPaused || !_hasActiveBurst)
            {
                return;
            }

            if ((nowUtc - _lastKeyUtc).TotalSeconds >= _settings.PauseTimeoutSeconds)
            {
                (recorded, filtered) = FinalizeLocked(BurstEndReason.IdlePause);
                liveState = BuildLiveStateLocked(nowUtc);
            }
            else
            {
                liveState = BuildLiveStateLocked(nowUtc);
            }
        }

        EmitEvents(recorded, filtered, liveState);
    }

    public void Flush(DateTimeOffset nowUtc)
    {
        TypingBurst? recorded = null;
        FilteredBurstEvent? filtered = null;
        LiveTypingState? liveState = null;

        lock (_sync)
        {
            if (!_hasActiveBurst)
            {
                return;
            }

            (recorded, filtered) = FinalizeLocked(BurstEndReason.ManualFlush);
            liveState = BuildLiveStateLocked(nowUtc);
        }

        EmitEvents(recorded, filtered, liveState);
    }

    public LiveTypingState GetLiveState(DateTimeOffset nowUtc)
    {
        lock (_sync)
        {
            return BuildLiveStateLocked(nowUtc);
        }
    }

    private void StartBurstLocked(DateTimeOffset timestampUtc)
    {
        _hasActiveBurst = true;
        _burstStartUtc = timestampUtc;
        _lastKeyUtc = timestampUtc;
        _completedWords = 0;
        _currentWordChars = 0;
        _currentWordHasAlphaNum = false;
        _characterCount = 0;
        _effectiveCharacterCount = 0;
        _backspaceCount = 0;
    }

    private int CurrentWordCountLocked => _completedWords + (_currentWordHasAlphaNum ? 1 : 0);

    private (TypingBurst? recorded, FilteredBurstEvent? filtered) FinalizeLocked(BurstEndReason endReason)
    {
        var startUtc = _burstStartUtc;
        var endUtc = _lastKeyUtc;
        var wordCount = CurrentWordCountLocked;
        var charCount = _characterCount;
        var effectiveChars = _effectiveCharacterCount;
        var backspaces = _backspaceCount;
        var durationSeconds = Math.Max(0.0, (endUtc - startUtc).TotalSeconds);

        // Reset active burst state immediately.
        _hasActiveBurst = false;
        _completedWords = 0;
        _currentWordChars = 0;
        _currentWordHasAlphaNum = false;
        _characterCount = 0;
        _effectiveCharacterCount = 0;
        _backspaceCount = 0;

        // 1. Optional strict click discard: drop any burst interrupted by a click.
        if (endReason == BurstEndReason.MouseClick && _settings.DiscardBurstOnClick)
        {
            Stats.FilteredClickCount++;
            return (null, new FilteredBurstEvent(endUtc, wordCount, durationSeconds, FilterReason.MouseClick, endReason));
        }

        // 2. Minimum word filter (default: < 3 words).
        if (wordCount < _settings.MinWords)
        {
            if (endReason == BurstEndReason.MouseClick)
            {
                Stats.FilteredClickCount++;
                return (null, new FilteredBurstEvent(endUtc, wordCount, durationSeconds, FilterReason.MouseClick, endReason));
            }

            Stats.FilteredShortCount++;
            return (null, new FilteredBurstEvent(endUtc, wordCount, durationSeconds, FilterReason.TooFewWords, endReason));
        }

        // 3. Minimum duration & effective character sanity filter.
        if (durationSeconds < _settings.MinimumBurstSeconds || effectiveChars <= 0)
        {
            Stats.FilteredNoiseCount++;
            return (null, new FilteredBurstEvent(endUtc, wordCount, durationSeconds, FilterReason.TooShortDuration, endReason));
        }

        var wpm = (effectiveChars / 5.0) / (durationSeconds / 60.0);
        var rawWpm = (charCount / 5.0) / (durationSeconds / 60.0);

        // 4. Unrealistic speed guard (e.g., macro/key-mash spike).
        if (wpm > _settings.MaxPlausibleWpm || wpm <= 0)
        {
            Stats.FilteredNoiseCount++;
            return (null, new FilteredBurstEvent(endUtc, wordCount, durationSeconds, FilterReason.UnrealisticSpeed, endReason));
        }

        Stats.RecordedCount++;
        var burst = new TypingBurst
        {
            Id = Guid.NewGuid(),
            StartUtc = startUtc,
            EndUtc = endUtc,
            DurationSeconds = Math.Round(durationSeconds, 2),
            WordCount = wordCount,
            CharacterCount = charCount,
            EffectiveCharacterCount = effectiveChars,
            BackspaceCount = backspaces,
            Wpm = Math.Round(wpm, 1),
            RawWpm = Math.Round(rawWpm, 1),
            EndReason = endReason
        };

        return (burst, null);
    }

    private LiveTypingState BuildLiveStateLocked(DateTimeOffset nowUtc)
    {
        if (!_hasActiveBurst || _isPaused)
        {
            return new LiveTypingState(false, 0, _settings.MinWords, 0, 0);
        }

        var words = CurrentWordCountLocked;
        var elapsed = Math.Max(0.0, (_lastKeyUtc - _burstStartUtc).TotalSeconds);
        double liveWpm = 0;

        if (elapsed >= _settings.MinimumBurstSeconds && _effectiveCharacterCount > 0)
        {
            var computed = (_effectiveCharacterCount / 5.0) / (elapsed / 60.0);
            if (computed <= _settings.MaxPlausibleWpm)
            {
                liveWpm = Math.Round(computed, 1);
            }
        }

        return new LiveTypingState(true, words, _settings.MinWords, Math.Round(elapsed, 1), liveWpm);
    }

    private void EmitEvents(TypingBurst? recorded, FilteredBurstEvent? filtered, LiveTypingState? liveState)
    {
        if (recorded is not null)
        {
            BurstRecorded?.Invoke(recorded);
        }

        if (filtered is not null)
        {
            BurstFiltered?.Invoke(filtered);
        }

        if (liveState is not null)
        {
            LiveStateChanged?.Invoke(liveState);
        }
    }
}
