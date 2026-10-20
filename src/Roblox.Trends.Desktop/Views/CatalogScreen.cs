using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Desktop.Controls;
using Roblox.Trends.Desktop.Styling;

namespace Roblox.Trends.Desktop.Views;

internal sealed class CatalogScreen : UserControl
{
    private readonly TextBox _search;
    private readonly TextBox _directId;
    private readonly ComboBox _source;
    private readonly ComboBox _qualification;
    private readonly ComboBox _sort;
    private readonly NumericUpDown _minCcu;
    private VirtualGameGrid _grid = null!;
    private Label _title = null!;
    private Label _footer = null!;
    private StatePanel _preview = null!;
    private Button _previous = null!;
    private Button _next = null!;
    private IReadOnlyList<DiscoveryBrowseItem> _rows = [];
    private long _total;
    private int _page = 1;
    private const int PageSize = 25;
    private readonly Label _feedback;
    private readonly TableLayoutPanel _wideLayout;
    private readonly Panel _catalogContent;
    private readonly Panel _detailsContent;
    private readonly Panel _contentHost;

    public CatalogScreen()
    {
        BackColor = ShellTheme.Background;
        AccessibleName = "Каталог Roblox-игр";

        TableLayoutPanel layout = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = ShellTheme.Background
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 146));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));

        TableLayoutPanel filterLayout = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = ShellTheme.Surface,
            Padding = new Padding(12, 8, 12, 4),
            AccessibleName = "Фильтры каталога"
        };
        filterLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        filterLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 63));
        filterLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 63));

        FlowLayoutPanel firstRow = NewFilterRow();
        _search = NewTextBox("Поиск по названию", 272);
        _search.MaxLength = 80;
        firstRow.Controls.Add(Labeled("Поиск", _search, 288));
        _source = NewCombo("Все источники", "Charts", "Search", "Рекомендации");
        firstRow.Controls.Add(Labeled("Источник обнаружения", _source, 174));
        _qualification = NewCombo("Растущие", "Все", "Не растущие", "Не определено");
        firstRow.Controls.Add(Labeled("Динамика", _qualification, 150));
        _minCcu = new()
        {
            Minimum = 0,
            Maximum = 10000000,
            Value = 50,
            Width = 120,
            AccessibleName = "Минимальное CCU"
        };
        ShellTheme.StyleInput(_minCcu);
        firstRow.Controls.Add(Labeled("Мин. CCU", _minCcu, 134));

        FlowLayoutPanel secondRow = NewFilterRow();
        _sort = NewCombo("Рост CCU", "CCU", "Visits/день", "Последнее обнаружение", "Первое обнаружение", "Universe ID");
        secondRow.Controls.Add(Labeled("Сортировка", _sort, 172));
        _directId = NewTextBox("Числовой Universe ID", 215);
        secondRow.Controls.Add(Labeled("Открыть карточку по ID", _directId, 232));
        Button openById = new()
        {
            Text = "Открыть ID →",
            Width = 156,
            Height = 33,
            Margin = new Padding(0, 24, 12, 0),
            AccessibleName = "Открыть карточку указанного Universe ID"
        };
        ShellTheme.StyleButton(openById, primary: true);
        openById.Click += (_, _) => OpenEnteredGame();
        _directId.KeyDown += (_, args) =>
        {
            if (args.KeyCode == Keys.Enter)
            {
                args.Handled = true;
                args.SuppressKeyPress = true;
                OpenEnteredGame();
            }
        };
        secondRow.Controls.Add(openById);
        Button apply = new()
        {
            Text = "Применить фильтры",
            Width = 174,
            Height = 33,
            Margin = new Padding(0, 24, 0, 0),
            AccessibleName = "Загрузить серверный каталог с выбранными фильтрами"
        };
        ShellTheme.StyleButton(apply, primary: true);
        apply.Click += (_, _) => ApplyFilters();
        secondRow.Controls.Add(apply);
        Button reset = new() { Text = "Сбросить", Width = 110, Height = 33, Margin = new Padding(8, 24, 0, 0) };
        ShellTheme.StyleButton(reset);
        reset.Click += (_, _) =>
        {
            _search.Clear();
            _source.SelectedIndex = 0;
            _qualification.SelectedIndex = 1;
            _sort.SelectedIndex = 3;
            _minCcu.Value = 0;
            ApplyFilters();
        };
        secondRow.Controls.Add(reset);
        _search.KeyDown += (_, args) =>
        {
            if (args.KeyCode != Keys.Enter) return;
            args.Handled = true;
            args.SuppressKeyPress = true;
            ApplyFilters();
        };

        filterLayout.Controls.Add(firstRow, 0, 0);
        filterLayout.Controls.Add(secondRow, 0, 1);

        _contentHost = new Panel { Dock = DockStyle.Fill, BackColor = ShellTheme.Background, Padding = new Padding(0, 12, 0, 0) };
        _wideLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = ShellTheme.Background
        };
        _wideLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _wideLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 298));
        _wideLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _catalogContent = MakeCatalogContent();
        _detailsContent = MakeDetailsContent();
        _wideLayout.Controls.Add(_catalogContent, 0, 0);
        _wideLayout.Controls.Add(_detailsContent, 1, 0);
        _contentHost.Controls.Add(_wideLayout);

        _feedback = ShellTheme.CreateLabel("Каталог не загружен. Нажмите «Применить фильтры» или откройте раздел заново.", muted: true);
        _feedback.Dock = DockStyle.Fill;
        _feedback.TextAlign = ContentAlignment.MiddleLeft;
        _feedback.AutoSize = false;
        _feedback.AutoEllipsis = true;
        _feedback.AccessibleName = "Состояние каталога";

        layout.Controls.Add(filterLayout, 0, 0);
        layout.Controls.Add(_contentHost, 0, 1);
        layout.Controls.Add(_feedback, 0, 2);
        Controls.Add(layout);

        _contentHost.Resize += (_, _) => RefreshResponsiveLayout();
        RefreshResponsiveLayout();
    }

    public event Action<ulong>? GameRequested;
    public event Action<DiscoveryBrowseFilter>? FilterRequested;
    public event Action<int>? PageRequested;

    public DiscoveryBrowseFilter CurrentFilter(int page = 1) => new(
        Source: new[] { "all", "roblox_charts", "roblox_search", "roblox_recommendations" }[_source.SelectedIndex],
        MinCcu: _minCcu.Value,
        Qualification: new[] { "rising", "all", "not_rising", "undetermined" }[_qualification.SelectedIndex],
        SortBy: new[] { "ccu_growth", "latest_ccu", "visits_rate", "last_seen", "first_seen", "universe_id" }[_sort.SelectedIndex],
        Page: page,
        PageSize: PageSize,
        Search: string.IsNullOrWhiteSpace(_search.Text) ? null : _search.Text.Trim());

    public void ShowLoading()
    {
        _feedback.Text = "Загрузка серверного каталога…";
        _title.Text = "КАТАЛОГ  ·  загрузка…";
        _rows = [];
        _grid.SetRows(_rows);
        _previous.Enabled = false;
        _next.Enabled = false;
    }

    public void ShowPage(DiscoveryBrowsePage page)
    {
        _rows = page.Items ?? [];
        _page = page.Filter.Page;
        _total = page.Total;
        _title.Text = $"КАТАЛОГ  ·  {_total:N0} игр в текущей выборке";
        _footer.Text = $"Страница {_page:N0} / {Math.Max(1, (_total + PageSize - 1) / PageSize):N0}  ·  {_rows.Count} строк";
        _previous.Enabled = _page > 1;
        _next.Enabled = (long)_page * PageSize < _total && _page < 10000;
        _grid.SetRows(_rows);
        _feedback.Text = _rows.Count == 0
            ? "По фильтрам нет результатов. Попробуйте выбрать «Все» или уменьшить минимальный CCU."
            : "Значения из backend; «—» означает отсутствие сопоставимых замеров. Клик по заголовку сортирует всю выборку на сервере.";
        _preview.SetState(_rows.Count == 0 ? PanelState.Empty : PanelState.Partial,
            _rows.Count == 0 ? "Нет подходящих игр" : "Выберите игру в таблице",
            "Дважды нажмите строку, чтобы открыть историю CCU / Visits, классификацию и источники.");
    }

    public void ShowError(string description)
    {
        _feedback.Text = description;
        _title.Text = "КАТАЛОГ  ·  загрузка не удалась";
        _rows = [];
        _grid.SetRows(_rows);
        _previous.Enabled = false;
        _next.Enabled = false;
        _preview.SetState(PanelState.Error, "Сервер не вернул каталог", description);
    }

    private void ApplyFilters() => FilterRequested?.Invoke(CurrentFilter());

    public void FocusSearch()
    {
        _search.Focus();
        _search.SelectAll();
    }

    private Panel MakeCatalogContent()
    {
        Panel container = new()
        {
            Dock = DockStyle.Fill,
            BackColor = ShellTheme.Surface,
            Padding = new Padding(8),
            Margin = new Padding(0, 0, 12, 0)
        };
        TableLayoutPanel gridLayout = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = ShellTheme.Surface
        };
        gridLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        gridLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        gridLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        gridLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));

        _title = ShellTheme.CreateLabel("КАТАЛОГ  ·  не загружен");
        _title.Dock = DockStyle.Fill;
        _title.AutoSize = false;
        _title.TextAlign = ContentAlignment.MiddleLeft;
        _title.Font = new Font(Font.FontFamily, 10F, FontStyle.Bold);
        _grid = new VirtualGameGrid();
        _grid.CellDoubleClick += (_, args) =>
        {
            if (args.RowIndex >= 0 && args.RowIndex < _rows.Count)
                GameRequested?.Invoke((ulong)_rows[args.RowIndex].UniverseId);
        };
        _grid.ColumnHeaderMouseClick += (_, args) =>
        {
            int sortIndex = args.ColumnIndex switch
            {
                1 => 5, // Universe ID
                2 => 1, // CCU
                3 => 2, // Visits/день
                4 => 0, // рост ~24ч
                6 => 3, // последнее обнаружение
                _ => -1
            };
            if (sortIndex < 0) return;
            _sort.SelectedIndex = sortIndex;
            ApplyFilters(); // sort on PostgreSQL, never on the current page alone
        };
        _grid.SelectionChanged += (_, _) =>
        {
            int index = _grid.CurrentCell?.RowIndex ?? -1;
            if (index < 0 || index >= _rows.Count) return;
            DiscoveryBrowseItem item = _rows[index];
            _preview.SetState(PanelState.Partial, item.Name ?? $"Universe {item.UniverseId}",
                $"Universe ID: {item.UniverseId}\n" +
                $"Жанровый контекст: {item.Genre ?? "неизвестно"}\n" +
                $"CCU: {item.LatestCcu?.ToString("N0") ?? "—"}\n" +
                $"Рост (сопоставимый ~24ч): {(item.CcuGrowthPercent.HasValue ? item.CcuGrowthPercent.Value.ToString("+0.##;-0.##;0") + "%" : "—")}\n" +
                $"Состояние: {item.Qualification}\n" +
                $"Обнаружений: {item.OriginCount:N0}\n" +
                "Двойной щелчок откроет карточку.");
        };
        FlowLayoutPanel footerPanel = new() { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true };
        _footer = ShellTheme.CreateLabel("Нет загруженных записей", muted: true);
        _footer.AutoSize = false;
        _footer.Width = 260;
        _footer.Height = 40;
        _footer.TextAlign = ContentAlignment.MiddleLeft;
        _previous = new Button { Text = "← Назад", Width = 90, Height = 34, Enabled = false };
        _next = new Button { Text = "Вперёд →", Width = 100, Height = 34, Enabled = false };
        ShellTheme.StyleButton(_previous);
        ShellTheme.StyleButton(_next);
        _previous.Click += (_, _) => PageRequested?.Invoke(_page - 1);
        _next.Click += (_, _) => PageRequested?.Invoke(_page + 1);
        footerPanel.Controls.Add(_footer);
        footerPanel.Controls.Add(_previous);
        footerPanel.Controls.Add(_next);

        gridLayout.Controls.Add(_title, 0, 0);
        gridLayout.Controls.Add(_grid, 0, 1);
        gridLayout.Controls.Add(footerPanel, 0, 2);
        container.Controls.Add(gridLayout);
        return container;
    }

    private Panel MakeDetailsContent()
    {
        Panel container = new()
        {
            Dock = DockStyle.Fill,
            BackColor = ShellTheme.Surface,
            Padding = new Padding(8)
        };
        _preview = new StatePanel { Dock = DockStyle.Fill };
        _preview.SetState(PanelState.Empty, "Карточка игры",
            "После загрузки каталога здесь появится выбранная игра. Пока можно открыть отдельную карточку по Universe ID через поле сверху.");
        container.Controls.Add(_preview);
        return container;
    }

    private void OpenEnteredGame()
    {
        if (!ulong.TryParse(_directId.Text.Trim(), out ulong gameId) || gameId == 0 || gameId > long.MaxValue)
        {
            _feedback.Text = "Введите положительный числовой Universe ID, затем нажмите «Открыть ID».";
            _directId.Focus();
            return;
        }

        _feedback.Text = $"Открывается карточка Universe ID {gameId}…";
        GameRequested?.Invoke(gameId);
    }

    private void RefreshResponsiveLayout()
    {
        // The old 298px preview took a third of the visible table at 1280px.
        // Keep the grid full width until a truly wide workspace is available.
        int width = _contentHost.ClientSize.Width;
        _wideLayout.ColumnStyles[1].Width = width >= 1530 ? 298 : 0;
        _detailsContent.Visible = width >= 1530;
    }

    private static FlowLayoutPanel NewFilterRow()
    {
        return new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoScroll = true,
            BackColor = ShellTheme.Surface,
            Margin = Padding.Empty
        };
    }

    private static ComboBox NewCombo(params string[] options)
    {
        ComboBox combo = new()
        {
            Height = 30,
            Width = 152,
            AccessibleName = string.Join(", ", options)
        };
        ShellTheme.StyleInput(combo);
        combo.Items.AddRange(options);
        combo.SelectedIndex = 0;
        return combo;
    }

    private static TextBox NewTextBox(string accessibleName, int width)
    {
        TextBox textBox = new()
        {
            Width = width,
            AccessibleName = accessibleName,
            BorderStyle = BorderStyle.FixedSingle
        };
        ShellTheme.StyleInput(textBox);
        return textBox;
    }

    private static Panel Labeled(string label, Control input, int width)
    {
        Panel container = new()
        {
            Width = width,
            Height = 55,
            Margin = new Padding(0, 0, 12, 0),
            BackColor = ShellTheme.Surface
        };
        Label title = ShellTheme.CreateLabel(label, muted: true);
        title.Location = new Point(0, 0);
        title.Size = new Size(width, 22);
        title.AutoSize = false;
        input.Location = new Point(0, 24);
        input.Width = width - 10;
        container.Controls.Add(title);
        container.Controls.Add(input);
        return container;
    }
}
