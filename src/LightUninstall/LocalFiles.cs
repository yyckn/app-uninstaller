using System.IO;

namespace LightUninstall;

internal static class LocalFiles
{
    internal static string? ExecutablePath { get; } =
#if NETFRAMEWORK
        System.Reflection.Assembly.GetEntryAssembly()?.Location;
#else
        Environment.ProcessPath;
#endif

    internal static string TrimDirectory(string path) => path.Length > 3 ? path.TrimEnd('\\', '/') : path;

#if NETFRAMEWORK
    // Framework lacks EnumerationOptions. Walk one level at a time so a junction
    // is filtered out before its target is ever enumerated.
    private static IEnumerable<string> Entries(string folder, string pattern, bool directories)
    {
        FileSystemInfo[] entries;
        try
        {
            var dir = new DirectoryInfo(folder);
            entries = directories ? dir.GetDirectories(pattern) : dir.GetFiles(pattern);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var entry in entries)
        {
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            // Framework wildcard matching can include e.g. .exe.config for *.exe.
            if (pattern == "*" || entry.Extension.Equals(pattern.Substring(1), StringComparison.OrdinalIgnoreCase))
                yield return entry.FullName;
        }
    }

    internal static IEnumerable<string> Folders(string root) => Entries(root, "*", true);
    internal static IEnumerable<string> Files(string root, string pattern, int depth = 0)
    {
        foreach (var file in Entries(root, pattern, false)) yield return file;
        if (depth == 0) yield break;
        foreach (var child in Folders(root))
            foreach (var file in Files(child, pattern, depth - 1)) yield return file;
    }
#else
    private static readonly EnumerationOptions Shallow = new() { AttributesToSkip = FileAttributes.ReparsePoint };
    internal static IEnumerable<string> Folders(string root) => Directory.EnumerateDirectories(root, "*", Shallow);
    internal static IEnumerable<string> Files(string root, string pattern, int depth = 0) =>
        Directory.EnumerateFiles(root, pattern, depth == 0 ? Shallow : new EnumerationOptions
        {
            AttributesToSkip = FileAttributes.ReparsePoint, MaxRecursionDepth = depth, RecurseSubdirectories = true
        });
#endif
}
