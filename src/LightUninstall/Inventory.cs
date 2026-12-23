using System.IO;
using Klocman.IO;
using UninstallTools;
using UninstallTools.Factory;
using Windows.Management.Deployment;

namespace LightUninstall;

internal enum Section { All, Desktop, Packaged, Steam, System }
internal enum Order { Name, Version, Date, Size, Publisher }

internal sealed record InstalledApp(
    string Name, string Publisher, string Version, long Kilobytes, DateTime Installed,
    string Location, string Identity, string Kind, string Scope, string IconPath,
    bool IsPackaged = false, bool IsComponent = false, uint SteamId = 0,
    string Command = "", string QuietCommand = "", Guid ProductCode = default, string Manifest = "", bool SteamTool = false)
{
    internal string[] ExecutableNames { get; init; } = [];
    internal string ModifyCommand { get; init; } = "";
    public string Size => FormatSize(Kilobytes);
    internal bool WindowsDate { get; init; }
    public string Date => Installed == default ? "—" : Installed.ToString("yyyy'/'MM'/'dd");
    public string DateHint => Installed == default ? "没有可核实的安装日期" :
        WindowsDate ? "Windows「程序和功能」报告的安装日期，可能随更新而改变" : Date;
    public string CompactInfo => $"{Field(Version)} | {Date} | {Field(Publisher)}";
    private static string Field(string value) => string.IsNullOrWhiteSpace(value) ? "—" : value;
    private static readonly string[] Palette = ["#126BC0","#7C55BA","#00857F","#B25432","#4C62A6","#257E4F","#B94371"];
    public string Initial => System.Globalization.StringInfo.GetNextTextElement(Name).ToUpperInvariant();
    public string TileColor => Palette[Name[0] % Palette.Length];
    public bool IsSteam => SteamId != 0;
    public bool IsDesktop => !IsSteam && !IsPackaged;
    public string Source => IsSteam ? "Steam AppID" : IsPackaged ? "应用包全名" : "注册表路径";
    public string SourceValue => IsSteam ? SteamId.ToString() : Identity;
    public bool CanUninstall => !IsComponent && (!IsDesktop || ProductCode != Guid.Empty ||
        !string.IsNullOrWhiteSpace(Command) || !string.IsNullOrWhiteSpace(QuietCommand));
    public bool QuietOnly => IsDesktop && ProductCode == Guid.Empty && Command.Length == 0 && SupportsQuiet;
    public bool SupportsQuiet => IsDesktop && (ProductCode != Guid.Empty || !string.IsNullOrWhiteSpace(QuietCommand));
    public bool CanReview => IsDesktop && !IsComponent && ProductCode == Guid.Empty && Kind != "Windows Installer (MSI)";
    public string Method => IsSteam ? "Steam 客户端" : IsPackaged ? "Windows 应用包" :
        ProductCode != Guid.Empty ? "Windows Installer" : QuietOnly ? "仅支持静默卸载" : "软件自带的卸载程序";
    public bool Selected { get; set; }

    public static string FormatSize(long kb) => kb switch
    {
        <= 0 => "—",
        >= 1024L * 1024 * 1024 => $"{kb / 1073741824d:0.##} TB",
        >= 1024 * 1024 => $"{kb / 1048576d:0.##} GB",
        >= 1024 => $"{kb / 1024d:0.#} MB",
        _ => $"{kb} KB"
    };

    public bool In(Section section) => section switch
    {
        Section.System => IsComponent,
        _ when IsComponent => false,
        Section.Steam => IsSteam && !SteamTool,
        Section.Desktop => IsDesktop || SteamTool,
        Section.Packaged => IsPackaged,
        _ => true
    };

    public bool Matches(string query) =>
        Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        Publisher.Contains(query, StringComparison.OrdinalIgnoreCase);
}

internal static class Inventory
{
    // Use BCU's fast registry factory directly. The full factory also scans disks,
    // indexes MSI components and inspects startup tasks, none needed for this view.
    public static List<InstalledApp> Desktop() => ReadDesktop(false);
    public static List<InstalledApp> DesktopForDisplay() => ReadDesktop(true);

    private static List<InstalledApp> ReadDesktop(bool display)
    {
        var products = MsiTools.MsiEnumProducts().ToHashSet();
        var factory = new RegistryFactory(products);
        var result = new List<InstalledApp>();
        foreach (var entry in factory.GetUninstallerEntries(_ => { }))
        {
            var name = entry.DisplayName.Trim();
            if (name.Length == 0) continue;
            bool hidden = entry.SystemComponent || entry.IsUpdate || entry.IsProtected ||
                (!entry.UninstallPossible && !entry.QuietUninstallPossible && entry.UninstallerKind != UninstallerType.Msiexec)
                || (name == entry.RegistryKeyName && Guid.TryParse(name, out _));
            var product = Guid.Empty;
            if (entry.UninstallerKind == UninstallerType.Msiexec &&
                Guid.TryParse(entry.RegistryKeyName, out var keyCode) && keyCode == entry.BundleProviderKey && products.Contains(keyCode))
                product = keyCode;
            // BCU falls back to QuietUninstallString if the interactive command is absent.
            // Keep that case explicit so a normal uninstall never silently opts in.
            string command = entry.UninstallString ?? "";
            if (command.Length > 0 && command == entry.QuietUninstallString)
            {
                using var key = entry.OpenRegKey(false);
                if (string.IsNullOrWhiteSpace(key?.GetValue("UninstallString") as string)) command = "";
            }
            var steamId = SteamCatalog.ReadId(entry.RegistryKeyName, entry.UninstallString);
            if (steamId == SteamCatalog.Redistributables) continue;
            string kind = entry.UninstallerKind switch
            {
                UninstallerType.Msiexec => "Windows Installer (MSI)",
                UninstallerType.InnoSetup => "Inno Setup",
                UninstallerType.Nsis => "NSIS",
                UninstallerType.Unknown => "桌面应用",
                _ => entry.UninstallerKind.ToString()
            };
            string modify = "";
            if (!hidden && steamId == 0 && !string.IsNullOrWhiteSpace(entry.ModifyPath))
            {
                using var registration = entry.OpenRegKey(false);
                if (registration?.GetValue("NoModify")?.ToString() != "1")
                    modify = (registration?.GetValue("ModifyPath") as string)?.Trim() ?? "";
            }
            result.Add(InstallDates.Resolve(new(name, Text(entry.Publisher), Text(entry.DisplayVersion),
                Math.Max(0, entry.EstimatedSize.GetKbSize()), entry.InstallDate,
                Text(entry.InstallLocation), entry.RegistryPath, kind,
                entry.RegistryPath.StartsWith("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase)
                    ? "当前用户" : "所有用户",
                entry.DisplayIcon ?? "", IsComponent: hidden, SteamId: steamId, Command: command,
                QuietCommand: entry.QuietUninstallString ?? "", ProductCode: product) { ModifyCommand = modify }, () => entry.OpenRegKey(false)));
        }
        if (display) WindowsPrograms.FillDates(result);
        return SteamCatalog.Merge(result, SteamCatalog.Read());
    }

    public static List<InstalledApp> Packaged()
    {
        var result = new List<InstalledApp>();
        var packages = new PackageManager().FindPackagesForUser(string.Empty);
        var systemApps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SystemApps") + "\\";
        foreach (var package in packages)
        {
            // Package data can disappear while another process is updating it.
            try
            {
                // IsStub incurs a deployment query per package. List all user registrations.
                if (package.IsFramework || package.IsResourcePackage || package.IsBundle || package.IsOptional) continue;
                var location = package.InstalledPath;
                if (location.StartsWith(systemApps, StringComparison.OrdinalIgnoreCase)) continue;
                string name = package.DisplayName;
                if (string.IsNullOrWhiteSpace(name) || name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
                    continue;
                var id = package.Id;
                var v = id.Version;
                string logo = "";
                try { if (package.Logo is { IsFile: true } uri) logo = uri.LocalPath; }
                catch (Exception ex) when (ex is not OutOfMemoryException) { /* Optional metadata. */ }
                result.Add(new(name, Text(package.PublisherDisplayName),
                    $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}", 0, package.InstalledDate.LocalDateTime.Date,
                    Text(location), id.FullName, "MSIX / AppX", "当前用户", logo, IsPackaged: true));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                System.Diagnostics.Trace.WriteLine($"Skipped unavailable package: {ex.Message}");
            }
        }
        return result;
    }

    private static string Text(string? value) => string.IsNullOrWhiteSpace(value) ? "—" : value!.Trim();
}
