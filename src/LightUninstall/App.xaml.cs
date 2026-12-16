using System.Windows;
using Microsoft.Win32;

namespace LightUninstall;

public partial class App : Application
{
    internal event Action<bool>? ThemeChanged;
    internal bool IsDark => dark == true;
#if !NETFRAMEWORK
    internal bool HasWindowing { get; private set; }
#endif
    private readonly ThemeSettings settings = new();
    private bool? dark;
    internal ThemeChoice Choice { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        if (StartupAccess.TryRelaunch(StartupAccess.Load(), StartupAccess.IsAdmin(), e.Args, ProcessStart))
        {
            Shutdown();
            return;
        }
        StartupUri = new Uri("MainWindow.xaml", UriKind.Relative);
#if !NETFRAMEWORK
        Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", AppContext.BaseDirectory);
#endif
        base.OnStartup(e);
#if !NETFRAMEWORK
        HasWindowing = TallTitleBar.Initialize();
#endif
        Choice = settings.Load();
        ApplyTheme();
        SystemEvents.UserPreferenceChanged += PreferenceChanged;
        Activated += AppActivated;
    }

    private static bool ProcessStart(System.Diagnostics.ProcessStartInfo start)
    {
        using var child = System.Diagnostics.Process.Start(start);
        return child != null;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= PreferenceChanged;
        Activated -= AppActivated;
#if !NETFRAMEWORK
        if (HasWindowing) TallTitleBar.Shutdown();
#endif
        base.OnExit(e);
    }

    internal bool ChooseTheme(ThemeChoice choice)
    {
        Choice = choice;
        ApplyTheme();
        return settings.TrySave(choice);
    }

    private void PreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (!Dispatcher.HasShutdownStarted) Dispatcher.InvokeAsync(() =>
        {
            FollowWindows();
#if NETFRAMEWORK
            FrameworkTheme.UpdateAccent(IsDark);
#endif
        });
    }

    private void AppActivated(object? sender, EventArgs e) => FollowWindows();

    private void FollowWindows()
    {
        if (Choice == ThemeChoice.System) ApplyTheme();
    }

    private void ApplyTheme()
    {
        bool useDark = ThemeSettings.IsDark(Choice, Choice == ThemeChoice.System && ThemeSettings.WindowsIsDark());
        if (dark == useDark) return;

#if NETFRAMEWORK
        FrameworkTheme.Apply(useDark);
#else
#pragma warning disable WPF0001 // WPF exposes runtime theme switching as an experimental API in .NET 10.
        ThemeMode = useDark ? ThemeMode.Dark : ThemeMode.Light;
#pragma warning restore WPF0001
#endif
        dark = useDark;
        ThemeChanged?.Invoke(useDark);
    }
}
