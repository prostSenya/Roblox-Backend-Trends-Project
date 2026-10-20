using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Contracts;
using Roblox.Trends.Desktop.Presentation;
using Roblox.Trends.Desktop.Networking;
using Roblox.Trends.Desktop.Styling;

namespace Roblox.Trends.Desktop.Views;

internal sealed partial class MainForm : Form, IMainView
{
    private readonly Dictionary<ShellSection, Button> _navButtons = new();
    private readonly Dictionary<ShellSection, Control> _sectionContent = new();
    private readonly CatalogScreen _catalog;
    private readonly GameDetailScreen _gameDetail;
    private readonly OverviewScreen _overview;
    private readonly BackendDiagnosticsScreen _backendDiagnostics;
    private string _profileName = string.Empty;
    private string _profileUrl = string.Empty;
    private bool _checkingBackend;
    private string _lastBackendSummary = "API: не проверялся";

    private ShellNavigation _navigation = new(ShellSection.Overview);
    private bool _manuallyCollapsed;

    public MainForm()
    {
        InitializeComponent();

        _catalog = new CatalogScreen();
        _catalog.GameRequested += id => GameRequested?.Invoke(id);
        _catalog.FilterRequested += filter => CatalogFiltersRequested?.Invoke(filter);
        _catalog.PageRequested += page => CatalogPageRequested?.Invoke(page);
        _gameDetail = new GameDetailScreen();
        _gameDetail.BackRequested += () => BackRequested?.Invoke();
        _gameDetail.HistoryRequested += days => HistoryPeriodRequested?.Invoke(days);
        _overview = new OverviewScreen();
        _overview.GamesRequested += () => SectionRequested?.Invoke(ShellSection.Games);
        _backendDiagnostics = new BackendDiagnosticsScreen();
        _sectionContent.Add(ShellSection.Settings, _backendDiagnostics);
        _sectionContent.Add(ShellSection.Sources, _backendDiagnostics);
        _sectionContent.Add(ShellSection.Games, _catalog);
        _sectionContent.Add(ShellSection.Overview, _overview);

        BuildNavigation();
        _sidebarToggle.Click += (_, _) =>
        {
            _manuallyCollapsed = !_manuallyCollapsed;
            RefreshSidebar();
        };
        _backButton.Click += (_, _) => BackRequested?.Invoke();
        _primaryAction.Click += (_, _) =>
        {
            if (_navigation.IsGameDetail)
                GameRequested?.Invoke(_navigation.GameId!.Value);
            else if (_navigation.Section == ShellSection.Games)
                CatalogRefreshRequested?.Invoke();
            else
                BackendCheckRequested?.Invoke();
        };
        Shown += (_, _) => BackendCheckRequested?.Invoke();
        Resize += (_, _) => RefreshSidebar();
        RefreshSidebar();
    }

    public event Action<ShellSection>? SectionRequested;

    public event Action<ulong>? GameRequested;

    public event Action? BackRequested;

    public event Action? BackendCheckRequested;
    public event Action<DiscoveryBrowseFilter>? CatalogFiltersRequested;
    public event Action<int>? CatalogPageRequested;
    public event Action? CatalogRefreshRequested;
    public event Action<int>? HistoryPeriodRequested;
    public DiscoveryBrowseFilter CatalogFilter => _catalog.CurrentFilter();
    public void ShowCatalogLoading() => _catalog.ShowLoading();
    public void ShowCatalogPage(DiscoveryBrowsePage page) => _catalog.ShowPage(page);
    public void ShowCatalogError(string message) => _catalog.ShowError(message);
    public void ShowGameMetadata(ApiReadResult<GameDetailsDto> result) => _gameDetail.ShowMetadata(result);
    public void ShowGameOrigins(ApiReadResult<DiscoveryOriginsResponse> result) => _gameDetail.ShowOrigins(result);
    public void ShowGameGrowth(ApiReadResult<GameGrowthReport> result) => _gameDetail.ShowGrowth(result);
    public void ShowHistoryLoading(int days) => _gameDetail.ShowHistoryLoading(days);
    public void ShowGameHistory(ApiReadResult<MetricHistorySeries> ccu, ApiReadResult<MetricHistorySeries> visits, int days) =>
        _gameDetail.ShowHistory(ccu, visits, days);

    public void ShowBackendProfile(string profileName, string baseUrl)
    {
        _profileName = profileName;
        _profileUrl = baseUrl;
        _backendStatus.Text = $"{profileName}  |  {baseUrl}  |  API не проверялся";
        _backendStatus.ToolTipText = "Профиль выбран. Запрос к API ещё не выполнялся.";
        _backendDiagnostics.SetProfile(profileName, baseUrl);
    }

    public void ShowBackendChecking()
    {
        _checkingBackend = true;
        _runtimeStatus.Text = "API: проверка…  |  Сбор: не проверялся";
        _backendDiagnostics.SetChecking();
        RefreshPrimaryAction();
    }

    public void ShowBackendCheck(BackendProbeResult result)
    {
        _checkingBackend = false;
        _lastBackendSummary = result.State switch
        {
            BackendProbeState.Ready => "HTTP ready / версия API не проверена",
            BackendProbeState.Offline => "не доступен",
            BackendProbeState.TimedOut => "таймаут",
            BackendProbeState.AuthenticationRequired => "нужна авторизация",
            BackendProbeState.MissingEndpoint => "нет /health/ready",
            BackendProbeState.NotReady => "не готов",
            _ => "неожиданный ответ"
        };
        _runtimeStatus.Text = $"API: {_lastBackendSummary}  |  Сбор: не проверялся";
        _backendStatus.Text = $"{_profileName}  |  {_profileUrl}  |  {_lastBackendSummary}";
        _backendStatus.ToolTipText = result.Description +
            (result.HttpStatus is null ? "" : $" HTTP {result.HttpStatus}.") +
            (result.CorrelationId is null ? "" : $" Correlation ID: {result.CorrelationId}");
        _backendDiagnostics.SetResult(result);
        RefreshPrimaryAction();
        RefreshSidebar();
    }

    public void ShowNavigation(ShellNavigation navigation)
    {
        _navigation = navigation;
        ShellPageInfo page = ShellPages.For(navigation.Section);
        _pageTitle.Text = navigation.IsGameDetail ? "Карточка Roblox-игры" : page.Heading;
        _pageDescription.Text = navigation.IsGameDetail
            ? $"Universe ID: {navigation.GameId}  ·  Серверная карточка и источники"
            : page.Description;
        _primaryAction.Text = navigation is { IsGameDetail: false, Section: ShellSection.Overview or ShellSection.Sources or ShellSection.Settings }
            ? "Проверить API" : navigation.IsGameDetail ? "Обновить игру"
            : navigation.Section == ShellSection.Games ? "Обновить каталог" : page.PrimaryAction;
        RefreshPrimaryAction();
        _backButton.Visible = navigation.IsGameDetail;
        _header.ColumnStyles[0].Width = navigation.IsGameDetail ? 114 : 0;

        foreach ((ShellSection section, Button button) in _navButtons)
        {
            bool selected = section == navigation.Section;
            button.BackColor = selected ? ShellTheme.Accent : ShellTheme.Sidebar;
            button.ForeColor = selected ? ShellTheme.AccentText : ShellTheme.Foreground;
            button.FlatAppearance.BorderColor = selected ? ShellTheme.Accent : ShellTheme.Sidebar;
        }

        Control content;
        if (navigation.IsGameDetail)
        {
            _gameDetail.ShowGame(navigation.GameId!.Value);
            content = _gameDetail;
        }
        else if (_sectionContent.TryGetValue(navigation.Section, out Control? existing))
        {
            content = existing;
        }
        else
        {
            content = new PlaceholderScreen(page);
            _sectionContent.Add(navigation.Section, content);
        }

        if (_pageHost.Controls.Count != 1 || _pageHost.Controls[0] != content)
        {
            _pageHost.SuspendLayout();
            _pageHost.Controls.Clear();
            content.Dock = DockStyle.Fill;
            _pageHost.Controls.Add(content);
            _pageHost.ResumeLayout();
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        // Controls detached from the page host are cached for filter/navigation restoration.
        // The normal form disposal only reaches the currently attached page.
        foreach (Control screen in _sectionContent.Values.Distinct())
        {
            if (!_pageHost.Controls.Contains(screen))
            {
                screen.Dispose();
            }
        }

        if (!_pageHost.Controls.Contains(_gameDetail))
        {
            _gameDetail.Dispose();
        }

        base.OnFormClosed(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Alt | Keys.Left) || (keyData == Keys.Escape && _navigation.IsGameDetail))
        {
            BackRequested?.Invoke();
            return true;
        }

        if (keyData == (Keys.Control | Keys.F))
        {
            SectionRequested?.Invoke(ShellSection.Games);
            _catalog.FocusSearch();
            return true;
        }

        if ((keyData & Keys.Modifiers) == Keys.Control)
        {
            Keys key = keyData & Keys.KeyCode;
            int index = key switch
            {
                Keys.D1 => 0, Keys.D2 => 1, Keys.D3 => 2, Keys.D4 => 3, Keys.D5 => 4,
                Keys.D6 => 5, Keys.D7 => 6, Keys.D8 => 7, Keys.D9 => 8, Keys.D0 => 9,
                _ => -1
            };
            if (index >= 0)
            {
                SectionRequested?.Invoke(ShellPages.All[index].Section);
                return true;
            }
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void RefreshPrimaryAction()
    {
        bool available = _navigation.IsGameDetail ||
            _navigation.Section is ShellSection.Games or ShellSection.Overview or ShellSection.Sources or ShellSection.Settings;
        _primaryAction.Enabled = available && !_checkingBackend;
        _primaryAction.AccessibleDescription = available
            ? "Обновить текущие данные с backend"
            : "Действие станет доступным после принятия API-контрактов.";
    }

    private void BuildNavigation()
    {
        for (int index = 0; index < ShellPages.All.Count; index++)
        {
            ShellPageInfo page = ShellPages.All[index];
            string shortcut = index == 9 ? "Ctrl+0" : $"Ctrl+{index + 1}";
            Button button = new()
            {
                Height = 44,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 0, 0, 5),
                AccessibleName = $"{page.Label}, {shortcut}",
                AccessibleDescription = page.Description,
                Tag = index
            };
            ShellTheme.StyleButton(button);
            button.Click += (_, _) => SectionRequested?.Invoke(page.Section);
            _navButtons.Add(page.Section, button);
            _sidebarButtons.Controls.Add(button);
        }
    }

    private void RefreshSidebar()
    {
        double logicalWidth = ClientSize.Width * 96D / Math.Max(96, DeviceDpi);
        bool collapse = _manuallyCollapsed || logicalWidth < 1120;
        _shell.ColumnStyles[0].Width = collapse ? ShellTheme.CompactSidebarWidth : ShellTheme.SidebarWidth;
        _sidebar.Padding = collapse ? new Padding(6, 14, 6, 10) : new Padding(12, 14, 12, 10);
        _brandLabel.Text = collapse ? "RT" : "RT  TRENDS";
        _sidebarFooter.Text = collapse ? "" : $"DESKTOP CLIENT\r\n{_lastBackendSummary}";
        _sidebarToggle.Text = collapse ? ">" : "≡";

        for (int index = 0; index < ShellPages.All.Count; index++)
        {
            ShellPageInfo page = ShellPages.All[index];
            Button button = _navButtons[page.Section];
            button.Width = collapse ? 44 : 166;
            button.Text = collapse ? $"{index + 1:00}" : $"{index + 1:00}   {page.Label}";
            button.TextAlign = collapse ? ContentAlignment.MiddleCenter : ContentAlignment.MiddleLeft;
        }
    }
}
