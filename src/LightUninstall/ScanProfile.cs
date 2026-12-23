using System.IO;
using System.Text.RegularExpressions;
using Klocman.Tools;

namespace LightUninstall;

// One profile per scan. Only executable basenames survive in history, never command lines.
internal sealed partial class ScanProfile
{
    private readonly InstalledApp app;
    private readonly InstalledApp[] others;
    private readonly CancellationToken token;
    private readonly IProgress<string>? progress;
    private readonly HashSet<string> installedNames;
    private readonly HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Candidate> hits = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string[] Components = ["Updater", "Update", "Mini", "Launcher", "Helper", "CrashReporter"];
    internal List<Candidate> Results => hits.Values.ToList();

    internal static InstalledApp Capture(InstalledApp app)
    {
        var executables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Try(() =>
        {
            var icon = Environment.ExpandEnvironmentVariables(Regex.Replace(app.IconPath, @",\s*-?\d+$", "").Trim('"', ' '));
            if (SteamCatalog.Local(icon) && icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(icon))
                executables.Add(Path.GetFileName(icon));
        });
        Try(() =>
        {
            if (!SteamCatalog.Local(app.Location) || !Recovery.IsSpecific(Path.GetFileName(LocalFiles.TrimDirectory(app.Location))) ||
                !NoLinks(app.Location)) return;
            foreach (var exe in LocalFiles.Files(app.Location, "*.exe").Take(128))
            {
                var stem = Path.GetFileNameWithoutExtension(exe);
                if (Usable(stem) && !stem.StartsWith("unins", StringComparison.OrdinalIgnoreCase) &&
                    (Normalize(stem) == Normalize(Path.GetFileName(LocalFiles.TrimDirectory(app.Location))) ||
                     Normalize(stem) == Normalize(app.Name) || SameProduct(exe, app)))
                    executables.Add(Path.GetFileName(exe));
            }
        });
        return app with { ExecutableNames = executables.Take(12).ToArray() };
    }

    private static bool SameProduct(string exe, InstalledApp app)
    {
        var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe);
        return !string.IsNullOrEmpty(info.ProductName) && Normalize(info.ProductName) == Normalize(app.Name);
    }

    private static bool NoLinks(string path)
    {
        for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
            if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0) return false;
        return true;
    }

    private static void Try(Action read)
    {
        try { read(); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
    }

    private static string Normalize(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToUpperInvariant();
    private static bool Usable(string name) => Recovery.IsSpecific(name) && Recovery.IsSpecific(Normalize(name)) &&
        !Version.TryParse(name.TrimStart('v', 'V'), out _) && name.Any(char.IsLetter);

    internal ScanProfile(InstalledApp target, InstalledApp[] installed, CancellationToken cancellation,
        IProgress<string>? progress = null)
    {
        app = target;
        others = installed;
        installedNames = new HashSet<string>(installed.Select(a => Normalize(a.Name)), StringComparer.OrdinalIgnoreCase);
        token = cancellation;
        this.progress = progress;
        AddName(app.Name);
        AddName(Regex.Replace(app.Name, @"(?i)\s+(?:版本\s*|v)?\d+(?:\.\d+)+(?:\s+\(x(?:64|86)\))?$", ""));
        if (SteamCatalog.Local(app.Location))
        {
            string location = LocalFiles.TrimDirectory(app.Location);
            var leaf = Path.GetFileName(location);
            if (Usable(leaf) && !Shared(location))
            {
                paths.Add(location);
                AddName(leaf);
            }
        }
        foreach (var exe in app.ExecutableNames)
            if (!string.IsNullOrEmpty(exe) && exe == Path.GetFileName(exe) && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                AddName(Path.GetFileNameWithoutExtension(exe));
    }

    private void AddName(string name)
    {
        if (!Usable(name)) return;
        var id = Normalize(name);
        if (others.Any(a => Normalize(a.Name).Contains(id, StringComparison.Ordinal) ||
            (SteamCatalog.Local(a.Location) && Normalize(Path.GetFileName(LocalFiles.TrimDirectory(a.Location))) == id))) return;
        if (id == Normalize(app.Publisher) && id != Normalize(app.Name)) return;
        ids.Add(id);
    }

    private bool Shared(string path) => others.Any(a => SteamCatalog.Local(a.Location) && Recovery.Overlap(a.Location, path));
    private bool Exact(string name) => ids.Contains(Normalize(name));
    private bool Component(string name)
    {
        var id = Normalize(name);
        return !installedNames.Contains(id) && ids.Any(alias => alias.Length >= 6 && (Components.Any(s => id.Equals(alias + s, StringComparison.OrdinalIgnoreCase))
            || id == "THE" + alias + "AUTHORS"));
    }
    private bool Related(string name)
    {
        var candidate = Normalize(name);
        return ids.Any(id => id.Length >= 6 && candidate.Contains(id, StringComparison.Ordinal));
    }
    private bool OwnedExecutable(string? command)
    {
        if (string.IsNullOrWhiteSpace(command) || !PointsToApp(command)) return false;
        if (!ProcessStartCommand.TryParse(Environment.ExpandEnvironmentVariables(command), out var parsed) ||
            !SteamCatalog.Local(parsed.FileName) || !parsed.FileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
        var file = Path.GetFullPath(parsed.FileName);
        return paths.Any(root => file.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) && !Shared(file);
    }
    private bool PointsToApp(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        string expanded = Environment.ExpandEnvironmentVariables(text).Replace('/', '\\');
        return paths.Any(root => expanded.Contains(root + "\\", StringComparison.OrdinalIgnoreCase) ||
            expanded.Trim('"', ' ', '\\').Equals(root, StringComparison.OrdinalIgnoreCase));
    }

    private void Add(Candidate hit) => hits.TryAdd(hit.Display, hit);

    private bool OriginalMissingProgram(string target)
    {
        if (!SteamCatalog.Local(app.Location) || !SteamCatalog.Local(target)) return false;
        var root = LocalFiles.TrimDirectory(Path.GetFullPath(app.Location));
        if (!paths.Contains(root) || !Path.GetFullPath(target).StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) ||
            !app.ExecutableNames.Contains(Path.GetFileName(target), StringComparer.OrdinalIgnoreCase)) return false;
        try { _ = File.GetAttributes(target); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return true; }
        return false;
    }
    private void Note(string path, string reason) => Add(new(app.Name, path, reason, ReadOnly: true));

    private void Stage(string message)
    {
        token.ThrowIfCancellationRequested();
        progress?.Report(message);
        token.ThrowIfCancellationRequested();
    }

    internal void Standard()
    {
        Stage("正在扫描应用文件和文件夹…");
        foreach (var root in Recovery.Roots().Where(SteamCatalog.Local).Distinct(StringComparer.OrdinalIgnoreCase))
            Try(() => Directories(root, false));
        var original = LocalFiles.TrimDirectory(app.Location);
        if (paths.Contains(original) && Directory.Exists(original) && !hits.ContainsKey(original))
        {
            if (Recovery.SafeDirectory(original, others, installed: true))
                Try(() => Installation(original));
            else Note(original, "登记的安装位置不在常用软件目录内或受保护");
        }
        Stage("正在扫描注册表和自启动项…");
        StandardRegistry();
        Stage("正在检查桌面和开始菜单快捷方式…");
        Shortcuts();
    }

    private void Installation(string path)
    {
        bool empty = !Directory.EnumerateFileSystemEntries(path).Any();
        Add(new(app.Name, path, empty ? "原安装目录已空" : "原安装目录，可能包含存档和个人文件", Recommended: empty));
    }

    private void Directories(string root, bool extended)
    {
        token.ThrowIfCancellationRequested();
        if (!NoLinks(root)) return;
        foreach (string path in LocalFiles.Folders(root))
        {
            token.ThrowIfCancellationRequested();
            string leaf = Path.GetFileName(path);
            if (!Usable(leaf)) continue;
            bool exact = Exact(leaf), component = Component(leaf);
            if (!exact && !component && !(extended && Related(leaf))) continue;
            if (Shared(path) || Recovery.Overlap(path, AppContext.BaseDirectory)) continue;
            if (extended)
            {
                if (Recovery.SafeDirectory(path, others))
                {
                    Add(new(app.Name, path, "仅名称相似，可能属于其他软件，请逐项确认"));
                    continue;
                }
                Note(path, "扩展位置或名称相近，需核实归属");
                continue;
            }
            if (!Recovery.SafeDirectory(path, others)) continue;
            if (paths.Contains(path)) { Installation(path); continue; }
            paths.Add(path);
            Add(new(app.Name, path, component ? "匹配关联组件，请确认未与其他应用共用" :
                "匹配应用名称或安装目录名，可能包含个人设置和存档"));
        }
    }

    private void Shortcuts()
    {
        foreach (var folder in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory,
            Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
        {
            Try(() =>
            {
                string root = Environment.GetFolderPath(folder);
                if (!SteamCatalog.Local(root) || !NoLinks(root)) return;
                bool nested = folder is Environment.SpecialFolder.Programs or Environment.SpecialFolder.CommonPrograms;
                foreach (var link in LocalFiles.Files(root, "*.lnk", nested ? 4 : 0))
                {
                    token.ThrowIfCancellationRequested();
                    Try(() =>
                    {
                        var target = WindowsTools.ResolveShortcut(link);
                        if (SteamCatalog.Local(target) && OwnedExecutable('"' + target + '"'))
                            Add(new(app.Name, link, "快捷方式指向 " + target, SingleFile: true,
                                Recommended: OriginalMissingProgram(target)));
                        else if (Exact(Path.GetFileNameWithoutExtension(link))) Note(link, "同名快捷方式，无法验证目标");
                    });
                }
            });
        }
    }
}
