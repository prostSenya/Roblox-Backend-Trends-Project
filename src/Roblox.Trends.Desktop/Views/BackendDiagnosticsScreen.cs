using Roblox.Trends.Desktop.Controls;
using Roblox.Trends.Desktop.Networking;
using Roblox.Trends.Desktop.Styling;

namespace Roblox.Trends.Desktop.Views;

internal sealed class BackendDiagnosticsScreen : UserControl
{
    private readonly Label _profile;
    private readonly StatePanel _state;

    public BackendDiagnosticsScreen()
    {
        BackColor = ShellTheme.Background;
        AccessibleName = "Диагностика подключения к API";
        TableLayoutPanel layout = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = ShellTheme.Background,
            Padding = new Padding(6)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 80));

        _profile = ShellTheme.CreateLabel("Профиль ещё не загружен", muted: true);
        _profile.Dock = DockStyle.Fill;
        _profile.AutoSize = false;
        _profile.TextAlign = ContentAlignment.MiddleLeft;
        _state = new StatePanel { Dock = DockStyle.Fill };
        _state.SetState(PanelState.Unavailable, "Проверка не выполнялась",
            "Нажмите «Проверить API» в правом верхнем углу или дождитесь первой проверки после открытия окна.");

        Label clarification = ShellTheme.CreateLabel(
            "Проверка /health/ready не подтверждает совместимость DTO, права пользователя или работу сборщиков. " +
            "Запросы каталога останутся отключены до принятия серверных Contracts и capabilities.", muted: true);
        clarification.Dock = DockStyle.Fill;
        clarification.AutoSize = false;
        clarification.TextAlign = ContentAlignment.MiddleLeft;
        layout.Controls.Add(_profile, 0, 0);
        layout.Controls.Add(_state, 0, 1);
        layout.Controls.Add(clarification, 0, 2);
        Controls.Add(layout);
    }

    public void SetProfile(string name, string url)
    {
        _profile.Text = $"Профиль: {name}   |   Адрес: {url}";
    }

    public void SetChecking()
    {
        _state.SetState(PanelState.Loading, "Проверяем готовность API", "Выполняется GET /health/ready с отменой и таймаутом.");
    }

    public void SetResult(BackendProbeResult result)
    {
        PanelState panelState = result.State switch
        {
            BackendProbeState.Ready => PanelState.Partial,
            BackendProbeState.MissingEndpoint => PanelState.Unavailable,
            _ => PanelState.Error
        };
        string heading = result.State switch
        {
            BackendProbeState.Ready => "Серверный endpoint доступен",
            BackendProbeState.Offline => "Сервер недоступен",
            BackendProbeState.TimedOut => "Истекло время ожидания",
            BackendProbeState.AuthenticationRequired => "Требуется авторизация",
            _ => "Готовность API не подтверждена"
        };
        string details = $"{result.Description}\n" +
            $"Проверено: {result.CheckedAtUtc:yyyy-MM-dd HH:mm:ss} UTC" +
            (result.HttpStatus is null ? "" : $"  |  HTTP {result.HttpStatus}") +
            (result.CorrelationId is null ? "" : $"  |  Correlation: {result.CorrelationId}");
        _state.SetState(panelState, heading, details);
    }
}
