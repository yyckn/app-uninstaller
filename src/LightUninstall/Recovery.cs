using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace LightUninstall;

internal sealed record Candidate(string App, string Path, string Reason, bool Registry = false,
    string? ValueName = null, string? Fingerprint = null, bool ReadOnly = false, bool SingleFile = false,
    string? Category = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Selected { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string Display => Registry ? @"HKEY_CURRENT_USER\Software\" + Path +
        (ValueName == null ? "" : "  →  " + ValueName) : Path;
    [System.Text.Json.Serialization.JsonIgnore]
    public string Group => ReadOnly ? "仅供查看" : Category ?? (Registry ? "注册表" : SingleFile ? "快捷方式" : "文件和文件夹");
}

// Persist only the fields needed for a later scan. Never replay a historical command.
internal sealed record ScanSource(string Identity, string Publisher, string Location, string[]? ExecutableNames = null)
{
    internal InstalledApp ForReview(string name) =>
        new(name, Publisher, "", 0, default, Location, Identity, "桌面应用", "", "") { ExecutableNames = ExecutableNames ?? [] };
}

internal sealed record LogItem(DateTime Time, string App, string Result, Candidate? Item = null, string? Backup = null,
    ScanSource? Source = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool CanRescan => Item == null && (Source != null || Result == "仍有登记，可能已取消或尚未完成");
    [System.Text.Json.Serialization.JsonIgnore]
    public string Date => Time.ToString("yyyy/MM/dd HH:mm");
    [System.Text.Json.Serialization.JsonIgnore]
    public string Label => Item == null ? Result : (Restorable ? "已隔离  " : "隔离副本不可用  ") + Item.Display;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Recyclable => Restorable && !Item!.Registry;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Restorable => Item != null && Backup != null && Recovery.Exists(Item, Backup);
}

internal static class Recovery
{
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "LightUninstall");
    private static readonly string Journal = Path.Combine(Folder, "history.jsonl");
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows","Microsoft","Microsoft.NET","WindowsApps","Common Files","Classes","Clients","Policies",
        "Google","Mozilla","Valve","Steam","Programs","Temp","Packages","Package Cache","LightUninstall",
        "Application Data","Local","Roaming","Users","Documents","Downloads","Desktop","Public","AppData",
        "ProgramData","Software","WOW6432Node","Start Menu","Startup","RegisteredApplications","NVIDIA Corporation",
        "Program Files","Program Files (x86)","System32","System","Common","Shared","Data","Games","Tools","Apps",
        "Application","Applications","Update","Updater","Installer","Uninstall","Setup","Cache","Logs","User Data",
        "Libraries","Windows NT","Default","Config","Drivers","SystemApps","Windows Kits","Internet Explorer",
        "Launcher","Helper","Client","Service","Server","Main","CrashReporter","Engine","Runtime","Microsoft Shared",
        "Browser","Resources","Plugins","Storage","System Volume Information","Recovery"
    };

    internal static bool IsSpecific(string? name) => name is { Length: >= 4 and < 128 } &&
        !name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) && !Reserved.Contains(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
        !name.StartsWith('.') && !name.EndsWith('.') && name == name.Trim();

    internal static string[] Roots()
    {
        static string Get(Environment.SpecialFolder id) => Environment.GetFolderPath(id);
        var local = Get(Environment.SpecialFolder.LocalApplicationData);
        return [local, Get(Environment.SpecialFolder.ApplicationData), Get(Environment.SpecialFolder.CommonApplicationData),
            Path.Combine(local, "Programs"), Get(Environment.SpecialFolder.ProgramFiles), Get(Environment.SpecialFolder.ProgramFilesX86)];
    }

    internal static bool Overlap(string a, string b)
    {
        a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)) + "\\";
        b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)) + "\\";
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool SafeDirectory(string path, IEnumerable<InstalledApp> others, bool backup = false, bool installed = false)
    {
        var parentPath = Path.GetDirectoryName(path);
        var roots = Roots().Where(SteamCatalog.Local).ToArray();
        bool vendorChild = installed && !backup && parentPath != null && IsSpecific(Path.GetFileName(parentPath)) &&
            roots.Contains(Path.GetDirectoryName(parentPath), StringComparer.OrdinalIgnoreCase);
        if (!SteamCatalog.Local(path) || !(backup ? IsBackup(Path.GetFileName(path)) : IsSpecific(Path.GetFileName(path))) ||
            !(vendorChild || roots.Contains(parentPath, StringComparer.OrdinalIgnoreCase)) ||
            !path.Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase) ||
            Overlap(path, AppContext.BaseDirectory) || Overlap(path, Folder)) return false;
        for (var parent = new DirectoryInfo(path); parent != null; parent = parent.Parent)
            if ((parent.Attributes & FileAttributes.ReparsePoint) != 0) return false;
        return others.All(other => !SteamCatalog.Local(other.Location) || !Overlap(other.Location, path));
    }

    // v0.4 only recorded a display name, so matches must remain informational.
    internal static List<string> LegacyMatches(string name)
    {
        if (!IsSpecific(name)) return [];
        var inventory = Inventory.Desktop();
        if (inventory.Any(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("仍有同名应用登记，暂不扫描。");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name };
        int suffix = name.LastIndexOf(' ');
        if (suffix > 0 && Version.TryParse(name[(suffix + 1)..], out _) && IsSpecific(name[..suffix]))
            names.Add(name[..suffix]);
        var matches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var software = Registry.CurrentUser.OpenSubKey("Software");
        foreach (var label in names)
        {
            using var key = software?.OpenSubKey(label);
            if (key != null) matches.Add(@"HKEY_CURRENT_USER\Software\" + label);
            foreach (var root in Roots().Where(SteamCatalog.Local))
            {
                var path = Path.Combine(root, label);
                if (Directory.Exists(path)) matches.Add(path);
            }
        }
        // Also check one vendor level, without walking through junctions or user files.
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var root in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            var path = Environment.GetFolderPath(root);
            if (!SteamCatalog.Local(path) || !Directory.Exists(path)) continue;
            foreach (var vendor in Directory.EnumerateDirectories(path, "*", options))
            {
                foreach (var label in names)
                {
                    var child = Path.Combine(vendor, label);
                    if (Directory.Exists(child)) matches.Add(child);
                }
            }
        }
        return matches.ToList();
    }

    internal static List<Candidate> Scan(InstalledApp app, bool force, bool deep = false, bool preview = false,
        CancellationToken token = default)
    {
        if (!app.IsDesktop || app.IsComponent || (force && !app.CanReview)) return [];
        var all = Inventory.Desktop();
        var current = all.FirstOrDefault(x => x.Identity == app.Identity);
        if (force && (current == null || !current.CanReview || current.Name != app.Name ||
            current.Location != app.Location || current.Command != app.Command)) return [];
        if (!force && !preview && (current != null || Removal.StillRegistered(app.Identity))) return [];
        if (preview && current != null && (current.Name != app.Name || current.Location != app.Location ||
            current.IsComponent || current.Publisher != app.Publisher)) return [];
        var others = all.Where(x => x.Identity != app.Identity).ToArray();
        if (others.Any(x => x.Name.Equals(app.Name, StringComparison.OrdinalIgnoreCase))) return [];
        var profile = new ScanProfile(app, others, token);
        profile.Standard();
        if (deep) profile.Deep();
        return profile.Results;
    }

    internal static void Record(LogItem entry)
    {
        Directory.CreateDirectory(Folder);
        File.AppendAllText(Journal, JsonSerializer.Serialize(entry) + Environment.NewLine);
    }

    internal static IEnumerable<LogItem> Read()
    {
        if (!File.Exists(Journal)) yield break;
        foreach (var line in File.ReadLines(Journal).Reverse())
        {
            LogItem? record;
            try { record = JsonSerializer.Deserialize<LogItem>(line); }
            catch (JsonException) { continue; }
            if (record != null) yield return record;
        }
    }

    private const string Prefix = "LightUninstall-Backup-";
    private static string Sibling(Candidate item, string backup) =>
        Path.Combine(Path.GetDirectoryName(item.Path)!, backup);

    private static bool IsBackup(string name) => name.StartsWith(Prefix, StringComparison.Ordinal) &&
        Guid.TryParseExact(name[Prefix.Length..], "N", out _);

    internal static bool Exists(Candidate item, string backup)
    {
        if (!IsBackup(backup) || string.IsNullOrWhiteSpace(item.Path) || item.ReadOnly) return false;
        if (!item.Registry) return SteamCatalog.Local(item.Path) && Directory.Exists(Sibling(item, backup));
        return RegistryResidue.Exists(item, backup);
    }

    internal static void Rename(Candidate item, string backup, bool restore)
    {
        if (!IsBackup(backup) || item.ReadOnly) throw new InvalidOperationException("隔离名称无效");
        if (item.Registry)
        {
            RegistryResidue.Move(item, backup, restore);
        }
        else
        {
            var path = Sibling(item, backup);
            if (!SafeDirectory(restore ? path : item.Path, [], restore) || !IsSpecific(Path.GetFileName(item.Path)))
                throw new InvalidOperationException("路径发生变化或受保护");
            Directory.Move(restore ? path : item.Path, restore ? item.Path : path);
        }
    }

    internal static void Quarantine(InstalledApp app, Candidate item)
    {
        // The caller revalidated all selected roots against a fresh scan. Move checks
        // the individual registry snapshot again immediately before changing it.
        if (!item.Registry || item.ReadOnly || item.App != app.Name) throw new InvalidOperationException("无效的隔离目标。");
        var backup = Prefix + Guid.NewGuid().ToString("N");
        // Write the recovery address before the same-parent rename. No recursive delete.
        Record(new(DateTime.Now, app.Name, "隔离记录", item, backup));
        Rename(item, backup, false);
    }

    internal static void Recycle(LogItem entry)
    {
        if (!entry.Recyclable) throw new InvalidOperationException("目录备份不存在。");
        var path = Sibling(entry.Item!, entry.Backup!);
        if (!SafeDirectory(path, Inventory.Desktop(), true)) throw new InvalidOperationException("无法安全移除该备份。");
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path,
            Microsoft.VisualBasic.FileIO.UIOption.AllDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin,
            Microsoft.VisualBasic.FileIO.UICancelOption.ThrowException);
        Record(new(DateTime.Now, entry.App, $"已交由 Windows 清理  {entry.Label}"));
    }

    internal static void Restore(LogItem entry)
    {
        if (!entry.Restorable) throw new InvalidOperationException("备份不存在。");
        Rename(entry.Item!, entry.Backup!, true);
        Record(new(DateTime.Now, entry.App, $"已恢复 {entry.Label}"));
    }
}
