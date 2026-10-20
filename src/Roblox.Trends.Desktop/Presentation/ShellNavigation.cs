namespace Roblox.Trends.Desktop.Presentation;

internal enum ShellSection
{
    Overview,
    Games,
    Mechanics,
    Themes,
    Combinations,
    ExternalSignals,
    Jobs,
    Reports,
    Sources,
    Settings
}

internal sealed record ShellPageInfo(
    ShellSection Section,
    string Label,
    string Heading,
    string Description,
    string PrimaryAction,
    string EmptyHeading,
    string EmptyDescription);

internal static class ShellPages
{
    public static IReadOnlyList<ShellPageInfo> All { get; } =
    [
        new(ShellSection.Overview, "Обзор", "Обзор рынка", "Общая картина каталога и сбора данных", "Обновить",
            "Сводные данные пока недоступны", "Сводка, покрытие и лидеры появятся после подключения read-only API."),
        new(ShellSection.Games, "Игры", "Каталог игр", "Поиск, подборки и наблюдение за играми Roblox", "Запустить сбор",
            "Каталог не загружен", "Подключение серверной выборки, фильтров и истории discovery запланировано в задачах 34 и 36."),
        new(ShellSection.Mechanics, "Механики", "Игровые механики", "Механики, предложения и подтверждённые классификации", "Добавить правило",
            "Механики ещё не загружены", "Подтверждённые механики и их динамика будут получаться из backend."),
        new(ShellSection.Themes, "Темы и сеттинги", "Темы и сеттинги", "Жанры, сеттинги и подтверждающие источники", "Изучить темы",
            "Классификация пока недоступна", "Метки и подтверждающие сведения будут загружаться через API."),
        new(ShellSection.Combinations, "Комбинации", "Поиск комбинаций", "Анализ пересечений механик и сеттингов", "Новый анализ",
            "Аналитика пока не подключена", "Расчёты и оценки принадлежат серверу. Локальных фиктивных рейтингов нет."),
        new(ShellSection.ExternalSignals, "Внешние сигналы", "Внешние сигналы", "Контент и сигналы вне Roblox", "Собрать сигналы",
            "Внешние источники не подключены", "Доступность YouTube, TikTok и ручных источников будет определяться возможностями API."),
        new(ShellSection.Jobs, "Задания", "Задания и сбор", "Очередь, состояние процессов и история запусков", "Обновить",
            "Нет информации о заданиях", "Работа API и сборщиков не проверялась. Статусы появятся после интеграции."),
        new(ShellSection.Reports, "Отчёты", "Отчёты и экспорт", "Снимки аналитики и готовые артефакты", "Создать отчёт",
            "Отчёты пока недоступны", "Загрузка отчётов и экспорт требуют серверных контрактов."),
        new(ShellSection.Sources, "Источники", "Источники данных", "Возможности интеграций и состояние источников", "Проверить",
            "Состояние источников неизвестно", "Клиент пока не запрашивает capabilities и не проверяет доступность источников."),
        new(ShellSection.Settings, "Настройки", "Настройки", "Профиль подключения и параметры рабочего пространства", "Проверить API",
            "Настройки подключения доступны только через конфигурацию", "Редактор профиля и диагностика подключения появятся в задаче 38.")
    ];

    public static ShellPageInfo For(ShellSection section) => All[(int)section];
}

internal sealed record ShellNavigation(ShellSection Section, ulong? GameId = null)
{
    public bool IsGameDetail => Section == ShellSection.Games && GameId.HasValue;
}
