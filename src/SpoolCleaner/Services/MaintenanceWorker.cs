using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SpoolCleaner.Options;

namespace SpoolCleaner.Services;

public sealed class MaintenanceWorker(
    SpoolMaintenance maintenance,
    IOptions<CleanerOptions> options,
    ILogger<MaintenanceWorker> logger) : BackgroundService
{
    private readonly CleanerOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "Spool Cleaner started. Directories: {Directories}; interval: {Interval}s; keep files younger than {Age}s; ACL: {Acl}.",
            string.Join(", ", _options.EffectiveDirectories), _options.Interval.TotalSeconds, _options.MinFileAge.TotalSeconds,
            _options.FixAcl ? "enabled" : "disabled");

        if (_options.RunOnStartup)
        {
            await RunOnce(stoppingToken);
        }

        using var timer = new PeriodicTimer(_options.Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RunOnce(stoppingToken);
        }
    }

    private async Task RunOnce(CancellationToken stoppingToken)
    {
        try
        {
            var report = await maintenance.ExecuteAsync(MaintenanceMode.Full, stoppingToken);
            logger.LogInformation("Maintenance pass complete in {Duration:F0} ms: {Summary}",
                (report.FinishedAt - report.StartedAt).TotalMilliseconds,
                report.Summary);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // service is stopping
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Maintenance pass failed.");
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Spool Cleaner is stopping.");
        await base.StopAsync(cancellationToken);
    }
}
