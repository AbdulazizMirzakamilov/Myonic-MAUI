using Microsoft.Maui.Graphics;
using Myonic.Core.Models;

namespace Myonic.Drawables;

public class WeeklyVolumeBarDrawable : IDrawable
{
    public List<WeeklyVolumePoint> Points { get; set; } = [];

    public Color BarColor { get; set; } = Color.FromArgb("#06474A");
    public Color PeakBarColor { get; set; } = Color.FromArgb("#16C7C7");
    public Color EmptyBarColor { get; set; } = Color.FromArgb("#E8FAF8");
    public Color GridColor { get; set; } = Color.FromArgb("#E6ECEA");
    public Color TextColor { get; set; } = Color.FromArgb("#849391");
    public Color ValueTextColor { get; set; } = Color.FromArgb("#102E2D");

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        try
        {
            float w = dirtyRect.Width;
            float h = dirtyRect.Height;

            if (w <= 0 || h <= 0) return;

            ApplyThemeColors();

            canvas.Antialias = true;
            canvas.Font = Microsoft.Maui.Graphics.Font.Default;

            double maxVol = 0;
            for (int i = 0; i < Points.Count; i++)
            {
                if (Points[i].VolumeKg > maxVol)
                    maxVol = Points[i].VolumeKg;
            }

            if (Points.Count == 0 || maxVol <= 0)
            {
                DrawEmptyState(canvas, w, h);
                return;
            }

            DrawBars(canvas, w, h, maxVol);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WeeklyVolumeBarDrawable] Draw error: {ex}");
        }
    }

    private void DrawEmptyState(ICanvas canvas, float w, float h)
    {
        canvas.FontColor = TextColor;
        canvas.FontSize = 13;
        canvas.DrawString("Нет данных о тренировочном объёме за этот период", 0, 0, w, h, HorizontalAlignment.Center, VerticalAlignment.Center);
    }

    private void DrawBars(ICanvas canvas, float w, float h, double maxVol)
    {
        const float padTop = 26;
        const float padBottom = 26;
        const float padLeft = 14;
        const float padRight = 14;

        float plotW = w - padLeft - padRight;
        float plotH = h - padTop - padBottom;
        if (plotW <= 0 || plotH <= 0) return;

        if (maxVol <= 0) maxVol = 1.0;

        // Baseline grid line
        float baselineY = h - padBottom;
        canvas.StrokeColor = GridColor;
        canvas.StrokeSize = 1;
        canvas.DrawLine(padLeft, baselineY, w - padRight, baselineY);

        int count = Points.Count;
        float gap = Math.Max(4, Math.Min(12, (plotW / count) * 0.25f));
        float totalGaps = gap * (count - 1);
        float barWidth = Math.Max(8, (plotW - totalGaps) / count);

        // Date label decimation if many points
        int labelStep = count > 10 ? 3 : (count > 6 ? 2 : 1);

        for (int i = 0; i < count; i++)
        {
            var pt = Points[i];
            float x = padLeft + i * (barWidth + gap);

            float barH = pt.VolumeKg > 0
                ? (float)((pt.VolumeKg / maxVol) * (plotH - 6))
                : 0;

            if (pt.VolumeKg > 0 && barH < 5) barH = 5;

            float y = baselineY - barH;

            if (pt.VolumeKg > 0)
            {
                bool isPeak = Math.Abs(pt.VolumeKg - maxVol) < 0.001;
                canvas.FillColor = isPeak ? PeakBarColor : BarColor;
                canvas.FillRoundedRectangle(x, y, barWidth, barH, 4);

                // Show volume label if it fits or if it is peak
                if (isPeak || count <= 6 || (i % labelStep == 0 && barWidth >= 22))
                {
                    canvas.FontColor = isPeak ? BarColor : ValueTextColor;
                    canvas.FontSize = 10;
                    string valStr = pt.VolumeKg >= 1000
                        ? $"{pt.VolumeKg / 1000.0:F1}т"
                        : $"{pt.VolumeKg:N0}";
                    canvas.DrawString(valStr, x - 10, y - 16, barWidth + 20, 14, HorizontalAlignment.Center, VerticalAlignment.Center);
                }
            }
            else
            {
                // Subtle empty bar placeholder
                canvas.FillColor = EmptyBarColor;
                canvas.FillRoundedRectangle(x, baselineY - 4, barWidth, 4, 2);
            }

            // X-axis date label
            if (i % labelStep == 0 || i == count - 1)
            {
                canvas.FontColor = TextColor;
                canvas.FontSize = 10;
                canvas.DrawString(pt.Label, x - 12, baselineY + 6, barWidth + 24, 16, HorizontalAlignment.Center, VerticalAlignment.Center);
            }
        }
    }

    private void ApplyThemeColors()
    {
        bool isDark = ChartThemeColors.IsDarkTheme;
        BarColor = ChartThemeColors.GetColor("KineticVolt", isDark ? ChartThemeColors.FallbackVoltDark : ChartThemeColors.FallbackVoltLight);
        PeakBarColor = ChartThemeColors.GetColor("KineticAccent", ChartThemeColors.FallbackAccent);
        EmptyBarColor = ChartThemeColors.GetColor("KineticWell", isDark ? ChartThemeColors.FallbackWellDark : ChartThemeColors.FallbackWellLight);
        GridColor = ChartThemeColors.GetColor("KineticBorder", isDark ? ChartThemeColors.FallbackBorderDark : ChartThemeColors.FallbackBorderLight);
        TextColor = ChartThemeColors.GetColor("KineticTextMuted", ChartThemeColors.FallbackMuted);
        ValueTextColor = ChartThemeColors.GetColor("KineticText", isDark ? ChartThemeColors.FallbackTextDark : ChartThemeColors.FallbackTextLight);
    }
}
