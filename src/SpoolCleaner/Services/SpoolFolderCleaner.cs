using Microsoft.Extensions.Logging;

namespace SpoolCleaner.Services;

public sealed record CleanupResult(
    string Directory,
    int DeletedFiles,
    int DeletedDirectories,
    int Skipped,
    long FreedBytes,
    List<string> Errors);

public static class SpoolFolderCleaner
{
    public static CleanupResult Clean(
        string directory,
        TimeSpan minAge,
        bool deleteSubdirectories,
        ILogger logger)
    {
        var errors = new List<string>();
        var deletedFiles = 0;
        var deletedDirs = 0;
        var skipped = 0;
        long freed = 0;

        if (!Directory.Exists(directory))
        {
            logger.LogWarning("Spool directory {Directory} does not exist.", directory);
            errors.Add($"Directory not found: {directory}");
            return new CleanupResult(directory, 0, 0, 0, 0, errors);
        }

        var threshold = DateTime.UtcNow - minAge;

        foreach (var file in Directory.EnumerateFiles(directory))
        {
            try
            {
                var info = new FileInfo(file);
                if (minAge > TimeSpan.Zero && info.LastWriteTimeUtc > threshold)
                {
                    skipped++;
                    logger.LogDebug("Keeping fresh spool file {File} (age {Age}).", file, DateTime.UtcNow - info.LastWriteTimeUtc);
                    continue;
                }

                var size = info.Length;
                info.Attributes = FileAttributes.Normal;
                info.Delete();
                deletedFiles++;
                freed += size;
                logger.LogInformation("Deleted spool file {File} ({Size} bytes).", file, size);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not delete spool file {File}.", file);
                errors.Add($"{file}: {ex.Message}");
            }
        }

        if (deleteSubdirectories)
        {
            foreach (var dir in Directory.EnumerateDirectories(directory))
            {
                try
                {
                    Directory.Delete(dir, recursive: true);
                    deletedDirs++;
                    logger.LogInformation("Deleted spool sub-directory {Directory}.", dir);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Could not delete spool sub-directory {Directory}.", dir);
                    errors.Add($"{dir}: {ex.Message}");
                }
            }
        }

        if (deletedFiles == 0 && deletedDirs == 0 && skipped == 0)
        {
            logger.LogInformation("Spool directory {Directory} is already empty.", directory);
        }
        else
        {
            logger.LogInformation(
                "Cleanup of {Directory}: {Files} file(s), {Dirs} folder(s) removed, {Skipped} skipped, {Freed} bytes freed, {Errors} error(s).",
                directory, deletedFiles, deletedDirs, skipped, freed, errors.Count);
        }

        return new CleanupResult(directory, deletedFiles, deletedDirs, skipped, freed, errors);
    }
}
