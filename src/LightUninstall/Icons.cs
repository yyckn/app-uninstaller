using System.IO;
using Klocman.IO;
using Klocman.Native;
using Klocman.Tools;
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

    internal static void Reset() => cache.Clear();

    public static Task<BitmapSource?> LoadAsync(InstalledApp app)
    {
        if (cache.TryGetValue(app.Identity, out var pending)) return pending;
        if (cache.Count >= 384) cache.Clear();
        return cache[app.Identity] = ReadAsync(app);
    }

    private static async Task<BitmapSource?> ReadAsync(InstalledApp app)
    {
        await slots.WaitAsync();
        try { return await Task.Run(() => Resolve(app)); }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
        finally { slots.Release(); }
    }

    internal static BitmapSource? Resolve(InstalledApp app)
    {
        foreach (var source in new Func<InstalledApp, IEnumerable<string>>[] { Registered, Package, Steam, ProgramFiles })
        {
            try
            {
                foreach (var path in source(app))
                    try { if (Read(path) is { } icon) return icon; }
                    catch (Exception e) when (e is not OutOfMemoryException) { /* Try the next resource. */ }
            }
            catch (Exception e) when (e is not OutOfMemoryException) { /* Optional source unavailable. */ }
        }
        return null;
    }

    private static IEnumerable<string> Registered(InstalledApp app)
    {
        if (app.IconPath.Length > 0) yield return app.IconPath;
        if (app.ProductCode != Guid.Empty &&
            MsiTools.MsiGetProductInfo(app.ProductCode, MsiWrapper.INSTALLPROPERTY.PRODUCTICON) is { Length: > 0 } icon)
            yield return icon;
    }

    private static IEnumerable<string> Package(InstalledApp app)
    {
        if (!app.IsPackaged) yield break;
        var folder = SteamCatalog.Local(app.IconPath) ? Path.GetDirectoryName(app.IconPath) : null;
        if (Directory.Exists(folder))
            foreach (var path in Variants(folder, app.IconPath)) yield return path;

        // Sparse packages can keep the executable and logo outside WindowsApps.
        if (!SteamCatalog.Local(app.Location)) yield break;
        var manifest = Path.Combine(app.Location, "AppxManifest.xml");
        if (!File.Exists(manifest) || new FileInfo(manifest).Length > 2_000_000) yield break;
        var document = System.Xml.Linq.XDocument.Load(manifest);
        // A sparse package's external logo URI can be stale even when the original
        // visual assets are available beside AppxManifest.xml.
        var properties = document.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "Properties");
        var logos = document.Descendants().Where(e => e.Name.LocalName == "VisualElements")
            .SelectMany(e => new[] { (string?)e.Attribute("Square44x44Logo"), (string?)e.Attribute("Square150x150Logo") })
            .Append(properties?.Elements().FirstOrDefault(e => e.Name.LocalName == "Logo")?.Value)
            .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Take(6);
        foreach (var relative in logos)
        {
            if (!relative.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                Path.IsPathRooted(relative) || relative.Contains(':') || relative.Split('\\', '/').Contains("..")) continue;
            var resource = Path.Combine(app.Location, relative);
            yield return resource;
            var assets = Path.GetDirectoryName(resource);
            if (Directory.Exists(assets))
                foreach (var variant in Variants(assets, resource)) yield return variant;
        }
        var names = document.Descendants().Select(x => (string?)x.Attribute("Executable"))
            .Where(x => x != null && x.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .Select(x => Path.GetFileName(x!)).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToArray();
        foreach (var name in names)
        {
            yield return Path.Combine(app.Location, name);
            if (folder == null) continue;
            var parent = new DirectoryInfo(folder);
            for (int i = 0; i < 3 && parent?.Parent != null; i++, parent = parent.Parent)
                yield return Path.Combine(parent.FullName, name);
        }
    }

    private static IEnumerable<string> Variants(string folder, string iconPath)
    {
        var prefix = Path.GetFileNameWithoutExtension(iconPath) + ".";
        foreach (var file in Directory.EnumerateFiles(folder, "*.png").Take(512)
            .Where(p => Path.GetFileName(p).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => p.Contains("targetsize-64") || p.Contains("scale-200")).Take(4))
            yield return file;
    }

    private static IEnumerable<string> Steam(InstalledApp app)
    {
        if (!app.IsSteam) yield break;
        foreach (var root in SteamCatalog.Roots().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var cache = Path.Combine(root, "appcache", "librarycache");
            var folder = Path.Combine(cache, app.SteamId.ToString());
            if (Directory.Exists(folder))
                foreach (var file in Directory.EnumerateFiles(folder, "*.jpg").Take(48))
                    if (Path.GetFileNameWithoutExtension(file) is { Length: 40 } hash && hash.All(Uri.IsHexDigit))
                        yield return file;
            yield return Path.Combine(cache, $"{app.SteamId}_icon.jpg");
        }
    }

    private static string Key(string text) => new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static IEnumerable<string> ProgramFiles(InstalledApp app)
    {
        var dir = app.Location;
        string? installer = null;
        if (app.IsDesktop)
        {
            var raw = Environment.ExpandEnvironmentVariables(app.Command).Trim().Trim('"');
            if (SteamCatalog.Local(raw) && raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(raw))
                installer = raw;
            else if (ProcessStartCommand.TryParse(app.Command, out var parsed) && SteamCatalog.Local(parsed.FileName) &&
                parsed.FileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) installer = parsed.FileName;
            if (!SteamCatalog.Local(dir)) dir = Path.GetDirectoryName(installer) ?? "";
        }
        if (SteamCatalog.Local(dir) && Directory.Exists(dir) && Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(dir)) != null)
        {
            var label = Key(app.Name);
            var folder = Key(Path.GetFileName(Path.TrimEndingDirectorySeparator(dir)));
            var files = Directory.EnumerateFiles(dir, "*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint })
                .Take(384).Where(p => Path.GetExtension(p).ToLowerInvariant() is ".exe" or ".ico").ToList();
            foreach (var file in files.OrderByDescending(p => Path.GetExtension(p).Equals(".ico", StringComparison.OrdinalIgnoreCase)))
            {
                var name = Key(Path.GetFileNameWithoutExtension(file));
                if (name.Length >= 2 && (label.StartsWith(name, StringComparison.Ordinal) || name == folder ||
                    (app.IsSteam && name.StartsWith(folder, StringComparison.Ordinal)))) yield return file;
            }
        }
        if (installer != null && !installer.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase))
            yield return installer;
    }

    private static BitmapSource? Read(string value)
    {
        var path = Environment.ExpandEnvironmentVariables(value).Trim().TrimStart('@');
        var index = 0;
        var comma = path.LastIndexOf(',');
        if (comma > 0 && int.TryParse(path.AsSpan(comma + 1), out index)) path = path[..comma];
        path = path.Trim('"', ' ');
        if (!Path.IsPathFullyQualified(path) || path[1] != ':' ||
            new DriveInfo(path[..1]).DriveType != DriveType.Fixed || !File.Exists(path)) return null;
        if (Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".ico")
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
        if (handle == IntPtr.Zero && index != 0) ExtractIconEx(path, 0, out handle, IntPtr.Zero, 1);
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
