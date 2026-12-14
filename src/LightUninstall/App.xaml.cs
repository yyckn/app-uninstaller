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
        if (StartupAccess.TryRelaunch(StartupAccess.Load(), StartupAccess.IsAdmin(), e.Args, ProcessStart))
        {
            Shutdown();
            return;
        }
        StartupUri = new Uri("MainWindow.xaml", UriKind.Relative);
        Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", AppContext.BaseDirectory);
        if (typeof(App).Assembly.GetManifestResourceNames().Contains("Microsoft.Windows.SDK.NET.br"))
        {
            System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += LoadProjection;
        }
        base.OnStartup(e);
        HasWindowing = TallTitleBar.Initialize();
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

    private static System.Reflection.Assembly? LoadProjection(
        System.Runtime.Loader.AssemblyLoadContext context, System.Reflection.AssemblyName name)
    {
        if (name.Name is not ("Microsoft.Windows.SDK.NET" or "Microsoft.InteractiveExperiences.Projection")) return null;
        using var input = typeof(App).Assembly.GetManifestResourceStream(name.Name + ".br");
        if (input == null) return null;
        using var decoder = new System.IO.Compression.BrotliStream(input, System.IO.Compression.CompressionMode.Decompress);
        using var data = new System.IO.MemoryStream();
        decoder.CopyTo(data);
        data.Position = 0;
        return context.LoadFromStream(data);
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
