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
            var items = Recovery.Read().ToList();
            Records.ItemsSource = items;
            Empty.Visibility = items.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        catch (Exception ex) { Message.Text = ex.Message; }
    }

    private async void Recycle(object sender, RoutedEventArgs e)
    {
        var item = (LogItem)((Button)sender).DataContext;
        if (!await confirm("清理隔离副本", $"回收后，轻卸无法直接恢复此副本。若系统提示永久删除，请仔细核实。\n\n{item.Item?.Display}", "移至回收站")) return;
        Message.Text = "";
        try { Recovery.Recycle(item); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Message.Text = "清理未完成。" + ex.Message; }
        Refresh();
    }

    private async void Restore(object sender, RoutedEventArgs e)
    {
        var item = (LogItem)((Button)sender).DataContext;
        if (!await confirm("恢复到原位置？", item.Label, "恢复")) return;
        Message.Text = "";
        try { Recovery.Restore(item); }
        catch (Exception ex) { Message.Text = "恢复未完成。" + ex.Message; }
        Refresh();
    }
}
