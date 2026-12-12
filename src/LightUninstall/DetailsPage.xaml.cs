using System.Windows;
using System.Windows.Controls;

namespace LightUninstall;

public partial class DetailsPage : UserControl
{
    internal DetailsPage(InstalledApp app)
    {
        InitializeComponent();
        DataContext = app;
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
            start.ArgumentList.Add(System.IO.Path.GetFullPath(app.Location));
            System.Diagnostics.Process.Start(start);
        }
        catch (Exception ex) { Message.Text = ex.Message; }
    }
}
