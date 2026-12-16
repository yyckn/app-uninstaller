using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace LightUninstall;

// Only individual HKCU values in these shared keys may be moved. Their parent is never renamed.
internal static class RegistryResidue
{
    internal const string Current = @"Microsoft\Windows\CurrentVersion\";
    internal const string AppPaths = Current + @"App Paths\";
    internal const string Association = Current + "ApplicationAssociationToasts";
    internal const string Run = Current + "Run";
    internal const string RunOnce = Current + "RunOnce";
    internal const string User32 = @"WOW6432Node\";
    internal const string Layers = @"Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
    private const string Software = @"Software\";
    private static bool ValueAllowed(Candidate c) => c.ValueName is { Length: > 0 } && c.Fingerprint != null &&
        (c.Path is Run or RunOnce or Association ||
         c.Path == Layers && SteamCatalog.Local(c.ValueName) && c.ValueName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));

    internal static string? Stamp(RegistryKey key, string name)
    {
        var data = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (data is not (string or int)) return null;
        var bytes = Encoding.UTF8.GetBytes($"{key.GetValueKind(name)}\0{data}");
#if NETFRAMEWORK
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
#else
        return Convert.ToHexString(SHA256.HashData(bytes));
#endif
    }

    private static (string Parent, string Leaf) Address(Candidate item)
    {
        if (Recovery.IsSpecific(item.Path)) return ("Software", item.Path);
        if (item.Path.StartsWith(User32, StringComparison.Ordinal) && Recovery.IsSpecific(item.Path[User32.Length..]))
            return (Software + User32.TrimEnd('\\'), item.Path[User32.Length..]);
        if (item.Path.StartsWith(AppPaths, StringComparison.Ordinal) && item.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && Recovery.IsSpecific(item.Path[AppPaths.Length..]) && item.Fingerprint != null)
            return (Software + AppPaths.TrimEnd('\\'), item.Path[AppPaths.Length..]);
        throw new InvalidOperationException("受保护的注册表项。");
    }

    internal static bool Exists(Candidate item, string backup)
    {
        try
        {
            if (item.ValueName != null)
            {
                using var data = Registry.CurrentUser.OpenSubKey(Software + backup);
                return ValueAllowed(item) && data != null && data.GetValue("Source") as string == item.Display &&
                    Stamp(data, "Data") == item.Fingerprint;
            }
            using var key = Registry.CurrentUser.OpenSubKey(Address(item).Parent + "\\" + backup);
            return key != null;
        }
        catch (Exception) { return false; }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegRenameKey(Microsoft.Win32.SafeHandles.SafeRegistryHandle key, string from, string to);

    internal static void Move(Candidate item, string backup, bool restore)
    {
        if (item.ValueName != null)
        {
            MoveValue(item, backup, restore);
            return;
        }
        var (parentPath, leaf) = Address(item);
        using var parent = Registry.CurrentUser.OpenSubKey(parentPath, true) ?? throw new InvalidOperationException("原注册表位置不存在。");
        if (item.Fingerprint != null)
        {
            using var original = parent.OpenSubKey(restore ? backup : leaf);
            if (original == null || Stamp(original, "") != item.Fingerprint) throw new InvalidOperationException("应用路径已变化。");
        }
        int error = RegRenameKey(parent.Handle, restore ? backup : leaf, restore ? leaf : backup);
        if (error != 0) throw new Win32Exception(error);
    }

    private static void MoveValue(Candidate item, string backup, bool restore)
    {
        if (!ValueAllowed(item)) throw new InvalidOperationException("不允许修改该注册表值。");
        string name = item.ValueName!;
        using var parent = Registry.CurrentUser.OpenSubKey(Software + item.Path, true) ??
            throw new InvalidOperationException("原注册表位置不存在。");
        string path = Software + backup;
        if (restore)
        {
            using (var saved = Registry.CurrentUser.OpenSubKey(path))
            {
                if (saved == null || saved.GetValue("Source") as string != item.Display || Stamp(saved, "Data") != item.Fingerprint ||
                    parent.GetValue(name) != null) throw new InvalidOperationException("备份已变化或原位置已被占用。");
                parent.SetValue(name, saved.GetValue("Data", null, RegistryValueOptions.DoNotExpandEnvironmentNames)!, saved.GetValueKind("Data"));
                if (Stamp(parent, name) != item.Fingerprint) throw new InvalidOperationException("恢复校验失败，已保留备份。");
            }
            Registry.CurrentUser.DeleteSubKey(path);
            return;
        }

        if (Stamp(parent, name) != item.Fingerprint) throw new InvalidOperationException("注册表值已变化，请重新扫描。");
        using var copy = Registry.CurrentUser.CreateSubKey(path);
        copy.SetValue("Source", item.Display, RegistryValueKind.String);
        copy.SetValue("Data", parent.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)!, parent.GetValueKind(name));
        copy.Flush();
        if (Stamp(copy, "Data") != item.Fingerprint || Stamp(parent, name) != item.Fingerprint)
            throw new InvalidOperationException("备份校验失败，已保留原值。");
        parent.DeleteValue(name);
    }
}
