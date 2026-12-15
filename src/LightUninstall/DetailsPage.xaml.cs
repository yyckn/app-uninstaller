using System.Windows;
using System.Windows.Controls;

namespace LightUninstall;

public partial class DetailsPage : UserControl
{
    internal DetailsPage(InstalledApp app)
    {
        InitializeComponent();
        DataContext = app;
        if (Removal.ChangeCommand(app) != null) ChangeButton.Visibility = Visibility.Visible;
    }

    private async void Change(object sender, RoutedEventArgs e)
    {
        var app = (InstalledApp)DataContext;
        ChangeButton.IsEnabled = false;
        Message.Text = "";
        try
        {
            var current = await Task.Run(() => Inventory.Desktop().SingleOrDefault(x => x.Identity == app.Identity));
            if (current == null || current.Name != app.Name || current.ProductCode != app.ProductCode ||
                current.ModifyCommand != app.ModifyCommand || current.Version != app.Version ||
                Removal.ChangeCommand(current) is not { } start)
                throw new InvalidOperationException("应用登记已变化，请刷新后重试。");
            if (!IsLoaded) return;
            using var process = System.Diagnostics.Process.Start(start);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { Message.Text = "已取消授权。"; }
        catch (Exception ex) { Message.Text = ex.Message; }
        finally { ChangeButton.IsEnabled = true; }
    }

    internal event Action<bool>? RemovalRequested;
    private void ForceReview(object sender, RoutedEventArgs e) => RemovalRequested?.Invoke(true);
    private void Uninstall(object sender, RoutedEventArgs e) => RemovalRequested?.Invoke(false);

    private void OpenLocation(object sender, RoutedEventArgs e)
    {
        var app = (InstalledApp)DataContext;
        try
        {
            if (!SteamCatalog.Local(app.Location) || !System.IO.Directory.Exists(app.Location))
                throw new System.IO.DirectoryNotFoundException("没有可用的本地安装目录。");
            var start = new System.Diagnostics.ProcessStartInfo(System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
#if NETFRAMEWORK
            start.Arguments = "\"" + System.IO.Path.GetFullPath(app.Location).TrimEnd('\\') + "\\\\\"";
#else
            start.ArgumentList.Add(System.IO.Path.GetFullPath(app.Location));
#endif
            System.Diagnostics.Process.Start(start);
        }
        catch (Exception ex) { Message.Text = ex.Message; }
    }
}
