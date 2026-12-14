using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace LightUninstall;

public partial class SettingsPage : UserControl
{
    public SettingsPage()
    {
        InitializeComponent();
        AdminToggle.IsChecked = StartupAccess.Load();
        AccessStatus.Text = StartupAccess.IsAdmin()
            ? "当前以管理员身份运行。关闭开关后，下次启动生效。"
            : "当前以普通权限运行。部分卸载程序可能单独请求授权。";
        VersionLabel.Text = $"版本 {typeof(App).Assembly.GetName().Version?.ToString(3)}";
        var app = (App)Application.Current;
        foreach (var option in new[] { Follow, Light, Dark })
        {
            var choice = Enum.Parse<ThemeChoice>((string)option.Tag);
            option.IsChecked = app.Choice == choice;
            option.Checked += (_, _) =>
                SaveError.Visibility = app.ChooseTheme(choice) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void ToggleAdmin(object sender, RoutedEventArgs e)
    {
        var saved = StartupAccess.Save(AdminToggle.IsChecked == true);
        if (!saved) AdminToggle.IsChecked = StartupAccess.Load();
        AdminError.Visibility = saved ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OpenProject(object sender, RoutedEventArgs e)
    {
        string url = sender == ProjectLink ? ProjectAddress.Text
            : "https://github.com/BCUninstaller/Bulk-Crap-Uninstaller";
        try
        {
            Process.Start(new ProcessStartInfo(url)
                { UseShellExecute = true });
            LinkError.Visibility = Visibility.Collapsed;
        }
        catch (Win32Exception)
        {
            LinkError.Text = $"无法打开浏览器。项目地址为 {url}";
            LinkError.Visibility = Visibility.Visible;
        }
    }
}
