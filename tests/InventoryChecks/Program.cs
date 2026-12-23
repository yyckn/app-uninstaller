using System.IO;
using System.Diagnostics;
using LightUninstall;
using Microsoft.Win32;

static void Check(bool value, string message)
{
    if (!value)
    {
        Console.Error.WriteLine(message);
        throw new InvalidOperationException(message);
    }
}

const string testBranch = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";
if (args.Length == 3 && args[0] == "--fixture" && Guid.TryParseExact(args[1], "N", out var token))
{
    var key = testBranch + $"LightUninstallTest-{token:N}";
    using (var entry = Registry.CurrentUser.OpenSubKey(key))
        if (entry?.GetValue("Marker") as string != args[1]) throw new InvalidOperationException("Unexpected fixture");
    if (args[2] == "cancel") Environment.ExitCode = 1602;
    else if (args[2] == "nonzero") Environment.ExitCode = 42;
    else if (args[2] == "worker-launcher")
    {
        using var worker = Process.Start(new ProcessStartInfo(TestEnvironment.ProcessPath, $"--fixture {token:N} worker")
            { UseShellExecute = false, CreateNoWindow = true });
        Environment.ExitCode = 42;
    }
    else if (args[2] == "worker")
    {
        Registry.CurrentUser.DeleteSubKey(key);
        await Task.Delay(3000);
    }
    else if (args[2] == "hang")
    {
        Registry.CurrentUser.DeleteSubKey(key);
        await Task.Delay(TimeSpan.FromSeconds(20));
    }
    else if (args[2] != "handoff") throw new InvalidOperationException("Unexpected fixture mode");
    return;
}

NavigationChecks.Run();
HistoryChecks.Run();
IconChecks.Run();
RemovalChecks.CheckOutcomes();
Console.WriteLine("Recovery journal and uninstall outcome checks passed.");
foreach (bool dark in new[] { false, true })
{
    Check(ThemeSettings.IsDark(ThemeChoice.System, dark) == dark, "Follow Windows");
    Check(ThemeSettings.IsDark(ThemeChoice.Dark, dark), "Force dark");
    Check(!ThemeSettings.IsDark(ThemeChoice.Light, dark), "Force light");
}
var folder = TestEnvironment.TempFolder("LightUninstallChecks-");
var path = Path.Combine(folder.FullName, "theme.txt");
try
{
    var settings = new ThemeSettings(folder.FullName);
    Check(!StartupAccess.Load(folder.FullName), "Admin request defaults off");
    foreach (bool enabled in new[] { true, false })
        Check(StartupAccess.Save(enabled, folder.FullName) && StartupAccess.Load(folder.FullName) == enabled,
            "Persist admin request");
    bool Unexpected(ProcessStartInfo _) => throw new Exception("Unexpected elevation request");
    Check(!StartupAccess.TryRelaunch(false, false, [], Unexpected) &&
          !StartupAccess.TryRelaunch(true, true, [], Unexpected), "Disabled or already elevated");
    Check(StartupAccess.TryRelaunch(true, false, ["ignored"], start =>
        start.UseShellExecute && start.Verb == "runas" && start.FileName == TestEnvironment.ProcessPath &&
        start.Arguments != "ignored" && !StartupAccess.TryRelaunch(true, false, [start.Arguments], Unexpected)),
        "Only request once for the current executable");
    Check(!StartupAccess.TryRelaunch(true, false, [], _ => throw new System.ComponentModel.Win32Exception(1223)),
        "Cancelled UAC continues normally");
    Check(settings.Load() == ThemeChoice.System, "Missing theme preference");
    foreach (ThemeChoice theme in Enum.GetValues(typeof(ThemeChoice)))
    {
        Check(settings.TrySave(theme), "Save preference");
        Check(new ThemeSettings(folder.FullName).Load() == theme, "Restore preference");
    }
    File.WriteAllText(path, "invalid");
    Check(settings.Load() == ThemeChoice.System, "Invalid theme preference");
}
finally
{
    File.Delete(path);
    File.Delete(Path.Combine(folder.FullName, "request-admin.txt"));
    folder.Delete();
}

var today = DateTime.Today;
Check(InstallDates.Parse("2024-2-29") == new DateTime(2024, 2, 29) &&
    InstallDates.Parse("2024/02/29") == new DateTime(2024, 2, 29) &&
    InstallDates.Parse("20230229") == default && InstallDates.Parse("20990101") == default, "Fallback installation dates");
var sample = new InstalledApp("Example", "Publisher", "1", 500 * 1024, today.AddDays(-29),
    "", "sample", "", "", "");
var dateRows = new List<InstalledApp> { sample with { Installed = default } };
var systemRow = new WindowsPrograms.Row(sample.Name, sample.Publisher, sample.Version, today);
WindowsPrograms.Merge(dateRows, [systemRow, systemRow]);
Check(dateRows[0].Installed == default, "Ignore ambiguous Windows records");
WindowsPrograms.Merge(dateRows, [systemRow with { Version = "2" }]);
Check(dateRows[0].Installed == default, "Reject a different product version");
WindowsPrograms.Merge(dateRows, [systemRow]);
Check(dateRows[0].WindowsDate && dateRows[0].Installed == today, "Read Windows installation date");
Check(sample.Matches("PUBL") && sample.Matches("ample") && !sample.Matches("test"), "Search");
Check((sample with { Version = "1.0.0", Installed = new(2026, 11, 11), Publisher = "XX公司" }).CompactInfo ==
      "1.0.0 | 2026/11/11 | XX公司" && (sample with { Version = "", Installed = default, Publisher = "—" }).CompactInfo ==
      "— | — | —", "Compact metadata order and missing values");
var game = sample with { SteamId = 42, Identity = "steam:42" };
Check(SteamCatalog.Merge([game with { Installed = default }], [game]).Single().Installed == game.Installed,
    "Steam merge retains dates when registry has no date");
Check(game.In(Section.Steam) && !game.In(Section.Desktop), "Steam section");
Check((game with { SteamTool = true }).In(Section.Desktop), "Steam tools");
Check(SteamCatalog.ReadId("Steam App 42", null) == 42 && SteamCatalog.ReadId("", "steam://uninstall/123") == 123, "Steam IDs");
Check(SteamCatalog.Merge([game], [game,game]).Count == 1 && SteamCatalog.Read([]).Count == 0, "Distinct Games");
var bigger = sample with { Name = "Example2", Kilobytes = 1024 * 1024, Version = "1.10", Installed = today };
var old = sample with { Version = "1.2" };
var missing = sample with { Kilobytes = 0, Installed = default };
Check(MainWindow.FormatSummary([bigger, missing]) == "2项，共1GB" &&
      MainWindow.FormatSummary([missing]) == "1项，大小未知" &&
      MainWindow.FormatSummary([sample with { Kilobytes = 1 }]) == "1项，共不足0.01GB", "List totals");
Check(AppSort.Sort([old, bigger], Order.Version, true)[0] == bigger, "Numeric version sort");
foreach (var column in new[] { Order.Size, Order.Date })
{
    Check(AppSort.Sort([missing, bigger, old], column, true).SequenceEqual([bigger, old, missing]), "Descending");
    Check(AppSort.Sort([missing, bigger, old], column, false).SequenceEqual([old, bigger, missing]), "Ascending");
}
Check(!Recovery.IsSpecific("Microsoft") && !Recovery.IsSpecific("../Desktop"), "Protected names");
Check(!Recovery.SafeDirectory(Environment.SystemDirectory, []), "System directory");
Check(Removal.ExitStatus(3010).Stop && !Removal.ExitStatus(1602).Verified, "Uninstall outcomes");
var msi = sample with { ProductCode = Guid.NewGuid() };
Check(!Removal.CanEnd(msi, TestEnvironment.ProcessPath) && !Removal.CanEnd(game, TestEnvironment.ProcessPath) &&
    !Removal.CanEnd(sample, Path.Combine(Environment.SystemDirectory, "rundll32.exe")), "Shared installers excluded");
Check(Removal.DesktopCommand(msi, true).Arguments == $"/x {msi.ProductCode:B} /qn /norestart", "MSI command");
Check(!Removal.DesktopCommand(msi, false).Arguments.Contains("/qn"), "MSI interactive");
var machine = msi with { Identity = @"HKEY_LOCAL_MACHINE\Software\Example", ModifyCommand = $"MsiExec.exe /I{msi.ProductCode:B}" };
Check(Removal.DesktopCommand(machine, true).Verb == "runas" && Removal.DesktopCommand(machine, false).Verb == "" &&
    Removal.DesktopCommand(machine with { Identity = @"HKEY_CURRENT_USER\Example" }, true).Verb == "", "Machine MSI quiet elevation");
Check(Removal.ChangeCommand(machine)?.Arguments == $"/i {msi.ProductCode:B}" &&
    Removal.ChangeCommand(machine with { ModifyCommand = $"MsiExec.exe /I{Guid.NewGuid():B}" }) == null &&
    Removal.ChangeCommand(machine with { IsComponent = true }) == null &&
    Removal.ChangeCommand(machine with { ModifyCommand = $"MsiExec.exe /X{msi.ProductCode:B}" }) == null, "MSI maintenance separated from uninstall");
Check(InstalledApp.FormatSize(0) == "—" && InstalledApp.FormatSize(1048576) == "1 GB", "Size");
var hidden = sample with { IsComponent = true };
Check(Enum.GetValues(typeof(Section)).Cast<Section>().Where(x => hidden.In(x)).SequenceEqual([Section.System]), "Hidden items");

if (args.Contains("--integration"))
{
    // Only touch names created by this run. The child never executes a third-party uninstaller.
    var id = Guid.NewGuid().ToString("N");
    var name = "LightUninstallTest-" + id;
    var keyPath = testBranch + name;
    var location = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name);
    var settingsKey = @"Software\" + name;
    var settings32 = @"Software\" + RegistryResidue.User32 + name;
    var backup = "LightUninstall-Backup-" + Guid.NewGuid().ToString("N");
    var nested = Path.Combine(location, "nested");
    var keep = Path.Combine(nested, "keep.txt");
    var remove = Path.Combine(nested, $"remove.{id}");
    var modified = Path.Combine(nested, "modified.txt");
    var filled = Path.Combine(location, "filled");
    var later = Path.Combine(filled, "later.txt");
    var empty = Path.Combine(location, "empty");
    var updater = location + "Updater";
    var similar = location + "OtherProduct";
    var fakeExe = Path.Combine(location, name + ".exe");
    var otherExe = Path.Combine(similar, name + ".exe");
    var association = name + "HTM." + id;
    var siblingValue = association + ".test";
    using var notifications = Registry.CurrentUser.CreateSubKey(@"Software\" + RegistryResidue.Association);
    try
    {
        Directory.CreateDirectory(location);
        using (var registration = Registry.CurrentUser.CreateSubKey(keyPath))
        {
            registration.SetValue("Marker", id);
            registration.SetValue("DisplayName", name);
            registration.SetValue("InstallLocation", location);
            registration.SetValue("UninstallString", $"\"{TestEnvironment.ProcessPath}\" --fixture {id} cancel");
            registration.SetValue("QuietUninstallString", $"\"{TestEnvironment.ProcessPath}\" --fixture {id} handoff");
        }
        using (var config = Registry.CurrentUser.CreateSubKey(settingsKey)) config.SetValue("Marker", id);
        var entry = Inventory.Desktop().Single(a => a.Name == name && a.Identity.Equals(@"HKEY_CURRENT_USER\" + keyPath, StringComparison.OrdinalIgnoreCase));
        Check(entry.CanUninstall && entry.SupportsQuiet, "Fixture classified");
        Check(entry.Installed == default && entry.Date == "—", "No date from directory or registry timestamps");
        var changed = await Removal.Execute(entry with { Version = "changed" }, true, default);
        Check(!changed.Verified && Removal.StillRegistered(entry.Identity), "Changed registration blocked");
        var cancel = await Removal.Execute(entry, false, default);
        Check(cancel.Message == "已取消" && Removal.StillRegistered(entry.Identity), "Cancellation: " + cancel.Message);
        Check(Recovery.Scan(entry, false) is { Items.Count: 0, BlockedReason: not null }, "Blocked cleanup after cancel");
        Check(Recovery.Scan(entry with { Version = "changed" }, true) is { Items.Count: 0, BlockedReason: not null },
            "Changed registration must not be reported as a clean scan");
        Check(Recovery.Scan(entry, true).Items.Any(c => c.Path == location), "Manual review");
        var timeout = await Removal.WaitForRegistrationAsync(entry, default, null, TimeSpan.Zero);
        Check(!timeout.Verified && timeout.Stop && timeout.Recheck, "Timeout must remain unverified and retryable");
        var replay = new ScanSource(entry.Identity, entry.Publisher, entry.Location).ForReview(entry.Name);
        Check(!replay.CanUninstall && !Removal.RegistrationGone(replay), "Rescan cannot execute or bypass registration");
        // The fixture launcher exits with zero. Model a separate worker removing its
        // registration later than the previous six-second verification deadline.
        var waiting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var progress = new Progress<string>(_ => waiting.TrySetResult(true));
        var verification = Removal.Execute(entry, true, default, progress);
        await waiting.Task.WithTimeout(TimeSpan.FromSeconds(60));
        Check(!verification.IsCompleted, "Registration must disappear before scanning");
        await Task.Delay(7000);
        Check(!verification.IsCompleted, "Premature result after successful launcher exit");
        using (var registration = Registry.CurrentUser.OpenSubKey(keyPath))
            Check(registration?.GetValue("Marker") as string == id, "Unexpected delayed fixture");
        Registry.CurrentUser.DeleteSubKey(keyPath);
        var removed = await verification.WithTimeout(TimeSpan.FromSeconds(10));
        Check(removed.Verified && !Removal.StillRegistered(entry.Identity), "Verified removal: " + removed.Message);
        Check(Removal.RegistrationGone(replay) && Recovery.Scan(replay, false).Items.Any(c => c.Path == location), "Verified rescan");
        Check(Recovery.LegacyMatches(name).Contains(location), "Name-only history preview");
        Directory.CreateDirectory(updater);
        Directory.CreateDirectory(similar);
        File.WriteAllText(fakeExe, "not an executable");
        var localized = ScanProfile.Capture(replay with { Name = "测试应用" + id });
        Check(localized.ExecutableNames.Contains(name + ".exe"), "Capture executable before uninstall");
        File.Delete(fakeExe);
        notifications.SetValue(association, 1, RegistryValueKind.DWord);
        notifications.SetValue(siblingValue, 5, RegistryValueKind.DWord);
        using (var config = Registry.CurrentUser.CreateSubKey(settings32)) config.SetValue("Marker", id);
        using (var layers = Registry.CurrentUser.CreateSubKey(@"Software\" + RegistryResidue.Layers))
        {
            layers.SetValue(fakeExe, "~ HIGHDPIAWARE");
            layers.SetValue(otherExe, "~ WIN8RTM");
        }
        var standard = Recovery.Scan(localized, false, deep: false).Items;
        var compat = standard.Single(c => c.Path == RegistryResidue.Layers && c.ValueName == fakeExe && !c.ReadOnly);
        Check(!standard.Any(c => c.ValueName == otherExe && !c.ReadOnly), "Sibling compatibility value must stay protected");
        Recovery.Rename(compat, backup, false);
        using (var layers = Registry.CurrentUser.OpenSubKey(@"Software\" + RegistryResidue.Layers))
            Check(layers?.GetValue(fakeExe) == null && layers?.GetValue(otherExe) as string == "~ WIN8RTM", "Isolate one compatibility value");
        Recovery.Rename(compat, backup, true);
        using (var layers = Registry.CurrentUser.OpenSubKey(@"Software\" + RegistryResidue.Layers))
            Check(layers?.GetValue(fakeExe) as string == "~ HIGHDPIAWARE", "Restore compatibility value");
        var user32 = standard.Single(c => c.Path == RegistryResidue.User32 + name && !c.ReadOnly);
        Recovery.Rename(user32, backup, false);
        Check(Recovery.Exists(user32, backup), "32-bit user configuration quarantine");
        Recovery.Rename(user32, backup, true);
        using (var config = Registry.CurrentUser.OpenSubKey(settings32))
            Check(config?.GetValue("Marker") as string == id, "32-bit user configuration restore");
        Check(standard.Any(c => c.Path == location && !c.ReadOnly) &&
            standard.Any(c => c.Path == updater && !c.ReadOnly) && standard.All(c => c.Path != similar),
            "Localized application name, installer alias, updater, no arbitrary prefix matches");
        var value = standard.Single(c => c.ValueName == association);
        notifications.SetValue(association, 2, RegistryValueKind.DWord);
        bool blocked = false;
        try { Recovery.Rename(value, backup, false); }
        catch (InvalidOperationException) { blocked = true; }
        Check(blocked && !Recovery.Exists(value, backup), "Changed value must not be moved");
        notifications.SetValue(association, 1, RegistryValueKind.DWord);
        Recovery.Rename(value, backup, false);
        Check(Recovery.Exists(value, backup) && notifications.GetValue(association) == null &&
            notifications.GetValue(siblingValue) is 5, "Isolate only the named registry value");
        notifications.SetValue(association, 3, RegistryValueKind.DWord);
        blocked = false;
        try { Recovery.Rename(value, backup, true); }
        catch (InvalidOperationException) { blocked = true; }
        Check(blocked && notifications.GetValue(association) is 3, "Do not overwrite existing values");
        notifications.DeleteValue(association);
        Recovery.Rename(value, backup, true);
        Check(!Recovery.Exists(value, backup) && notifications.GetValue(association) is 1 &&
              notifications.GetValue(siblingValue) is 5, "Registry value restore");
        var stages = new List<string>();
        var leftovers = Recovery.Scan(entry, false, progress: new RemovalChecks.ProgressSink(stages.Add)).Items;
        Check(stages.First().Contains("安装登记") && stages.Any(s => s.Contains("注册表")) &&
            stages.Any(s => s.Contains("快捷方式")) && stages.Any(s => s.Contains("计划任务")) &&
            stages.Last().Contains("BCU"), "Deep scan phase progress");
        var fuzzy = leftovers.Single(c => c.Path == similar);
        Check(!fuzzy.ReadOnly && !fuzzy.Recommended, "Fuzzy local application folders require manual opt-in");
        Check(compat.Recommended, "Missing captured executable compatibility setting is low risk");
        var tiers = ResidualNode.Build(name, [fuzzy, compat], default, out _);
        Check(tiers.Selected == null && tiers.Selection().Single().Display == compat.Display, "Only recommended defaults checked");
        tiers.Children.Last().Selected = true;
        Check(tiers.Selection().Any(n => n.Display == similar && n.NeedsReview), "Review group selectable");
        var directory = leftovers.Single(c => !c.Registry && c.Path == location);
        var setting = leftovers.Single(c => c.Registry && c.Path == name);
        Check(!Recovery.SafeDirectory(location, [sample with { Location = Path.Combine(location, "other") }]), "Shared location");
        foreach (var candidate in new[] { directory, setting })
        {
            Check(!candidate.Selected, "Opt-in only");
            Recovery.Rename(candidate, backup, false);
            Check(Recovery.Exists(candidate, backup), "Quarantine");
            Recovery.Rename(candidate, backup, true);
            Check(!Recovery.Exists(candidate, backup), "Restore");
        }
        Directory.CreateDirectory(nested);
        Directory.CreateDirectory(empty);
        File.WriteAllText(keep, "preserve");
        File.WriteAllText(remove, "remove");
        directory = Recovery.Scan(entry, false, deep: false).Items.Single(c => !c.Registry && c.Path == location);
        var childDirectory = directory with { Path = nested };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tree = ResidualNode.Build(name, [directory, childDirectory], default, out var skipped, seen);
        Check(skipped == 0, "Nested fixture");
        tree.Selected = true;
        tree.Selection().Single(node => node.Display == keep).Selected = false;
        Check(!tree.Selection().Any(node => node.Display == keep), "Overlapping roots have one checkbox per file");
        var duplicate = ResidualNode.Build("Second app", [childDirectory], default, out _, seen);
        Check(!duplicate.CanSelect, "A second app must not reselect files from the first tree");
        tree.Selected = true;
        try
        {
            tree.Clean(entry, false, false, default, disposal: (FileDisposal)99);
            throw new InvalidOperationException("Unexpected file disposal mode was accepted");
        }
        catch (ArgumentOutOfRangeException ex) when (ex.ParamName == "disposal") { }
        Check(File.Exists(remove) && File.Exists(keep) && Directory.Exists(empty), "Invalid mode must leave all items intact");
        using (var stop = new CancellationTokenSource())
        {
            var partial = tree.Clean(entry, false, false, stop.Token, new RemovalChecks.ProgressSink(status =>
            {
                if (status.Contains("已处理")) stop.Cancel();
            }));
            Check(partial.Disposal == FileDisposal.Recycle && partial.Cancelled &&
                partial.Folders == 1 && partial.Files == 0 && partial.Failed == 0 &&
                !Directory.Exists(empty) && File.Exists(keep) && File.Exists(remove), "Stop between selected items");
        }
        foreach (var disposal in new[] { FileDisposal.Recycle, FileDisposal.Permanent })
        {
            if (disposal == FileDisposal.Permanent) remove = Path.Combine(nested, $"remove.{Guid.NewGuid():N}");
            Check(!RecycleChecks.ContainsFixture(remove), "Test file must be absent from the Recycle Bin before cleanup");
            Directory.CreateDirectory(empty);
            Directory.CreateDirectory(filled);
            File.WriteAllText(remove, "remove");
            File.WriteAllText(modified, "initial");
            tree = ResidualNode.Build(name, [directory], default, out skipped);
            Check(skipped == 0, "Incomplete test snapshot");
            tree.Selected = true;
            tree.Selection().Single(n => n.Display == keep).Selected = false;
            File.AppendAllText(modified, " changed");
            // This directory was empty when selected. Never remove a new child as part of its parent.
            File.WriteAllText(later, "created after scan");
            var result = tree.Clean(entry, false, false, default, disposal: disposal);
            Check(result.Disposal == disposal && !result.Cancelled && result.Files == 1 && result.Folders == 1 &&
                result.Failed == 2 && !Directory.Exists(empty) && !File.Exists(remove) &&
                result.ToString().Contains(disposal == FileDisposal.Recycle ? "已移至回收站" : "已永久删除"),
                $"Selective cleanup ({disposal}): {result}");
            Check(RecycleChecks.ContainsFixture(remove) == (disposal == FileDisposal.Recycle),
                $"Unexpected Shell Recycle Bin state after {disposal}");
            Check(File.ReadAllText(keep) == "preserve" && File.ReadAllText(modified) == "initial changed" &&
                File.ReadAllText(later) == "created after scan", $"Unselected, changed and new files preserved ({disposal})");
            File.Delete(later);
        }
        using (var registration = Registry.CurrentUser.CreateSubKey(keyPath))
        {
            registration.SetValue("Marker", id);
            registration.SetValue("DisplayName", name);
            registration.SetValue("InstallLocation", location);
            registration.SetValue("UninstallString", $"\"{TestEnvironment.ProcessPath}\" --fixture {id} hang");
        }
        var hanging = Inventory.Desktop().Single(x => x.Name == name);
        var started = new TaskCompletionSource<UninstallerWait>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool cleared = false;
        var pending = Removal.Execute(hanging, false, default, waiting: handle =>
        {
            if (handle == null) cleared = true;
            else started.TrySetResult(handle);
        });
        var child = await started.Task.WithTimeout(TimeSpan.FromSeconds(8));
        for (int i = 0; i < 80 && Removal.StillRegistered(entry.Identity); i++) await Task.Delay(100);
        Check(!Removal.StillRegistered(entry.Identity) && !pending.IsCompleted && child.Id != TestEnvironment.ProcessId &&
              child.Executable.Equals(TestEnvironment.ProcessPath, StringComparison.OrdinalIgnoreCase), "Only our waiting fixture");
        child.End();
        var ended = await pending.WithTimeout(TimeSpan.FromSeconds(8));
        Check(child.Forced && cleared && ended.Verified && ended.Message.Contains("强制结束"), "Force-end then verify: " + ended.Message);
        using (var registration = Registry.CurrentUser.CreateSubKey(keyPath))
        {
            registration.SetValue("Marker", id);
            registration.SetValue("DisplayName", name);
            registration.SetValue("InstallLocation", location);
            registration.SetValue("UninstallString", $"\"{TestEnvironment.ProcessPath}\" --fixture {id} nonzero");
        }
        var launcher = Inventory.Desktop().Single(x => x.Name == name);
        var inconclusive = await Removal.Execute(launcher, false, default);
        Check(inconclusive.Status == RemovalStatus.Unconfirmed && inconclusive.Stop && inconclusive.Recheck &&
            Removal.StillRegistered(entry.Identity), "Nonzero launch with registration retained must stay read-only");
        using (var registration = Registry.CurrentUser.OpenSubKey(keyPath, true))
            registration!.SetValue("UninstallString", $"\"{TestEnvironment.ProcessPath}\" --fixture {id} worker-launcher");
        launcher = Inventory.Desktop().Single(x => x.Name == name);
        var workerWait = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var work = Removal.Execute(launcher, false, default, new RemovalChecks.ProgressSink(message =>
        {
            if (message.Contains("卸载相关进程")) workerWait.TrySetResult(true);
        }));
        await workerWait.Task.WithTimeout(TimeSpan.FromSeconds(12));
        for (int i = 0; i < 50 && Removal.StillRegistered(entry.Identity); i++) await Task.Delay(100);
        Check(!Removal.StillRegistered(entry.Identity) && !work.IsCompleted, "Wait for live child after registration removal");
        var completed = await work.WithTimeout(TimeSpan.FromSeconds(12));
        Check(completed.Verified && completed.Message.Contains("42") && !completed.Recheck &&
            !Removal.StillRegistered(entry.Identity), "Worker exited after removing registration");
        Console.WriteLine("Integration passed: alias matching, scan stages, Recycle Bin and permanent deletion, invalid mode, cancellation, changed files, registry recovery, delayed, hung and nonzero launcher fixtures.");
    }
    finally
    {
        Registry.CurrentUser.DeleteSubKey(keyPath, false);
        Registry.CurrentUser.DeleteSubKey(settingsKey, false);
        Registry.CurrentUser.DeleteSubKey(settings32, false);
        Registry.CurrentUser.DeleteSubKey(@"Software\" + RegistryResidue.User32 + backup, false);
        using (var layers = Registry.CurrentUser.OpenSubKey(@"Software\" + RegistryResidue.Layers, true))
        {
            layers?.DeleteValue(fakeExe, false);
            layers?.DeleteValue(otherExe, false);
        }
        Registry.CurrentUser.DeleteSubKey(@"Software\" + backup, false);
        notifications.DeleteValue(association, false);
        notifications.DeleteValue(siblingValue, false);
        File.Delete(fakeExe);
        if (Directory.Exists(updater)) Directory.Delete(updater);
        if (Directory.Exists(similar)) Directory.Delete(similar);
        foreach (var file in new[] { keep, remove, modified, later }) if (File.Exists(file)) File.Delete(file);
        if (Directory.Exists(filled)) Directory.Delete(filled);
        if (Directory.Exists(nested)) Directory.Delete(nested);
        if (Directory.Exists(empty)) Directory.Delete(empty);
        if (Directory.Exists(location)) Directory.Delete(location);
        var sibling = Path.Combine(Path.GetDirectoryName(location)!, backup);
        if (Directory.Exists(sibling)) Directory.Delete(sibling);
    }
}
if (!args.Contains("--live")) return;
for (int run = 1; run <= 3; run++)
{
    var watch = Stopwatch.StartNew();
    long desktopMs = 0, packagedMs = 0;
    var desktop = Task.Run(() => { var list = Inventory.DesktopForDisplay(); desktopMs = watch.ElapsedMilliseconds; return list; });
    var packaged = Task.Run(() => { var list = Inventory.Packaged(); packagedMs = watch.ElapsedMilliseconds; return list; });
    await Task.WhenAll(desktop, packaged);
    watch.Stop();
    var items = (await desktop).Concat(await packaged).ToList();
    Check(items.Count > 0, "Empty inventory");
    Check(items.All(x => !string.IsNullOrWhiteSpace(x.Name) && !string.IsNullOrWhiteSpace(x.Identity)), "Required fields");
    Check(items.Select(x => x.Identity).Distinct(StringComparer.OrdinalIgnoreCase).Count() == items.Count, "Duplicate identity");
    if (run == 1)
    {
        var visible = items.Where(a => a.In(Section.All)).ToArray();
        var icons = await Task.WhenAll(visible.Select(Icons.LoadAsync));
        Console.WriteLine($"Icons {icons.Count(i => i != null)}/{visible.Length}, maintenance {visible.Count(a => Removal.ChangeCommand(a) != null)}");
        Console.WriteLine($"Dates: {visible.Count(a => a.Installed != default)} of {visible.Length}, Windows Shell {visible.Count(a => a.WindowsDate)}");
        foreach (var item in visible.Where(a => a.Name == "iTunes" && a.ProductCode != Guid.Empty))
            Console.WriteLine($"iTunes: quiet verb={Removal.DesktopCommand(item, true).Verb}, modify={Removal.ChangeCommand(item)?.Arguments}, icon={await Icons.LoadAsync(item) != null}");
    }
    int Count(Section section) => items.Count(x => x.In(section));
    Check(Count(Section.All) == Count(Section.Desktop) + Count(Section.Packaged) + Count(Section.Steam), "Source totals");
    Check(Count(Section.All) + Count(Section.System) == items.Count, "Component totals");
    Console.WriteLine($"Run {run}: {watch.ElapsedMilliseconds} ms, desktop {Count(Section.Desktop)} ({desktopMs} ms), packaged {Count(Section.Packaged)} ({packagedMs} ms), Steam games {Count(Section.Steam)}, hidden {Count(Section.System)}");
}

internal static class TestEnvironment
{
    internal static readonly string ProcessPath;
    internal static readonly int ProcessId;

    static TestEnvironment()
    {
        using var process = Process.GetCurrentProcess();
        ProcessId = process.Id;
        ProcessPath = process.MainModule?.FileName ?? throw new InvalidOperationException("No fixture executable");
    }

    internal static DirectoryInfo TempFolder(string prefix) =>
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N")));

    internal static async Task<T> WithTimeout<T>(this Task<T> operation, TimeSpan timeout)
    {
#if NETFRAMEWORK
        using var timer = new CancellationTokenSource();
        if (await Task.WhenAny(operation, Task.Delay(timeout, timer.Token)) != operation)
            throw new TimeoutException($"Fixture exceeded {timeout}.");
        timer.Cancel();
        return await operation;
#else
        return await operation.WaitAsync(timeout);
#endif
    }
}
