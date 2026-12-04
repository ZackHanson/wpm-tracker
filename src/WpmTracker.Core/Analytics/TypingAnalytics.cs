using WpmTracker.Core.Models;

namespace WpmTracker.Core.Analytics;

public enum TimeRangeFilter
{
    Today = 0,
    Last7Days = 1,
    Last30Days = 2,
    AllTime = 3
}

public sealed record TypingSummary(
    int BurstCount,
    int TotalWords,
    double TotalActiveSeconds,
    double AverageWpm,
    double PeakWpm,
    double LatestWpm,
    double? TrendDeltaWpm);

public sealed record DailySpeedPoint(
    DateOnly Date,
    double AverageWpm,
    double MinWpm,
    double MaxWpm,
    int BurstCount,
    int TotalWords);

public static class TypingAnalytics
{
    public static List<TypingBurst> FilterByRange(
        IEnumerable<TypingBurst> bursts,
        TimeRangeFilter range,
        DateTimeOffset nowLocal)
    {
        DateTimeOffset? cutoffLocal = range switch
        {
            TimeRangeFilter.Today => new DateTimeOffset(nowLocal.Year, nowLocal.Month, nowLocal.Day, 0, 0, 0, nowLocal.Offset),
            TimeRangeFilter.Last7Days => nowLocal.Date.AddDays(-6) is var d7
                ? new DateTimeOffset(d7.Year, d7.Month, d7.Day, 0, 0, 0, nowLocal.Offset)
                : null,
            TimeRangeFilter.Last30Days => nowLocal.Date.AddDays(-29) is var d30
                ? new DateTimeOffset(d30.Year, d30.Month, d30.Day, 0, 0, 0, nowLocal.Offset)
                : null,
            TimeRangeFilter.AllTime => null,
            _ => null
        };

        var query = bursts;
        if (cutoffLocal is DateTimeOffset cutoff)
        {
            var cutoffUtc = cutoff.ToUniversalTime();
            query = query.Where(b => b.EndUtc >= cutoffUtc);
        }

        return query.OrderBy(b => b.EndUtc).ToList();
    }

    public static TypingSummary Summarize(IReadOnlyList<TypingBurst> bursts)
    {
        if (bursts.Count == 0)
        {
            return new TypingSummary(0, 0, 0, 0, 0, 0, null);
        }

        var ordered = bursts.OrderBy(b => b.EndUtc).ToList();
        var totalWords = ordered.Sum(b => b.WordCount);
        var totalSeconds = ordered.Sum(b => b.DurationSeconds);

        // Time-weighted average WPM gives true overall speed across bursts of varying lengths.
        var totalEffectiveChars = ordered.Sum(b => b.EffectiveCharacterCount);
        var weightedAvg = totalSeconds > 0
            ? Math.Round((totalEffectiveChars / 5.0) / (totalSeconds / 60.0), 1)
            : Math.Round(ordered.Average(b => b.Wpm), 1);

        var peak = Math.Round(ordered.Max(b => b.Wpm), 1);
        var latest = Math.Round(ordered[^1].Wpm, 1);

        double? trendDelta = null;
        if (ordered.Count >= 4)
        {
            var split = ordered.Count / 2;
            var earlierAvg = ordered.Take(split).Average(b => b.Wpm);
            var recentAvg = ordered.Skip(split).Average(b => b.Wpm);
            trendDelta = Math.Round(recentAvg - earlierAvg, 1);
        }

        return new TypingSummary(
            ordered.Count,
            totalWords,
            Math.Round(totalSeconds, 1),
            weightedAvg,
            peak,
            latest,
            trendDelta);
    }

    public static List<double> ComputeMovingAverage(IReadOnlyList<double> values, int windowSize = 5)
    {
        var result = new List<double>(values.Count);
        if (values.Count == 0)
        {
            return result;
        }

        var w = Math.Max(1, windowSize);
        double runningSum = 0;

        for (var i = 0; i < values.Count; i++)
        {
            runningSum += values[i];
            if (i >= w)
            {
                runningSum -= values[i - w];
            }

            var count = Math.Min(i + 1, w);
            result.Add(Math.Round(runningSum / count, 1));
        }

        return result;
    }

    public static List<DailySpeedPoint> AggregateDaily(IReadOnlyList<TypingBurst> bursts)
    {
        return bursts
            .GroupBy(b => DateOnly.FromDateTime(b.EndUtc.ToLocalTime().Date))
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var list = g.ToList();
                var totalSec = list.Sum(b => b.DurationSeconds);
                var totalEff = list.Sum(b => b.EffectiveCharacterCount);
                var avg = totalSec > 0
                    ? Math.Round((totalEff / 5.0) / (totalSec / 60.0), 1)
                    : Math.Round(list.Average(b => b.Wpm), 1);

                return new DailySpeedPoint(
                    g.Key,
                    avg,
                    Math.Round(list.Min(b => b.Wpm), 1),
                    Math.Round(list.Max(b => b.Wpm), 1),
                    list.Count,
                    list.Sum(b => b.WordCount));
            })
            .ToList();
    }
}
