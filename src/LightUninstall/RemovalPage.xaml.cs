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
    private readonly List<Outcome> outcomes = [];
    private int scanFailures;
    private bool canClean;
    private bool hasFiles;
    private bool hasRegistry;
    private string skippedNotice = "";
    private string? reviewTitle;
    private bool ScanOnly => force || FromHistory;
    private string Summary => (ScanOnly ? "" : Outcome.Summary(outcomes, apps.Length)) +
        (scanFailures > 0 ? $"有 {scanFailures} 项未完成扫描。" : "");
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
            : "请先保存工作。软件自带的卸载程序可能直接删除数据，轻卸无法撤销。清理残留时可另选文件处理方式。";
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
            ? "旧记录只保存了应用名称，无法确认文件归属。本次仅查找同名目录和设置，不会删除内容。"
            : "将重新核验安装登记，确认已移除后扫描残留。此操作不会再次启动卸载程序。";
        Targets.Visibility = Visibility.Collapsed;
        Results.Visibility = Visibility.Visible;
        Report.Text = $"{item.App}\n{item.Date}  ·  {item.Result}";
        Quiet.Visibility = Visibility.Collapsed;
        ScanHint.Text = "将自动执行深度扫描。";
        if (item.Source == null) ScanHint.Visibility = Visibility.Collapsed;
        Run.Content = "开始扫描";
        Progress.Maximum = 1;
    }

    private void CancelClick(object sender, RoutedEventArgs e)
    {
        if (!Busy && Candidates.Visibility == Visibility.Visible && reviews.Count > 0)
        {
            Report.Text += canClean ? "已跳过残留清理。" : "未执行清理。";
            Finish();
            return;
        }
        if (!Busy) { ReturnRequested?.Invoke(); return; }
        stop.Cancel();
        EndProcess.Visibility = Visibility.Collapsed;
        Cancel.IsEnabled = false;
        Message.Text = reviews.Count > 0 ? "正在停止清理，已处理的项目不会自动恢复。" :
            ScanOnly ? "正在停止扫描…" :
            "已停止队列。已启动的外部卸载程序可能仍在运行。";
    }

    private void ViewReportClick(object sender, RoutedEventArgs e)
    {
        if (Busy || TryReturnToReview()) return;
        reviewTitle = Title;
        Title = "操作结果";
        ViewReport.Content = "返回残留";
        DisposalOptions.Visibility = Candidates.Visibility = Cancel.Visibility = Run.Visibility = Message.Visibility = Visibility.Collapsed;
        ReportView.Visibility = Visibility.Visible;
        ReportView.ScrollToTop();
    }

    internal bool TryReturnToReview()
    {
        if (reviewTitle == null) return false;
        Title = reviewTitle;
        reviewTitle = null;
        ViewReport.Content = "查看结果";
        Candidates.Visibility = Cancel.Visibility = Visibility.Visible;
        Message.ClearValue(VisibilityProperty);
        DisposalOptions.Visibility = hasFiles ? Visibility.Visible : Visibility.Collapsed;
        ReportView.Visibility = Visibility.Collapsed;
        Run.Visibility = canClean ? Visibility.Visible : Visibility.Collapsed;
        return true;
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

    private IProgress<string> Track(string label) => new Progress<string>(status =>
    {
        if (Busy && !stop.IsCancellationRequested) Message.Text = label + "    " + status;
    });

    private async Task PreviewAsync(InstalledApp app, IProgress<string> progress)
    {
        Title = "正在扫描";
        Progress.IsIndeterminate = true;
        Message.Text = "卸载程序已退出，正在扫描残留并核验安装登记…";
        try
        {
            var tree = await Task.Run(() => ResidualNode.Build(app.Name,
                Recovery.Scan(app, false, preview: true, token: stop.Token, progress: progress).Items, stop.Token, out _), stop.Token);
            if (tree.Children.Count == 0 || stop.IsCancellationRequested) return;
            Prompt.Text = "Windows 仍保留安装登记，卸载可能还在进行。确认登记移除后会自动重新扫描，再供你选择。";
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
        int actionable = trees.Sum(t => t.Tree.Children.Where(c => c.CanSelect).Sum(c => c.Children.Count));
        int notes = trees.Sum(t => t.Tree.Children.Where(c => !c.CanSelect).Sum(c => c.Children.Count));
        canClean = actionable > 0;
        Title = canClean ? "清理卸载残留" : "未发现可安全清理的残留";
        Prompt.Text = Summary + (canClean
            ? $"可清理 {actionable} 项，请核对个人设置和存档。" +
                (notes > 0 ? $"另有 {notes} 条相关记录已保护，展开可查看原因。" : "")
            : $"发现 {notes} 条相关记录，可能涉及其他应用或系统设置。下方列出了保留原因，可直接点击“完成”。");
        Candidates.Tag = true;
        Candidates.ItemsSource = reviews.Select(x => x.Tree).ToList();
        Candidates.Visibility = Visibility.Visible;
        ReportView.Visibility = Progress.Visibility = Visibility.Collapsed;
        var roots = trees.SelectMany(t => t.Tree.Children).SelectMany(group => group.Children);
        hasFiles = roots.Any(node => node.Kind is ResidualKind.File or ResidualKind.Folder);
        hasRegistry = roots.Any(node => node.Kind == ResidualKind.Registry);
        skippedNotice = skipped > 0 ? "部分路径无法安全展开，已跳过。" : "";
        // A permanent choice is intentionally scoped to this review only.
        RecycleChoice.IsChecked = true;
        DisposalOptions.Visibility = hasFiles ? Visibility.Visible : Visibility.Collapsed;
        UpdateDisposalHint();
        ViewReport.Visibility = Report.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Run.Visibility = canClean ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (_, tree) in reviews) tree.SelectionChanged += UpdateSelection;
        UpdateSelection();
        Cancel.Content = canClean ? "跳过" : "完成";
    }

    private void DisposalChanged(object sender, RoutedEventArgs e)
    {
        if (IsInitialized) UpdateDisposalHint();
    }

    private void UpdateDisposalHint()
    {
        var hint = !hasFiles ? "" : PermanentChoice.IsChecked == true
            ? "永久删除将跳过回收站，无法撤销。"
            : "无法回收的项目会跳过。";
        Message.Text = skippedNotice + hint + (hasRegistry ? "注册表项将隔离，可从历史记录恢复。" : "");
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
        bool permanent = files + folders > 0 && PermanentChoice.IsChecked == true;
        var disposal = permanent ? FileDisposal.Permanent : FileDisposal.Recycle;
        var action = permanent ? "永久删除" : "移至回收站";
        var summary = (files + folders == 0 ? "" : $"将 {files} 个文件、{folders} 个文件夹{action}。只处理空文件夹。\n" +
            (permanent ? "此操作无法撤销，文件不会进入回收站。\n" : "无法回收的项目会跳过，可在 Windows 回收站中查看已回收的项目。\n")) +
            (keys == 0 ? "" : $"隔离 {keys} 个注册表项，可从历史记录恢复。\n") + "\n" +
            string.Join("\n", selected.Take(12).Select(n => n.Display)) +
            (selected.Count > 12 ? $"\n另有 {selected.Count - 12} 项" : "");
        if (!await confirm(permanent ? "确认永久删除所选文件？" : "确认清理所选残留？", summary,
            permanent ? "永久删除" : "确认清理")) return;
        Busy = true;
        Title = "正在清理";
        Prompt.Text = "正在重新核对路径和安装登记。";
        DisposalOptions.Visibility = Candidates.Visibility = Run.Visibility = ViewReport.Visibility = Visibility.Collapsed;
        ReportView.Visibility = Progress.Visibility = Visibility.Visible;
        Progress.IsIndeterminate = true;
        Cancel.Content = "停止清理";
        foreach (var (app, tree) in targets)
        {
            if (stop.IsCancellationRequested) break;
            Message.Text = app.Name;
            var progress = Track(app.Name);
            try
            {
                var result = await Task.Run(() => tree.Clean(app, force, true, stop.Token, progress, disposal));
                Log(app.Name, result.ToString());
                if (result.Cancelled) { stop.Cancel(); break; }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception ex) { Log(app.Name, $"清理失败。{ex.Message}"); }
        }
        Finish();
        ReportView.ScrollToEnd();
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
            if (canClean && Candidates.Visibility == Visibility.Visible) await DeleteSelectedAsync();
            return;
        }

        Started = Busy = true;
        Run.IsEnabled = false;
        Cancel.Content = ScanOnly ? "停止扫描" : "停止队列";
        bool silent = Quiet.IsChecked == true;
        var scanned = new List<(InstalledApp App, ResidualNode Tree)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int skipped = 0;
        Body.VerticalAlignment = VerticalAlignment.Stretch;
        Options.Visibility = Targets.Visibility = Visibility.Collapsed;
        Results.Visibility = Visibility.Visible;
        Progress.Visibility = Visibility.Visible;
        Progress.IsIndeterminate = ScanOnly;
        Title = ScanOnly ? "正在扫描" : "正在卸载";
        Prompt.Text = ScanOnly ? "正在检查可供复核的项目。" : "停止队列不会强行结束已启动的卸载程序。";
        Report.Text = "";
        if (history is { Source: null })
        {
            try
            {
                Message.Text = "正在核对同名安装登记和常用目录…";
                var matches = await Task.Run(() => Recovery.LegacyMatches(history.App, stop.Token), stop.Token);
                Progress.Value = 1;
                Report.Text = $"{history.App}  ·  未检测到同名安装登记。\n\n" + (matches.Count == 0
                    ? "未发现名称匹配的残留。"
                    : $"以下 {matches.Count} 个名称匹配的项目仅供参考，旧记录无法确认归属。\n" + string.Join("\n", matches));
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { Report.Text = "已停止扫描。"; }
            catch (Exception ex) { Report.Text = ex.Message; }
            Finish();
            return;
        }
        foreach (var target in apps)
        {
            if (stop.IsCancellationRequested) break;
            Progress.IsIndeterminate = ScanOnly;
            var label = $"{outcomes.Count + 1} / {apps.Length}    {target.Name}";
            Message.Text = label + (target.IsSteam ? "    请在 Steam 中确认" : "    正在核对应用信息…");
            var progress = Track(label);
            var app = target.IsDesktop && !FromHistory ? await Task.Run(() => ScanProfile.Capture(target)) : target;
            if (stop.IsCancellationRequested) break;
            Outcome result;
            if (force) result = new("手动扫描");
            else if (FromHistory)
            {
                try
                {
                    result = await Task.Run(() => Removal.RegistrationGone(app))
                        ? new("复查通过，未检测到安装登记", RemovalStatus.Verified)
                        : new("仍检测到安装登记，暂不扫描。请核实是否已卸载。", Stop: true);
                }
                catch (Exception ex) { result = new($"核验失败。{ex.Message}", Stop: true); }
            }
            else
            {
                if (Title != "正在卸载") Title = "正在卸载";
                if (!app.IsSteam) Message.Text = label + "    正在卸载…";
                result = await Task.Run(() => Removal.Execute(app, silent && quietTargets.Contains(app.Identity), stop.Token, progress,
                    handle => Dispatcher.Invoke(() => SetWaiting(handle)),
                    () => Dispatcher.InvokeAsync(() => PreviewAsync(app, progress)).Task.Unwrap()));
                outcomes.Add(result);
            }
            var source = app.IsDesktop && !FromHistory && (result.Recheck || result.Verified)
                ? new ScanSource(app.Identity, app.Publisher, app.Location, app.ExecutableNames) : null;
            // A read-only rescan should not append a second uninstall entry to history.
            if (FromHistory) Report.Text += $"{app.Name}  ·  {result.Message}\n";
            else Log(app.Name, result.Message, source);
            if (Candidates.Visibility == Visibility.Visible)
            {
                if (result.Recheck && scanned.Count == 0 && !stop.IsCancellationRequested)
                {
                    AppendUnprocessed();
                    Busy = false;
                    Title = "残留预览";
                    Prompt.Text = Summary + result.Message;
                    Message.Text = "还无法确认卸载完成，暂不清理。请稍后在“历史记录”中选择“补扫残留”。";
                    Progress.Visibility = Run.Visibility = Visibility.Collapsed;
                    ViewReport.Visibility = Visibility.Visible;
                    Cancel.Content = "返回列表";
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
                    Progress.IsIndeterminate = true;
                    Message.Text = label + "    正在深度扫描残留…";
                    var (tree, blocked) = await Task.Run<(ResidualNode? Tree, string? Blocked)>(() =>
                    {
                        var scan = Recovery.Scan(app, force, token: stop.Token, progress: progress);
                        if (scan.BlockedReason != null) return (null, scan.BlockedReason);
                        progress.Report("正在整理残留列表…");
                        var root = ResidualNode.Build(app.Name, scan.Items, stop.Token, out var omitted, seen);
                        skipped += omitted;
                        return (root, null);
                    }, stop.Token);
                    if (tree == null)
                    {
                        scanFailures++;
                        Report.Text += $"已跳过扫描。{blocked}\n";
                    }
                    else if (tree.Children.Count > 0)
                    {
                        scanned.Add((app, tree));
                        Report.Text += tree.CanSelect ? "已找到可复核的残留。\n" : "仅发现受保护的相关记录，无可安全清理的项目。\n";
                    }
                    else Report.Text += "未发现符合条件的残留。\n";
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    scanFailures++;
                    if (FromHistory) Report.Text += $"扫描失败。{ex.Message}\n";
                    else Log(app.Name, $"扫描失败。{ex.Message}");
                }
            }
            Progress.Value = outcomes.Count;
        }
        AppendUnprocessed();
        if (scanned.Count == 0 || stop.IsCancellationRequested)
        {
            if (stop.IsCancellationRequested)
                Report.Text += ScanOnly ? "已停止扫描，未执行清理。\n" : "已停止队列，未执行残留清理。\n";
            if (skipped > 0) Report.Text += "部分路径无法安全展开，已跳过。";
            Finish();
            return;
        }
        ShowReview(scanned, skipped);
    }

    private void AppendUnprocessed()
    {
        if (ScanOnly || outcomes.Count == apps.Length) return;
        Report.Text += "\n未执行以下应用的卸载\n" + string.Join("\n", apps.Skip(outcomes.Count).Select(a => a.Name)) + "\n";
    }

    private void Finish()
    {
        Busy = false;
        Title = !stop.IsCancellationRequested ? "操作结果" :
            reviews.Count > 0 ? "已停止清理" : ScanOnly ? "已停止扫描" : "已停止队列";
        Prompt.Text = Summary + (ScanOnly ? "本次扫描未启动卸载程序。" : "返回后将刷新列表。");
        Message.Text = "";
        DisposalOptions.Visibility = Candidates.Visibility = ViewReport.Visibility = Progress.Visibility = Run.Visibility = Visibility.Collapsed;
        ReportView.Visibility = Visibility.Visible;
        Cancel.IsEnabled = true;
        Cancel.Content = FromHistory ? "返回历史记录" : "返回列表";
    }
}
