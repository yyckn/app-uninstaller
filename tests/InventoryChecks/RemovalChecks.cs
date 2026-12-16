using System.Windows;
using System.Windows.Controls;
using LightUninstall;

internal static class RemovalChecks
{
    internal sealed class ProgressSink(Action<string> receive) : IProgress<string>
    {
        public void Report(string value) => receive(value);
    }

    internal static void CheckOutcomes()
    {
        var summary = Outcome.Summary([new("ok", RemovalStatus.Verified), Removal.ExitStatus(1602),
            Removal.ExitStatus(1223), Removal.ExitStatus(1603), Removal.ExitStatus(0), Removal.ExitStatus(3010)], 8);
        if (summary != "已卸载 1 项，已取消 2 项，失败 1 项，需重启 1 项，待核实 1 项，未执行 2 项。" ||
            Removal.ExitStatus(1641) is not { Status: RemovalStatus.RestartRequired, Stop: true } ||
            Outcome.Summary([Removal.ExitStatus(1602)], 1) != "已取消 1 项。")
            throw new InvalidOperationException("Incorrect uninstall counts: " + summary);
        var cancelled = new CancellationToken(true);
        try
        {
            Recovery.LegacyMatches("Example", cancelled);
            throw new InvalidOperationException("Legacy rescan ignored cancellation");
        }
        catch (OperationCanceledException) when (cancelled.IsCancellationRequested) { }
    }

    internal static void CheckReview(InstalledApp app)
    {
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static Task<bool> Unexpected(string title, string message, string action) =>
            throw new InvalidOperationException("Unexpected confirmation: " + title);
        var page = new RemovalPage([app], true, Unexpected);
        var note = ResidualNode.Build(app.Name, [new(app.Name, "shared", "线索", ReadOnly: true)], default, out _);
        page.Report.Text = "扫描完成\n";
        page.ShowReview([(app, note)], 0);
        if (page.Title != "未发现可安全清理的残留" || !note.Children.Single().Expanded || page.Run.Visibility != Visibility.Collapsed ||
            page.DisposalOptions.Visibility != Visibility.Collapsed ||
            page.Run.IsEnabled || (string)page.Cancel.Content != "完成" || !page.Prompt.Text.Contains("保留原因"))
            throw new InvalidOperationException("Read-only matches must not offer cleanup");
        Click(page.ViewReport);
        Click(page.ViewReport);
        if (page.Run.Visibility != Visibility.Collapsed || page.Title != "未发现可安全清理的残留" ||
            page.DisposalOptions.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Read-only review became actionable");
        Click(page.Cancel);
        if (page.Report.Text.Contains("已跳过") || page.ViewReport.Visibility != Visibility.Collapsed ||
            page.ReportView.Visibility != Visibility.Visible || page.Prompt.Text.Contains("已卸载"))
            throw new InvalidOperationException("Read-only completion must not report a skipped cleanup or an uninstall");

        var tree = ResidualNode.Build(app.Name, [new(app.Name, "Example", "示例", Registry: true)], default, out _);
        var review = new RemovalPage([app], false, Unexpected);
        review.Report.Text = "示例应用  ·  已取消\n";
        review.ShowReview([(app, tree)], 1);
        tree.Selected = true;
        if (review.DisposalOptions.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Registry-only cleanup must not offer file disposal choices");
        var size = new Size(380, 372);
        review.Measure(size);
        review.Arrange(new Rect(size));
        review.UpdateLayout();
        if (review.Candidates.ActualHeight < 70 || review.ViewReport.Visibility != Visibility.Visible ||
            review.Run.TranslatePoint(new Point(review.Run.ActualWidth, 0), review).X > size.Width)
            throw new InvalidOperationException("Review buttons must fit in the compact layout");
        Click(review.ViewReport);
        if (review.ReportView.Visibility != Visibility.Visible || review.Candidates.Visibility != Visibility.Collapsed ||
            review.Cancel.Visibility != Visibility.Collapsed || review.Run.Visibility != Visibility.Collapsed ||
            review.DisposalOptions.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Report should not offer actions on hidden selections");
        Click(review.Run);
        if (!review.TryReturnToReview() || review.TryReturnToReview() || !review.Run.IsEnabled ||
            review.Run.Visibility != Visibility.Visible || tree.Selected != true || !review.Report.Text.Contains("已取消") ||
            review.DisposalOptions.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Returning to the tree must preserve the report and selections");
        var cancelled = tree.Clean(app, false, true, new CancellationToken(true));
        if (!cancelled.Cancelled || cancelled.Keys != 0 || cancelled.Failed != 0 || cancelled.Disposal != FileDisposal.Recycle)
            throw new InvalidOperationException("Stop before validation");
    }
}
