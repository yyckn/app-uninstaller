using System.Globalization;
using System.IO;
using Klocman.IO;
using Klocman.Native;
using Microsoft.Win32;

namespace LightUninstall;

internal static class InstallDates
{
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
        try
        {
            using var key = registration?.Invoke();
            if (key != null)
            {
                var date = Parse(key.GetValue("InstallDate")?.ToString());
                if (date != default) return app with { Installed = date };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException) { }
        var msiDate = app.ProductCode == Guid.Empty ? default :
            Parse(MsiTools.MsiGetProductInfo(app.ProductCode, MsiWrapper.INSTALLPROPERTY.INSTALLDATE));
        return app with { Installed = msiDate };
    }
}
