namespace SpoolCleaner.Infrastructure;

public static class AppPaths
{
    /// <summary>%ProgramData%\SpoolCleaner</summary>
    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "SpoolCleaner");

    public static string DefaultLogDirectory => Path.Combine(DataDirectory, "logs");

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(DefaultLogDirectory);
    }

    public static string Expand(string path) =>
        Environment.ExpandEnvironmentVariables(path ?? string.Empty);
}
