using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace LightUninstall;

internal static class EmbeddedLibraries
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        var host = typeof(EmbeddedLibraries).Assembly;
        const string prefix = "Libraries.";
        var resources = host.GetManifestResourceNames()
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(name => Path.GetFileNameWithoutExtension(name.Substring(prefix.Length)),
                name => new Lazy<Assembly>(() =>
                {
                    using var stream = host.GetManifestResourceStream(name)!;
                    using var bytes = new MemoryStream();
                    stream.CopyTo(bytes);
                    return Assembly.Load(bytes.ToArray());
                }), StringComparer.OrdinalIgnoreCase);
        AppDomain.CurrentDomain.AssemblyResolve += (_, args) =>
            resources.TryGetValue(new AssemblyName(args.Name).Name, out var library) ? library.Value : null;
    }
}
