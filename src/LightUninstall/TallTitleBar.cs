using System.Windows;
using System.Windows.Interop;
using Microsoft.UI.Windowing;
using Microsoft.Windows.ApplicationModel.DynamicDependency;

namespace LightUninstall;

internal static class TallTitleBar
{
    internal static bool Initialize()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return false;
        try
        {
            // Optional framework dependency. Missing runtime must not prompt or exit the process.
            return Bootstrap.TryInitialize(Microsoft.WindowsAppSDK.Release.MajorMinor, "", default,
                Bootstrap.InitializeOptions.None, out _);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    internal static void Shutdown() => Bootstrap.Shutdown();

    internal static void TryEnable(Window window, FrameworkElement title)
    {
        AppWindowTitleBar? bar = null;
        try
        {
            if (!AppWindowTitleBar.IsCustomizationSupported()) return;
            var id = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(new WindowInteropHelper(window).Handle);
            bar = AppWindow.GetFromWindowId(id).TitleBar;
            bar.ExtendsContentIntoTitleBar = true;
            bar.PreferredHeightOption = TitleBarHeightOption.Tall;
            bar.ButtonBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            bar.ButtonInactiveBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            var app = (App)Application.Current;
            void UpdateColors(bool dark)
            {
                byte tone = dark ? (byte)255 : (byte)0;
                var ink = Windows.UI.Color.FromArgb(255, tone, tone, tone);
                bar.ButtonForegroundColor = ink;
                bar.ButtonHoverForegroundColor = ink;
                bar.ButtonPressedForegroundColor = ink;
                bar.ButtonInactiveForegroundColor = Windows.UI.Color.FromArgb(150, tone, tone, tone);
                bar.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(24, tone, tone, tone);
                bar.ButtonPressedBackgroundColor = Windows.UI.Color.FromArgb(36, tone, tone, tone);
            }
            UpdateColors(app.IsDark);
            app.ThemeChanged += UpdateColors;
            window.Closed += (_, _) => app.ThemeChanged -= UpdateColors;
            title.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or NotSupportedException or ArgumentException)
        {
            bar?.ResetToDefault();
        }
    }
}
