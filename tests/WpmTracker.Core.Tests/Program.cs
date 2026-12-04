using WpmTracker.Core.Analytics;
using WpmTracker.Core.Engine;
using WpmTracker.Core.Models;
using WpmTracker.Core.Storage;

var runner = new TestRunner();

runner.Test("Filters out bursts with fewer than 3 words (1 and 2 words)", () =>
{
    var engine = new TypingBurstEngine();
    var recorded = new List<TypingBurst>();
    var filtered = new List<FilteredBurstEvent>();
    engine.BurstRecorded += recorded.Add;
    engine.BurstFiltered += filtered.Add;

    var t = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    // 1 word ("hello")
    t = SimulateText(engine, "hello", t, 120);
    engine.OnTick(t.AddSeconds(3));

    // 2 words ("hello world")
    t = t.AddSeconds(5);
    t = SimulateText(engine, "hello world", t, 120);
    engine.OnTick(t.AddSeconds(3));

    Assert.Equal(0, recorded.Count, "Should not record < 3 words");
    Assert.Equal(2, filtered.Count, "Should emit 2 filtered events");
    Assert.Equal(FilterReason.TooFewWords, filtered[0].Reason);
    Assert.Equal(FilterReason.TooFewWords, filtered[1].Reason);
    Assert.Equal(2, engine.Stats.FilteredShortCount);
});

runner.Test("Records 3+ word bursts and excludes idle timeout from duration", () =>
{
    var engine = new TypingBurstEngine();
    var recorded = new List<TypingBurst>();
    engine.BurstRecorded += recorded.Add;

    var start = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
    // "hello world today" = 17 chars, 16 intervals * 125ms = 2.00s exact typing duration
    var end = SimulateText(engine, "hello world today", start, 125);
    // Pause for 4 seconds before tick
    engine.OnTick(end.AddSeconds(4.0));

    Assert.Equal(1, recorded.Count, "Should record 3-word burst");
    var b = recorded[0];
    Assert.Equal(3, b.WordCount);
    Assert.Equal(17, b.CharacterCount);
    Assert.Equal(17, b.EffectiveCharacterCount);
    Assert.Near(2.0, b.DurationSeconds, 0.01, "Idle pause must NOT be included in duration");
    // (17 / 5) / (2 / 60) = 3.4 * 30 = 102.0 WPM
    Assert.Near(102.0, b.Wpm, 0.1);
    Assert.Equal(BurstEndReason.IdlePause, b.EndReason);
});

runner.Test("Mouse clicks split bursts and filter out click-separated short snippets", () =>
{
    var engine = new TypingBurstEngine();
    var recorded = new List<TypingBurst>();
    var filtered = new List<FilteredBurstEvent>();
    engine.BurstRecorded += recorded.Add;
    engine.BurstFiltered += filtered.Add;

    var t = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    // Type 2 words, click, type 2 words, click, type 1 word, pause -> none reach 3 continuous words
    t = SimulateText(engine, "hello world", t, 120);
    engine.OnMouseClick(t.AddMilliseconds(200));

    t = t.AddMilliseconds(500);
    t = SimulateText(engine, "quick test", t, 120);
    engine.OnMouseClick(t.AddMilliseconds(200));

    t = t.AddMilliseconds(500);
    t = SimulateText(engine, "done", t, 120);
    engine.OnTick(t.AddSeconds(3.0));

    Assert.Equal(0, recorded.Count, "Click-split short snippets must all be filtered out");
    Assert.Equal(3, filtered.Count);
    Assert.Equal(FilterReason.MouseClick, filtered[0].Reason);
    Assert.Equal(FilterReason.MouseClick, filtered[1].Reason);
    Assert.Equal(FilterReason.TooFewWords, filtered[2].Reason);
    Assert.Equal(2, engine.Stats.FilteredClickCount);
});

runner.Test("Mouse click after 3+ words excludes click delay from duration", () =>
{
    var engine = new TypingBurstEngine();
    var recorded = new List<TypingBurst>();
    engine.BurstRecorded += recorded.Add;

    var start = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
    // 4 words: "this is a test" = 14 chars, 13 * 150ms = 1.95s
    var end = SimulateText(engine, "this is a test", start, 150);
    // User clicks "Send" 1.2s later (still under 2.5s pause timeout)
    engine.OnMouseClick(end.AddSeconds(1.2));

    Assert.Equal(1, recorded.Count);
    Assert.Equal(4, recorded[0].WordCount);
    Assert.Near(1.95, recorded[0].DurationSeconds, 0.01, "Click delay must be excluded");
    Assert.Equal(BurstEndReason.MouseClick, recorded[0].EndReason);
});

runner.Test("Strict DiscardBurstOnClick discards even 3+ word bursts ended by click", () =>
{
    var engine = new TypingBurstEngine(new TrackerSettings
    {
        MinWords = 3,
        FilterOnClick = true,
        DiscardBurstOnClick = true
    });
    var recorded = new List<TypingBurst>();
    var filtered = new List<FilteredBurstEvent>();
    engine.BurstRecorded += recorded.Add;
    engine.BurstFiltered += filtered.Add;

    var start = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
    var end = SimulateText(engine, "one two three four", start, 150);
    engine.OnMouseClick(end.AddMilliseconds(400));

    Assert.Equal(0, recorded.Count);
    Assert.Equal(1, filtered.Count);
    Assert.Equal(FilterReason.MouseClick, filtered[0].Reason);
});

runner.Test("Click after natural idle pause preserves IdlePause reason even in strict click mode", () =>
{
    var engine = new TypingBurstEngine(new TrackerSettings
    {
        MinWords = 3,
        FilterOnClick = true,
        DiscardBurstOnClick = true,
        PauseTimeoutSeconds = 2.5
    });
    var recorded = new List<TypingBurst>();
    engine.BurstRecorded += recorded.Add;

    var start = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
    var end = SimulateText(engine, "one two three", start, 150);
    // Click arrives 5 seconds later — burst already paused naturally!
    engine.OnMouseClick(end.AddSeconds(5.0));

    Assert.Equal(1, recorded.Count);
    Assert.Equal(BurstEndReason.IdlePause, recorded[0].EndReason);
});

runner.Test("Backspaces remove phantom words and reduce net WPM", () =>
{
    var engine = new TypingBurstEngine();
    var recorded = new List<TypingBurst>();
    engine.BurstRecorded += recorded.Add;

    var t = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
    // Type "one two ab" then backspace twice -> only 2 words remain!
    t = SimulateText(engine, "one two ab", t, 150);
    t = t.AddMilliseconds(150);
    engine.OnKeyDown(KeyKind.Backspace, t);
    t = t.AddMilliseconds(150);
    engine.OnKeyDown(KeyKind.Backspace, t);
    engine.OnTick(t.AddSeconds(3.0));

    Assert.Equal(0, recorded.Count, "Deleted 3rd word should not count toward min-3-words");

    // Now type 3 real words with a typo correction
    t = t.AddSeconds(5.0);
    t = SimulateText(engine, "one two threex", t, 150);
    t = t.AddMilliseconds(150);
    engine.OnKeyDown(KeyKind.Backspace, t);
    engine.OnTick(t.AddSeconds(3.0));

    Assert.Equal(1, recorded.Count);
    Assert.Equal(3, recorded[0].WordCount);
    Assert.Equal(1, recorded[0].BackspaceCount);
    Assert.True(recorded[0].Wpm < recorded[0].RawWpm, "Net WPM should be lower than Raw WPM after backspace");
});

runner.Test("ArchiveStore persists bursts, reloads safely, deletes, and exports CSV", () =>
{
    var tempDir = Path.Combine(Path.GetTempPath(), "wpm_tracker_test_" + Guid.NewGuid().ToString("N"));
    try
    {
        var store = new ArchiveStore(tempDir);
        var b1 = new TypingBurst
        {
            StartUtc = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero),
            EndUtc = new DateTimeOffset(2026, 12, 2, 10, 0, 5, TimeSpan.Zero),
            DurationSeconds = 5.0,
            WordCount = 6,
            CharacterCount = 30,
            EffectiveCharacterCount = 30,
            BackspaceCount = 0,
            Wpm = 72.0,
            RawWpm = 72.0,
            EndReason = BurstEndReason.IdlePause
        };
        var b2 = new TypingBurst
        {
            StartUtc = new DateTimeOffset(2026, 12, 3, 14, 0, 0, TimeSpan.Zero),
            EndUtc = new DateTimeOffset(2026, 12, 3, 14, 0, 4, TimeSpan.Zero),
            DurationSeconds = 4.0,
            WordCount = 5,
            CharacterCount = 28,
            EffectiveCharacterCount = 26,
            BackspaceCount = 2,
            Wpm = 78.0,
            RawWpm = 84.0,
            EndReason = BurstEndReason.MouseClick
        };

        store.AppendBurst(b1);
        store.AppendBurst(b2);
        // Append a corrupt line to verify resilience
        File.AppendAllText(store.BurstsFilePath, "{broken json\n");

        var loaded = store.LoadAllBursts();
        Assert.Equal(2, loaded.Count);
        Assert.Equal(b1.Id, loaded[0].Id);
        Assert.Equal(b2.Id, loaded[1].Id);

        var csvPath = Path.Combine(tempDir, "export.csv");
        store.ExportCsv(csvPath, loaded);
        var csvLines = File.ReadAllLines(csvPath);
        Assert.Equal(3, csvLines.Length, "Header + 2 data lines");
        Assert.True(csvLines[0].StartsWith("Id,StartLocal,"), "CSV header should match");

        Assert.True(store.DeleteBurst(b1.Id), "Delete should succeed");
        Assert.Equal(1, store.LoadAllBursts().Count);

        var settings = new TrackerSettings { MinWords = 4, DiscardBurstOnClick = true };
        store.SaveSettings(settings);
        var reloadedSettings = store.LoadSettings();
        Assert.Equal(4, reloadedSettings.MinWords);
        Assert.True(reloadedSettings.DiscardBurstOnClick, "Settings should round-trip");
    }
    finally
    {
        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
});

runner.Test("TypingAnalytics computes time ranges, weighted averages, moving avg, and daily rollups", () =>
{
    var nowLocal = new DateTimeOffset(2026, 12, 3, 16, 0, 0, TimeSpan.FromHours(-6));
    var bursts = new List<TypingBurst>
    {
        MakeBurst(nowLocal.AddDays(-10), 60, 10, 50),
        MakeBurst(nowLocal.AddDays(-2), 70, 10, 58),
        MakeBurst(nowLocal.AddHours(-2), 80, 10, 67),
        MakeBurst(nowLocal.AddHours(-1), 90, 10, 75),
    };

    var today = TypingAnalytics.FilterByRange(bursts, TimeRangeFilter.Today, nowLocal);
    Assert.Equal(2, today.Count);

    var week = TypingAnalytics.FilterByRange(bursts, TimeRangeFilter.Last7Days, nowLocal);
    Assert.Equal(3, week.Count);

    var all = TypingAnalytics.FilterByRange(bursts, TimeRangeFilter.AllTime, nowLocal);
    Assert.Equal(4, all.Count);

    var summary = TypingAnalytics.Summarize(all);
    Assert.Equal(4, summary.BurstCount);
    Assert.Equal(90.0, summary.PeakWpm);
    Assert.True(summary.TrendDeltaWpm is > 0, "Trend delta should be positive");

    var ma = TypingAnalytics.ComputeMovingAverage([60, 70, 80, 90], windowSize: 2);
    Assert.Near(60.0, ma[0], 0.01);
    Assert.Near(65.0, ma[1], 0.01);
    Assert.Near(75.0, ma[2], 0.01);
    Assert.Near(85.0, ma[3], 0.01);

    var daily = TypingAnalytics.AggregateDaily(all);
    Assert.Equal(3, daily.Count, "3 distinct calendar dates");
    Assert.Equal(2, daily[^1].BurstCount, "2 bursts on today's date");
});

return runner.PrintSummary();

static DateTimeOffset SimulateText(TypingBurstEngine engine, string text, DateTimeOffset start, int intervalMs)
{
    var t = start;
    for (var i = 0; i < text.Length; i++)
    {
        if (i > 0)
        {
            t = t.AddMilliseconds(intervalMs);
        }

        var c = text[i];
        var kind = char.IsLetterOrDigit(c)
            ? KeyKind.Alphanumeric
            : char.IsWhiteSpace(c)
                ? KeyKind.WordSeparator
                : KeyKind.Punctuation;

        engine.OnKeyDown(kind, t);
    }

    return t;
}

static TypingBurst MakeBurst(DateTimeOffset endLocal, double wpm, double durationSeconds, int effectiveChars) => new()
{
    StartUtc = endLocal.AddSeconds(-durationSeconds).ToUniversalTime(),
    EndUtc = endLocal.ToUniversalTime(),
    DurationSeconds = durationSeconds,
    WordCount = Math.Max(3, effectiveChars / 5),
    CharacterCount = effectiveChars,
    EffectiveCharacterCount = effectiveChars,
    BackspaceCount = 0,
    Wpm = wpm,
    RawWpm = wpm,
    EndReason = BurstEndReason.IdlePause
};

sealed class TestRunner
{
    private int _passed;
    private int _failed;

    public void Test(string name, Action body)
    {
        try
        {
            body();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"[FAIL] {name}: {ex.Message}");
        }
    }

    public int PrintSummary()
    {
        Console.WriteLine($"\nResult: {_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }
}

static class Assert
{
    public static void Equal<T>(T expected, T actual, string? msg = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception($"{msg ?? "Assertion failed"}: expected <{expected}>, got <{actual}>");
        }
    }

    public static void Near(double expected, double actual, double tolerance, string? msg = null)
    {
        if (Math.Abs(expected - actual) > tolerance)
        {
            throw new Exception($"{msg ?? "Assertion failed"}: expected ~{expected}, got {actual}");
        }
    }

    public static void True(bool condition, string msg)
    {
        if (!condition)
        {
            throw new Exception(msg);
        }
    }
}
