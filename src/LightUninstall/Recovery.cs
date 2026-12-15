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

internal sealed record ScanResult(List<Candidate> Items, string? BlockedReason = null);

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
            Overlap(path, AppContext.BaseDirectory) || Overlap(path, Folder) ||
            (Environment.ProcessPath is { } executable && Overlap(path, executable))) return false;
        for (var parent = new DirectoryInfo(path); parent != null; parent = parent.Parent)
            if ((parent.Attributes & FileAttributes.ReparsePoint) != 0) return false;
        return others.All(other => !SteamCatalog.Local(other.Location) || !Overlap(other.Location, path));
    }

    // v0.4 only recorded a display name, so matches must remain informational.
    internal static List<string> LegacyMatches(string name, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!IsSpecific(name)) return [];
        var inventory = Inventory.Desktop();
        token.ThrowIfCancellationRequested();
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
            token.ThrowIfCancellationRequested();
            using var key = software?.OpenSubKey(label);
            if (key != null) matches.Add(@"HKEY_CURRENT_USER\Software\" + label);
            foreach (var root in Roots().Where(SteamCatalog.Local))
            {
                token.ThrowIfCancellationRequested();
                var path = Path.Combine(root, label);
                if (Directory.Exists(path)) matches.Add(path);
            }
        }
        // Also check one vendor level, without walking through junctions or user files.
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var root in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            token.ThrowIfCancellationRequested();
            var path = Environment.GetFolderPath(root);
            if (!SteamCatalog.Local(path) || !Directory.Exists(path)) continue;
            foreach (var vendor in Directory.EnumerateDirectories(path, "*", options))
            {
                token.ThrowIfCancellationRequested();
                foreach (var label in names)
                {
                    var child = Path.Combine(vendor, label);
                    if (Directory.Exists(child)) matches.Add(child);
                }
            }
        }
        token.ThrowIfCancellationRequested();
        return matches.ToList();
    }

    internal static ScanResult Scan(InstalledApp app, bool force, bool deep = true, bool preview = false,
        CancellationToken token = default, IProgress<string>? progress = null)
    {
        token.ThrowIfCancellationRequested();
        if (!app.IsDesktop || app.IsComponent || (force && !app.CanReview))
            return new([], "此应用不支持所选扫描方式。");
        progress?.Report("正在核对安装登记…");
        token.ThrowIfCancellationRequested();
        var all = Inventory.Desktop();
        token.ThrowIfCancellationRequested();
        var current = all.FirstOrDefault(x => x.Identity.Equals(app.Identity, StringComparison.OrdinalIgnoreCase));
        if (force && (current == null || !current.CanReview || current.Name != app.Name ||
            current.Location != app.Location || current.Command != app.Command || current.Version != app.Version ||
            current.Publisher != app.Publisher || current.QuietCommand != app.QuietCommand))
            return new([], "应用登记已变化，请刷新列表后重新核对。");
        if (!force && !preview && (current != null || Removal.StillRegistered(app.Identity)))
            return new([], "仍检测到安装登记，请先确认卸载已完成。");
        if (preview && current != null && (current.Name != app.Name || current.Location != app.Location ||
            current.IsComponent || current.Publisher != app.Publisher))
            return new([], "应用登记已变化，无法预览残留。");
        var others = all.Where(x => !x.Identity.Equals(app.Identity, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (others.Any(x => x.Name.Equals(app.Name, StringComparison.OrdinalIgnoreCase)))
            return new([], "仍有同名应用，无法确认残留归属。");
        var profile = new ScanProfile(app, others, token, progress);
        profile.Standard();
        if (deep) profile.Deep();
        token.ThrowIfCancellationRequested();
        return new(profile.Results);
    }

    internal static void Record(LogItem entry)
    {
        Directory.CreateDirectory(Folder);
        Append(Journal, entry);
    }

    internal static void Append(string journal, LogItem entry)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(entry);
        using var stream = new FileStream(journal, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
        // A crash can leave a partial last line. Keep it separate from the next recovery address.
        if (stream.Length > 0)
        {
            stream.Seek(-1, SeekOrigin.End);
            if (stream.ReadByte() != '\n') stream.WriteByte((byte)'\n');
        }
        stream.Write(data);
        stream.Write("\r\n"u8);
        stream.Flush(flushToDisk: true);
    }

    internal static (List<LogItem> Items, int Skipped) ReadHistory(string? journal = null)
    {
        var items = new List<LogItem>();
        int skipped = 0;
        try
        {
            using var stream = File.Open(journal ?? Journal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                LogItem? record;
                try { record = JsonSerializer.Deserialize<LogItem>(line); }
                catch (JsonException) { skipped++; continue; }
                if (record == null || record.Time == default || string.IsNullOrWhiteSpace(record.App) ||
                    string.IsNullOrWhiteSpace(record.Result) ||
                    (record.Item is { } item && (string.IsNullOrWhiteSpace(item.Path) ||
                        record.Backup == null || !IsBackup(record.Backup))) ||
                    (record.Source is { } source && (string.IsNullOrWhiteSpace(source.Identity) ||
                        !source.Identity.Contains('\\') || source.Publisher == null || source.Location == null)))
                {
                    skipped++;
                    continue;
                }
                items.Add(record);
            }
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        items.Reverse();
        return (items, skipped);
    }

    private const string Prefix = "LightUninstall-Backup-";
    private static string Sibling(Candidate item, string backup) =>
        Path.Combine(Path.GetDirectoryName(item.Path)!, backup);

    private static bool IsBackup(string name) => name.StartsWith(Prefix, StringComparison.Ordinal) &&
        Guid.TryParseExact(name[Prefix.Length..], "N", out _);

    internal static bool Exists(Candidate item, string backup)
    {
        if (!IsBackup(backup) || string.IsNullOrWhiteSpace(item.Path) || item.ReadOnly) return false;
        if (!item.Registry) return SteamCatalog.Local(item.Path) && Path.GetDirectoryName(item.Path) != null &&
            Directory.Exists(Sibling(item, backup));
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

    internal static string Recycle(LogItem entry)
    {
        if (!entry.Recyclable) throw new InvalidOperationException("目录备份不存在。");
        var path = Sibling(entry.Item!, entry.Backup!);
        if (!SafeDirectory(path, Inventory.Desktop(), true)) throw new InvalidOperationException("无法安全移除该备份。");
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path,
            Microsoft.VisualBasic.FileIO.UIOption.AllDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin,
            Microsoft.VisualBasic.FileIO.UICancelOption.ThrowException);
        return LogCompletion(entry, "已交由 Windows 清理");
    }

    internal static string Restore(LogItem entry)
    {
        if (!entry.Restorable) throw new InvalidOperationException("备份不存在。");
        Rename(entry.Item!, entry.Backup!, true);
        return LogCompletion(entry, "已恢复");
    }

    private static string LogCompletion(LogItem entry, string action)
    {
        // The backup is gone after success. Its dynamic Label would now say "unavailable".
        var message = $"{action}  {entry.Item!.Display}";
        try { Record(new(DateTime.Now, entry.App, message)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return $"{message}。无法保存历史记录。{ex.Message}";
        }
        return action + "。";
    }
}
