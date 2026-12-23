using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace LightUninstall;

internal static class InstallDates
{
    [DllImport("advapi32.dll", EntryPoint = "RegQueryInfoKeyW")]
    private static extern int Query(SafeRegistryHandle key, IntPtr buffer, IntPtr length, IntPtr reserved,
        IntPtr keys, IntPtr maxKey, IntPtr maxClass, IntPtr values, IntPtr maxName, IntPtr maxData,
        IntPtr security, out long written);

    private static bool Valid(DateTime date) => date.Year >= 1990 && date.Date <= DateTime.Today;

    internal static DateTime Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return default;
        string text = value!.Trim();
        if (DateTime.TryParseExact(text, new[] { "yyyyMMdd", "yyyy-M-d", "yyyy/M/d", "yyyy.M.d",
            "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss", "yyyy年M月d日" },
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && Valid(date)) return date.Date;
        if (long.TryParse(text, out long stamp) && text.Length is 10 or 13)
        {
            date = DateTimeOffset.FromUnixTimeSeconds(text.Length == 13 ? stamp / 1000 : stamp).LocalDateTime;
            if (Valid(date)) return date.Date;
        }
        return default;
    }

    internal static InstalledApp Resolve(InstalledApp app, Func<RegistryKey?>? registration = null)
    {
        if (Valid(app.Installed)) return app;
        DateTime estimate = default;
        try
        {
            using var key = registration?.Invoke();
            if (key != null)
            {
                var date = Parse(key.GetValue("InstallDate")?.ToString());
                if (date != default) return app with { Installed = date };
                if (Query(key.Handle, default, default, default, default, default, default, default, default,
                    default, default, out var stamp) == 0) estimate = DateTime.FromFileTime(stamp);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException) { }
        try
        {
            if (SteamCatalog.Local(app.Location) && Directory.Exists(app.Location) &&
                Recovery.IsSpecific(Path.GetFileName(LocalFiles.TrimDirectory(app.Location))))
            {
                var created = Directory.GetCreationTime(app.Location);
                if (Valid(created)) estimate = created;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException) { }
        return app with { Installed = Valid(estimate) ? estimate.Date : default, EstimatedDate = Valid(estimate) };
    }
}
