using System.Drawing;

namespace Roblox.Trends.Desktop.Styling;

internal static class ShellTheme
{
    public const int SidebarWidth = 218;
    public const int CompactSidebarWidth = 78;
    public const int Spacing = 8;

    public static bool HighContrast => SystemInformation.HighContrast;

    public static Color Background => HighContrast ? SystemColors.Window : Color.FromArgb(13, 20, 33);
    public static Color Sidebar => HighContrast ? SystemColors.Control : Color.FromArgb(15, 24, 39);
    public static Color Surface => HighContrast ? SystemColors.Control : Color.FromArgb(23, 33, 51);
    public static Color Raised => HighContrast ? SystemColors.Control : Color.FromArgb(34, 47, 68);
    public static Color Border => HighContrast ? SystemColors.WindowText : Color.FromArgb(53, 69, 94);
    public static Color Foreground => HighContrast ? SystemColors.WindowText : Color.FromArgb(235, 242, 251);
    public static Color Muted => HighContrast ? SystemColors.WindowText : Color.FromArgb(181, 195, 215);
    public static Color Accent => HighContrast ? SystemColors.Highlight : Color.FromArgb(61, 123, 242);
    public static Color AccentText => HighContrast ? SystemColors.HighlightText : Color.White;

    public static void StyleButton(Button button, bool primary = false)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = primary ? Accent : Border;
        button.BackColor = primary ? Accent : Raised;
        button.ForeColor = primary ? AccentText : Foreground;
        button.UseVisualStyleBackColor = false;
        button.Cursor = Cursors.Hand;
        button.Padding = new Padding(8, 2, 8, 2);
    }

    public static void StyleInput(Control control)
    {
        control.BackColor = HighContrast ? SystemColors.Window : Raised;
        control.ForeColor = Foreground;
        if (control is ComboBox comboBox)
        {
            comboBox.FlatStyle = FlatStyle.Flat;
            comboBox.DropDownStyle = ComboBoxStyle.DropDownList;
        }
    }

    public static Label CreateLabel(string text, bool muted = false)
    {
        return new Label
        {
            AutoSize = true,
            Text = text,
            ForeColor = muted ? Muted : Foreground,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            UseMnemonic = false
        };
    }
}
