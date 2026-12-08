using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging;
using SpoolCleaner.Infrastructure;
using SpoolCleaner.Options;
using SpoolCleaner.Services;

namespace SpoolCleaner;

internal static class Program
{
    private const string ServiceName = "SpoolCleaner";
    private const string DisplayName = "Spool Cleaner";

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
        }
        catch
        {
            // no console attached (started by the SCM)
        }

        var command = (args.FirstOrDefault() ?? "run").TrimStart('-', '/').ToLowerInvariant();

        try
        {
            return command switch
            {
                "install" or "config" => InstallService(),
                "uninstall" or "remove" => UninstallService(),
                "start" => ServiceCommand(() => WindowsServiceInstaller.StartService(ServiceName)),
                "stop" => ServiceCommand(() => WindowsServiceInstaller.StopService(ServiceName, TimeSpan.FromSeconds(30))),
                "clean" => await RunOnceAsync(MaintenanceMode.CleanOnly),
                "repair" or "acl" => await RunOnceAsync(MaintenanceMode.AclOnly),
                "maintain" or "once" => await RunOnceAsync(MaintenanceMode.Full),
                "status" => ShowStatus(),
                "run" or "service" => await RunAsServiceAsync(),
                "help" or "h" => PrintHelpResult(),
                _ => UnknownCommand(args[0])
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 1;
        }
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
            Spool Cleaner - служба Windows, которая очищает папку очереди печати (spool\PRINTERS)
                            и восстанавливает права доступа к ней (Все = полный доступ).

            Команды:
              SpoolCleaner install     Установить (или обновить) службу и запустить её.
              SpoolCleaner uninstall   Остановить и удалить службу.
              SpoolCleaner start       Запустить службу.
              SpoolCleaner stop        Остановить службу.
              SpoolCleaner clean       Удалить файлы очереди сейчас и выйти.
              SpoolCleaner repair      Только проверить/исправить права доступа и выйти.
              SpoolCleaner maintain    Полный проход (очистка + права) и выход.
              SpoolCleaner status      Состояние службы и последний отчёт.
              SpoolCleaner run         Консольный режим (так службу запускает SCM).
            """);
    }

    private static int UnknownCommand(string value)
    {
        Console.Error.WriteLine($"Неизвестная команда: {value}");
        PrintHelp();
        return 2;
    }

    private static int PrintHelpResult()
    {
        PrintHelp();
        return 0;
    }

    private static int ServiceCommand(Func<bool> action)
    {
        if (!RequireWindowsAndAdmin())
        {
            return 4;
        }

        var ok = action();
        Console.WriteLine($"Служба '{ServiceName}': {WindowsServiceInstaller.GetState(ServiceName)}");
        return ok ? 0 : 3;
    }

    private static int InstallService()
    {
        if (!RequireWindowsAndAdmin())
        {
            return 4;
        }

        var exePath = Environment.ProcessPath ?? throw new InvalidOperationException("Не удалось определить путь к exe.");
        EnsureConfigurationFile();

        var created = WindowsServiceInstaller.EnsureService(
            ServiceName,
            DisplayName,
            "Очищает папку очереди печати (spool\\PRINTERS) и следит за правами доступа к ней.",
            $"\"{exePath}\"");

        Console.WriteLine(created
            ? $"Служба '{ServiceName}' установлена (автозапуск с системой)."
            : $"Служба '{ServiceName}' уже была установлена - настройки обновлены.");
        Console.WriteLine($"  Исполняемый файл: {exePath}");
        Console.WriteLine($"  Логи:             {AppPaths.DefaultLogDirectory}");

        if (!WindowsServiceInstaller.StartService(ServiceName))
        {
            Console.WriteLine("ВНИМАНИЕ: служба установлена, но не перешла в состояние RUNNING. Проверьте журнал приложения.");
            return 3;
        }

        Console.WriteLine($"Служба '{ServiceName}': {WindowsServiceInstaller.GetState(ServiceName)}");
        return 0;
    }

    private static int UninstallService()
    {
        if (!RequireWindowsAndAdmin())
        {
            return 4;
        }

        var removed = WindowsServiceInstaller.DeleteService(ServiceName);
        Console.WriteLine(removed
            ? $"Служба '{ServiceName}' удалена."
            : $"Служба '{ServiceName}' не была установлена.");
        return 0;
    }

    private static int ShowStatus()
    {
        Console.WriteLine($"Состояние службы : {WindowsServiceInstaller.GetState(ServiceName)}");
        Console.WriteLine($"Каталог логов    : {AppPaths.DefaultLogDirectory}");
        Console.WriteLine($"Конфигурация     : {Path.Combine(AppContext.BaseDirectory, "appsettings.json")}");

        var report = Path.Combine(AppPaths.DataDirectory, "last-report.json");
        if (File.Exists(report))
        {
            Console.WriteLine($"Последний отчёт  : {report}");
            Console.WriteLine(File.ReadAllText(report));
        }
        else
        {
            Console.WriteLine("Последний отчёт  : (ещё не создан)");
        }

        return 0;
    }

    private static bool RequireWindowsAndAdmin()
    {
        if (!WindowsServiceInstaller.IsWindows)
        {
            Console.Error.WriteLine("Утилита предназначена для Windows.");
            return false;
        }

        if (!WindowsServiceInstaller.IsElevated())
        {
            Console.Error.WriteLine("Требуются права администратора. Запустите из консоли, открытой от имени администратора.");
            return false;
        }

        return true;
    }

    /// <summary>Keeps appsettings.json next to the exe when the file was not deployed.</summary>
    private static void EnsureConfigurationFile()
    {
        var target = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        if (File.Exists(target))
        {
            return;
        }

        File.WriteAllText(target, DefaultConfiguration);
    }

    private const string DefaultConfiguration = """
        {
          "Cleaner": {
            "Directories": [ "%SystemRoot%\\System32\\spool\\PRINTERS" ],
            "IntervalSeconds": 300,
            "MinFileAgeSeconds": 900,
            "RunOnStartup": true,
            "FixAcl": true,
            "RecurseAcl": true,
            "AclSid": "S-1-1-0",
            "StopSpoolerBeforeCleanup": false,
            "DeleteSubdirectories": true
          },
          "LogDirectory": "%ProgramData%\\SpoolCleaner\\logs",
          "LogRetainDays": 14,
          "Logging": { "LogLevel": { "Default": "Information" } }
        }
        """;

    private static async Task<int> RunAsServiceAsync()
    {
        AppPaths.EnsureDirectories();

        var isService = !Environment.UserInteractive || WindowsServiceHelpers.IsWindowsService();
        using var host = BuildHost(Array.Empty<string>(), addConsole: !isService);
        await host.RunAsync();
        return 0;
    }

    private static async Task<int> RunOnceAsync(MaintenanceMode mode)
    {
        AppPaths.EnsureDirectories();

        using var host = BuildHost(Array.Empty<string>(), addConsole: true);
        var maintenance = host.Services.GetRequiredService<SpoolMaintenance>();

        var report = await maintenance.ExecuteAsync(mode, CancellationToken.None);
        Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        return report.Errors.Count == 0 ? 0 : 3;
    }

    private static IHost BuildHost(string[] args, bool addConsole)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory
        });

        builder.Services.Configure<CleanerOptions>(builder.Configuration.GetSection(CleanerOptions.SectionName));

        var logDirectory = AppPaths.Expand(builder.Configuration["LogDirectory"] ?? "%ProgramData%\\SpoolCleaner\\logs");
        var retainDays = int.TryParse(builder.Configuration["LogRetainDays"], out var days) ? days : 14;

        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(new FileLoggerProvider(logDirectory, retainDays));
        if (addConsole)
        {
            builder.Logging.AddSimpleConsole(o =>
            {
                o.SingleLine = true;
                o.TimestampFormat = "yyyy-MM-dd HH:mm:ss ";
            });
        }

        builder.Services.AddSingleton<SpoolMaintenance>();
        builder.Services.AddHostedService<MaintenanceWorker>();
        builder.Services.AddWindowsService(options => options.ServiceName = ServiceName);

        return builder.Build();
    }
}
