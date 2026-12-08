using Microsoft.Extensions.Logging;

namespace SpoolCleaner.Infrastructure;

/// <summary>Stop / start helper for the print spooler (optional mode).</summary>
internal static class ServiceControl
{
    public static bool TryStop(string name, TimeSpan timeout, ILogger logger)
    {
        try
        {
            if (WindowsServiceInstaller.StopService(name, timeout))
            {
                logger.LogInformation("Service {Name} stopped.", name);
                return true;
            }

            logger.LogWarning("Service {Name} did not stop within {Timeout}.", name, timeout);
            return false;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not stop service {Name}.", name);
            return false;
        }
    }

    public static void TryStart(string name, TimeSpan timeout, ILogger logger)
    {
        try
        {
            if (WindowsServiceInstaller.StartService(name, timeout))
            {
                logger.LogInformation("Service {Name} started.", name);
            }
            else
            {
                logger.LogWarning("Service {Name} did not start within {Timeout}.", name, timeout);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not start service {Name}.", name);
        }
    }
}
