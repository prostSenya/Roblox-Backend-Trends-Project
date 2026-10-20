using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Desktop.Styling;

namespace Roblox.Trends.Desktop.Controls;

/// <summary>Only the current bounded server page is materialized (25 rows by default).</summary>
internal sealed class VirtualGameGrid : DataGridView
{
    private IReadOnlyList<DiscoveryBrowseItem> _items = [];

    public VirtualGameGrid()
    {
        AccessibleName = "Каталог Roblox-игр";
        AccessibleDescription = "Текущая серверная страница. Двойной щелчок открывает игру; заголовок сортирует серверную выборку.";
        Dock = DockStyle.Fill;
        VirtualMode = true;
        ReadOnly = true;
        AllowUserToAddRows = false;
        AllowUserToDeleteRows = false;
        AllowUserToResizeRows = false;
        MultiSelect = false;
        RowHeadersVisible = false;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        EnableHeadersVisualStyles = false;
        BackgroundColor = ShellTheme.Surface;
        GridColor = ShellTheme.Border;
        BorderStyle = BorderStyle.None;
        ColumnHeadersHeight = 43;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        RowTemplate.Height = 38;
        DefaultCellStyle.BackColor = ShellTheme.Surface;
        DefaultCellStyle.ForeColor = ShellTheme.Foreground;
        DefaultCellStyle.SelectionBackColor = ShellTheme.Accent;
        DefaultCellStyle.SelectionForeColor = ShellTheme.AccentText;
        ColumnHeadersDefaultCellStyle.BackColor = ShellTheme.Raised;
        ColumnHeadersDefaultCellStyle.ForeColor = ShellTheme.Foreground;
        AlternatingRowsDefaultCellStyle.BackColor = ShellTheme.Background;
        Columns.Add(NewColumn("Name", "Игра", 285));
        Columns.Add(NewColumn("UniverseId", "Universe ID", 130));
        Columns.Add(NewColumn("Ccu", "CCU", 105));
        Columns.Add(NewColumn("Visits", "Visits/день", 120));
        Columns.Add(NewColumn("Growth", "Рост CCU ~24ч", 135));
        Columns.Add(NewColumn("Qualification", "Динамика", 155));
        Columns.Add(NewColumn("LastSeen", "Обнаружена UTC", 151));
        Columns.Add(NewColumn("Sources", "Источники", 105));
        CellValueNeeded += OnCellValueNeeded;
        CellFormatting += OnCellFormatting;
        RowCount = 0;
    }

    public void SetRows(IReadOnlyList<DiscoveryBrowseItem> items)
    {
        _items = items;
        RowCount = items.Count;
        ClearSelection();
        Invalidate();
    }

    private static DataGridViewTextBoxColumn NewColumn(string name, string label, int width) => new()
    {
        Name = name, HeaderText = label, Width = width, MinimumWidth = 70,
        SortMode = DataGridViewColumnSortMode.Programmatic
    };

    private void OnCellValueNeeded(object? sender, DataGridViewCellValueEventArgs args)
    {
        if (args.RowIndex < 0 || args.RowIndex >= _items.Count) return;
        DiscoveryBrowseItem item = _items[args.RowIndex];
        args.Value = args.ColumnIndex switch
        {
            0 => item.Name ?? "Название неизвестно",
            1 => item.UniverseId.ToString(),
            2 => item.LatestCcu?.ToString("N0") ?? "—",
            3 => item.VisitsPerDay?.ToString("N0") ?? "—",
            4 => item.CcuGrowthPercent.HasValue
                ? item.CcuGrowthPercent.Value.ToString("+0.##;-0.##;0") + "%" : "—",
            5 => item.Qualification switch
            {
                "rising" => "Рост подтверждён",
                "not_rising" or "observed_not_rising" => "Рост не подтверждён",
                "stable_low" => "Низкая активность",
                _ => "Недостаточно истории"
            },
            6 => item.LastSeenAtUtc.ToString("dd.MM.yyyy HH:mm"),
            7 => item.OriginCount.ToString("N0"),
            _ => null
        };
    }

    private void OnCellFormatting(object? sender, DataGridViewCellFormattingEventArgs args)
    {
        if (args.RowIndex < 0 || args.RowIndex >= _items.Count) return;
        DiscoveryBrowseItem item = _items[args.RowIndex];
        if (args.ColumnIndex == 4 && item.CcuGrowthPercent.HasValue)
        {
            args.CellStyle.ForeColor = item.CcuGrowthPercent.Value > 0
                ? Color.FromArgb(86, 210, 151) : item.CcuGrowthPercent.Value < 0
                    ? Color.FromArgb(242, 123, 126) : ShellTheme.Foreground;
        }
        if (args.ColumnIndex == 5 && item.Qualification == "rising")
            args.CellStyle.ForeColor = Color.FromArgb(86, 210, 151);
        if (args.ColumnIndex is 2 or 3 or 4 && args.Value is "—")
            args.CellStyle.ForeColor = ShellTheme.Muted;
    }
}
