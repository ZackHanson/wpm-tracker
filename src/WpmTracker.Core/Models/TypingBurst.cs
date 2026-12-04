namespace WpmTracker.Core.Models;

public sealed record TypingBurst
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTimeOffset StartUtc { get; init; }
    public DateTimeOffset EndUtc { get; init; }
    public double DurationSeconds { get; init; }
    public int WordCount { get; init; }
    public int CharacterCount { get; init; }
    public int EffectiveCharacterCount { get; init; }
    public int BackspaceCount { get; init; }
    public double Wpm { get; init; }
    public double RawWpm { get; init; }
    public BurstEndReason EndReason { get; init; }
}

public sealed record FilteredBurstEvent(
    DateTimeOffset TimestampUtc,
    int WordCount,
    double DurationSeconds,
    FilterReason Reason,
    BurstEndReason EndReason);

public sealed record LiveTypingState(
    bool IsTyping,
    int CurrentWordCount,
    int MinWordsRequired,
    double ElapsedSeconds,
    double LiveWpm);

public sealed class FilterStats
{
    public int RecordedCount { get; set; }
    public int FilteredShortCount { get; set; }
    public int FilteredClickCount { get; set; }
    public int FilteredNoiseCount { get; set; }
    public int TotalClicksObserved { get; set; }

    public int TotalFiltered => FilteredShortCount + FilteredClickCount + FilteredNoiseCount;
}
