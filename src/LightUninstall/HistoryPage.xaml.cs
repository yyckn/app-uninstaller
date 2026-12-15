using System.Windows;
using System.Windows.Controls;

namespace LightUninstall;

public partial class HistoryPage : UserControl
{
    private readonly Func<string, string, string, Task<bool>> confirm;

    internal HistoryPage(Func<string, string, string, Task<bool>> confirm)
    {
        InitializeComponent();
        this.confirm = confirm;
        Refresh();
    }

    internal event Action<LogItem>? RescanRequested;

    private void Rescan(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is LogItem { CanRescan: true } item)
            RescanRequested?.Invoke(item);
    }

    private void Refresh()
    {
        try
        {
            var (items, skipped) = Recovery.ReadHistory();
            ReadWarning.Text = skipped == 0 ? "" : $"已跳过 {skipped} 条不完整或损坏的记录。原始历史文件已保留。";
            Records.ItemsSource = items;
            Empty.Visibility = items.Count > 0 || skipped > 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        catch (Exception ex)
        {
            Empty.Visibility = Visibility.Collapsed;
            Records.ItemsSource = null;
            ReadWarning.Text = "无法读取历史记录，请稍后重新打开此页面。" + ex.Message;
        }
    }

    private async void Recycle(object sender, RoutedEventArgs e)
    {
        var item = (LogItem)((Button)sender).DataContext;
        if (!await confirm("清理隔离副本", $"回收后，轻卸无法直接恢复此副本。若系统提示永久删除，请仔细核实。\n\n{item.Item?.Display}", "移至回收站")) return;
        Message.Text = "";
        try { Message.Text = Recovery.Recycle(item); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Message.Text = "清理未完成。" + ex.Message; }
        Refresh();
    }

    private async void Restore(object sender, RoutedEventArgs e)
    {
        var item = (LogItem)((Button)sender).DataContext;
        if (!await confirm("恢复到原位置？", item.Label, "恢复")) return;
        Message.Text = "";
        try { Message.Text = Recovery.Restore(item); }
        catch (Exception ex) { Message.Text = "恢复未完成。" + ex.Message; }
        Refresh();
    }
}
