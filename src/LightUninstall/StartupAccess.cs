using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;

namespace LightUninstall;

internal static class StartupAccess
{
    private const string Attempted = "--elevation-requested";

    private static string Preference(string? folder) => Path.Combine(folder ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LightUninstall"),
        "request-admin.txt");

    internal static bool Load(string? folder = null)
    {
        try { return File.ReadAllText(Preference(folder)).Trim() == "1"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException) { return false; }
    }

    internal static bool Save(bool enabled, string? folder = null)
    {
        try
        {
            var path = Preference(folder);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, enabled ? "1" : "0");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException) { return false; }
    }

    internal static bool IsAdmin()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    internal static bool TryRelaunch(bool enabled, bool elevated, string[] args, Func<ProcessStartInfo, bool> launch)
    {
        if (!enabled || elevated || args.Contains(Attempted) || LocalFiles.ExecutablePath is not { } exe ||
            Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            // Use the original apphost, including for single-file builds. Do not forward arbitrary arguments.
            return launch(new ProcessStartInfo(exe, Attempted)
            {
                UseShellExecute = true, Verb = "runas", WorkingDirectory = Path.GetDirectoryName(exe)!
            });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            // Cancellation (1223) or a launch failure leaves the original instance running.
            return false;
        }
    }
}
