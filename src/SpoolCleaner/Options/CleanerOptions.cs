namespace SpoolCleaner.Options;

public enum MaintenanceMode
{
    /// <summary>Clean the spool folder and check permissions.</summary>
    Full,

    /// <summary>Only clean the spool folder.</summary>
    CleanOnly,

    /// <summary>Only check / repair permissions.</summary>
    AclOnly
}

public sealed class CleanerOptions
{
    public const string SectionName = "Cleaner";

    /// <summary>
    /// Directories that are cleaned, one by one. Environment variables are expanded.
    /// The array starts empty on purpose: the configuration binder appends to an existing
    /// array, which would duplicate the default entries. When nothing is configured,
    /// <see cref="DefaultDirectories"/> is used.
    /// </summary>
    public string[] Directories { get; set; } = Array.Empty<string>();

    public static readonly string[] DefaultDirectories =
    {
        @"%SystemRoot%\System32\spool\PRINTERS"
    };

    /// <summary>Configured directories, or the well-known print spool folder.</summary>
    public IReadOnlyList<string> EffectiveDirectories =>
        Directories.Length > 0 ? Directories : DefaultDirectories;

    /// <summary>How often the maintenance loop runs.</summary>
    public int IntervalSeconds { get; set; } = 300;

    /// <summary>
    /// Files younger than this are left alone, so a job that is being spooled right now
    /// is not destroyed. Set to 0 to delete everything.
    /// </summary>
    public int MinFileAgeSeconds { get; set; } = 900;

    /// <summary>Run one maintenance pass immediately when the service starts.</summary>
    public bool RunOnStartup { get; set; } = true;

    /// <summary>Check and repair the ACL of every directory.</summary>
    public bool FixAcl { get; set; } = true;

    /// <summary>Apply the ACL repair to sub-directories too.</summary>
    public bool RecurseAcl { get; set; } = true;

    /// <summary>
    /// Principal that must have full control. The default is Everyone (S-1-1-0),
    /// which is language independent - "Все" on a Russian machine, "Everyone" on English.
    /// </summary>
    public string AclSid { get; set; } = "S-1-1-0";

    /// <summary>Stop the Spooler service while deleting (the most reliable, but brief print outage).</summary>
    public bool StopSpoolerBeforeCleanup { get; set; }

    /// <summary>Also delete sub-directories found in the spool folder.</summary>
    public bool DeleteSubdirectories { get; set; } = true;

    public TimeSpan Interval => TimeSpan.FromSeconds(Math.Max(10, IntervalSeconds));

    public TimeSpan MinFileAge => TimeSpan.FromSeconds(Math.Max(0, MinFileAgeSeconds));
}
