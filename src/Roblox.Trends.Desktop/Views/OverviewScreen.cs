using Roblox.Trends.Desktop.Controls;
using Roblox.Trends.Desktop.Styling;

namespace Roblox.Trends.Desktop.Views;

internal sealed class OverviewScreen : UserControl
{
    public OverviewScreen()
    {
        BackColor = ShellTheme.Background;
        AccessibleName = "Обзор рынка";

        TableLayoutPanel layout = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = ShellTheme.Background
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 150));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));

        FlowLayoutPanel metrics = new()
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoScroll = true,
            BackColor = ShellTheme.Background,
            AccessibleName = "Показатели каталога"
        };
        metrics.Controls.Add(new MetricTile("Игры в каталоге", "—", "API не подключён"));
        metrics.Controls.Add(new MetricTile("Игры под наблюдением", "—", "Нет данных о сборе"));
        metrics.Controls.Add(new MetricTile("Свежесть данных", "—", "Не проверялась"));

        StatePanel state = new() { Dock = DockStyle.Fill };
        state.SetState(PanelState.Unavailable,
            "Мониторинг ещё не подключён",
            "Пока доступны навигация и интерфейсные экраны. Количество игр, лидеры CCU/Visits и состояние сборщиков появятся после интеграции backend API. Нуль не подставляется вместо отсутствующих измерений.");

        Panel actions = new() { Dock = DockStyle.Fill, BackColor = ShellTheme.Background };
        Button openGames = new()
        {
            Text = "Открыть каталог игр  →",
            AccessibleName = "Открыть раздел Игры",
            Width = 260,
            Height = 42,
            Location = new Point(0, 12)
        };
        ShellTheme.StyleButton(openGames, primary: true);
        openGames.Click += (_, _) => GamesRequested?.Invoke();
        actions.Controls.Add(openGames);

        layout.Controls.Add(metrics, 0, 0);
        layout.Controls.Add(state, 0, 1);
        layout.Controls.Add(actions, 0, 2);
        Controls.Add(layout);
    }

    public event Action? GamesRequested;
}
