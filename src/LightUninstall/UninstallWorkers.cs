using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LightUninstall;

// Observe descendants only. Never use a snapshot PID to terminate a process.
internal static class UninstallWorkers
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Entry
    {
        public int Size, Usage, Id;
        public UIntPtr Heap;
        public int Module, Threads, Parent, Priority, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle CreateToolhelp32Snapshot(int flags, int pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool Process32FirstW(SafeFileHandle snapshot, ref Entry entry);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool Process32NextW(SafeFileHandle snapshot, ref Entry entry);

    private static List<Entry> Snapshot()
    {
        using var handle = CreateToolhelp32Snapshot(2, 0);
        var item = new Entry { Size = Marshal.SizeOf<Entry>() };
        if (handle.IsInvalid || !Process32FirstW(handle, ref item)) throw new Win32Exception();
        var entries = new List<Entry>();
        do { entries.Add(item); } while (Process32NextW(handle, ref item));
        if (Marshal.GetLastWin32Error() != 18) throw new Win32Exception();
        return entries;
    }

    internal static async Task<bool> Wait(Process launcher, CancellationToken stop, IProgress<string>? progress, Action onExit)
    {
        var family = new HashSet<int> { launcher.Id };
        Stopwatch? tail = null;
        int quiet = 0;
        while (true)
        {
            stop.ThrowIfCancellationRequested();
            bool exited = launcher.HasExited;
            var entries = Snapshot();
            // Keep exited intermediaries until the hand-off has settled.
            int count;
            do
            {
                count = family.Count;
                foreach (var item in entries)
                    if (family.Contains(item.Parent)) family.Add(item.Id);
            } while (family.Count != count);
            if (exited)
            {
                if (tail == null)
                {
                    onExit();
                    tail = Stopwatch.StartNew();
                }
                var workers = entries.Count(p => p.Id != launcher.Id && family.Contains(p.Id));
                if (workers == 0)
                {
                    if (++quiet >= 4) return true;
                }
                else
                {
                    quiet = 0;
                    progress?.Report($"正在等待 {workers} 个卸载相关进程退出，尚未扫描…");
                }
                if (tail.Elapsed >= TimeSpan.FromSeconds(90)) return false;
            }
            await Task.Delay(300, stop);
        }
    }
}
