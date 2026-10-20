using Roblox.Trends.Desktop.Styling;

namespace Roblox.Trends.Desktop.Controls;

internal enum PanelState
{
    Empty,
    Loading,
    Partial,
    Unavailable,
    Error,
    Expired
}

internal sealed class StatePanel : UserControl
{
    private readonly Label _title;
    private readonly Label _description;
    private readonly Label _state;

    public StatePanel()
    {
        BackColor = ShellTheme.Surface;
        Padding = new Padding(24);
        AccessibleName = "Состояние данных";

        TableLayoutPanel layout = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = ShellTheme.Surface,
            AutoScroll = true
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _state = ShellTheme.CreateLabel(string.Empty, muted: true);
        _state.Margin = new Padding(0, 0, 0, 14);
        _title = ShellTheme.CreateLabel(string.Empty);
        _title.Font = new Font(Font.FontFamily, 14F, FontStyle.Bold);
        _title.Margin = new Padding(0, 0, 0, 12);
        _description = ShellTheme.CreateLabel(string.Empty, muted: true);
        _description.MaximumSize = new Size(640, 0);
        layout.SizeChanged += (_, _) =>
        {
            _description.MaximumSize = new Size(Math.Max(160, layout.ClientSize.Width - 8), 0);
        };
        _description.AutoSize = true;
        _description.Margin = new Padding(0, 0, 0, 8);

        layout.Controls.Add(_state, 0, 0);
        layout.Controls.Add(_title, 0, 1);
        layout.Controls.Add(_description, 0, 2);
        Controls.Add(layout);
        SetState(PanelState.Unavailable, "Нет подключённых данных", "Сначала необходимо подключить API.");
    }

    public void SetState(PanelState state, string title, string description)
    {
        _state.Text = state switch
        {
            PanelState.Empty => "НЕТ ДАННЫХ",
            PanelState.Loading => "ЗАГРУЗКА",
            PanelState.Partial => "НЕПОЛНЫЕ ДАННЫЕ",
            PanelState.Unavailable => "ФУНКЦИЯ НЕ ПОДКЛЮЧЕНА",
            PanelState.Error => "ОШИБКА",
            PanelState.Expired => "ДАННЫЕ УСТАРЕЛИ",
            _ => "СОСТОЯНИЕ НЕИЗВЕСТНО"
        };
        _title.Text = title;
        _description.Text = description;
        AccessibleDescription = $"{_state.Text}. {title}. {description}";
    }
}
