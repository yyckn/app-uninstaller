using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace LightUninstall;

internal static class Icons
{
    // Only realized list rows request icons. Cache is accessed on the dispatcher.
    private static readonly Dictionary<string, Task<BitmapSource?>> cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim slots = new(3);

    public static Task<BitmapSource?> LoadAsync(string path)
    {
        if (cache.TryGetValue(path, out var pending)) return pending;
        if (cache.Count >= 384) cache.Clear();
        return cache[path] = ReadAsync(path);
    }

    private static async Task<BitmapSource?> ReadAsync(string path)
    {
        await slots.WaitAsync();
        try { return await Task.Run(() => Read(path)); }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
        finally { slots.Release(); }
    }

    private static BitmapSource? Read(string value)
    {
        var path = Environment.ExpandEnvironmentVariables(value).Trim();
        var index = 0;
        var comma = path.LastIndexOf(',');
        if (comma > 0 && int.TryParse(path.AsSpan(comma + 1), out index)) path = path[..comma];
        path = path.Trim('"', ' ');
        if (!Path.IsPathFullyQualified(path) || path[1] != ':' ||
            new DriveInfo(path[..1]).DriveType != DriveType.Fixed || !File.Exists(path)) return null;
        if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            using var stream = File.OpenRead(path);
            var png = new BitmapImage();
            png.BeginInit();
            png.CacheOption = BitmapCacheOption.OnLoad;
            png.DecodePixelWidth = 64;
            png.StreamSource = stream;
            png.EndInit();
            png.Freeze();
            return png;
        }
        ExtractIconEx(path, index, out var handle, IntPtr.Zero, 1);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var icon = Imaging.CreateBitmapSourceFromHIcon(handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            icon.Freeze();
            return icon;
        }
        finally { DestroyIcon(handle); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int index, out IntPtr large, IntPtr small, uint count);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
