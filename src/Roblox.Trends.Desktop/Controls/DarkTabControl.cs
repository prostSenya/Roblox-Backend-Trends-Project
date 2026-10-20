using Roblox.Trends.Desktop.Styling;

namespace Roblox.Trends.Desktop.Controls;

/// <summary>Owner-drawn navigation tabs to avoid light system tab headers on dark surfaces.</summary>
internal sealed class DarkTabControl : TabControl
{
    public DarkTabControl()
    {
        DrawMode = TabDrawMode.OwnerDrawFixed;
        SizeMode = TabSizeMode.Fixed;
        ItemSize = new Size(155, 34);
        BackColor = ShellTheme.Surface;
        ForeColor = ShellTheme.Foreground;
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        base.OnDrawItem(e);
        if (e.Index < 0 || e.Index >= TabPages.Count) return;
        bool selected = e.Index == SelectedIndex;
        Rectangle area = GetTabRect(e.Index);
        using SolidBrush background = new(selected ? ShellTheme.Accent : ShellTheme.Raised);
        e.Graphics.FillRectangle(background, area);
        TextRenderer.DrawText(e.Graphics, TabPages[e.Index].Text, Font,
            area, selected ? ShellTheme.AccentText : ShellTheme.Foreground,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}
