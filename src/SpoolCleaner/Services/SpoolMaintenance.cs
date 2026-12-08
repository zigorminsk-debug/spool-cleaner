using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SpoolCleaner.Infrastructure;
using SpoolCleaner.Options;

namespace SpoolCleaner.Services;

public sealed record MaintenanceReport(
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    MaintenanceMode Mode,
    List<CleanupResult> Cleanups,
    List<AclCheckResult> Acl,
    string Summary)
{
    public List<string> Errors { get; init; } = new();
}

public sealed class SpoolMaintenance(
    IOptions<CleanerOptions> options,
    ILogger<SpoolMaintenance> logger)
{
    private readonly CleanerOptions _options = options.Value;

    public async Task<MaintenanceReport> ExecuteAsync(MaintenanceMode mode, CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.Now;
        var report = new MaintenanceReport(started, started, mode, new(), new(), string.Empty);
        var summary = new List<string>();

        foreach (var raw in _options.EffectiveDirectories)
        {
            var directory = AppPaths.Expand(raw);
            if (string.IsNullOrWhiteSpace(directory))
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (mode is MaintenanceMode.Full or MaintenanceMode.CleanOnly)
            {
                var cleanup = await RunCleanupAsync(directory, cancellationToken);
                report.Cleanups.Add(cleanup);
                report.Errors.AddRange(cleanup.Errors);
                summary.Add($"{directory}: {cleanup.DeletedFiles} file(s), {cleanup.DeletedDirectories} folder(s) removed, " +
                            $"{cleanup.Skipped} skipped, {cleanup.FreedBytes} bytes freed");
            }

            if (_options.FixAcl && mode is MaintenanceMode.Full or MaintenanceMode.AclOnly)
            {
                var acl = await Task.Run(
                    () => AclInspector.EnsureEveryoneFullControl(directory, _options.AclSid, _options.RecurseAcl, logger),
                    cancellationToken);
                report.Acl.Add(acl);

                if (acl.Error is not null)
                {
                    report.Errors.Add($"{directory}: {acl.Error}");
                }

                summary.Add($"{directory}: ACL {(acl.EveryoneHasFullControl ? "OK" : "FAILED")}");
            }
        }

        var finished = DateTimeOffset.Now;
        var final = report with
        {
            FinishedAt = finished,
            Summary = summary.Count == 0 ? "nothing to do" : string.Join("; ", summary)
        };

        WriteLastReport(final);
        return final;
    }

    private async Task<CleanupResult> RunCleanupAsync(string directory, CancellationToken cancellationToken)
    {
        if (!_options.StopSpoolerBeforeCleanup)
        {
            return await Task.Run(
                () => SpoolFolderCleaner.Clean(directory, _options.MinFileAge, _options.DeleteSubdirectories, logger),
                cancellationToken);
        }

        logger.LogInformation("Stopping the Spooler service before cleaning {Directory}.", directory);
        var stopped = ServiceControl.TryStop("Spooler", TimeSpan.FromSeconds(30), logger);
        try
        {
            return await Task.Run(
                () => SpoolFolderCleaner.Clean(directory, _options.MinFileAge, _options.DeleteSubdirectories, logger),
                cancellationToken);
        }
        finally
        {
            if (stopped)
            {
                ServiceControl.TryStart("Spooler", TimeSpan.FromSeconds(30), logger);
            }
        }
    }

    private void WriteLastReport(MaintenanceReport report)
    {
        try
        {
            var path = Path.Combine(AppPaths.DataDirectory, "last-report.json");
            File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not write the last report file.");
        }
    }
}
