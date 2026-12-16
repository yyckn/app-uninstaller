using System.IO;
using Microsoft.Win32;
using UninstallTools;
using UninstallTools.Junk;
using UninstallTools.Junk.Confidence;
using UninstallTools.Junk.Containers;
using UninstallTools.Junk.Finders.Drive;
using UninstallTools.Junk.Finders.Registry;
using Microsoft.Win32.TaskScheduler;

namespace LightUninstall;

internal sealed partial class ScanProfile
{
    internal void Deep()
    {
        Stage("正在扫描临时目录和扩展位置…");
        foreach (var root in Recovery.Roots().Append(Path.GetTempPath()).Where(SteamCatalog.Local))
            Try(() => Directories(root, true));
        foreach (var disk in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
        {
            token.ThrowIfCancellationRequested();
            foreach (var area in new[] { "", "Programs", "Program Files", "Program Files (x86)", "Apps", "Software" })
                Try(() => Directories(Path.Combine(disk.RootDirectory.FullName, area), true));
        }
        Stage("正在检查右键菜单和应用协议…");
        Try(DeepRegistry);
        Stage("正在检查系统服务和驱动…");
        Try(Services);
        Stage("正在检查计划任务…");
        Try(Tasks);
        Stage("正在使用 BCU 检查关联组件…");
        Try(Bcu);
    }

    private void DeepRegistry()
    {
        SoftwareViews((software, _) =>
        {
            foreach (var name in software.GetSubKeyNames())
            {
                token.ThrowIfCancellationRequested();
                if (Usable(name) && Related(name)) Note(software.Name + "\\" + name, "仅名称相近，无法确认配置归属");
            }
            using var classes = software.OpenSubKey("Classes");
            if (classes == null) return;
            foreach (string kind in new[] { "*", "Directory", @"Directory\Background", "Folder", "Drive", "AllFilesystemObjects" })
            foreach (string suffix in new[] { @"\shell", @"\shellex\ContextMenuHandlers" })
            {
                using var shell = classes.OpenSubKey(kind + suffix);
                if (shell == null) continue;
                foreach (var name in shell.GetSubKeyNames())
                {
                    token.ThrowIfCancellationRequested();
                    using var command = shell.OpenSubKey(name + @"\command");
                    if (Related(name) || PointsToApp(command?.GetValue("") as string)) Note(shell.Name + "\\" + name, "右键菜单可能包含其他应用的操作");
                }
            }
            foreach (var name in classes.GetSubKeyNames())
            {
                token.ThrowIfCancellationRequested();
                if (name.StartsWith('.') || name.Contains('.')) continue;
                using var protocol = classes.OpenSubKey(name);
                if (protocol?.GetValue("URL Protocol") == null) continue;
                using var command = protocol.OpenSubKey(@"shell\open\command");
                if (PointsToApp(command?.GetValue("") as string)) Note(protocol.Name, "协议可能由其他应用调用");
            }
        });
        foreach (var (hive, key) in new[] { (Registry.CurrentUser, "Environment"),
            (Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment") })
            Try(() =>
            {
                using var env = hive.OpenSubKey(key);
                if (env != null)
                    foreach (var name in env.GetValueNames())
                    {
                        token.ThrowIfCancellationRequested();
                        if (PointsToApp(env.GetValue(name) as string)) Note(env.Name + "  →  " + name, "环境变量可能还包含其他程序的路径");
                    }
            });
        using var usage = Registry.CurrentUser.OpenSubKey(@"Software\" + RegistryResidue.Current + @"Explorer\FeatureUsage");
        if (usage == null) return;
        foreach (var kind in usage.GetSubKeyNames())
        {
            token.ThrowIfCancellationRequested();
            using var key = usage.OpenSubKey(kind);
            if (key == null) continue;
            foreach (var value in key.GetValueNames())
            {
                token.ThrowIfCancellationRequested();
                if (Related(value) || PointsToApp(value)) Note(key.Name + "  →  " + value, "Windows 使用记录，不能据此判断程序仍有残留");
            }
        }
    }

    private void Services()
    {
        using var services = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
        if (services == null) return;
        foreach (var name in services.GetSubKeyNames())
        {
            token.ThrowIfCancellationRequested();
            Try(() =>
            {
                using var service = services.OpenSubKey(name);
                if (PointsToApp(service?.GetValue("ImagePath") as string) || Related(name))
                    Note(services.Name + "\\" + name, "服务或驱动可能仍被系统使用");
            });
        }
    }

    private void Tasks()
    {
        using var tasks = new TaskService();
        void Visit(TaskFolder folder)
        {
            token.ThrowIfCancellationRequested();
            foreach (var task in folder.Tasks)
            {
                token.ThrowIfCancellationRequested();
                Try(() =>
                {
                    if (Related(task.Name) || task.Definition.Actions.OfType<ExecAction>().Any(a => PointsToApp(a.Path)))
                        Note(task.Path, "计划任务可能包含其他操作，无法确认独占归属");
                });
            }
            foreach (TaskFolder sub in folder.SubFolders)
                Try(() => Visit(sub));
        }
        Visit(tasks.RootFolder);
    }

    private void Bcu()
    {
        static ApplicationUninstallerEntry Entry(InstalledApp a) => new()
        {
            DisplayName = a.Name, Publisher = a.Publisher == "—" ? "" : a.Publisher,
            InstallLocation = SteamCatalog.Local(a.Location) ? a.Location : null,
            RegistryPath = a.Identity, RegistryKeyName = Path.GetFileName(a.Identity),
            UninstallString = a.Command
        };
        var target = Entry(app);
        var context = others.Select(Entry).Append(target).ToArray();
        IJunkCreator[] detectors = [new InstallLocationScanner(), new CommonDriveJunkScanner(), new SoftwareRegKeyScanner(),
            new ComScanner(), new FirewallRuleScanner(), new UserAssistScanner(), new AppCompatFlagScanner()];
        foreach (var detector in detectors)
        {
            token.ThrowIfCancellationRequested();
            Try(() =>
            {
                detector.Setup(context);
                token.ThrowIfCancellationRequested();
                foreach (var hit in detector.FindJunk(target))
                {
                    token.ThrowIfCancellationRequested();
                    if (hit.Confidence.GetConfidence() < ConfidenceLevel.Good) continue;
                    if (hit is FileSystemJunk { Path: DirectoryInfo dir } && Recovery.SafeDirectory(dir.FullName, others))
                        Add(new(app.Name, dir.FullName, "BCU 目录匹配，需核实归属"));
                    if (hit is not RegistryKeyJunk key) continue;
                    if (key is not RegistryValueJunk && Recovery.IsSpecific(key.RegKeyName) &&
                        string.Equals(key.RegKeyParentPath, @"HKEY_CURRENT_USER\Software", StringComparison.OrdinalIgnoreCase))
                        Add(new(app.Name, key.RegKeyName, "BCU 配置项匹配，需核实归属", true));
                    else Note(key is RegistryValueJunk value ? value.FullRegKeyPath + "  →  " + value.ValueName : key.GetDisplayName(), detector switch
                    {
                        ComScanner => "COM 组件可能被其他应用调用", FirewallRuleScanner => "防火墙规则可能影响其他程序联网",
                        UserAssistScanner => "Windows 使用历史，无法确认应用归属",
                        AppCompatFlagScanner => "兼容性记录未核实到原程序路径", _ => "关联配置缺少独占归属证据"
                    });
                }
            });
        }
    }
}
