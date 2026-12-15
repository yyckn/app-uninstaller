using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Klocman.Tools;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace LightUninstall;

internal enum RemovalStatus { Verified, Cancelled, Failed, RestartRequired, Unconfirmed }

internal sealed record Outcome(string Message, RemovalStatus Status = RemovalStatus.Failed, bool Stop = false, bool Recheck = false)
{
    internal bool Verified => Status == RemovalStatus.Verified;

    internal static string Summary(IReadOnlyCollection<Outcome> results, int total)
    {
        var parts = new List<string>();
        foreach (var status in Enum.GetValues<RemovalStatus>())
        {
            int count = results.Count(result => result.Status == status);
            if (count == 0) continue;
            string label = status switch
            {
                RemovalStatus.Verified => "已卸载",
                RemovalStatus.Cancelled => "已取消",
                RemovalStatus.Failed => "失败",
                RemovalStatus.RestartRequired => "需重启",
                _ => "待核实"
            };
            parts.Add($"{label} {count} 项");
        }
        if (total > results.Count) parts.Add($"未执行 {total - results.Count} 项");
        return string.Join("，", parts) + "。";
    }
}

// The lifetime of this reference is bounded by the wait for this particular launch.
// Never look up a process by name or PID, or terminate a shared installer service.
internal sealed class UninstallerWait(Process process, string executable)
{
    public string Executable => executable;
    public int Id => process.Id;
    public bool Forced { get; private set; }

    internal void End()
    {
        if (Forced || process.HasExited) return;
        process.Kill(entireProcessTree: false);
        Forced = true;
    }
}

internal static class Removal
{
    internal static bool CanEnd(InstalledApp app, string path) =>
        app.CanReview && app.CanUninstall &&
        SteamCatalog.Local(path) && !Path.GetFullPath(path).StartsWith(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase) &&
        Path.GetFileNameWithoutExtension(path).ToLowerInvariant() is not
            ("msiexec" or "steam" or "explorer" or "rundll32" or "svchost" or "dllhost");

    internal static ProcessStartInfo DesktopCommand(InstalledApp app, bool quiet)
    {
        if (!app.CanUninstall || !app.IsDesktop || (quiet && !app.SupportsQuiet))
            throw new InvalidOperationException("该条目不支持所选卸载方式。");
        if (app.ProductCode != Guid.Empty)
        {
            string options = quiet ? "/qn" : "";
            return new(Path.Combine(Environment.SystemDirectory, "msiexec.exe"),
                $"/x {app.ProductCode:B} {options} /norestart")
            {
                UseShellExecute = true,
                Verb = quiet && app.Identity.StartsWith(@"HKEY_LOCAL_MACHINE\", StringComparison.OrdinalIgnoreCase)
                    ? "runas" : ""
            };
        }

        if (app.Kind == "Windows Installer (MSI)")
            throw new InvalidOperationException("MSI 产品编号未通过本机验证，请使用系统设置。");
        var command = quiet ? app.QuietCommand : app.Command;
        if (string.IsNullOrWhiteSpace(command))
            throw new InvalidOperationException("该软件仅提供静默卸载。请明确选择静默卸载。");
        return RegisteredProgram(command);
    }

    internal static ProcessStartInfo? ChangeCommand(InstalledApp app)
    {
        if (!app.IsDesktop || !app.CanUninstall || string.IsNullOrWhiteSpace(app.ModifyCommand)) return null;
        if (app.ProductCode != Guid.Empty)
        {
            // Only use the verified product code. Never pass arbitrary registry arguments to msiexec.
            var match = System.Text.RegularExpressions.Regex.Match(app.ModifyCommand,
                """(?i)^"?(?:[^"]*\\)?msiexec(?:\.exe)?"?\s+/i\s*(\{[0-9a-f-]{36}\})$""");
            if (!match.Success || !Guid.TryParse(match.Groups[1].Value, out var id) || id != app.ProductCode) return null;
            return new(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), $"/i {id:B}") { UseShellExecute = true };
        }
        if (app.Kind == "Windows Installer (MSI)" ||
            app.ModifyCommand.Equals(app.Command, StringComparison.OrdinalIgnoreCase) ||
            app.ModifyCommand.Equals(app.QuietCommand, StringComparison.OrdinalIgnoreCase)) return null;
        try { return RegisteredProgram(app.ModifyCommand); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }

    private static ProcessStartInfo RegisteredProgram(string command)
    {
        if (!ProcessStartCommand.TryParse(command, out var parsed))
            throw new InvalidOperationException("无法解析已登记的卸载命令。");
        var path = Environment.ExpandEnvironmentVariables(parsed.FileName);
        if (!SteamCatalog.Local(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(path)) throw new FileNotFoundException("未找到可用的本地卸载程序。请检查安装记录或使用强制清理。");
        string exe = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        if (exe is "cmd" or "powershell" or "pwsh" or "wscript" or "cscript" or "mshta" or "msiexec")
            throw new InvalidOperationException("无法安全确认该脚本或安装包，已停止。");
        return new(path, parsed.Arguments) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path)! };
    }

    internal static Outcome ExitStatus(int code) => code switch
    {
        0 => new("等待核实", RemovalStatus.Unconfirmed),
        1223 or 1602 => new("已取消", RemovalStatus.Cancelled),
        3010 or 1641 => new("需要重启，暂不清理", RemovalStatus.RestartRequired, Stop: true),
        _ => new($"卸载程序返回 {code}，暂不清理")
    };

    internal static bool StillRegistered(string identity)
    {
        var parts = identity.Split('\\', 2);
        var hive = parts[0] switch
        {
            "HKEY_CURRENT_USER" => Registry.CurrentUser,
            "HKEY_LOCAL_MACHINE" => Registry.LocalMachine,
            _ => throw new InvalidOperationException("无法确认登记来源。")
        };
        using var entry = hive.OpenSubKey(parts[1]);
        return entry != null;
    }

    internal static bool RegistrationGone(InstalledApp app)
    {
        if (StillRegistered(app.Identity)) return false;
        return !Inventory.Desktop().Any(x =>
            x.Identity.Equals(app.Identity, StringComparison.OrdinalIgnoreCase) ||
            x.Name.Equals(app.Name, StringComparison.OrdinalIgnoreCase));
    }

    internal static async Task<Outcome> WaitForRegistrationAsync(InstalledApp app, CancellationToken stop,
        IProgress<string>? progress, TimeSpan timeout)
    {
        // A launcher can return success while another process is still uninstalling.
        // Poll the original key cheaply, then check the inventory before allowing a scan.
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            stop.ThrowIfCancellationRequested();
            if (RegistrationGone(app))
                return new("已卸载，登记已移除", RemovalStatus.Verified);
            var remaining = timeout - elapsed.Elapsed;
            if (remaining <= TimeSpan.Zero)
                return new("仍检测到安装登记，尚未确认卸载结果。可稍后在历史记录中重新核验并扫描。",
                    RemovalStatus.Unconfirmed, Stop: true, Recheck: true);
            progress?.Report($"正在等待卸载登记更新，最多再等 {Math.Ceiling(remaining.TotalSeconds)} 秒");
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(remaining.TotalMilliseconds, 1000)), stop);
        }
    }

    internal static async Task<Outcome> Execute(InstalledApp app, bool quiet, CancellationToken stop,
        IProgress<string>? progress = null, Action<UninstallerWait?>? waiting = null, Func<Task>? preview = null)
    {
        try
        {
            stop.ThrowIfCancellationRequested();
            if (!app.CanUninstall) return new("受保护或无法卸载");
            var list = app.IsPackaged ? Inventory.Packaged() : Inventory.Desktop();
            var current = list.SingleOrDefault(x => x.Identity == app.Identity);
            if (current == null || !current.CanUninstall || current.Name != app.Name ||
                current.Publisher != app.Publisher || current.Location != app.Location || current.Version != app.Version ||
                current.ProductCode != app.ProductCode || current.Command != app.Command ||
                current.QuietCommand != app.QuietCommand || current.Manifest != app.Manifest ||
                current.SteamId != app.SteamId)
                return new("登记信息已变化，请刷新后重试");
            stop.ThrowIfCancellationRequested();

            if (app.IsPackaged)
            {
                var pm = new PackageManager();
                var result = await pm.RemovePackageAsync(app.Identity);
                if (result.ExtendedErrorCode != null) return new($"移除失败。{result.ErrorText}");
                if (pm.FindPackagesForUser("").Any(p => p.Id.FullName == app.Identity))
                    return new("应用包仍在系统中");
                return new("已从当前用户移除", RemovalStatus.Verified);
            }
            if (app.IsSteam)
            {
                var client = SteamCatalog.Roots().Select(root => Path.Combine(root, "steam.exe")).FirstOrDefault(File.Exists);
                if (client == null) return new("未找到 Steam 客户端");
                using var steam = Process.Start(new ProcessStartInfo(client, $"steam://uninstall/{app.SteamId}")
                    { UseShellExecute = true });
                // Steam can hand off to an already running client. Its launcher exit is not a result.
                for (var i = 0; i < 60; i++)
                {
                    await Task.Delay(1000, stop);
                    bool gone = app.Manifest != "" ? !File.Exists(app.Manifest) : !StillRegistered(app.Identity);
                    if (gone && !Inventory.Desktop().Any(x => x.SteamId == app.SteamId))
                        return new("Steam 已移除游戏", RemovalStatus.Verified);
                }
                return new("请在 Steam 中确认卸载，再刷新列表", RemovalStatus.Unconfirmed, Stop: true);
            }

            var command = DesktopCommand(app, quiet);
            using var process = Process.Start(command);
            try
            {
                bool forced = false;
                if (process != null)
                {
                    var handle = waiting != null && CanEnd(app, command.FileName)
                        ? new UninstallerWait(process, command.FileName) : null;
                    try
                    {
                        if (handle != null) waiting!(handle);
                        await process.WaitForExitAsync(stop);
                    }
                    finally { if (handle != null) waiting!(null); }
                    forced = handle?.Forced == true;
                    if (!forced && process.ExitCode != 0)
                    {
                        var code = process.ExitCode;
                        if (code == 1603 && app.ProductCode != Guid.Empty)
                            return new(quiet ? "Windows Installer 卸载失败（1603），暂不清理。请取消静默卸载后重试，查看安装程序提示。"
                                : "Windows Installer 卸载失败（1603），暂不清理。请检查管理员权限和安装程序日志。");
                        if (code is 1223 or 1602 or 3010 or 1641 || !app.CanReview) return ExitStatus(code);
                        // A worker can finish while the read-only preview is being collected.
                        if (preview != null && StillRegistered(app.Identity)) await preview();
                        stop.ThrowIfCancellationRequested();
                        if (RegistrationGone(app)) return new($"卸载程序返回 {code}，登记已移除", RemovalStatus.Verified);
                        return new($"卸载程序返回 {code}，未确认卸载完成。可稍后在历史记录中补扫。",
                            RemovalStatus.Unconfirmed, Stop: true, Recheck: true);
                    }
                }
                stop.ThrowIfCancellationRequested();
                // A launcher may hand off to a worker. Show a read-only tree while waiting
                // for the original registration to disappear, then take a fresh snapshot.
                if (process != null && preview != null && StillRegistered(app.Identity)) await preview();
                var outcome = await WaitForRegistrationAsync(app, stop, progress, TimeSpan.FromSeconds(90));
                return forced ? outcome with { Message = "已强制结束卸载进程。" + outcome.Message } : outcome;
            }
            catch (OperationCanceledException)
            {
                return new("已停止等待。可稍后在历史记录中重新核验并扫描。", RemovalStatus.Unconfirmed, Stop: true, Recheck: true);
            }
        }
        catch (OperationCanceledException) { return new("已停止等待，请复查系统状态", RemovalStatus.Unconfirmed, Stop: true); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return new("已取消授权", RemovalStatus.Cancelled); }
        catch (Exception ex) { return new($"未完成。{ex.Message}"); }
    }
}
