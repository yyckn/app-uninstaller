using System.IO.Compression;

// The .NET SDK's built-in bundle compression requires a self-contained runtime.
foreach (var name in new[] { "Microsoft.Windows.SDK.NET", "Microsoft.InteractiveExperiences.Projection" })
{
    using var input = File.OpenRead(Path.Combine(args[0], name + ".dll"));
    using var output = File.Create(Path.Combine(args[1], name + ".br"));
    using var encoder = new BrotliStream(output, CompressionLevel.SmallestSize);
    input.CopyTo(encoder);
}
