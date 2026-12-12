using System.Windows;
using Microsoft.Win32;

namespace LightUninstall;

public partial class App : Application
{
    internal event Action<bool>? ThemeChanged;
    internal bool IsDark => dark == true;
    internal bool HasWindowing { get; private set; }
    private readonly ThemeSettings settings = new();
    private bool? dark;
    internal ThemeChoice Choice { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        HasWindowing = TallTitleBar.Initialize();
        Choice = settings.Load();
        ApplyTheme();
        SystemEvents.UserPreferenceChanged += PreferenceChanged;
        Activated += AppActivated;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= PreferenceChanged;
        Activated -= AppActivated;
        if (HasWindowing) TallTitleBar.Shutdown();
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
        if (!Dispatcher.HasShutdownStarted) Dispatcher.InvokeAsync(FollowWindows);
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

#pragma warning disable WPF0001 // WPF exposes runtime theme switching as an experimental API in .NET 10.
        ThemeMode = useDark ? ThemeMode.Dark : ThemeMode.Light;
#pragma warning restore WPF0001
        dark = useDark;
        ThemeChanged?.Invoke(useDark);
    }
}
