using System.IO;
using System.Text.Json;
using LightUninstall;

internal static class HistoryChecks
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("LightUninstallHistory-");
        string journal = Path.Combine(folder.FullName, "history.jsonl");
        try
        {
            var empty = Recovery.ReadHistory(journal);
            if (empty.Items.Count != 0 || empty.Skipped != 0) throw new InvalidOperationException("Missing history");
            var older = new LogItem(DateTime.Now, "应用甲", "仍有登记，可能已取消或尚未完成");
            File.WriteAllText(journal, JsonSerializer.Serialize(older));
            Recovery.Append(journal, new(DateTime.Now, "应用乙", "已取消"));
            File.AppendAllText(journal, "\n{}\nnull\n{\"Time\":");
            string backup = "LightUninstall-Backup-" + Guid.NewGuid().ToString("N");
            var entry = new LogItem(DateTime.Now, "应用丙", "隔离记录",
                new Candidate("应用丙", "HistoryTest", "测试", Registry: true), backup);
            Recovery.Append(journal, entry);
            var (items, skipped) = Recovery.ReadHistory(journal);
            if (skipped != 3 || items.Count != 3 || items[0].Backup != backup ||
                items[0].Item?.Path != "HistoryTest" || items[1].App != "应用乙" || !items[2].CanRescan)
                throw new InvalidOperationException("Recoverable history must survive malformed and interrupted lines");
            if (!File.ReadAllText(journal).Contains("{\"Time\":\n"))
                throw new InvalidOperationException("Preserve damaged history");
        }
        finally
        {
            File.Delete(journal);
            folder.Delete();
        }
    }
}
