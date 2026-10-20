using System.Runtime.InteropServices;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Contracts;
using Roblox.Trends.Desktop.Controls;
using Roblox.Trends.Desktop.Networking;
using Roblox.Trends.Desktop.Styling;

namespace Roblox.Trends.Desktop.Views;

internal sealed class GameDetailScreen : UserControl
{
    private readonly Label _gameTitle;
    private readonly Label _feedback;
    private readonly Label _ccuKpi;
    private readonly Label _visitsKpi;
    private readonly Label _favoritesKpi;
    private readonly Label _trendKpi;
    private readonly StatePanel _metadata;
    private readonly StatePanel _growthSummary;
    private readonly StatePanel _origins;
    private readonly Label _historyStatus;
    private readonly HistoryPlot _ccuPlot;
    private readonly HistoryPlot _visitsPlot;
    private readonly DataGridView _historyTable;
    private readonly Button[] _periodButtons;
    private ulong _gameId;
    private int _selectedDays = 7;

    public GameDetailScreen()
    {
        BackColor = ShellTheme.Background;
        AccessibleName = "Аналитическая карточка Roblox-игры";
        TableLayoutPanel layout = new()
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = ShellTheme.Background
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 74));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));

        FlowLayoutPanel header = new()
        {
            Dock = DockStyle.Fill, BackColor = ShellTheme.Surface, AutoScroll = true,
            WrapContents = false, Padding = new Padding(16, 13, 16, 10)
        };
        _gameTitle = ShellTheme.CreateLabel("Universe ID: —");
        _gameTitle.AutoSize = false;
        _gameTitle.Size = new Size(490, 43);
        _gameTitle.TextAlign = ContentAlignment.MiddleLeft;
        _gameTitle.Font = new Font(Font.FontFamily, 13F, FontStyle.Bold);
        Button copyId = new() { Text = "Копировать ID", Width = 162, Height = 40 };
        ShellTheme.StyleButton(copyId);
        copyId.Click += (_, _) => CopyUniverseId();
        header.Controls.Add(_gameTitle);
        header.Controls.Add(copyId);

        DarkTabControl tabs = new() { Dock = DockStyle.Fill };
        TabPage overviewPage = NewTab(tabs, "Обзор");
        TabPage originPage = NewTab(tabs, "Источники");
        TabPage historyPage = NewTab(tabs, "История CCU / Visits");

        TableLayoutPanel overviewLayout = new()
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
            BackColor = ShellTheme.Background, AutoScroll = true
        };
        overviewLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        overviewLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 105));
        overviewLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 206));
        overviewLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        TableLayoutPanel metrics = new() { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1 };
        for (int i = 0; i < 4; i++) metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        _ccuKpi = MakeKpi(metrics, 0, "CCU · последняя точка");
        _visitsKpi = MakeKpi(metrics, 1, "Visits · всего");
        _favoritesKpi = MakeKpi(metrics, 2, "Избранное");
        _trendKpi = MakeKpi(metrics, 3, "Тренд за 1 день");
        _metadata = new StatePanel { Dock = DockStyle.Fill };
        _growthSummary = new StatePanel { Dock = DockStyle.Fill };
        overviewLayout.Controls.Add(metrics, 0, 0);
        overviewLayout.Controls.Add(_metadata, 0, 1);
        overviewLayout.Controls.Add(_growthSummary, 0, 2);
        overviewPage.Controls.Add(overviewLayout);

        _origins = new StatePanel { Dock = DockStyle.Fill };
        originPage.Controls.Add(_origins);

        TableLayoutPanel historyLayout = new()
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5,
            BackColor = ShellTheme.Background, AutoScroll = true
        };
        historyLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        historyLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        historyLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        historyLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 180));
        historyLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 180));
        historyLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        FlowLayoutPanel chooser = new() { Dock = DockStyle.Fill, WrapContents = false, BackColor = ShellTheme.Surface };
        _periodButtons = [MakePeriodButton("24 часа", 1), MakePeriodButton("7 дней", 7), MakePeriodButton("30 дней", 30)];
        foreach (Button button in _periodButtons) chooser.Controls.Add(button);
        _historyStatus = ShellTheme.CreateLabel("История ещё не загружена", muted: true);
        _historyStatus.Dock = DockStyle.Fill;
        _historyStatus.AutoSize = false;
        _historyStatus.Padding = new Padding(9, 7, 9, 7);
        _ccuPlot = new HistoryPlot { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 4) };
        _visitsPlot = new HistoryPlot { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 4) };
        _historyTable = new DataGridView
        {
            Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
            AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
            RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = ShellTheme.Surface, GridColor = ShellTheme.Border,
            BorderStyle = BorderStyle.None, EnableHeadersVisualStyles = false
        };
        _historyTable.ColumnHeadersDefaultCellStyle.BackColor = ShellTheme.Raised;
        _historyTable.ColumnHeadersDefaultCellStyle.ForeColor = ShellTheme.Foreground;
        _historyTable.DefaultCellStyle.BackColor = ShellTheme.Surface;
        _historyTable.DefaultCellStyle.ForeColor = ShellTheme.Foreground;
        _historyTable.DefaultCellStyle.SelectionBackColor = ShellTheme.Accent;
        _historyTable.DefaultCellStyle.SelectionForeColor = ShellTheme.AccentText;
        _historyTable.Columns.Add("Metric", "Метрика");
        _historyTable.Columns.Add("Time", "Время (UTC)");
        _historyTable.Columns.Add("Value", "Наблюдавшееся значение");
        historyLayout.Controls.Add(chooser, 0, 0);
        historyLayout.Controls.Add(_historyStatus, 0, 1);
        historyLayout.Controls.Add(_ccuPlot, 0, 2);
        historyLayout.Controls.Add(_visitsPlot, 0, 3);
        historyLayout.Controls.Add(_historyTable, 0, 4);
        historyPage.Controls.Add(historyLayout);
        UpdatePeriodButtons();

        Panel bottom = new() { Dock = DockStyle.Fill, BackColor = ShellTheme.Background };
        Button back = new() { Text = "← Вернуться к каталогу", Width = 235, Height = 40 };
        ShellTheme.StyleButton(back);
        back.Click += (_, _) => BackRequested?.Invoke();
        _feedback = ShellTheme.CreateLabel(string.Empty, muted: true);
        _feedback.Location = new Point(252, 11);
        _feedback.AutoSize = true;
        bottom.Controls.Add(back);
        bottom.Controls.Add(_feedback);
        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(tabs, 0, 1);
        layout.Controls.Add(bottom, 0, 2);
        Controls.Add(layout);
    }

    public event Action? BackRequested;
    public event Action<int>? HistoryRequested;

    public void ShowGame(ulong gameId)
    {
        _gameId = gameId;
        _gameTitle.Text = $"Universe ID: {gameId}";
        _feedback.Text = "Загрузка…";
        _selectedDays = 7;
        UpdatePeriodButtons();
        foreach (Label label in new[] { _ccuKpi, _visitsKpi, _favoritesKpi, _trendKpi }) label.Text = "—";
        _metadata.SetState(PanelState.Loading, "Загрузка карточки", "Запрашиваем метаданные у backend.");
        _growthSummary.SetState(PanelState.Loading, "Проверка динамики", "Запрашиваем серверный отчёт роста.");
        _origins.SetState(PanelState.Loading, "Загрузка источников", "Запрашиваем сохранённые evidence.");
        ShowHistoryLoading(7);
    }

    public void ShowMetadata(ApiReadResult<GameDetailsDto> response)
    {
        if (response.State == ApiReadState.Success && response.Value is { } detail)
        {
            GameListItemDto item = detail.Game;
            _gameTitle.Text = item.Name;
            foreach (var observation in detail.ObservationsSummary)
            {
                if (!observation.LatestValue.HasValue) continue;
                switch (observation.MetricKey.ToLowerInvariant())
                {
                    case "ccu": case "concurrent_players": _ccuKpi.Text = observation.LatestValue.Value.ToString("N0"); break;
                    case "visits": _visitsKpi.Text = observation.LatestValue.Value.ToString("N0"); break;
                    case "favorites": _favoritesKpi.Text = observation.LatestValue.Value.ToString("N0"); break;
                }
            }
            _metadata.SetState(PanelState.Partial, $"{item.Name} · Universe {item.UniverseId}",
                $"Разработчик: {item.DeveloperName}\n" +
                $"Механика: {item.MainMechanic ?? "не определена"}  ·  Сеттинг: {item.Theme ?? "не определён"}\n" +
                $"Фаза классификации: {DescribeReason(item.Phase)}  ·  Уверенность: {item.Confidence}\n" +
                "Метрики — отдельные сохранённые снимки. Не интерпретируйте их как рост без истории.");
            _feedback.Text = "Серверная карточка загружена";
            return;
        }
        if (response.State == ApiReadState.NotFound)
        {
            _metadata.SetState(PanelState.Empty, "Нет аналитической карточки",
                "Игра может находиться в Discovery, но ещё отсутствовать в аналитическом каталоге /api/v1/games. История роста запрашивается независимо.");
            _feedback.Text = "Состав Discovery и аналитического каталога различается";
            return;
        }
        _metadata.SetState(PanelState.Error, "Метаданные не загружены", ApiErrorText(response.State, response.Error));
        _feedback.Text = "Проверьте доступность API";
    }

    public void ShowGrowth(ApiReadResult<GameGrowthReport> response)
    {
        if (response.State == ApiReadState.Success && response.Value is { } report)
        {
            if (report.Ccu.LatestValue.HasValue) _ccuKpi.Text = report.Ccu.LatestValue.Value.ToString("N0");
            if (report.Visits.LatestValue.HasValue) _visitsKpi.Text = report.Visits.LatestValue.Value.ToString("N0");
            GrowthWindow? day = report.Ccu.Windows.FirstOrDefault(w => w.Days == 1);
            _trendKpi.Text = day is { Status: "complete", Change.Percent: { } delta }
                ? delta.ToString("+0.##;-0.##;0") + "%" : "—";
            string lines = string.Join("\n", report.Ccu.Windows.OrderBy(w => w.Days).Select(window =>
                $"CCU {window.Days}д: {WindowText(window)}")) + "\n" +
                string.Join("\n", report.Visits.Windows.OrderBy(w => w.Days).Select(window =>
                    $"Visits {window.Days}д: {WindowText(window)}"));
            _growthSummary.SetState(PanelState.Partial,
                $"Серверная квалификация: {DescribeReason(report.QualificationStatus)}",
                $"Причина: {DescribeReason(report.QualificationReason)}\n" +
                $"Политика: {report.PolicyVersion} · Срез: {report.AsOfUtc:yyyy-MM-dd HH:mm} UTC\n\n{lines}\n" +
                "Пустые значения означают отсутствие достаточной сопоставимой истории, не нулевой рост.");
            return;
        }
        _growthSummary.SetState(PanelState.Error, "Отчёт роста недоступен", ApiErrorText(response.State, response.Error));
    }

    public void ShowOrigins(ApiReadResult<DiscoveryOriginsResponse> response)
    {
        if (response.State == ApiReadState.Success && response.Value is { } origins)
        {
            if (origins.Items.Count == 0)
            {
                _origins.SetState(PanelState.Empty, "Нет сохранённых источников",
                    "В пределах срока хранения не найдено свидетельств обнаружения этой игры.");
                return;
            }
            string lines = string.Join("\n", origins.Items.Take(25).Select(o =>
                $"{o.FetchedAtUtc:u} | {o.SourceId}" +
                (string.IsNullOrWhiteSpace(o.QueryText) ? "" : $" | запрос: {o.QueryText}")));
            _origins.SetState(PanelState.Partial,
                $"Источники: {origins.Items.Count}" + (origins.MoreMayExist ? " (показана часть)" : ""),
                lines + "\n\nЭто сохранённые свидетельства обнаружения, а не вся история игры.");
            return;
        }
        _origins.SetState(PanelState.Error, "Источники не загружены", ApiErrorText(response.State, response.Error));
    }

    public void ShowHistoryLoading(int days)
    {
        _selectedDays = days;
        UpdatePeriodButtons();
        _historyStatus.Text = $"Загружаем замеры за {days} дн. из backend…";
        _historyTable.Rows.Clear();
        _ccuPlot.SetSeries("ccu", [], DateTime.UtcNow.AddDays(-days), DateTime.UtcNow);
        _visitsPlot.SetSeries("visits", [], DateTime.UtcNow.AddDays(-days), DateTime.UtcNow);
    }

    public void ShowHistory(ApiReadResult<MetricHistorySeries> ccu, ApiReadResult<MetricHistorySeries> visits, int days)
    {
        if (days != _selectedDays) return;
        if (ccu.State != ApiReadState.Success || visits.State != ApiReadState.Success ||
            ccu.Value is not { } ccuSeries || visits.Value is not { } visitsSeries)
        {
            _historyStatus.Text = $"Не удалось получить историю. CCU: {ApiErrorText(ccu.State, ccu.Error)}; " +
                                  $"Visits: {ApiErrorText(visits.State, visits.Error)}";
            return;
        }
        DateTime ccuUntil = ccuSeries.AsOfUtc;
        DateTime visitsUntil = visitsSeries.AsOfUtc;
        DateTime ccuFrom = ccuUntil.AddDays(-days);
        DateTime visitsFrom = visitsUntil.AddDays(-days);
        var ccuPoints = ccuSeries.Points.Where(point => point.ObservedAtUtc >= ccuFrom && point.ObservedAtUtc <= ccuUntil)
            .OrderBy(point => point.ObservedAtUtc).ToArray();
        var visitsPoints = visitsSeries.Points.Where(point => point.ObservedAtUtc >= visitsFrom && point.ObservedAtUtc <= visitsUntil)
            .OrderBy(point => point.ObservedAtUtc).ToArray();
        _ccuPlot.SetSeries("ccu", ccuPoints, ccuFrom, ccuUntil);
        _visitsPlot.SetSeries("visits", visitsPoints, visitsFrom, visitsUntil);
        _historyTable.Rows.Clear();
        foreach (var point in ccuPoints.Select(p => (Metric: "CCU", Point: p))
                     .Concat(visitsPoints.Select(p => (Metric: "Visits", Point: p)))
                     .OrderByDescending(row => row.Point.ObservedAtUtc))
        {
            _historyTable.Rows.Add(point.Metric, point.Point.ObservedAtUtc.ToString("yyyy-MM-dd HH:mm:ss"), point.Point.Value.ToString("N0"));
        }
        string completeness = ccuSeries.Truncated || visitsSeries.Truncated
            ? "Достигнут лимит чтения; часть более ранних точек не загружена." : "";
        _historyStatus.Text = $"{days} дн. · CCU: {ccuPoints.Length} точек · Visits: {visitsPoints.Length} точек. " +
            "UTC · исходные значения; график не является расчётом DAU или retention. " + completeness;
    }

    private static string WindowText(GrowthWindow window)
    {
        string coverage = $"{window.CoveredSlots}/{window.ExpectedSlots} интервалов";
        if (window.Status != "complete") return $"{DescribeReason(window.Status)} ({coverage}; {DescribeReason(window.Reason)})";
        string delta = window.Change?.Percent is { } change
            ? change.ToString("+0.##;-0.##;0") + "%" : "изменение неизвестно";
        if (window.VisitsPerDay.HasValue) delta += $", {window.VisitsPerDay:N0} Visits/день";
        return $"{delta} · {coverage}";
    }

    private static string DescribeReason(string? code) => code switch
    {
        null or "" => "неизвестно",
        "insufficient_history" or "insufficient_comparable_history" => "недостаточно сопоставимых наблюдений",
        "undetermined" => "не определено",
        "rising" => "рост подтверждён политикой",
        "not_rising" => "рост не подтверждён",
        "complete" => "достаточная история",
        "partial" or "incomplete" => "неполная история",
        _ => code.Replace('_', ' ')
    };

    private Button MakePeriodButton(string label, int days)
    {
        Button button = new() { Text = label, Width = 116, Height = 32, Margin = new Padding(5, 5, 0, 5) };
        ShellTheme.StyleButton(button);
        button.Tag = days;
        button.Click += (_, _) =>
        {
            if (_selectedDays == days) return;
            ShowHistoryLoading(days);
            HistoryRequested?.Invoke(days);
        };
        return button;
    }

    private void UpdatePeriodButtons()
    {
        foreach (Button button in _periodButtons)
            ShellTheme.StyleButton(button, primary: (int)button.Tag! == _selectedDays);
    }

    private static Label MakeKpi(TableLayoutPanel parent, int index, string caption)
    {
        Panel container = new() { Dock = DockStyle.Fill, BackColor = ShellTheme.Raised, Margin = new Padding(0, 0, 8, 8) };
        Label title = ShellTheme.CreateLabel(caption, muted: true);
        title.Dock = DockStyle.Top;
        title.Height = 29;
        title.Padding = new Padding(12, 8, 0, 0);
        title.AutoSize = false;
        Label value = ShellTheme.CreateLabel("—");
        value.Dock = DockStyle.Fill;
        value.AutoSize = false;
        value.Font = new Font(SystemFonts.DefaultFont.FontFamily, 17F, FontStyle.Bold);
        value.Padding = new Padding(12, 2, 0, 0);
        container.Controls.Add(value);
        container.Controls.Add(title);
        parent.Controls.Add(container, index, 0);
        return value;
    }

    private static TabPage NewTab(TabControl tabs, string title)
    {
        TabPage page = new(title) { BackColor = ShellTheme.Background, ForeColor = ShellTheme.Foreground, Padding = new Padding(6) };
        tabs.TabPages.Add(page);
        return page;
    }

    private static string ApiErrorText(ApiReadState state, string? message) =>
        $"{state}: {message ?? "Сервер не предоставил подробности."}";

    private void CopyUniverseId()
    {
        try
        {
            Clipboard.SetText(_gameId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            _feedback.Text = "ID скопирован";
        }
        catch (ExternalException)
        {
            _feedback.Text = "Не удалось скопировать ID.";
        }
    }
}
