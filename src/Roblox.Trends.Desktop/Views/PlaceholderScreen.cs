using Roblox.Trends.Desktop.Controls;
using Roblox.Trends.Desktop.Presentation;
using Roblox.Trends.Desktop.Styling;

namespace Roblox.Trends.Desktop.Views;

internal sealed class PlaceholderScreen : UserControl
{
    public PlaceholderScreen(ShellPageInfo page)
    {
        BackColor = ShellTheme.Background;
        AccessibleName = page.Heading;
        StatePanel state = new() { Dock = DockStyle.Fill };
        state.SetState(PanelState.Unavailable, page.EmptyHeading, page.EmptyDescription);
        Controls.Add(state);
    }
}
