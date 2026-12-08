using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Logging;

namespace SpoolCleaner.Services;

public sealed record AclCheckResult(
    string Path,
    bool Exists,
    bool EveryoneOnAccessList,
    bool EveryoneHasFullControl,
    bool Changed,
    string? Error);

public static class AclInspector
{
    private const AccessControlType Allow = AccessControlType.Allow;

    public static AclCheckResult EnsureEveryoneFullControl(
        string path,
        string principalSid,
        bool recurse,
        ILogger logger)
    {
        if (!Directory.Exists(path))
        {
            return new AclCheckResult(path, false, false, false, false, "Directory does not exist.");
        }

        try
        {
            var sid = ResolveSid(principalSid);
            var di = new DirectoryInfo(path);
            var security = di.GetAccessControl(AccessControlSections.Access);

            var denyRemoved = RemoveDenyRules(security, sid, logger, path);
            var present = IsOnAccessList(security, sid, out var hasFullControl);
            if (present && hasFullControl && !denyRemoved)
            {
                logger.LogInformation("ACL OK on {Path}: {Sid} has Full control.", path, sid.Value);
                return new AclCheckResult(path, true, true, true, false, null);
            }

            if (present && hasFullControl && denyRemoved)
            {
                logger.LogWarning("ACL on {Path}: a Deny entry was blocking {Sid} - restoring Full control.", path, sid.Value);
            }
            else if (present)
            {
                logger.LogWarning("ACL on {Path}: {Sid} exists but does not have Full control - fixing.", path, sid.Value);
            }
            else
            {
                logger.LogWarning("ACL on {Path}: {Sid} is missing from the access list - adding Full control.", path, sid.Value);
            }

            var rule = new FileSystemAccessRule(
                sid,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                Allow);

            security.AddAccessRule(rule);
            di.SetAccessControl(security);

            TryEnableInheritance(di, security, logger);

            if (recurse)
            {
                foreach (var child in Directory.EnumerateDirectories(path))
                {
                    try
                    {
                        EnsureEveryoneFullControl(child, principalSid, recurse: true, logger);
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "Could not repair ACL on {Path}.", child);
                    }
                }
            }

            // Verify the change actually took effect.
            var recheck = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access);
            var ok = IsOnAccessList(recheck, sid, out var fullNow);
            if (ok && fullNow)
            {
                logger.LogInformation("ACL repaired on {Path}.", path);
            }
            else
            {
                logger.LogWarning("ACL on {Path} still looks wrong after the repair attempt.", path);
            }

            return new AclCheckResult(path, true, ok, fullNow, true, ok && fullNow ? null : "Verification failed.");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "ACL check failed for {Path}.", path);
            return new AclCheckResult(path, Directory.Exists(path), false, false, false, ex.Message);
        }
    }

    /// <summary>
    /// An explicit "Deny" entry for the principal would cancel the allow rule,
    /// so such entries are removed. Returns true when something was removed.
    /// </summary>
    private static bool RemoveDenyRules(DirectorySecurity security, SecurityIdentifier sid, ILogger logger, string path)
    {
        var removed = false;
        try
        {
            foreach (FileSystemAccessRule rule in security.GetAccessRules(true, false, typeof(SecurityIdentifier)))
            {
                if (rule.IdentityReference.Equals(sid) && rule.AccessControlType == AccessControlType.Deny)
                {
                    security.RemoveAccessRuleSpecific(rule);
                    removed = true;
                }
            }

            if (removed)
            {
                logger.LogWarning("ACL on {Path}: removed an explicit Deny entry for {Sid}.", path, sid.Value);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not remove Deny rules on {Path}.", path);
        }

        return removed;
    }

    private static void TryEnableInheritance(DirectoryInfo di, DirectorySecurity security, ILogger logger)
    {
        try
        {
            if (security.AreAccessRulesProtected)
            {
                security.SetAccessRuleProtection(isProtected: false, preserveInheritance: true);
                di.SetAccessControl(security);
                logger.LogInformation("Re-enabled ACL inheritance on {Path}.", di.FullName);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not re-enable ACL inheritance on {Path}.", di.FullName);
        }
    }

    private static bool IsOnAccessList(DirectorySecurity security, SecurityIdentifier sid, out bool hasFullControl)
    {
        hasFullControl = false;
        var present = false;

        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (!rule.IdentityReference.Equals(sid) || rule.AccessControlType != Allow)
            {
                continue;
            }

            present = true;
            if ((rule.FileSystemRights & FileSystemRights.FullControl) == FileSystemRights.FullControl)
            {
                hasFullControl = true;
                return true;
            }
        }

        return present;
    }

    private static SecurityIdentifier ResolveSid(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return new SecurityIdentifier(WellKnownSidType.WorldSid, null); // Everyone
        }

        if (value.StartsWith("S-", StringComparison.OrdinalIgnoreCase))
        {
            return new SecurityIdentifier(value);
        }

        return (SecurityIdentifier)new NTAccount(value).Translate(typeof(SecurityIdentifier));
    }
}
