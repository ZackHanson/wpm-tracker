using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using WpmTracker.Core.Analytics;
using WpmTracker.Core.Models;

namespace WpmTracker.App.Controls;

public enum ChartDisplayMode
{
    Bursts = 0,
    DailyAverage = 1
}

/// <summary>
/// High-DPI interactive WPF chart for plotting typing speed over time,
/// with area gradient fill, moving-average trend overlay, daily range bands, and hover tooltips.
/// </summary>
public sealed class WpmChartControl : FrameworkElement
{
    private static readonly Typeface UiTypeface = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface UiSemiBold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface UiBold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private static readonly Brush GridBrush = Freeze(new SolidColorBrush(Color.FromArgb(40, 148, 163, 184)));
    private static readonly Brush AxisTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(148, 163, 184)));
    private static readonly Brush MutedTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(100, 116, 139)));
    private static readonly Brush LineStrokeBrush = Freeze(new SolidColorBrush(Color.FromRgb(129, 140, 248)));
    private static readonly Brush PointFillBrush = Freeze(new SolidColorBrush(Color.FromRgb(79, 70, 229)));
    private static readonly Brush PointHighlightBrush = Freeze(new SolidColorBrush(Color.FromRgb(199, 210, 254)));
    private static readonly Brush TrendBrush = Freeze(new SolidColorBrush(Color.FromRgb(16, 185, 129)));
    private static readonly Brush RangeBandBrush = Freeze(new SolidColorBrush(Color.FromArgb(65, 99, 102, 241)));
    private static readonly Brush CrosshairBrush = Freeze(new SolidColorBrush(Color.FromArgb(110, 148, 163, 184)));
    private static readonly Brush TooltipBgBrush = Freeze(new SolidColorBrush(Color.FromArgb(242, 15, 23, 42)));
    private static readonly Brush TooltipBorderBrush = Freeze(new SolidColorBrush(Color.FromRgb(51, 65, 85)));
    private static readonly Brush TooltipTitleBrush = Freeze(new SolidColorBrush(Color.FromRgb(248, 250, 252)));
    private static readonly Brush TooltipSubBrush = Freeze(new SolidColorBrush(Color.FromRgb(148, 163, 184)));
    private static readonly Brush TooltipAccentBrush = Freeze(new SolidColorBrush(Color.FromRgb(129, 140, 248)));

    private static readonly Pen GridPen = FreezePen(new Pen(GridBrush, 1));
    private static readonly Pen LinePen = FreezePen(new Pen(LineStrokeBrush, 2.5) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
    private static readonly Pen TrendPen = FreezePen(new Pen(TrendBrush, 1.8) { DashStyle = new DashStyle([5, 4], 0), LineJoin = PenLineJoin.Round });
    private static readonly Pen CrosshairPen = FreezePen(new Pen(CrosshairBrush, 1) { DashStyle = new DashStyle([3, 3], 0) });
    private static readonly Pen PointBorderPen = FreezePen(new Pen(TooltipTitleBrush, 1.5));
    private static readonly Pen TooltipBorderPen = FreezePen(new Pen(TooltipBorderBrush, 1));

    private IReadOnlyList<TypingBurst> _bursts = Array.Empty<TypingBurst>();
    private IReadOnlyList<DailySpeedPoint> _dailyPoints = Array.Empty<DailySpeedPoint>();
    private IReadOnlyList<double> _trendValues = Array.Empty<double>();
    private ChartDisplayMode _mode = ChartDisplayMode.Bursts;
    private bool _showTrendLine = true;
    private TimeRangeFilter _range = TimeRangeFilter.Today;

    private readonly List<Point> _plottedPoints = new();
    private int _hoveredIndex = -1;

    public WpmChartControl()
    {
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        Cursor = Cursors.Cross;
    }

    public void SetData(
        IReadOnlyList<TypingBurst> bursts,
        ChartDisplayMode mode,
        bool showTrendLine,
        TimeRangeFilter range)
    {
        _bursts = bursts;
        _mode = mode;
        _showTrendLine = showTrendLine;
        _range = range;
        _hoveredIndex = -1;

        if (_mode == ChartDisplayMode.Bursts)
        {
            _dailyPoints = Array.Empty<DailySpeedPoint>();
            var values = _bursts.Select(b => b.Wpm).ToList();
            _trendValues = TypingAnalytics.ComputeMovingAverage(values, windowSize: Math.Clamp(values.Count / 5, 3, 7));
        }
        else
        {
            _dailyPoints = TypingAnalytics.AggregateDaily(_bursts);
            var values = _dailyPoints.Select(d => d.AverageWpm).ToList();
            _trendValues = TypingAnalytics.ComputeMovingAverage(values, windowSize: 3);
        }

        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_plottedPoints.Count == 0)
        {
            return;
        }

        var pos = e.GetPosition(this);
        var nearestIdx = -1;
        var bestDist = double.MaxValue;

        for (var i = 0; i < _plottedPoints.Count; i++)
        {
            var dx = Math.Abs(_plottedPoints[i].X - pos.X);
            if (dx < bestDist)
            {
                bestDist = dx;
                nearestIdx = i;
            }
        }

        if (bestDist > 64)
        {
            nearestIdx = -1;
        }

        if (nearestIdx != _hoveredIndex)
        {
            _hoveredIndex = nearestIdx;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoveredIndex != -1)
        {
            _hoveredIndex = -1;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        _plottedPoints.Clear();

        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 40 || height < 40)
        {
            return;
        }

        // Transparent hit-test backdrop so mouse events fire everywhere in the chart area.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var count = _mode == ChartDisplayMode.Bursts ? _bursts.Count : _dailyPoints.Count;

        if (count == 0)
        {
            DrawEmptyState(dc, width, height, dpi);
            return;
        }

        const double padLeft = 48;
        const double padRight = 20;
        const double padTop = 18;
        const double padBottom = 34;

        var plotWidth = Math.Max(10, width - padLeft - padRight);
        var plotHeight = Math.Max(10, height - padTop - padBottom);
        var plotRect = new Rect(padLeft, padTop, plotWidth, plotHeight);

        var maxDataWpm = _mode == ChartDisplayMode.Bursts
            ? _bursts.Max(b => b.Wpm)
            : _dailyPoints.Max(d => d.MaxWpm);

        var (yMin, yMax, yStep) = ComputeNiceYAxis(maxDataWpm);

        // 1. Horizontal gridlines & Y-axis labels
        for (var v = yMin; v <= yMax + 0.001; v += yStep)
        {
            var y = MapY(v, yMin, yMax, plotRect);
            dc.DrawLine(GridPen, new Point(plotRect.Left, y), new Point(plotRect.Right, y));

            var label = MakeText($"{v:0}", 11, AxisTextBrush, UiTypeface, dpi);
            dc.DrawText(label, new Point(plotRect.Left - label.Width - 10, y - label.Height / 2));
        }

        // 2. Compute plotted points
        for (var i = 0; i < count; i++)
        {
            var x = count == 1
                ? plotRect.Left + plotRect.Width / 2
                : plotRect.Left + (plotRect.Width * i / (count - 1));

            var val = _mode == ChartDisplayMode.Bursts
                ? _bursts[i].Wpm
                : _dailyPoints[i].AverageWpm;

            var y = MapY(val, yMin, yMax, plotRect);
            _plottedPoints.Add(new Point(x, y));
        }

        // 3. In Daily mode, draw min-max vertical range bars behind the curve
        if (_mode == ChartDisplayMode.DailyAverage)
        {
            var barWidth = Math.Clamp(plotWidth / Math.Max(count * 3.5, 4), 6, 22);
            for (var i = 0; i < _dailyPoints.Count; i++)
            {
                var pt = _dailyPoints[i];
                var x = _plottedPoints[i].X;
                var yHigh = MapY(pt.MaxWpm, yMin, yMax, plotRect);
                var yLow = MapY(pt.MinWpm, yMin, yMax, plotRect);
                var bandHeight = Math.Max(4, yLow - yHigh);
                dc.DrawRoundedRectangle(
                    RangeBandBrush,
                    null,
                    new Rect(x - barWidth / 2, yHigh, barWidth, bandHeight),
                    barWidth / 2,
                    barWidth / 2);
            }
        }

        // 4. Area fill under the WPM curve
        if (_plottedPoints.Count >= 2)
        {
            var areaGeom = new StreamGeometry();
            using (var ctx = areaGeom.Open())
            {
                ctx.BeginFigure(new Point(_plottedPoints[0].X, plotRect.Bottom), true, true);
                foreach (var pt in _plottedPoints)
                {
                    ctx.LineTo(pt, true, true);
                }
                ctx.LineTo(new Point(_plottedPoints[^1].X, plotRect.Bottom), true, true);
            }
            areaGeom.Freeze();

            var fillBrush = new LinearGradientBrush(
                Color.FromArgb(95, 79, 70, 229),
                Color.FromArgb(0, 79, 70, 229),
                new Point(0, 0),
                new Point(0, 1));
            fillBrush.Freeze();

            dc.DrawGeometry(fillBrush, null, areaGeom);

            // Primary WPM polyline
            var lineGeom = new StreamGeometry();
            using (var ctx = lineGeom.Open())
            {
                ctx.BeginFigure(_plottedPoints[0], false, false);
                for (var i = 1; i < _plottedPoints.Count; i++)
                {
                    ctx.LineTo(_plottedPoints[i], true, true);
                }
            }
            lineGeom.Freeze();
            dc.DrawGeometry(null, LinePen, lineGeom);
        }

        // 5. Moving average trend line
        if (_showTrendLine && _trendValues.Count >= 2 && _trendValues.Count == _plottedPoints.Count)
        {
            var trendGeom = new StreamGeometry();
            using (var ctx = trendGeom.Open())
            {
                var p0 = new Point(_plottedPoints[0].X, MapY(_trendValues[0], yMin, yMax, plotRect));
                ctx.BeginFigure(p0, false, false);
                for (var i = 1; i < _trendValues.Count; i++)
                {
                    var pi = new Point(_plottedPoints[i].X, MapY(_trendValues[i], yMin, yMax, plotRect));
                    ctx.LineTo(pi, true, true);
                }
            }
            trendGeom.Freeze();
            dc.DrawGeometry(null, TrendPen, trendGeom);
        }

        // 6. Data point dots (hide dense dots when > 80 points, except hovered point)
        var showAllDots = count <= 80;
        var dotRadius = count <= 25 ? 4.0 : 3.0;
        if (showAllDots)
        {
            for (var i = 0; i < _plottedPoints.Count; i++)
            {
                if (i == _hoveredIndex)
                {
                    continue;
                }
                dc.DrawEllipse(PointFillBrush, PointBorderPen, _plottedPoints[i], dotRadius, dotRadius);
            }
        }

        // 7. X-axis labels (up to 6 evenly spaced labels)
        DrawXAxisLabels(dc, count, plotRect, dpi);

        // 8. Hover crosshair + highlighted marker + tooltip card
        if (_hoveredIndex >= 0 && _hoveredIndex < _plottedPoints.Count)
        {
            var pt = _plottedPoints[_hoveredIndex];
            dc.DrawLine(CrosshairPen, new Point(pt.X, plotRect.Top), new Point(pt.X, plotRect.Bottom));
            dc.DrawEllipse(PointHighlightBrush, null, pt, 8, 8);
            dc.DrawEllipse(PointFillBrush, PointBorderPen, pt, 4.5, 4.5);

            DrawTooltip(dc, _hoveredIndex, pt, plotRect, dpi);
        }
    }

    private void DrawXAxisLabels(DrawingContext dc, int count, Rect plotRect, double dpi)
    {
        var maxLabels = Math.Max(2, (int)(plotRect.Width / 110));
        var indices = new SortedSet<int> { 0, count - 1 };

        if (count > 2)
        {
            var step = Math.Max(1, (int)Math.Ceiling((double)(count - 1) / (maxLabels - 1)));
            for (var i = step; i < count - 1; i += step)
            {
                indices.Add(i);
            }
        }

        double lastRight = double.MinValue;
        foreach (var idx in indices)
        {
            var text = FormatXLabel(idx);
            var ft = MakeText(text, 11, AxisTextBrush, UiTypeface, dpi);
            var x = Math.Clamp(_plottedPoints[idx].X - ft.Width / 2, plotRect.Left, plotRect.Right - ft.Width);
            if (x < lastRight + 10)
            {
                continue;
            }

            dc.DrawText(ft, new Point(x, plotRect.Bottom + 10));
            lastRight = x + ft.Width;
        }
    }

    private string FormatXLabel(int index)
    {
        if (_mode == ChartDisplayMode.DailyAverage)
        {
            return _dailyPoints[index].Date.ToString("MMM d", CultureInfo.CurrentCulture);
        }

        var localTime = _bursts[index].EndUtc.ToLocalTime();
        return _range == TimeRangeFilter.Today
            ? localTime.ToString("h:mm tt", CultureInfo.CurrentCulture)
            : localTime.ToString("MMM d, h:mm tt", CultureInfo.CurrentCulture);
    }

    private void DrawTooltip(DrawingContext dc, int index, Point anchor, Rect plotRect, double dpi)
    {
        string headline;
        string line1;
        string line2;

        if (_mode == ChartDisplayMode.Bursts)
        {
            var b = _bursts[index];
            headline = $"{b.Wpm:F1} WPM";
            line1 = $"{b.WordCount} words · {b.DurationSeconds:F1}s · Raw {b.RawWpm:F1}";
            var reasonLabel = b.EndReason switch
            {
                BurstEndReason.IdlePause => "Pause",
                BurstEndReason.MouseClick => "Click",
                BurstEndReason.NavigationOrShortcut => "Shortcut",
                _ => "Flush"
            };
            line2 = $"{b.EndUtc.ToLocalTime():MMM d, h:mm:ss tt} · {reasonLabel}";
        }
        else
        {
            var d = _dailyPoints[index];
            headline = $"{d.AverageWpm:F1} WPM avg";
            line1 = $"Range {d.MinWpm:F0}–{d.MaxWpm:F0} WPM · {d.TotalWords:N0} words";
            line2 = $"{d.Date:ddd, MMM d, yyyy} · {d.BurstCount} bursts";
        }

        var ftHeadline = MakeText(headline, 14, TooltipTitleBrush, UiBold, dpi);
        var ftLine1 = MakeText(line1, 11.5, TooltipAccentBrush, UiSemiBold, dpi);
        var ftLine2 = MakeText(line2, 11, TooltipSubBrush, UiTypeface, dpi);

        const double padX = 12;
        const double padY = 9;
        var boxW = Math.Max(ftHeadline.Width, Math.Max(ftLine1.Width, ftLine2.Width)) + padX * 2;
        var boxH = ftHeadline.Height + ftLine1.Height + ftLine2.Height + padY * 2 + 6;

        var boxX = anchor.X + 14;
        if (boxX + boxW > plotRect.Right)
        {
            boxX = anchor.X - boxW - 14;
        }
        boxX = Math.Clamp(boxX, plotRect.Left, Math.Max(plotRect.Left, plotRect.Right - boxW));

        var boxY = Math.Clamp(anchor.Y - boxH / 2, plotRect.Top, Math.Max(plotRect.Top, plotRect.Bottom - boxH));

        dc.DrawRoundedRectangle(TooltipBgBrush, TooltipBorderPen, new Rect(boxX, boxY, boxW, boxH), 8, 8);

        var curY = boxY + padY;
        dc.DrawText(ftHeadline, new Point(boxX + padX, curY));
        curY += ftHeadline.Height + 3;
        dc.DrawText(ftLine1, new Point(boxX + padX, curY));
        curY += ftLine1.Height + 3;
        dc.DrawText(ftLine2, new Point(boxX + padX, curY));
    }

    private static void DrawEmptyState(DrawingContext dc, double width, double height, double dpi)
    {
        var title = MakeText("No typing bursts recorded in this range yet", 14, AxisTextBrush, UiSemiBold, dpi);
        var sub = MakeText("Type 3 or more continuous words in any app — short snippets and clicks are filtered automatically.", 12, MutedTextBrush, UiTypeface, dpi);

        var totalH = title.Height + sub.Height + 6;
        var startY = (height - totalH) / 2;

        dc.DrawText(title, new Point((width - title.Width) / 2, startY));
        dc.DrawText(sub, new Point((width - sub.Width) / 2, startY + title.Height + 6));
    }

    private static (double yMin, double yMax, double yStep) ComputeNiceYAxis(double maxVal)
    {
        var ceiling = Math.Max(40, maxVal * 1.15);
        double step = ceiling switch
        {
            <= 60 => 10,
            <= 120 => 20,
            <= 180 => 30,
            <= 250 => 50,
            _ => 60
        };
        var yMax = Math.Ceiling(ceiling / step) * step;
        return (0, yMax, step);
    }

    private static double MapY(double value, double yMin, double yMax, Rect plotRect)
    {
        var ratio = (value - yMin) / Math.Max(1, yMax - yMin);
        return plotRect.Bottom - Math.Clamp(ratio, 0, 1) * plotRect.Height;
    }

    private static FormattedText MakeText(string text, double size, Brush brush, Typeface typeface, double dpi)
    {
        return new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            typeface,
            size,
            brush,
            dpi);
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private static Pen FreezePen(Pen pen)
    {
        pen.Freeze();
        return pen;
    }
}
