using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace LightUninstall;

// Steam's optional local v29 binary cache has a shared key table. Only inspect the
// leading common metadata for IDs already found in installed manifests.
internal static class SteamMetadata
{
    internal static void Apply(List<string> roots, List<InstalledApp> games)
    {
        var byId = games.ToLookup(g => g.SteamId);
        foreach (var root in roots)
        {
            try
            {
                using var stream = new FileStream(Path.Combine(root, "appcache", "appinfo.vdf"), FileMode.Open,
                    FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new BinaryReader(stream);
                if (reader.ReadUInt32() != 0x07564429) continue;
                reader.ReadUInt32();
                long table = reader.ReadInt64();
                if (table < 16 || table > stream.Length - 4 || stream.Length - table > 8_000_000) continue;
                stream.Position = table + 4;
                var keys = Encoding.UTF8.GetString(reader.ReadBytes((int)(stream.Length - stream.Position))).Split('\0');
                int type = Array.IndexOf(keys, "type");
                if (type < 0) continue;
                var marker = new byte[5] { 1, 0, 0, 0, 0 };
                BinaryPrimitives.WriteInt32LittleEndian(marker.AsSpan(1), type);
                stream.Position = 16;
                while (stream.Position + 8 <= table)
                {
                    uint id = reader.ReadUInt32();
                    uint size = reader.ReadUInt32();
                    long end = stream.Position + size;
                    if (id == 0 || size < 60 || end > table) break;
                    if (byId.Contains(id))
                    {
                        stream.Position += 60;
                        var data = reader.ReadBytes((int)Math.Min(size - 60, 4096));
                        int start = data.AsSpan().IndexOf(marker);
                        if (start >= 0)
                        {
                            var text = data.AsSpan(start + marker.Length);
                            int length = text.IndexOf((byte)0);
                            if (length is > 0 and < 32 && Encoding.UTF8.GetString(data, start + marker.Length, length).ToLowerInvariant()
                                is "application" or "tool" or "software" or "music" or "video" or "dlc")
                            {
                                foreach (var game in byId[id])
                                {
                                    int i = games.IndexOf(game);
                                    if (i >= 0) games[i] = game with { SteamTool = true, Kind = "Steam 应用" };
                                }
                            }
                        }
                    }
                    stream.Position = end;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
