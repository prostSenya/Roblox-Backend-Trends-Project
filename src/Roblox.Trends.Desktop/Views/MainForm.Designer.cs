using Roblox.Trends.Desktop.Styling;

namespace Roblox.Trends.Desktop.Views;

internal sealed partial class MainForm
{
    private TableLayoutPanel _shell = null!;
    private Panel _sidebar = null!;
    private FlowLayoutPanel _sidebarButtons = null!;
    private Button _sidebarToggle = null!;
    private Label _brandLabel = null!;
    private Label _sidebarFooter = null!;
    private Label _pageTitle = null!;
    private Label _pageDescription = null!;
    private Button _backButton = null!;
    private Button _primaryAction = null!;
    private TableLayoutPanel _header = null!;
    private Panel _pageHost = null!;
    private ToolStripStatusLabel _backendStatus = null!;
    private ToolStripStatusLabel _runtimeStatus = null!;

    private void InitializeComponent()
    {
        SuspendLayout();

        _shell = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = ShellTheme.Background
        };
        _shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ShellTheme.SidebarWidth));
        _shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _sidebar = new Panel { Dock = DockStyle.Fill, BackColor = ShellTheme.Sidebar, Padding = new Padding(12, 14, 12, 10) };
        TableLayoutPanel sidebarLayout = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = ShellTheme.Sidebar
        };
        sidebarLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        sidebarLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
        sidebarLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        sidebarLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));

        TableLayoutPanel sidebarHeader = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = ShellTheme.Sidebar
        };
        sidebarHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        sidebarHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40));
        _brandLabel = ShellTheme.CreateLabel("RT  TRENDS");
        _brandLabel.Font = new Font(Font.FontFamily, 12F, FontStyle.Bold);
        _brandLabel.Dock = DockStyle.Fill;
        _brandLabel.TextAlign = ContentAlignment.MiddleLeft;
        _sidebarToggle = new Button
        {
            Text = "≡",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 12, 0, 12),
            AccessibleName = "Свернуть или развернуть меню",
            TabStop = true
        };
        ShellTheme.StyleButton(_sidebarToggle);
        sidebarHeader.Controls.Add(_brandLabel, 0, 0);
        sidebarHeader.Controls.Add(_sidebarToggle, 1, 0);

        _sidebarButtons = new FlowLayoutPanel
        {
            AccessibleName = "Основное меню",
            Dock = DockStyle.Fill,
            AutoScroll = true,
            WrapContents = false,
            FlowDirection = FlowDirection.TopDown,
            BackColor = ShellTheme.Sidebar,
            Margin = Padding.Empty,
            Padding = new Padding(0, 8, 0, 0)
        };
        _sidebarFooter = ShellTheme.CreateLabel("DESKTOP CLIENT\r\nAPI не подключён", muted: true);
        _sidebarFooter.Dock = DockStyle.Fill;
        _sidebarFooter.TextAlign = ContentAlignment.MiddleLeft;
        _sidebarFooter.AccessibleName = "Состояние приложения";
        sidebarLayout.Controls.Add(sidebarHeader, 0, 0);
        sidebarLayout.Controls.Add(_sidebarButtons, 0, 1);
        sidebarLayout.Controls.Add(_sidebarFooter, 0, 2);
        _sidebar.Controls.Add(sidebarLayout);

        TableLayoutPanel main = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = ShellTheme.Background,
            Padding = new Padding(18, 12, 18, 12)
        };
        main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        main.RowStyles.Add(new RowStyle(SizeType.Absolute, 106));
        main.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = ShellTheme.Background,
            Margin = new Padding(0, 0, 0, 14)
        };
        _header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
        _header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
        _header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _backButton = new Button
        {
            Text = "← Назад",
            AccessibleName = "Вернуться к каталогу игр",
            Dock = DockStyle.Top,
            Height = 42,
            Visible = false,
            Margin = new Padding(0, 22, 14, 0)
        };
        ShellTheme.StyleButton(_backButton);
        TableLayoutPanel headings = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = ShellTheme.Background
        };
        headings.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        headings.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        headings.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _pageTitle = ShellTheme.CreateLabel("Roblox Trends");
        _pageTitle.Font = new Font(Font.FontFamily, 19F, FontStyle.Bold);
        _pageTitle.Dock = DockStyle.Fill;
        _pageTitle.TextAlign = ContentAlignment.BottomLeft;
        _pageTitle.AutoEllipsis = true;
        _pageTitle.AutoSize = false;
        _pageDescription = ShellTheme.CreateLabel(string.Empty, muted: true);
        _pageDescription.Dock = DockStyle.Fill;
        _pageDescription.TextAlign = ContentAlignment.MiddleLeft;
        _pageDescription.AutoSize = false;
        _pageDescription.AutoEllipsis = true;
        headings.Controls.Add(_pageTitle, 0, 0);
        headings.Controls.Add(_pageDescription, 0, 1);

        _primaryAction = new Button
        {
            Text = "Обновить",
            Dock = DockStyle.Top,
            Height = 42,
            Margin = new Padding(12, 22, 0, 0),
            Enabled = false,
            AccessibleName = "Основное действие: недоступно, требуется API",
            AccessibleDescription = "Действие будет доступно после подключения серверного контракта."
        };
        ShellTheme.StyleButton(_primaryAction, primary: true);
        _header.Controls.Add(_backButton, 0, 0);
        _header.Controls.Add(headings, 1, 0);
        _header.Controls.Add(_primaryAction, 2, 0);

        _pageHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = ShellTheme.Background,
            AccessibleName = "Содержимое выбранного раздела"
        };
        main.Controls.Add(_header, 0, 0);
        main.Controls.Add(_pageHost, 0, 1);
        _shell.Controls.Add(_sidebar, 0, 0);
        _shell.Controls.Add(main, 1, 0);

        StatusStrip statusStrip = new()
        {
            Dock = DockStyle.Bottom,
            SizingGrip = false,
            BackColor = ShellTheme.Raised,
            ForeColor = ShellTheme.Foreground,
            Padding = new Padding(12, 4, 12, 4)
        };
        _backendStatus = new ToolStripStatusLabel
        {
            Spring = true,
            TextAlign = ContentAlignment.MiddleLeft,
            Text = "Профиль не загружен",
            AccessibleName = "Профиль сервера"
        };
        _runtimeStatus = new ToolStripStatusLabel
        {
            Text = "API: не проверялся  |  Сбор: не проверялся",
            TextAlign = ContentAlignment.MiddleRight,
            AccessibleName = "Статусы API и сбора"
        };
        statusStrip.Items.AddRange([_backendStatus, _runtimeStatus]);

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1280, 720);
        MinimumSize = new Size(900, 560);
        StartPosition = FormStartPosition.CenterScreen;
        Text = "Roblox Trends";
        AccessibleName = "Roblox Trends — анализ игр Roblox";
        BackColor = ShellTheme.Background;
        ForeColor = ShellTheme.Foreground;
        KeyPreview = true;
        Controls.Add(_shell);
        Controls.Add(statusStrip);

        ResumeLayout(false);
        PerformLayout();
    }
}
