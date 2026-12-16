using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace LightUninstall;

internal static class WindowBackdrop
{
    private const int ImmersiveDarkMode = 20, SystemBackdropType = 38, MainWindowMaterial = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, in int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, in Margins margins);

    internal static void Attach(Window window, App app)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        void Apply(bool dark) => DwmSetWindowAttribute(hwnd, ImmersiveDarkMode, dark ? 1 : 0, sizeof(int));
        Apply(app.IsDark);
        app.ThemeChanged += Apply;
        window.Closed += (_, _) => app.ThemeChanged -= Apply;

        // DWM supplies the solid fallback when transparency is disabled. On older
        // Windows versions keep WPF's opaque theme background and native chrome.
        var target = HwndSource.FromHwnd(hwnd)?.CompositionTarget;
        if (target == null || SystemParameters.HighContrast ||
            DwmSetWindowAttribute(hwnd, SystemBackdropType, MainWindowMaterial, sizeof(int)) != 0) return;
        var glass = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        if (DwmExtendFrameIntoClientArea(hwnd, glass) != 0) return;
        window.Background = Brushes.Transparent;
        target.BackgroundColor = Colors.Transparent;
    }
}
