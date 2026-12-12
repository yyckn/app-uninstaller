using System.Runtime.InteropServices;

namespace LightUninstall;

internal static class AppSort
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StrCmpLogicalW(string left, string right);

    internal static List<InstalledApp> Sort(IEnumerable<InstalledApp> source, Order column, bool descending)
    {
        static string Field(InstalledApp a, Order key) => key switch
        {
            Order.Version => a.Version, Order.Publisher => a.Publisher, _ => a.Name
        };
        bool Missing(InstalledApp a) => column switch
        {
            Order.Date => a.Installed == default, Order.Size => a.Kilobytes <= 0,
            _ => Field(a, column) is "" or "—"
        };
        var comparer = Comparer<InstalledApp>.Create((a,b) => column switch
        {
            Order.Date => a.Installed.CompareTo(b.Installed),
            Order.Size => a.Kilobytes.CompareTo(b.Kilobytes),
            _ => StrCmpLogicalW(Field(a, column), Field(b, column))
        });
        var ordered = source.OrderBy(Missing);
        return (descending ? ordered.ThenByDescending(a => a, comparer) : ordered.ThenBy(a => a, comparer))
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.Identity).ToList();
    }
}
