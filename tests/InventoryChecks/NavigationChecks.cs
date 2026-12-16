using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.IO;
using LightUninstall;

internal static class NavigationChecks
{
    internal static void Run()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { CheckRoutes(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new InvalidOperationException("Navigation checks failed", failure);
        Console.WriteLine("Fluent themes, compact layouts, content header, mouse back and list state passed.");
    }

    private static void CheckThemes(App app, MainWindow window)
    {
        Color? light = null;
        foreach (bool dark in new[] { false, true })
        {
#if NETFRAMEWORK
            FrameworkTheme.Apply(dark);
#else
#pragma warning disable WPF0001
            app.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;
#pragma warning restore WPF0001
#endif
            if (window.TryFindResource("ControlCornerRadius") is not CornerRadius radius || radius.TopLeft != 4 ||
                window.TryFindResource("AccentButtonStyle") is not Style ||
                window.TryFindResource("CardBackgroundFillColorDefaultBrush") is not Brush ||
                window.TryFindResource("LayerFillColorDefaultBrush") is not Brush ||
                window.TryFindResource("TextFillColorPrimaryBrush") is not SolidColorBrush text || text.Color == light)
                throw new InvalidOperationException($"Missing or unchanged Fluent colors, dark={dark}");
            light = text.Color;
        }
#if NETFRAMEWORK
        FrameworkTheme.Apply(ThemeSettings.WindowsIsDark());
#else
#pragma warning disable WPF0001
        app.ThemeMode = ThemeMode.System;
#pragma warning restore WPF0001
#endif
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var item = VisualTreeHelper.GetChild(parent, i);
            if (item is T match) yield return match;
            foreach (var child in Descendants<T>(item)) yield return child;
        }
    }

    private static void CheckTree(InstalledApp app)
    {
        var root = TestEnvironment.TempFolder("LightUninstallTree-").FullName;
        var folder = Path.Combine(root, "data");
        var first = Path.Combine(folder, "first.txt");
        var second = Path.Combine(folder, "second.txt");
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(first, "1");
            File.WriteAllText(second, "2");
            var tree = ResidualNode.Build(app.Name, [new(app.Name, root, "安装目录"),
                new(app.Name, "shared", "只读线索", ReadOnly: true)], default, out int skipped);
            var directory = tree.Children.First().Children.Single();
            var protectedItem = tree.Children.Last().Children.Single();
            var data = directory.Children.Single();
            if (skipped != 0 || tree.Selected != false || data.Children.Count != 2)
                throw new InvalidOperationException("Tree snapshot");
            int confirmations = 0;
            bool permanent = false;
            var page = new RemovalPage([app], false, (_, message, action) =>
            {
                if (!message.Contains(first) || message.Contains(second)) throw new InvalidOperationException("Confirmation scope");
                if (action.Contains("永久删除") != permanent ||
                    !message.Contains(permanent ? "永久删除" : "回收站"))
                    throw new InvalidOperationException("Confirmation must explain the chosen file disposal mode");
                confirmations++;
                return Task.FromResult(false);
            });
            page.ShowReview([(app, tree)], 0);
            if (page.DisposalOptions.Visibility != Visibility.Visible || page.RecycleChoice.IsChecked != true ||
                page.PermanentChoice.IsChecked != false)
                throw new InvalidOperationException("File review must default to the Recycle Bin");
            var size = new Size(380, 372);
            page.Measure(size);
            page.Arrange(new Rect(size));
            page.UpdateLayout();
            var boxes = Descendants<CheckBox>(page.Candidates).ToList();
            var top = boxes.Single(b => b.DataContext == tree);
            if (page.Run.IsEnabled || !top.IsEnabled || !boxes.Any(b => b.DataContext == directory) || page.Candidates.ActualHeight < 70)
                throw new InvalidOperationException("Top-level review should expand and fit");
            top.SetCurrentValue(CheckBox.IsCheckedProperty, true);
            protectedItem.Selected = true;
            if (tree.Selection().Count() != 4 || protectedItem.Selected != false || protectedItem.CanSelect ||
                tree.Selected != true) throw new InvalidOperationException("Select nested folders, excluding read-only results");
            data.Children.Last().Selected = false;
            if (tree.Selected != null || directory.Selected != null || data.Selected != null ||
                top.IsChecked != null || !page.Run.IsEnabled || tree.Selection().Single().Display != first)
                throw new InvalidOperationException("Partial folder selection");
            page.Run.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (confirmations != 1 || page.Busy || !File.Exists(first) || !File.Exists(second))
                throw new InvalidOperationException("Decline must preserve files and review");
            permanent = true;
            page.PermanentChoice.IsChecked = true;
            if (page.RecycleChoice.IsChecked != false || !page.Run.IsEnabled || tree.Selection().Single().Display != first)
                throw new InvalidOperationException("Disposal choices must be exclusive and preserve the selection");
            page.Run.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (confirmations != 2 || page.Busy || !File.Exists(first) || !File.Exists(second))
                throw new InvalidOperationException("Declining permanent deletion must preserve both files");
            directory.Selected = false;
            if (tree.Selected != false || tree.Selection().Any()) throw new InvalidOperationException("Clear nested folder");
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
            Directory.Delete(folder);
            Directory.Delete(root);
        }
    }

    private static void CheckRoutes()
    {
        // Exercise routed input on an unshown window. No native input or uninstall is sent.
        var app = new App();
        app.InitializeComponent();
#if NETFRAMEWORK
        FrameworkTheme.Apply(false);
#else
#pragma warning disable WPF0001
        app.ThemeMode = ThemeMode.System;
#pragma warning restore WPF0001
#endif
        var window = new MainWindow();
        CheckThemes(app, window);
        if (window.WindowStyle != WindowStyle.SingleBorderWindow || window.ResizeMode != ResizeMode.CanResize ||
            System.Windows.Shell.WindowChrome.GetWindowChrome(window) != null)
            throw new InvalidOperationException("Expected the native resizable Windows title bar");
        static void Click(Control button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        bool MouseEvent(MouseButton button, RoutedEvent routedEvent)
        {
            var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, button) { RoutedEvent = routedEvent };
            window.Search.RaiseEvent(args);
            return args.Handled;
        }

        if (window.Preferences.VersionLabel.Text != "版本 1.3.0" ||
            window.Preferences.ProjectAddress.Text != "https://github.com/yyckn/app-uninstaller")
            throw new InvalidOperationException("Development version or project address changed");
        var root = (FrameworkElement)window.Content;
        window.Search.Text = "example";
        Click(window.Desktop);
        if (window.Search.Text != "" || window.ClearSearch.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Sidebar category change must reset search");
        window.Search.Text = "example";
        window.AppTitle.Visibility = Visibility.Visible;
        foreach (var (width, steam) in new[] { (1118, true), (920, true), (919, true), (672, true),
                     (671, true), (650, true), (560, true), (520, true), (500, true), (499, true), (404, true), (450, true),
                     (450, false), (404, false), (650, true), (1118, true) })
        {
            window.Steam.Visibility = steam ? Visibility.Visible : Visibility.Collapsed;
            var size = new Size(width, 528);
            window.AdaptLayout(width);
            string[] labels = width < 920
                ? ["全部", "桌面应用", "商店应用", "Steam游戏", "其他项"]
                : ["全部应用", "桌面应用", "微软商店应用", "Steam游戏", "隐藏与系统项"];
            if (!window.Categories.Children.OfType<RadioButton>().Select(b => (string)b.Content).SequenceEqual(labels))
                throw new InvalidOperationException($"Incorrect navigation labels at {width} DIPs");
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            if (width < 920)
            {
                foreach (var button in window.Categories.Children.OfType<RadioButton>().Concat([window.Settings])
                             .Where(b => b.Visibility == Visibility.Visible))
                {
                    var glyph = (TextBlock)button.Template.FindName("Glyph", button);
                    if (button.FontSize != 14 || ((width >= 520 || !steam && width == 450) && glyph.Visibility != Visibility.Visible)
                        || (width == 404 && steam && glyph.Visibility != Visibility.Collapsed))
                        throw new InvalidOperationException($"Unexpected navigation density at {width} DIPs");
                }
            }
            if (!window.InventoryPage.IsAncestorOf(window.Summary) || window.Summary.Text != "0项，共0GB" ||
                window.Summary.TranslatePoint(new Point(), root).Y < window.Rows.TranslatePoint(new Point(), root).Y + window.Rows.ActualHeight)
                throw new InvalidOperationException($"Expected list totals in the footer at {width} DIPs");
            static double Right(FrameworkElement element, FrameworkElement root) =>
                element.TranslatePoint(new Point(element.ActualWidth, 0), root).X;
            var compact = width < 672;
            var headers = new[] { window.ByName, window.ByVersion, window.ByDate, window.ByPublisher, window.BySize };
            if (headers.Any(b => b.Visibility != (compact ? Visibility.Collapsed : Visibility.Visible)) ||
                window.SortPicker.Visibility != (compact ? Visibility.Visible : Visibility.Collapsed) ||
                (compact && (window.SortPicker.TranslatePoint(new Point(), root).X < 12 ||
                 Right(window.SortPicker, root) > window.HistoryButton.TranslatePoint(new Point(), root).X ||
                 Right(window.Refresh, root) > width - 12)))
                throw new InvalidOperationException($"Sort control layout at {width}: picker={window.SortPicker.Visibility}, " +
                    $"left={window.SortPicker.TranslatePoint(new Point(), root).X}, right={Right(window.SortPicker, root)}, " +
                    $"history={window.HistoryButton.TranslatePoint(new Point(), root).X}, refresh={Right(window.Refresh, root)}");
            if (DockPanel.GetDock(window.Sidebar) != (width < 920 ? Dock.Top : Dock.Left) ||
                (width < 920 && Right(window.SystemItems, root) > window.Settings.TranslatePoint(new Point(), root).X) ||
                window.Search.ActualWidth < 180 || window.Rows.ActualHeight < 100 ||
                (!compact && (Right(window.ByPublisher, root) > window.ByVersion.TranslatePoint(new Point(), root).X ||
                Right(window.BySize, root) > width)) || window.Search.Text != "example" ||
                window.Desktop.IsChecked != true || window.Heading.Text != "桌面应用")
                throw new InvalidOperationException($"Navigation or toolbar layout at {width} DIPs, Steam={steam}, " +
                    $"categories end={Right(window.SystemItems, root)}, settings start={window.Settings.TranslatePoint(new Point(), root).X}, " +
                    $"padding={window.All.Padding}, nav width={window.Sidebar.DesiredSize.Width}, category width={window.Categories.ActualWidth}");
        }
        Click(window.ByDate);
        if (window.SortPicker.SelectedIndex != 5 || (string)window.ByDate.Content != "安装日期 ↓")
            throw new InvalidOperationException("Date header should select descending date");
        window.AdaptLayout(404);
        Click(window.ByName);
        if (window.SortPicker.SelectedIndex != 5 || window.SortPicker.Items.Count != 10)
            throw new InvalidOperationException("Compact layout must only sort through the dropdown");
        var columns = new[] { window.ByName, window.ByVersion, window.ByDate, window.ByPublisher, window.BySize };
        for (int i = 0; i < 10; i++)
        {
            window.SortPicker.SelectedIndex = i;
            if (!columns[i / 2].Content.ToString()!.EndsWith(i % 2 == 0 ? " ↑" : " ↓"))
                throw new InvalidOperationException($"Sort direction mismatch at index {i}");
        }
        window.AdaptLayout(1118);
        if ((string)window.BySize.Content != "大小 ↓" || window.SortPicker.SelectedIndex != 9)
            throw new InvalidOperationException("Must retain sort on resize");
        window.AdaptLayout(404);
        Click(window.Packaged);
        if (window.Heading.Text != "微软商店应用" || window.Search.Text != "")
            throw new InvalidOperationException("Top navigation must preserve the full page title");
        window.Search.Text = "store";
        Click(window.BackButton);
        if (window.Search.Text != "") throw new InvalidOperationException("Back across tabs must clear search");
        window.Search.Text = "example";
        Click(window.Settings);
        if (!window.BackButton.IsEnabled || window.Preferences.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Settings route");
        if (MouseEvent(MouseButton.XButton2, Mouse.PreviewMouseDownEvent) ||
            window.Preferences.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Forward button must not navigate back");
        if (!MouseEvent(MouseButton.XButton1, Mouse.PreviewMouseDownEvent) ||
            !MouseEvent(MouseButton.XButton1, Mouse.PreviewMouseUpEvent) ||
            window.Desktop.IsChecked != true || window.InventoryPage.Visibility != Visibility.Visible ||
            window.Search.Text != "" || !window.BackButton.IsEnabled)
            throw new InvalidOperationException("A side click must return exactly one level");
        Click(window.BackButton);
        if (window.All.IsChecked != true || window.BackButton.IsEnabled)
            throw new InvalidOperationException("Back should stop at root");
        window.Search.Text = "example";
        Click(window.HistoryButton);
        var history = window.SubPage.Content;
        if (window.Heading.Text != "历史记录") throw new InvalidOperationException("Header title");
        var confirmation = window.ConfirmAsync("测试确认", "不会更改文件", "继续");
        if (window.Sidebar.IsEnabled || window.Confirmation.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Confirmation must stay on the current page");
        MouseEvent(MouseButton.XButton1, Mouse.PreviewMouseDownEvent);
        if (confirmation.Status != TaskStatus.RanToCompletion || confirmation.Result || !window.Sidebar.IsEnabled ||
            window.SubPage.Content != history || window.SubPage.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Back must cancel only the confirmation");
        Click(window.BackButton);
        if (window.InventoryPage.Visibility != Visibility.Visible || window.BackButton.IsEnabled)
            throw new InvalidOperationException("History must return to the original list");
        var target = new InstalledApp("Example", "", "", 0, default, "", "", "", "", "", Command: "dummy");
        var desktop = target with { Identity = "desktop" };
        var store = target with { Identity = "store", Name = "Other", IsPackaged = true };
        window.ApplyInventory([desktop], [store], true);
        window.SelectAll.IsChecked = true;
        Click(window.SelectAll);
        if (!desktop.Selected || store.Selected || !window.Batch.IsEnabled)
            throw new InvalidOperationException("Select all must be limited to visible results");
        window.Search.Clear();
        var same = desktop with { Selected = false };
        window.ApplyInventory([same], null, true);
        if (!same.Selected || window.SelectAll.IsChecked != null || window.Rows.Items.Count != 2 ||
            !window.Batch.IsEnabled || !window.Rows.Items.Contains(store))
            throw new InvalidOperationException("Refresh must preserve unchanged selections and failed provider rows");
        var replaced = same with { Command = "other", Selected = false };
        window.ApplyInventory([replaced], [], true);
        if (replaced.Selected || window.Batch.IsEnabled || window.Rows.Items.Count != 1)
            throw new InvalidOperationException("Changed commands must not inherit a previous selection");
        window.SelectAll.IsChecked = true;
        Click(window.SelectAll);
        window.ApplyInventory(null, [], false);
        if (replaced.Selected || window.SelectAll.IsChecked != false || window.Batch.IsEnabled)
            throw new InvalidOperationException("After an operation no selection must survive, even on a failed refresh");
        CheckTree(target);
        RemovalChecks.CheckReview(target);
        var product = Guid.NewGuid();
        var maintenance = target with { ProductCode = product, ModifyCommand = $"MsiExec.exe /I{product:B}" };
        if (new DetailsPage(target).ChangeButton.Visibility != Visibility.Collapsed ||
            new DetailsPage(maintenance).ChangeButton.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Maintenance is only available for registered commands");
        var options = new RemovalPage([target], false, window.ConfirmAsync);
        if (options.Quiet.Visibility != Visibility.Collapsed || options.Quiet.IsChecked == true ||
            options.ScanHint.Visibility != Visibility.Visible || !options.ScanHint.Text.Contains("深度扫描") ||
            options.EndProcess.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Uninstall defaults");
        var quiet = target with { Identity = "quiet", QuietCommand = $"\"{TestEnvironment.ProcessPath}\" --fixture" };
        foreach (var supported in new[] { quiet, target with { ProductCode = Guid.NewGuid() } })
        {
            var mixed = new RemovalPage([target, supported], false, window.ConfirmAsync);
            if (mixed.Quiet.Visibility != Visibility.Visible || mixed.Quiet.IsChecked != true || !mixed.Run.IsEnabled ||
                mixed.FindName("Deep") != null) throw new InvalidOperationException("Supported quiet defaults");
            mixed.Quiet.IsChecked = false;
            if (!mixed.Run.IsEnabled) throw new InvalidOperationException("Interactive fallback");
        }
        var only = new RemovalPage([quiet with { Command = "" }], false, window.ConfirmAsync);
        if (!only.Run.IsEnabled || only.Quiet.IsChecked != true) throw new InvalidOperationException("Quiet-only defaults");
        only.Quiet.IsChecked = false;
        if (only.Run.IsEnabled) throw new InvalidOperationException("Quiet-only must not launch interactively");
        only.Quiet.IsChecked = true;
        if (!only.Run.IsEnabled || only.Message.Text != "") throw new InvalidOperationException("Quiet-only re-enable");
        if (new RemovalPage([quiet], true, window.ConfirmAsync).Quiet.Visibility != Visibility.Collapsed ||
            new RemovalPage([quiet with { QuietCommand = "missing.exe" }], false, window.ConfirmAsync).Quiet.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("No quiet controls for scans or invalid commands");
        foreach (int count in new[] { 1, 40 })
        {
            var preview = new RemovalPage(Enumerable.Repeat(quiet, count).ToArray(), false, window.ConfirmAsync);
            var size = new Size(380, 372);
            preview.Measure(size);
            preview.Arrange(new Rect(size));
            if (preview.Targets.ActualHeight < 50 || preview.Options.ActualHeight < 40 ||
                preview.Options.TranslatePoint(new Point(0, preview.Options.ActualHeight), preview).Y >
                preview.Run.TranslatePoint(new Point(), preview).Y)
                throw new InvalidOperationException($"Confirmation options must fit with {count} targets");
        }
        var oldEntry = new LogItem(DateTime.Now, "Example", "仍有登记，可能已取消或尚未完成");
        var review = new RemovalPage(oldEntry, window.ConfirmAsync);
        if (!oldEntry.CanRescan || !review.FromHistory || review.ScanHint.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Legacy history must be read-only");
        window.Close();
        app.Shutdown();
    }
}
