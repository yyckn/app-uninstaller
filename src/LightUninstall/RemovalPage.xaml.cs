using System.Windows.Controls;
using System.Windows;

namespace LightUninstall;

public partial class RemovalPage : UserControl
{
    private readonly InstalledApp[] apps;
    private readonly HashSet<string> quietTargets = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool force;
    private readonly LogItem? history;
    internal bool FromHistory => history != null;
    private readonly CancellationTokenSource stop = new();
    private IReadOnlyList<(InstalledApp App, ResidualNode Tree)> reviews = [];
    private UninstallerWait? waiting;
    private bool confirmingEnd;
    internal event Action? DismissEndConfirmation;
    private readonly Func<string, string, string, Task<bool>> confirm;
    internal event Action? StateChanged;
    internal event Action? TitleChanged;
    internal string Title
    {
        get;
        private set { field = value; TitleChanged?.Invoke(); }
    } = "";
    internal event Action? ReturnRequested;
    internal bool Busy
    {
        get;
        private set { field = value; StateChanged?.Invoke(); }
    }
    internal bool Started { get; private set; }

    internal RemovalPage(InstalledApp[] targets, bool forceReview, Func<string, string, string, Task<bool>> confirm)
    {
        InitializeComponent();
        this.confirm = confirm;
        apps = targets;
        force = forceReview;
        Title = force ? "扫描残留" : $"卸载 {apps.Length} 个应用？";
        Prompt.Text = force ? "仅用于卸载程序损坏的桌面应用。跳过官方卸载会导致软件无法运行，安装登记和服务仍可能保留。"
            : "将按顺序调用下列卸载方式。请先保存工作，卸载可能删除本地数据。官方卸载操作无法通过轻卸撤销。";
        Targets.ItemsSource = apps;
        if (!force)
            foreach (var app in apps.Where(a => a.SupportsQuiet))
            {
                try { _ = Removal.DesktopCommand(app, true); quietTargets.Add(app.Identity); }
                catch (Exception) { /* An unavailable quiet command must not replace the normal one. */ }
            }
        Quiet.Visibility = quietTargets.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Quiet.IsChecked = quietTargets.Count > 0;
        if (force || !apps.Any(a => a.IsDesktop)) ScanHint.Visibility = Visibility.Collapsed;
        if (!apps.Any(a => a.IsDesktop)) Deep.Visibility = Visibility.Collapsed;
        if (force) Run.Content = "开始扫描";
        else if (apps.Any(a => a.QuietOnly && !quietTargets.Contains(a.Identity)))
        {
            Run.IsEnabled = false;
            Message.Text = "所选应用中有不可用的静默卸载命令，请返回列表重新选择。";
        }
        else if (apps.Any(a => a.QuietOnly))
        {
            Quiet.Checked += (_, _) => { Run.IsEnabled = true; Message.Text = ""; };
            Quiet.Unchecked += (_, _) =>
            {
                Run.IsEnabled = false;
                Message.Text = "所选应用中有仅支持静默卸载的项目，请勾选静默卸载或返回重新选择。";
            };
        }
        Progress.Maximum = apps.Length;
    }

    internal RemovalPage(LogItem item, Func<string, string, string, Task<bool>> confirm)
    {
        InitializeComponent();
        this.confirm = confirm;
        history = item;
        apps = item.Source == null ? [] : [item.Source.ForReview(item.App)];
        Title = "补扫残留";
        Prompt.Text = item.Source == null
            ? "旧记录只保存了应用名称。将核对同名安装登记，并列出可能相关的目录和设置项，仅供查看。"
            : "将重新核验安装登记，确认已移除后扫描残留。此操作不会再次启动卸载程序。";
        Targets.Visibility = Visibility.Collapsed;
        Results.Visibility = Visibility.Visible;
        Report.Text = $"{item.App}\n{item.Date}  ·  {item.Result}";
        Quiet.Visibility = Visibility.Collapsed;
        ScanHint.Text = "默认执行标准扫描。";
        if (item.Source == null) ScanHint.Visibility = Deep.Visibility = Visibility.Collapsed;
        Run.Content = "开始扫描";
        Progress.Maximum = 1;
    }

    private void CancelClick(object sender, RoutedEventArgs e)
    {
        if (!Busy && Candidates.Visibility == Visibility.Visible && reviews.Count > 0)
        {
            Candidates.Visibility = Visibility.Collapsed;
            ReportView.Visibility = Visibility.Visible;
            Report.Text += "已跳过残留清理。";
            Finish();
            return;
        }
        if (!Busy) { ReturnRequested?.Invoke(); return; }
        stop.Cancel();
        EndProcess.Visibility = Visibility.Collapsed;
        Cancel.IsEnabled = false;
        Message.Text = reviews.Count > 0 ? "正在停止清理，已处理的项目不会自动恢复。" :
            "已停止队列。已启动的外部卸载程序可能仍在运行。";
    }

    private void SetWaiting(UninstallerWait? handle)
    {
        waiting = handle;
        EndProcess.Visibility = handle != null && !stop.IsCancellationRequested ? Visibility.Visible : Visibility.Collapsed;
        if (handle == null && confirmingEnd) DismissEndConfirmation?.Invoke();
    }

    private async void EndProcessClick(object sender, RoutedEventArgs e)
    {
        if (waiting is not { } handle || confirmingEnd || stop.IsCancellationRequested) return;
        confirmingEnd = true;
        bool accepted = await confirm("强制结束卸载进程？",
            $"仅当卸载已完成、卸载程序仍未退出时使用。强制结束可能导致卸载不完整或数据损坏。\n\n{handle.Executable}\n进程 ID  {handle.Id}",
            "强制结束");
        confirmingEnd = false;
        if (!accepted || waiting != handle || stop.IsCancellationRequested) return;
        try
        {
            handle.End();
            EndProcess.Visibility = Visibility.Collapsed;
            Message.Text = "正在等待进程退出…";
        }
        catch (Exception ex) { Message.Text = $"无法结束卸载进程。{ex.Message}"; }
    }

    private async Task PreviewAsync(InstalledApp app, bool deep)
    {
        Title = "正在扫描";
        Message.Text = "卸载程序已退出，正在扫描残留并核验安装登记…";
        try
        {
            var tree = await Task.Run(() => ResidualNode.Build(app.Name,
                Recovery.Scan(app, false, deep, preview: true, token: stop.Token), stop.Token, out _), stop.Token);
            if (tree.Children.Count == 0 || stop.IsCancellationRequested) return;
            Prompt.Text = "安装登记仍在，以下项目仅供查看。确认卸载完成后将自动重新扫描。";
            Candidates.Tag = false;
            Candidates.ItemsSource = new[] { tree };
            Candidates.Visibility = Visibility.Visible;
            ReportView.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Report.Text += $"预览失败。{ex.Message}\n"; }
    }

    internal void ShowReview(IReadOnlyList<(InstalledApp App, ResidualNode Tree)> trees, int skipped)
    {
        reviews = trees;
        Started = true;
        Busy = false;
        Body.VerticalAlignment = VerticalAlignment.Stretch;
        Options.Visibility = Targets.Visibility = Visibility.Collapsed;
        Results.Visibility = Visibility.Visible;
        Title = "清理卸载残留";
        int actionable = trees.Sum(t => t.Tree.Children.Where(c => c.CanSelect).Sum(c => c.Children.Count));
        int notes = trees.Sum(t => t.Tree.Children.Where(c => !c.CanSelect).Sum(c => c.Children.Count));
        Prompt.Text = $"发现 {actionable} 个可选项目，{notes} 条只读线索。请核对个人设置、存档及共享文件。";
        Candidates.Tag = true;
        Candidates.ItemsSource = reviews.Select(x => x.Tree).ToList();
        Candidates.Visibility = Visibility.Visible;
        ReportView.Visibility = Progress.Visibility = Visibility.Collapsed;
        Message.Text = (skipped > 0 ? "部分路径无法安全展开，已跳过。" : "") +
            "文件优先移至回收站，注册表项将隔离，可从历史记录恢复。";
        foreach (var (_, tree) in reviews) tree.SelectionChanged += UpdateSelection;
        UpdateSelection();
        Cancel.Content = actionable > 0 ? "跳过" : "完成";
    }

    private void UpdateSelection()
    {
        int count = reviews.Sum(x => x.Tree.Selection().Count());
        Run.IsEnabled = count > 0;
        Run.Content = count == 0 ? "清理所选" : $"清理所选 ({count})";
    }

    private async Task DeleteSelectedAsync()
    {
        var targets = reviews.Where(x => x.Tree.Selected != false).ToList();
        var selected = targets.SelectMany(x => x.Tree.Selection()).ToList();
        if (selected.Count == 0) { Message.Text = "请先勾选要清理的项目。"; return; }
        int files = selected.Count(n => n.Kind == ResidualKind.File);
        int folders = selected.Count(n => n.Kind == ResidualKind.Folder);
        int keys = selected.Count - files - folders;
        var summary = $"删除 {files} 个文件、{folders} 个文件夹，隔离 {keys} 个注册表项。\n" +
            "只删除空文件夹。文件将交给 Windows 回收，可能无法恢复。注册表项可在历史记录中恢复。\n\n" +
            string.Join("\n", selected.Take(12).Select(n => n.Display)) +
            (selected.Count > 12 ? $"\n另有 {selected.Count - 12} 项" : "");
        if (!await confirm("确认清理所选残留？", summary, "确认清理")) return;
        Busy = true;
        Title = "正在清理";
        Prompt.Text = "正在重新核对路径和安装登记。";
        Candidates.Visibility = Run.Visibility = Visibility.Collapsed;
        ReportView.Visibility = Visibility.Visible;
        Cancel.Content = "停止清理";
        bool deep = Deep.IsChecked == true;
        foreach (var (app, tree) in targets)
        {
            if (stop.IsCancellationRequested) break;
            Message.Text = app.Name;
            try
            {
                var result = await Task.Run(() => tree.Clean(app, force, deep, stop.Token));
                Log(app.Name, result.ToString());
                if (result.Cancelled) break;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception ex) { Log(app.Name, $"清理失败。{ex.Message}"); }
        }
        Finish();
    }

    private void Log(string name, string result, ScanSource? source = null)
    {
        Report.Text += $"{name}  ·  {result}\n";
        try { Recovery.Record(new(DateTime.Now, name, result, Source: source)); }
        catch (Exception ex) { Report.Text += $"无法保存历史记录。{ex.Message}\n"; }
    }

    private async void RunClick(object sender, RoutedEventArgs e)
    {
        if (Busy) return;
        if (Started)
        {
            await DeleteSelectedAsync();
            return;
        }

        Started = Busy = true;
        Run.IsEnabled = false;
        Cancel.Content = "停止队列";
        bool silent = Quiet.IsChecked == true;
        bool deep = Deep.IsChecked == true;
        var scanned = new List<(InstalledApp App, ResidualNode Tree)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int skipped = 0;
        Body.VerticalAlignment = VerticalAlignment.Stretch;
        Options.Visibility = Targets.Visibility = Visibility.Collapsed;
        Results.Visibility = Visibility.Visible;
        Progress.Visibility = Visibility.Visible;
        Title = force || FromHistory ? "正在扫描" : "正在卸载";
        Prompt.Text = force || FromHistory ? "正在检查可供复核的项目。" : "停止队列不会强行结束已启动的卸载程序。";
        Report.Text = "";
        if (history is { Source: null })
        {
            try
            {
                var matches = await Task.Run(() => Recovery.LegacyMatches(history.App));
                Progress.Value = 1;
                Report.Text = $"{history.App}  ·  未检测到同名安装登记。\n\n" + (matches.Count == 0
                    ? "未发现名称匹配的残留。"
                    : $"以下 {matches.Count} 个名称匹配的项目仅供参考，旧记录无法确认归属。\n" + string.Join("\n", matches));
            }
            catch (Exception ex) { Report.Text = ex.Message; }
            Finish();
            return;
        }
        foreach (var target in apps)
        {
            if (stop.IsCancellationRequested) break;
            var app = target.IsDesktop && !FromHistory ? await Task.Run(() => ScanProfile.Capture(target)) : target;
            if (stop.IsCancellationRequested) break;
            var label = $"{Progress.Value + 1} / {apps.Length}    {app.Name}";
            Message.Text = label + (app.IsSteam ? "    请在 Steam 中确认" : "");
            var progress = new Progress<string>(status =>
            {
                if (Busy && !stop.IsCancellationRequested) Message.Text = label + "    " + status;
            });
            Outcome result;
            if (force) result = new("手动扫描");
            else if (FromHistory)
            {
                try
                {
                    result = await Task.Run(() => Removal.RegistrationGone(app))
                        ? new("复查通过，未检测到安装登记", Verified: true)
                        : new("仍检测到安装登记，暂不扫描。请核实是否已卸载。", Stop: true);
                }
                catch (Exception ex) { result = new($"核验失败。{ex.Message}", Stop: true); }
            }
            else
            {
                if (Title != "正在卸载") Title = "正在卸载";
                result = await Task.Run(() => Removal.Execute(app, silent && quietTargets.Contains(app.Identity), stop.Token, progress,
                    handle => Dispatcher.Invoke(() => SetWaiting(handle)),
                    () => Dispatcher.InvokeAsync(() => PreviewAsync(app, deep)).Task.Unwrap()));
            }
            var source = app.IsDesktop && !FromHistory && (result.Recheck || result.Verified)
                ? new ScanSource(app.Identity, app.Publisher, app.Location, app.ExecutableNames) : null;
            // A read-only rescan should not append a second uninstall entry to history.
            if (FromHistory) Report.Text += $"{app.Name}  ·  {result.Message}\n";
            else Log(app.Name, result.Message, source);
            Progress.Value++;
            if (Candidates.Visibility == Visibility.Visible)
            {
                if (result.Recheck && scanned.Count == 0 && !stop.IsCancellationRequested)
                {
                    Finish();
                    Title = "残留预览";
                    Prompt.Text = result.Message;
                    Message.Text = "未确认卸载完成，仅供查看。可稍后从历史记录补扫。";
                    return;
                }
                Candidates.ItemsSource = null;
                Candidates.Visibility = Visibility.Collapsed;
                ReportView.Visibility = Visibility.Visible;
                Prompt.Text = "停止队列不会强行结束已启动的卸载程序。";
            }
            if (stop.IsCancellationRequested || result.Stop) break;
            if (app.IsDesktop && (force || result.Verified))
            {
                try
                {
                    if (Title != "正在扫描") Title = "正在扫描";
                    Message.Text = label + (deep ? "    正在深度扫描残留…" : "    正在执行标准扫描…");
                    var tree = await Task.Run(() =>
                    {
                        var found = Recovery.Scan(app, force, deep, token: stop.Token).Where(item => seen.Add(item.Display));
                        var root = ResidualNode.Build(app.Name, found, stop.Token, out var omitted);
                        skipped += omitted;
                        return root;
                    }, stop.Token);
                    if (tree.Children.Count > 0) scanned.Add((app, tree));
                    else if (!force) Report.Text += "未发现符合条件的残留。\n";
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    if (FromHistory) Report.Text += $"扫描失败。{ex.Message}\n";
                    else Log(app.Name, $"扫描失败。{ex.Message}");
                }
            }
        }
        if (scanned.Count == 0 || stop.IsCancellationRequested)
        {
            if (force && scanned.Count == 0) Report.Text += "没有找到可安全清理的项目。";
            if (skipped > 0) Report.Text += "部分路径无法安全展开，已跳过。";
            Finish();
            return;
        }
        ShowReview(scanned, skipped);
    }

    private void Finish()
    {
        Busy = false;
        Title = stop.IsCancellationRequested ? (reviews.Count > 0 ? "已停止清理" : "已停止等待") : "操作结果";
        Prompt.Text = FromHistory ? "本次补扫未启动卸载程序。" :
            $"已处理 {(int)Progress.Value} / {apps.Length} 项。返回后将刷新列表。";
        Message.Text = "";
        Progress.Visibility = Run.Visibility = Visibility.Collapsed;
        Cancel.IsEnabled = true;
        Cancel.Content = FromHistory ? "返回历史记录" : "返回列表";
    }
}
