namespace Myonic.Drawables;

public record WeightDataPoint(DateTime Date, double Weight);

public class WeightTrendDrawable : IDrawable
{
    private readonly List<WeightDataPoint> _sortedBuffer = [];
    private Color _cachedAccentForFill = ChartThemeColors.FallbackAccent;
    private Color _cachedFillColor = ChartThemeColors.FallbackAccent.WithAlpha(0.18f);

    public List<WeightDataPoint> DataPoints { get; set; } = [];
    public Color LineColor { get; set; } = ChartThemeColors.FallbackVoltLight;
    public Color FillColor { get; set; } = ChartThemeColors.FallbackAccent.WithAlpha(0.18f);
    public Color GridColor { get; set; } = ChartThemeColors.FallbackBorderLight;
    public Color TextColor { get; set; } = ChartThemeColors.FallbackMuted;
    public Color DotColor { get; set; } = ChartThemeColors.FallbackAccent;
    public Color DotCoreColor { get; set; } = Colors.White;

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        try
        {
            var w = dirtyRect.Width;
            var h = dirtyRect.Height;

            if (w <= 0 || h <= 0) return;

            ApplyThemeColors();

            canvas.Antialias = true;
            canvas.Font = Microsoft.Maui.Graphics.Font.Default;

            if (DataPoints.Count == 0)
            {
                DrawEmptyState(canvas, w, h);
                return;
            }

            if (DataPoints.Count == 1)
            {
                DrawSinglePoint(canvas, w, h);
                return;
            }

            DrawChart(canvas, w, h);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WeightTrendDrawable] Draw error: {ex}");
        }
    }

    private void DrawEmptyState(ICanvas canvas, float w, float h)
    {
        canvas.FontColor = TextColor;
        canvas.FontSize = 13;
        canvas.DrawString("Добавьте первый замер веса", 0, 0, w, h, HorizontalAlignment.Center, VerticalAlignment.Center);
    }

    private void DrawSinglePoint(ICanvas canvas, float w, float h)
    {
        var pt = DataPoints[0];

        float y = h / 2;
        canvas.StrokeColor = GridColor;
        canvas.StrokeSize = 1;
        canvas.DrawLine(0, y, w, y);

        canvas.FontColor = TextColor;
        canvas.FontSize = 11;
        canvas.DrawString($"{pt.Weight:F1} кг", 8, y - 8, HorizontalAlignment.Left);

        float cx = w / 2;
        DrawDot(canvas, cx, y, 6);
    }

    private void DrawChart(ICanvas canvas, float w, float h)
    {
        const float padTop = 20;
        const float padBottom = 24;
        const float padLeft = 40;
        const float padRight = 12;

        float plotW = w - padLeft - padRight;
        float plotH = h - padTop - padBottom;

        if (plotW <= 0 || plotH <= 0) return;

        IReadOnlyList<WeightDataPoint> pointsList = GetSortedPointsAndStats(
            out double minW,
            out double maxW,
            out var minDate,
            out var maxDate);

        double range = maxW - minW;
        if (range < 0.5) range = 2.0;
        double padKg = range * 0.15;
        double yMin = minW - padKg;
        double yMax = maxW + padKg;
        double yRange = yMax - yMin;

        double totalDays = Math.Max((maxDate - minDate).TotalDays, 1);
        float bottomY = padTop + plotH;

        float ToX(DateTime d) => padLeft + (float)(((d - minDate).TotalDays / totalDays) * plotW);
        float ToY(double weight) => bottomY - (float)(((weight - yMin) / yRange) * plotH);

        DrawGridLine(canvas, padLeft, w - padRight, ToY(minW), $"{minW:F1}");
        DrawGridLine(canvas, padLeft, w - padRight, ToY(maxW), $"{maxW:F1}");

        var linePath = new PathF();
        var fillPath = new PathF();

        float firstX = ToX(pointsList[0].Date);
        float firstY = ToY(pointsList[0].Weight);
        linePath.MoveTo(firstX, firstY);
        fillPath.MoveTo(firstX, bottomY);
        fillPath.LineTo(firstX, firstY);

        float lastX = firstX;
        for (int i = 1; i < pointsList.Count; i++)
        {
            float px = ToX(pointsList[i].Date);
            float py = ToY(pointsList[i].Weight);
            linePath.LineTo(px, py);
            fillPath.LineTo(px, py);
            lastX = px;
        }

        fillPath.LineTo(lastX, bottomY);
        fillPath.Close();

        canvas.FillColor = FillColor;
        canvas.FillPath(fillPath);

        canvas.StrokeColor = LineColor;
        canvas.StrokeSize = 2.5f;
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeLineJoin = LineJoin.Round;
        canvas.DrawPath(linePath);

        for (int i = 0; i < pointsList.Count; i++)
        {
            DrawDot(canvas, ToX(pointsList[i].Date), ToY(pointsList[i].Weight), 4.5f);
        }
    }

    private IReadOnlyList<WeightDataPoint> GetSortedPointsAndStats(
        out double minW,
        out double maxW,
        out DateTime minDate,
        out DateTime maxDate)
    {
        bool isSorted = true;
        var first = DataPoints[0];
        minW = first.Weight;
        maxW = first.Weight;
        DateTime prevDate = first.Date;

        for (int i = 1; i < DataPoints.Count; i++)
        {
            var pt = DataPoints[i];
            if (pt.Date < prevDate) isSorted = false;
            prevDate = pt.Date;
            if (pt.Weight < minW) minW = pt.Weight;
            if (pt.Weight > maxW) maxW = pt.Weight;
        }

        if (isSorted)
        {
            minDate = DataPoints[0].Date;
            maxDate = DataPoints[^1].Date;
            return DataPoints;
        }

        _sortedBuffer.Clear();
        _sortedBuffer.AddRange(DataPoints);
        _sortedBuffer.Sort(static (a, b) => a.Date.CompareTo(b.Date));
        minDate = _sortedBuffer[0].Date;
        maxDate = _sortedBuffer[^1].Date;
        return _sortedBuffer;
    }

    private void DrawGridLine(ICanvas canvas, float x1, float x2, float y, string label)
    {
        canvas.StrokeColor = GridColor;
        canvas.StrokeSize = 1;
        canvas.DrawLine(x1, y, x2, y);

        canvas.FontColor = TextColor;
        canvas.FontSize = 10;
        canvas.DrawString(label, 4, y + 4, HorizontalAlignment.Left);
    }

    private void DrawDot(ICanvas canvas, float cx, float cy, float radius)
    {
        canvas.FillColor = DotColor;
        canvas.FillCircle(cx, cy, radius);

        canvas.FillColor = DotCoreColor;
        canvas.FillCircle(cx, cy, radius * 0.45f);
    }

    private void ApplyThemeColors()
    {
        bool isDark = ChartThemeColors.IsDarkTheme;
        var primary = ChartThemeColors.GetColor("KineticVolt", isDark ? ChartThemeColors.FallbackVoltDark : ChartThemeColors.FallbackVoltLight);
        var accent = ChartThemeColors.GetColor("KineticAccent", ChartThemeColors.FallbackAccent);
        LineColor = primary;
        DotColor = accent;

        if (!ReferenceEquals(accent, _cachedAccentForFill))
        {
            _cachedAccentForFill = accent;
            _cachedFillColor = accent.WithAlpha(0.18f);
        }

        FillColor = _cachedFillColor;
        GridColor = ChartThemeColors.GetColor("KineticBorder", isDark ? ChartThemeColors.FallbackBorderDark : ChartThemeColors.FallbackBorderLight);
        TextColor = ChartThemeColors.GetColor("KineticTextMuted", ChartThemeColors.FallbackMuted);
        DotCoreColor = ChartThemeColors.GetColor("KineticSurface", isDark ? ChartThemeColors.FallbackSurfaceDark : Colors.White);
    }
}
