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
