using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LightUninstall;

internal static class IconChecks
{
    internal static void Run()
    {
        var root = Directory.CreateTempSubdirectory("LightUninstallIcons-");
        var package = root.CreateSubdirectory("Package");
        var assets = package.CreateSubdirectory("Assets");
        var manifest = Path.Combine(package.FullName, "AppxManifest.xml");
        var logo = Path.Combine(assets.FullName, "Logo.scale-200.png");
        var outside = Path.Combine(root.FullName, "Outside.png");
        var app = new InstalledApp("Example", "", "", 0, default, package.FullName, "package", "", "",
            Path.Combine(root.FullName, "Missing", "Logo.png"), IsPackaged: true);
        try
        {
            var image = BitmapSource.Create(16, 16, 96, 96, PixelFormats.Bgra32, null, new byte[1024], 64);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var stream = File.Create(logo)) encoder.Save(stream);
            File.WriteAllText(manifest, """
                <Package xmlns:uap="urn:test"><Applications><Application>
                    <uap:VisualElements Square44x44Logo="Assets\Logo.png"/>
                </Application></Applications></Package>
                """);
            if (Icons.Resolve(app) is not { IsFrozen: true })
                throw new InvalidOperationException("Package logo should use the declared scale variant");
            File.Move(logo, outside);
            File.WriteAllText(manifest, "<Package><Properties><Logo>../Outside.png</Logo></Properties></Package>");
            if (Icons.Resolve(app with { IconPath = "" }) != null)
                throw new InvalidOperationException("Manifest resource must remain inside the package");
        }
        finally
        {
            File.Delete(manifest);
            File.Delete(logo);
            File.Delete(outside);
            assets.Delete();
            package.Delete();
            root.Delete();
        }
    }
}
