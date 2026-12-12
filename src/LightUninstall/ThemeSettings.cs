using System.IO;
using System.Security;
using Microsoft.Win32;

namespace LightUninstall;

internal enum ThemeChoice { System, Light, Dark }

internal sealed class ThemeSettings
{
    private readonly string file;

    internal ThemeSettings(string? folder = null)
    {
        folder ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LightUninstall");
        file = Path.Combine(folder, "theme.txt");
    }

    internal ThemeChoice Load()
    {
        try
        {
            return File.ReadAllText(file).Trim() switch
            {
                nameof(ThemeChoice.Light) => ThemeChoice.Light,
                nameof(ThemeChoice.Dark) => ThemeChoice.Dark,
                _ => ThemeChoice.System
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return ThemeChoice.System;
        }
    }

    internal bool TrySave(ThemeChoice choice)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, choice.ToString());
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }

    internal static bool IsDark(ThemeChoice choice, bool systemDark) =>
        choice == ThemeChoice.System ? systemDark : choice == ThemeChoice.Dark;

    internal static bool WindowsIsDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }
}
