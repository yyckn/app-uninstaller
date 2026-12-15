using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace LightUninstall;

// Keep native window controls, DWM shadows, snap and the system corner preference.
internal static class TallTitleBar
{
    internal static bool Initialize() => true;
    internal static void Shutdown() { }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    internal static void TryEnable(Window window, FrameworkElement title)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var app = (App)Application.Current;
        void Apply(bool dark)
        {
            int flag = dark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 20, ref flag, sizeof(int));
        }
        Apply(app.IsDark);
        app.ThemeChanged += Apply;
        window.Closed += (_, _) => app.ThemeChanged -= Apply;
    }
}
