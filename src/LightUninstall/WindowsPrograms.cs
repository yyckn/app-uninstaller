using System.Reflection;
using System.Runtime.InteropServices;

namespace LightUninstall;

// Read the Programs and Features column directly. Never infer a date from files or registry timestamps.
internal static class WindowsPrograms
{
    internal readonly record struct Row(string Name, string Publisher, string Version, DateTime Date);

    internal static void FillDates(List<InstalledApp> apps)
    {
        if (!apps.Any(a => !a.IsComponent && a.Installed == default)) return;
        try { Merge(apps, Read()); }
        catch (Exception ex) when (ex is COMException or TargetInvocationException or MissingMemberException or InvalidCastException)
        {
            System.Diagnostics.Trace.WriteLine($"Windows program dates unavailable: {ex.Message}");
        }
    }

    internal static void Merge(List<InstalledApp> apps, List<Row> rows)
    {
        static string Field(string value) => string.IsNullOrWhiteSpace(value) ? "—" : value.Trim().ToUpperInvariant();
        static (string, string, string) Key(string name, string publisher, string version) =>
            (Field(name), Field(publisher), Field(version));
        var dates = rows.ToLookup(r => Key(r.Name, r.Publisher, r.Version));
        var registrations = apps.ToLookup(a => Key(a.Name, a.Publisher, a.Version));
        for (int i = 0; i < apps.Count; i++)
        {
            var app = apps[i];
            if (app.Installed != default || app.IsComponent) continue;
            var key = Key(app.Name, app.Publisher, app.Version);
            if (registrations[key].Count() != 1 || dates[key].Count() != 1) continue;
            var date = dates[key].Single().Date;
            if (date.Year >= 1990 && date.Date <= DateTime.Today)
                apps[i] = app with { Installed = date.Date, WindowsDate = true };
        }
    }

    private static List<Row> Read()
    {
        static object? Call(object obj, string method, params object[] args) =>
            obj.GetType().InvokeMember(method, BindingFlags.InvokeMethod | BindingFlags.GetProperty, null, obj, args);
        var rows = new List<Row>();
        object? shell = null, folder = null, items = null;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type == null || (shell = Activator.CreateInstance(type)) == null ||
                (folder = Call(shell, "NameSpace", "shell:::{7B81BE6A-CE2B-4676-A29E-EB907A5126C5}")) == null ||
                (items = Call(folder, "Items")) == null) return rows;
            int count = Convert.ToInt32(Call(items, "Count"));
            for (int index = 0; index < count; index++)
            {
                var item = Call(items, "Item", index);
                if (item == null) continue;
                try
                {
                    object? Property(string key) => Call(item, "ExtendedProperty", "System.Software." + key);
                    // Shell returns UTC as a COM DATE with unspecified Kind.
                    var date = Property("DateInstalled") is DateTime utc ? utc.ToLocalTime().Date : default;
                    rows.Add(new(Call(item, "Name") as string ?? "", Property("Publisher") as string ?? "",
                        Property("ProductVersion") as string ?? "", date));
                }
                finally { Marshal.ReleaseComObject(item); }
            }
            return rows;
        }
        finally
        {
            if (items != null) Marshal.ReleaseComObject(items);
            if (folder != null) Marshal.ReleaseComObject(folder);
            if (shell != null) Marshal.ReleaseComObject(shell);
        }
    }
}
