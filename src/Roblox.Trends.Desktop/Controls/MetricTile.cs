using Roblox.Trends.Desktop.Styling;

namespace Roblox.Trends.Desktop.Controls;

internal sealed class MetricTile : Panel
{
    public MetricTile(string title, string value, string explanation)
    {
        BackColor = ShellTheme.Raised;
        Size = new Size(260, 128);
        Margin = new Padding(0, 0, 12, 12);
        Padding = new Padding(16);
        AccessibleName = title;
        AccessibleDescription = $"{value}. {explanation}";

        Label titleLabel = ShellTheme.CreateLabel(title, muted: true);
        titleLabel.Location = new Point(16, 14);
        titleLabel.Size = new Size(228, 24);
        titleLabel.AutoSize = false;

        Label valueLabel = ShellTheme.CreateLabel(value);
        valueLabel.Font = new Font(Font.FontFamily, 20F, FontStyle.Bold);
        valueLabel.Location = new Point(16, 43);
        valueLabel.Size = new Size(228, 39);
        valueLabel.AutoSize = false;

        Label detailLabel = ShellTheme.CreateLabel(explanation, muted: true);
        detailLabel.Location = new Point(16, 92);
        detailLabel.Size = new Size(228, 24);
        detailLabel.AutoSize = false;

        Controls.Add(titleLabel);
        Controls.Add(valueLabel);
        Controls.Add(detailLabel);
    }
}
