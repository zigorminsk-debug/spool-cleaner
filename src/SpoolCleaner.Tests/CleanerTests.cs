using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Logging.Abstractions;
using SpoolCleaner.Services;
using Xunit;

namespace SpoolCleaner.Tests;

public sealed class SpoolFolderCleanerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "spool-cleaner-tests", Guid.NewGuid().ToString("N"));

    public SpoolFolderCleanerTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch
        {
            // best effort
        }
    }

    [Fact]
    public void Clean_DeletesOldSpoolFiles()
    {
        var old = Path.Combine(_root, "00001.SPL");
        File.WriteAllText(old, "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-2));

        var result = SpoolFolderCleaner.Clean(_root, TimeSpan.FromMinutes(10), true, NullLogger.Instance);

        Assert.False(File.Exists(old));
        Assert.Equal(1, result.DeletedFiles);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Clean_KeepsFilesYoungerThanMinAge()
    {
        var fresh = Path.Combine(_root, "00002.SPL");
        File.WriteAllText(fresh, "x");

        var result = SpoolFolderCleaner.Clean(_root, TimeSpan.FromMinutes(10), true, NullLogger.Instance);

        Assert.True(File.Exists(fresh));
        Assert.Equal(0, result.DeletedFiles);
        Assert.Equal(1, result.Skipped);
    }

    [Fact]
    public void Clean_ZeroMinAge_DeletesEverything()
    {
        var fresh = Path.Combine(_root, "00003.SPL");
        File.WriteAllText(fresh, "x");

        var result = SpoolFolderCleaner.Clean(_root, TimeSpan.Zero, true, NullLogger.Instance);

        Assert.False(File.Exists(fresh));
        Assert.Equal(1, result.DeletedFiles);
        Assert.True(result.FreedBytes > 0);
    }

    [Fact]
    public void Clean_RemovesSubDirectories_WhenEnabled()
    {
        var nested = Path.Combine(_root, "job");
        Directory.CreateDirectory(nested);
        File.WriteAllText(Path.Combine(nested, "spool.tmp"), "x");

        var result = SpoolFolderCleaner.Clean(_root, TimeSpan.Zero, true, NullLogger.Instance);

        Assert.False(Directory.Exists(nested));
        Assert.Equal(1, result.DeletedDirectories);
    }

    [Fact]
    public void Clean_MissingDirectory_ReturnsError()
    {
        var result = SpoolFolderCleaner.Clean(Path.Combine(_root, "nope"), TimeSpan.Zero, true, NullLogger.Instance);

        Assert.Single(result.Errors);
    }
}

public sealed class AclInspectorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "spool-cleaner-acl", Guid.NewGuid().ToString("N"));

    public AclInspectorTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch
        {
            // best effort
        }
    }

    [Fact]
    public void EnsureEveryoneFullControl_AddsEveryoneWithFullControl()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // ACL identity translation requires Windows
        }

        var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);

        var result = AclInspector.EnsureEveryoneFullControl(_root, "S-1-1-0", recurse: true, NullLogger.Instance);

        Assert.True(result.Exists);
        Assert.True(result.EveryoneOnAccessList);
        Assert.True(result.EveryoneHasFullControl);
        Assert.Null(result.Error);

        var security = new DirectoryInfo(_root).GetAccessControl(AccessControlSections.Access);
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Where(r => r.AccessControlType == AccessControlType.Allow && r.IdentityReference.Equals(everyone))
            .ToList();

        Assert.NotEmpty(rules);
        Assert.Contains(rules, r => (r.FileSystemRights & FileSystemRights.FullControl) == FileSystemRights.FullControl);
    }

    [Fact]
    public void EnsureEveryoneFullControl_IsIdempotent()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var first = AclInspector.EnsureEveryoneFullControl(_root, "S-1-1-0", recurse: false, NullLogger.Instance);
        var second = AclInspector.EnsureEveryoneFullControl(_root, "S-1-1-0", recurse: false, NullLogger.Instance);

        Assert.True(first.EveryoneHasFullControl);
        Assert.True(second.EveryoneHasFullControl);
        Assert.False(second.Changed);
    }

    [Fact]
    public void EnsureEveryoneFullControl_RemovesDenyEntry()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        var di = new DirectoryInfo(_root);
        var security = di.GetAccessControl(AccessControlSections.Access);
        security.AddAccessRule(new FileSystemAccessRule(everyone, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Deny));
        di.SetAccessControl(security);

        var result = AclInspector.EnsureEveryoneFullControl(_root, "S-1-1-0", recurse: false, NullLogger.Instance);

        Assert.True(result.EveryoneHasFullControl);
        var recheck = new DirectoryInfo(_root).GetAccessControl(AccessControlSections.Access);
        Assert.DoesNotContain(
            recheck.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>(),
            r => r.AccessControlType == AccessControlType.Deny && r.IdentityReference.Equals(everyone));
    }

    [Fact]
    public void EnsureEveryoneFullControl_RepairsBrokenInheritance()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var di = new DirectoryInfo(_root);
        var security = di.GetAccessControl(AccessControlSections.Access);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, false, typeof(SecurityIdentifier)))
        {
            security.RemoveAccessRuleAll(rule);
        }

        di.SetAccessControl(security);

        var result = AclInspector.EnsureEveryoneFullControl(_root, "S-1-1-0", recurse: true, NullLogger.Instance);

        Assert.True(result.EveryoneHasFullControl);
        Assert.Null(result.Error);
    }
}
