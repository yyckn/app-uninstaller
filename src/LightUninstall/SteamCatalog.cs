using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace LightUninstall;

internal static class SteamCatalog
{
    internal const uint Redistributables = 228980;

    private static readonly Regex SteamEntry = new(@"^Steam App (\d+)$|steam://uninstall/(\d+)\b", RegexOptions.IgnoreCase);

    private static readonly Regex Pair = new("""^\s*"([^"]+)"\s*"((?:\\.|[^"\\])*)"[ \t]*""", RegexOptions.Multiline);

    internal static uint ReadId(string key, string? command)
    {
        var match = SteamEntry.Match(key);
        if (!match.Success) match = SteamEntry.Match(command ?? "");
        return uint.TryParse(match.Groups[1].Value + match.Groups[2].Value, out var value) ? value : 0;
    }

    private static IEnumerable<KeyValuePair<string,string>> Pairs(string file)
    {
        if (!File.Exists(file) || new FileInfo(file).Length > 8_000_000) yield break;
        foreach (Match m in Pair.Matches(File.ReadAllText(file)))
            yield return new(m.Groups[1].Value, m.Groups[2].Value.Replace(@"\\", @"\").Replace("\\\"", "\""));
    }

    internal static bool Local(string? path) => path is { Length: >= 3 } && path[1] == ':' &&
        path[2] is '\\' or '/' && path[0] is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') &&
        new DriveInfo(path[..1]).DriveType == DriveType.Fixed;

    internal static IEnumerable<string> Roots()
    {
        foreach (var (key, field) in new[] {
            (@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath"),
            (@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
            (@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam", "InstallPath") })
            if (Registry.GetValue(key, field, null) is string path && Local(path) && Directory.Exists(path))
                yield return Path.GetFullPath(path);
    }

    internal static List<InstalledApp> Read(IEnumerable<string>? roots = null)
    {
        var sources = (roots ?? Roots()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in sources)
        {
            libraries.Add(Path.Combine(root, "steamapps"));
            foreach (var folder in new[] { "steamapps", "config" })
            {
                try
                {
                    foreach (var (key, path) in Pairs(Path.Combine(root, folder, "libraryfolders.vdf")))
                        if ((key.Equals("path", StringComparison.OrdinalIgnoreCase) || uint.TryParse(key, out _)) && Local(path))
                            libraries.Add(Path.Combine(Path.GetFullPath(path), "steamapps"));
                }
                catch (Exception ex) when (IsFileError(ex)) { }
            }
        }
        var games = new List<InstalledApp>();
        foreach (var library in libraries)
        {
            try
            {
                foreach (var manifest in Directory.EnumerateFiles(library, "appmanifest_*.acf"))
                {
                    try
                    {
                        var fields = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var (key, val) in Pairs(manifest)) fields.TryAdd(key, val);
                        if (!uint.TryParse(fields.GetValueOrDefault("appid"), out var id) || id is 0 or Redistributables ||
                            !Path.GetFileName(manifest).Equals($"appmanifest_{id}.acf", StringComparison.OrdinalIgnoreCase) ||
                            !fields.TryGetValue("name", out var name) || string.IsNullOrWhiteSpace(name) ||
                            !fields.TryGetValue("installdir", out var leaf) || leaf is "" or "." or ".." ||
                            leaf.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
                        var dir = Path.Combine(library, "common", leaf);
                        if (!Directory.Exists(dir) || (uint.TryParse(fields.GetValueOrDefault("StateFlags"), out var flags) && (flags & 4) == 0)) continue;
                        long.TryParse(fields.GetValueOrDefault("SizeOnDisk"), out var bytes);
                        games.Add(InstallDates.Resolve(new(name, "Steam", "—", Math.Max(bytes / 1024, 0), default, dir,
                            $"steam:{id}", "Steam 游戏", "Steam 游戏库", "", SteamId: id, Manifest: manifest)));
                    }
                    catch (Exception ex) when (IsFileError(ex)) { }
                }
            }
            catch (Exception ex) when (IsFileError(ex)) { }
        }
        SteamMetadata.Apply(sources, games);
        return games;
    }

    private static bool IsFileError(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException;

    internal static List<InstalledApp> Merge(IEnumerable<InstalledApp> desktop, IEnumerable<InstalledApp> manifests)
    {
        var result = desktop.Where(x => !x.IsSteam).ToList();
        var registered = desktop.Where(x => x.IsSteam).DistinctBy(x => x.SteamId).ToDictionary(x => x.SteamId);
        foreach (var game in manifests.DistinctBy(x => x.SteamId))
        {
            if (registered.Remove(game.SteamId, out var row))
            {
                bool useGameDate = game.Installed != default && (row.Installed == default || row.EstimatedDate);
                result.Add(game with { IconPath = row.IconPath, Installed = useGameDate ? game.Installed : row.Installed,
                    EstimatedDate = useGameDate ? game.EstimatedDate : row.EstimatedDate, Version = row.Version,
                    Publisher = row.Publisher == "—" ? "Steam" : row.Publisher,
                    Kilobytes = game.Kilobytes > 0 ? game.Kilobytes : row.Kilobytes, IsComponent = row.IsComponent });
            }
            else result.Add(game);
        }
        result.AddRange(registered.Values.Where(x => Directory.Exists(x.Location)).Select(x => x with { Kind = "Steam 游戏" }));
        return result;
    }
}
