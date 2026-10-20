using System.Drawing.Drawing2D;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Desktop.Styling;

namespace Roblox.Trends.Desktop.Controls;

/// <summary>Read-only rendering of retained measurements. No growth analysis is calculated here.</summary>
internal sealed class HistoryPlot : Control
{
    private readonly ToolTip _tooltip = new();
    private IReadOnlyList<GrowthHistoryPoint> _points = [];
    private string _metric = "ccu";
    private DateTime _fromUtc;
    private DateTime _untilUtc;

    public HistoryPlot()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = ShellTheme.Surface;
        ForeColor = ShellTheme.Foreground;
        Height = 190;
        AccessibleName = "График сохранённых измерений";
    }

    public void SetSeries(string metric, IReadOnlyList<GrowthHistoryPoint> points, DateTime fromUtc, DateTime untilUtc)
    {
        _metric = metric;
        _points = points.OrderBy(point => point.ObservedAtUtc).ToArray();
        _fromUtc = fromUtc;
        _untilUtc = untilUtc;
        AccessibleDescription = $"{metric}: {_points.Count} точек, время UTC; отсутствие данных не равно нулю.";
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        Rectangle rect = new(69, 28, Math.Max(1, Width - 91), Math.Max(1, Height - 68));
        using Pen grid = new(ShellTheme.Border);
        using Brush secondary = new SolidBrush(ShellTheme.Muted);
        using Brush accentBrush = new SolidBrush(ShellTheme.Accent);
        using Pen accent = new(ShellTheme.Accent, 2.4f);
        using Font caption = new(Font.FontFamily, 8.5f);

        g.DrawString(_metric == "ccu" ? "CCU · concurrent players" : "Visits · накопительные", caption, secondary, 12, 7);
        for (int i = 0; i <= 3; i++)
        {
            float y = rect.Top + rect.Height * i / 3f;
            g.DrawLine(grid, rect.Left, y, rect.Right, y);
        }
        if (_points.Count == 0)
        {
            TextRenderer.DrawText(g, "Нет сохранённых замеров за период", Font, rect,
                ShellTheme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }

        decimal min = _points.Min(p => p.Value);
        decimal max = _points.Max(p => p.Value);
        double range = (double)(max - min);
        if (range <= 0) range = 1;
        for (int i = 0; i <= 3; i++)
        {
            decimal labelValue = max - (max - min) * i / 3m;
            g.DrawString(Compact(labelValue), caption, secondary, 5, rect.Top + rect.Height * i / 3f - 9);
        }
        double totalTicks = Math.Max(1, (_untilUtc - _fromUtc).TotalSeconds);
        PointF[] lines = _points.Select(p => new PointF(
            rect.Left + (float)Math.Clamp((p.ObservedAtUtc - _fromUtc).TotalSeconds / totalTicks, 0, 1) * rect.Width,
            rect.Bottom - 5 - (float)((double)(p.Value - min) / range) * (rect.Height - 10))).ToArray();
        if (lines.Length > 1) g.DrawLines(accent, lines);
        foreach (PointF point in lines)
            g.FillEllipse(accentBrush, point.X - 2.7f, point.Y - 2.7f, 5.4f, 5.4f);
        string left = _fromUtc.ToString("dd.MM HH:mm");
        string right = _untilUtc.ToString("dd.MM HH:mm") + " UTC";
        g.DrawString(left, caption, secondary, rect.Left, rect.Bottom + 8);
        SizeF rightSize = g.MeasureString(right, caption);
        g.DrawString(right, caption, secondary, rect.Right - rightSize.Width, rect.Bottom + 8);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_points.Count == 0) return;
        int left = 69;
        double duration = Math.Max(1, (_untilUtc - _fromUtc).TotalSeconds);
        double ratio = Math.Clamp((double)(e.X - left) / Math.Max(1, Width - 91), 0, 1);
        DateTime at = _fromUtc.AddSeconds(ratio * duration);
        GrowthHistoryPoint closest = _points.MinBy(p => Math.Abs((p.ObservedAtUtc - at).Ticks))!;
        _tooltip.SetToolTip(this, $"{closest.ObservedAtUtc:dd.MM.yyyy HH:mm} UTC: {closest.Value:N0}");
    }

    private static string Compact(decimal value) => Math.Abs(value) switch
    {
        >= 1_000_000_000m => (value / 1_000_000_000m).ToString("0.##") + "B",
        >= 1_000_000m => (value / 1_000_000m).ToString("0.##") + "M",
        >= 1000m => (value / 1000m).ToString("0.##") + "K",
        _ => value.ToString("0.##")
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tooltip.Dispose();
        base.Dispose(disposing);
    }
}
