using System.IO;
using Microsoft.Win32;

namespace LightUninstall;

internal sealed partial class ScanProfile
{
    private static void SoftwareViews(Action<RegistryKey, bool> inspect)
    {
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            // HKCU\Software is shared. Its explicit WOW6432Node is inspected separately.
            if (hive == RegistryHive.CurrentUser && view == RegistryView.Registry32) continue;
            Try(() =>
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var software = baseKey.OpenSubKey("Software");
                if (software != null) inspect(software, hive == RegistryHive.CurrentUser);
                if (hive == RegistryHive.CurrentUser)
                {
                    using var wow = software?.OpenSubKey("WOW6432Node");
                    if (wow != null) inspect(wow, false);
                }
            });
        }
    }

    private void StandardRegistry()
    {
        SoftwareViews((software, writable) =>
        {
            string prefix = software.Name;
            if (software.View == RegistryView.Registry32) prefix += @"\WOW6432Node";
            foreach (var name in software.GetSubKeyNames())
            {
                token.ThrowIfCancellationRequested();
                if (!Usable(name) || !(Exact(name) || Component(name))) continue;
                if (writable) Add(new(app.Name, name, "软件专属配置，可能包含用户设置", true));
                else Note(prefix + "\\" + name, "系统或 32 位软件配置");
            }
            Try(() =>
            {
                using var keys = software.OpenSubKey(RegistryResidue.AppPaths.TrimEnd('\\'));
                if (keys == null) return;
                foreach (string exe in keys.GetSubKeyNames())
                {
                    token.ThrowIfCancellationRequested();
                    if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !Recovery.IsSpecific(exe)) continue;
                    Try(() =>
                    {
                        using var key = keys.OpenSubKey(exe);
                        if (key?.GetValue(null) is not string target || !OwnedExecutable(target)) return;
                        var stamp = RegistryResidue.Stamp(key, "");
                        if (writable && stamp != null)
                            Add(new(app.Name, RegistryResidue.AppPaths + exe, "程序路径登记指向原安装位置", true, Fingerprint: stamp));
                        else Note(prefix + "\\" + RegistryResidue.AppPaths + exe, "应用路径登记");
                    });
                }
            });
            foreach (var path in new[] { RegistryResidue.Run, RegistryResidue.RunOnce, RegistryResidue.Association,
                RegistryResidue.Current + @"Explorer\StartupApproved\Run", RegistryResidue.Current + @"Explorer\StartupApproved\Run32" })
            {
                Try(() =>
                {
                    using var key = software.OpenSubKey(path);
                    if (key == null) return;
                    bool startup = path is RegistryResidue.Run or RegistryResidue.RunOnce;
                    bool association = path == RegistryResidue.Association;
                    foreach (var name in key.GetValueNames())
                    {
                        token.ThrowIfCancellationRequested();
                        if (string.IsNullOrEmpty(name)) continue;
                        string address = prefix + "\\" + path + "  →  " + name;
                        if (!startup && !association)
                        {
                            if (Related(name)) Note(address, "启动审批记录，可能控制禁用状态");
                            continue;
                        }
                        bool match = startup ? OwnedExecutable(key.GetValue(name) as string) :
                            ids.Any(id => id.Length >= 6 && Normalize(name).StartsWith(id, StringComparison.Ordinal));
                        if (!match)
                        {
                            if (Related(name)) Note(address, "名称相关，未核实程序路径");
                            continue;
                        }
                        string reason = startup ? "自启动命令引用应用路径" : "文件关联通知记录";
                        var stamp = RegistryResidue.Stamp(key, name);
                        if (writable && stamp != null)
                            Add(new(app.Name, path, reason, true, name, stamp, Category: startup ? "自启动项" : "文件关联"));
                        else Note(address, reason);
                    }
                });
            }
            Try(() =>
            {
                using var classes = software.OpenSubKey("Classes");
                if (classes == null) return;
                foreach (var id in classes.GetSubKeyNames())
                {
                    token.ThrowIfCancellationRequested();
                    if (!Related(id)) continue;
                    Note(prefix + @"\Classes\" + id, "应用文件类型或协议登记");
                }
                using var applications = classes.OpenSubKey("Applications");
                if (applications != null)
                    foreach (var exe in applications.GetSubKeyNames().Where(e => Exact(Path.GetFileNameWithoutExtension(e))))
                        Note(prefix + @"\Classes\Applications\" + exe, "文件打开方式");
            });
        });
        Try(() =>
        {
            using var exts = Registry.CurrentUser.OpenSubKey(@"Software\" + RegistryResidue.Current + @"Explorer\FileExts");
            if (exts == null) return;
            foreach (var ext in exts.GetSubKeyNames())
            {
                token.ThrowIfCancellationRequested();
                using var choices = exts.OpenSubKey(ext + @"\OpenWithProgids");
                if (choices == null) continue;
                foreach (string id in choices.GetValueNames().Where(Related)) Note(choices.Name + "  →  " + id, "文件打开方式");
            }
        });
    }
}
