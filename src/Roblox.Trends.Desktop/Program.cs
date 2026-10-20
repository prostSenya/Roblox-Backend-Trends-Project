using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Roblox.Trends.Desktop.Bootstrap;
using Roblox.Trends.Desktop.Presentation;
using Roblox.Trends.Desktop.Views;

namespace Roblox.Trends.Desktop;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        try
        {
            System.Windows.Forms.Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            ApplicationConfiguration.Initialize();
            HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
            {
                DisableDefaults = true,
                ContentRootPath = AppContext.BaseDirectory
            });
            builder.Configuration
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
                .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
                .AddEnvironmentVariables("ROBLOXTRENDS_");
            builder.Logging.AddConfiguration(builder.Configuration.GetSection("Logging"));
            builder.Logging.AddDebug();
            builder.Services.AddDesktop(builder.Configuration);

            using IHost host = builder.Build();
            host.StartAsync().GetAwaiter().GetResult();

            try
            {
                using IServiceScope scope = host.Services.CreateScope();
                MainForm mainForm = scope.ServiceProvider.GetRequiredService<MainForm>();
                scope.ServiceProvider.GetRequiredService<MainPresenter>().Initialize();
                System.Windows.Forms.Application.Run(mainForm);
            }
            finally
            {
                host.StopAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            }

            return 0;
        }
        catch (Exception exception)
        {
            string logPath = WriteStartupError(exception);
            string message = $"{exception.Message}\n\nПодробная ошибка сохранена в:\n{logPath}";
            try
            {
                MessageBox.Show(message, "Roblox Trends — ошибка запуска", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch
            {
                // The console launcher can still report the non-zero exit status.
            }
            return 1;
        }
    }

    private static string WriteStartupError(Exception exception)
    {
        string logPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RobloxTrends", "logs", "desktop-startup.log");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
            File.AppendAllText(logPath,
                $"[{DateTimeOffset.Now:O}] Fatal startup error{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
            return logPath;
        }
        catch
        {
            return "Не удалось записать файл диагностики";
        }
    }
}
