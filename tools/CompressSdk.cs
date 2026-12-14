using System.IO.Compression;

// The .NET SDK's built-in bundle compression requires a self-contained runtime.
foreach (var name in new[] { "Microsoft.Windows.SDK.NET", "Microsoft.InteractiveExperiences.Projection" })
{
    using var input = File.OpenRead(Path.Combine(args[0], name + ".dll"));
    var path = Path.Combine(args[1], name + ".br");
    if (File.Exists(path))
    {
        try
        {
            using var cached = new BrotliStream(File.OpenRead(path), CompressionMode.Decompress);
            if (System.Security.Cryptography.SHA256.HashData(cached).SequenceEqual(System.Security.Cryptography.SHA256.HashData(input)))
                continue;
        }
        catch (InvalidDataException) { }
        input.Position = 0;
    }
    using var output = File.Create(path);
    using var encoder = new BrotliStream(output, CompressionLevel.SmallestSize);
    input.CopyTo(encoder);
}
