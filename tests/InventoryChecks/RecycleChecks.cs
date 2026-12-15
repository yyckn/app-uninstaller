using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

internal static class RecycleChecks
{
    // Shell may rename the base name on disk. Each fixture gets a unique extension.
    // Ask Shell for the count of just that extension, without reading other items.
    internal static bool ContainsFixture(string path)
    {
        string extension = Path.GetExtension(path);
        if (extension.Length != 33 || !Guid.TryParseExact(extension.Substring(1), "N", out _))
            throw new ArgumentException("Expected a unique fixture extension", nameof(path));

        static object? Call(object target, string name, params object[] args) =>
            target.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, target, args);

        object? shell = null, bin = null, items = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!)!;
            bin = Call(shell, "NameSpace", 10) ?? throw new InvalidOperationException("Recycle Bin is unavailable");
            items = Call(bin, "Items") ?? throw new InvalidOperationException("Recycle Bin query failed");
            const int nonFolders = 0x40;
            Call(items, "Filter", nonFolders, "*" + extension);
            int count = (int)items.GetType().InvokeMember("Count", BindingFlags.GetProperty, null, items, null)!;
            return count > 0;
        }
        finally
        {
            if (items != null) Marshal.ReleaseComObject(items);
            if (bin != null) Marshal.ReleaseComObject(bin);
            if (shell != null) Marshal.ReleaseComObject(shell);
        }
    }
}
