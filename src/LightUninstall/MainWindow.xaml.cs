using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Controls;
using System.Windows.Input;

namespace LightUninstall;

public partial class MainWindow : Window
{
    private readonly List<InstalledApp> apps = [];
    private readonly RadioButton[] sections;
    private readonly string[] sectionTitles;
    private enum Screen { List, Settings, Details, History, Removal }
    private sealed record Destination(Screen Page, Section Category, InstalledApp? App = null);
    private readonly Stack<Destination> trail = new();
    private Destination active = new(Screen.List, Section.All);
    private Section current;
    private TaskCompletionSource<bool>? pending;
    private RemovalPage? RemovalView => SubPage.Content as RemovalPage;
    private bool loading;
    private bool ready;
    private Order sort = Order.Name;
    private bool descending;
    private sealed record SortChoice(Order Key, bool Descending, string Label);
    private readonly Button[] sortHeaders;
    private bool tightActions;
    private int selectedCount;
    private RadioButton? previous;
    private List<InstalledApp> visibleApps = [];

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
#if !NETFRAMEWORK
        if (((App)Application.Current).HasWindowing)
            TallTitleBar.TryEnable(this, AppTitle);
#endif
        WindowBackdrop.Attach(this, (App)Application.Current);
    }

    public MainWindow()
    {
        InitializeComponent();
        sortHeaders = [ByName, ByVersion, ByDate, ByPublisher, BySize];
        foreach (var header in sortHeaders)
        {
            var key = Enum.Parse<Order>((string)header.Tag);
            string label = key == Order.Publisher ? "开发者" : HeaderLabel(header);
            SortPicker.Items.Add(new SortChoice(key, false, $"按{label}升序"));
            SortPicker.Items.Add(new SortChoice(key, true, $"按{label}降序"));
        }
        SortPicker.SelectedIndex = 0;
        sections = [All, Desktop, Packaged, Steam, SystemItems];
        sectionTitles = sections.Select(button => (string)button.Content).ToArray();
        previous = All;
        AdaptLayout(Width);
        foreach (var section in sections.Append(Settings)) section.Click += ChangeSection;
        ready = true;
    }

    private enum LayoutMode { Sidebar, Top, Compact }
    private LayoutMode? layout;
    private (Visibility Steam, double Scale, double Labels, double Icons, int Count)? topMeasurement;

    private void LayoutChanged(object sender, SizeChangedEventArgs e) => AdaptLayout(e.NewSize.Width);

    internal void AdaptLayout(double width)
    {
        var mode = width < 672 ? LayoutMode.Compact : width < 920 ? LayoutMode.Top : LayoutMode.Sidebar;
        bool top = mode != LayoutMode.Sidebar;
        bool tight = width < 500;
        if (mode == layout && tight == tightActions)
        {
            if (top) FitTopNavigation(width);
            return;
        }
        layout = mode;
        tightActions = tight;
        HistoryIcon.Visibility = BatchIcon.Visibility = Visible(!tight);
        double padding = tight ? 6 : 12;
        HistoryButton.Padding = Batch.Padding = new Thickness(padding, 0, padding, 0);
        UpdateBatchLabel();
        bool compact = mode == LayoutMode.Compact;
        DockPanel.SetDock(Sidebar, top ? Dock.Top : Dock.Left);
        DockPanel.SetDock(Settings, top ? Dock.Right : Dock.Bottom);
        Sidebar.Width = top ? double.NaN : 216;
        Sidebar.Margin = top ? new Thickness(4, 0, 4, 4) : new Thickness(4, 12, 4, 8);
        Categories.Orientation = top ? Orientation.Horizontal : Orientation.Vertical;
        var style = (Style)FindResource(top ? "TopNav" : "Nav");
        foreach (var button in sections.Append(Settings)) button.Style = style;
        All.Content = top ? "全部" : sectionTitles[(int)Section.All];
        Packaged.Content = top ? "商店应用" : sectionTitles[(int)Section.Packaged];
        SystemItems.Content = top ? "其他项" : sectionTitles[(int)Section.System];
        if (top) FitTopNavigation(width);
        else topMeasurement = null;
        PageFrame.CornerRadius = top ? default : new CornerRadius(8, 0, 0, 0);
        PageFrame.BorderThickness = new Thickness(top ? 0 : 1, 1, 0, 0);
        PageInsets.Margin = compact ? new Thickness(12) : new Thickness(24, 24, 24, 16);
        Heading.FontSize = compact ? 20 : 28;
        Toolbar.Margin = compact ? new Thickness(0, 12, 0, 4) : new Thickness(0, 24, 0, 12);
        Grid.SetColumnSpan(SearchBox, compact ? 3 : 1);
        SearchWidth.MaxWidth = compact ? double.PositiveInfinity : 384;
        Grid.SetRow(Actions, compact ? 1 : 0);
        Grid.SetRow(Refresh, compact ? 1 : 0);
        Actions.Margin = compact ? new Thickness(0, 8, 8, 0) : new Thickness(12, 0, 8, 0);
        Refresh.Margin = new Thickness(0, compact ? 8 : 0, 0, 0);
        Resources["CompactList"] = Visible(compact);
        Resources["StandardList"] = Visible(!compact);
        Resources["NameMargin"] = new Thickness(0, 0, compact ? 6 : 16, 0);
        Resources["VersionWidth"] = new GridLength(compact ? 0 : 136);
        Resources["DateWidth"] = new GridLength(compact ? 0 : 96);
        Resources["SizeWidth"] = new GridLength(76);
        Resources["ChevronWidth"] = new GridLength(tight ? 0 : compact ? 20 : 32);
        Resources["RowChevron"] = Visible(!tight);
        Resources["RowInsets"] = tight ? new Thickness(8) : new Thickness(12, 8, 12, 8);
        Resources["LogoMargin"] = new Thickness(0, 0, tight ? 8 : 12, 0);
        Resources["ActionDock"] = compact ? Dock.Bottom : Dock.Right;
        Resources["ActionMargin"] = compact ? new Thickness(0, 12, 0, 0) : new Thickness(16, 0, 0, 0);
        Resources["ThemeColumns"] = compact ? 1 : 3;
        Resources["ThemePreviews"] = Visible(!compact);
    }

    private void FitTopNavigation(double width)
    {
        // Measure labels independently of the current padding and collapsed icons.
        var scale = VisualTreeHelper.GetDpi(Sidebar).DpiScaleX;
        var resources = Sidebar.Resources;
        if (topMeasurement is not { } cached || cached.Steam != Steam.Visibility || cached.Scale != scale)
        {
            double labels = Sidebar.Margin.Left + Sidebar.Margin.Right, glyphs = 0;
            int count = 0;
            foreach (var button in sections.Append(Settings).Where(b => b.Visibility == Visibility.Visible))
            {
                button.ApplyTemplate();
                var label = (ContentPresenter)button.Template.FindName("Label", button);
                var glyph = (TextBlock)button.Template.FindName("Glyph", button);
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                labels += label.DesiredSize.Width;
                glyphs += glyph.Width + glyph.Margin.Left + glyph.Margin.Right;
                count++;
            }
            topMeasurement = (Steam.Visibility, scale, labels, glyphs, count);
        }

        var nav = topMeasurement.Value;
        // Leave one physical pixel per button for fractional DPI rounding.
        var spare = width - nav.Labels - nav.Count / scale;
        const int minIconPadding = 6;
        var showIcons = spare >= nav.Icons + 2 * minIconPadding * nav.Count;
        var icons = Visible(showIcons);
        var padding = Math.Max(0, Math.Min(12, Math.Floor((spare - (showIcons ? nav.Icons : 0)) / (2 * nav.Count))));
        var inset = new Thickness(padding, 0, padding, 0);
        if (!Equals(resources["TopNavIcons"], icons)) resources["TopNavIcons"] = icons;
        if (!Equals(resources["TopNavPadding"], inset)) resources["TopNavPadding"] = inset;
    }

    private async void Start(object sender, RoutedEventArgs e) => await ReadAsync();
    private async void Reload(object sender, RoutedEventArgs e) => await ReadAsync();

    private async Task ReadAsync(bool preserveSelection = true)
    {
        if (loading) return;
        loading = true;
        Icons.Reset();
        Refresh.IsEnabled = false;
        Batch.IsEnabled = false;
        Status.Text = "正在刷新…";
        Notice.Visibility = Visibility.Collapsed;
        var issues = new List<string>();
        async Task<List<InstalledApp>?> Load(string source, Func<List<InstalledApp>> read)
        {
            try
            {
                var result = await Task.Run(read);
                // First paint can be partial. During refresh keep filtering, details and
                // checkboxes on the same snapshot until both providers have finished.
                if (apps.Count == 0 && result.Count > 0)
                {
                    apps.AddRange(result);
                    UpdateCounts();
                    Render();
                }
                return result;
            }
            catch (Exception ex)
            {
                issues.Add($"{source}读取失败，已有结果未更新。{ex.Message}");
                return null;
            }
        }
        var results = await Task.WhenAll(Load("桌面应用", Inventory.DesktopForDisplay), Load("商店应用", Inventory.Packaged));
        loading = false;
        Refresh.IsEnabled = true;
        Notice.Text = string.Join(Environment.NewLine, issues);
        Notice.Visibility = Visible(issues.Count > 0);
        Status.Text = issues.Count == 0 ? $"上次刷新  {DateTime.Now:HH:mm:ss}" : "刷新未完成";
        ApplyInventory(results[0], results[1], preserveSelection);
    }

    internal void ApplyInventory(List<InstalledApp>? desktop, List<InstalledApp>? packaged, bool preserveSelection)
    {
        // Null means the provider failed, whereas an empty result means all of its
        // applications disappeared. Never carry a checkmark across a changed record.
        var next = desktop ?? apps.Where(a => !a.IsPackaged).ToList();
        var store = packaged ?? apps.Where(a => a.IsPackaged).ToList();
        var selected = apps.Where(a => preserveSelection && a.Selected && a.CanUninstall)
            .Select(a => a with { Selected = false }).ToHashSet();
        apps.Clear();
        foreach (var item in next.Concat(store))
        {
            item.Selected = selected.Contains(item.Selected ? item with { Selected = false } : item);
            apps.Add(item);
        }
        UpdateCounts();
        Render();
    }

    private void UpdateCounts()
    {
        Steam.Visibility = Visible(apps.Any(a => a.In(Section.Steam)));
        if (layout is LayoutMode.Top or LayoutMode.Compact) FitTopNavigation(LayoutRoot.ActualWidth);
        if (current == Section.Steam && Steam.Visibility != Visibility.Visible)
        {
            active = active with { Category = Section.All };
            if (active.Page != Screen.Settings) All.IsChecked = true;
            SetCategory(Section.All);
            Search.Clear();
        }
        for (int i = 0; i < sections.Length; i++)
            sections[i].DataContext = apps.Count(a => a.In((Section)i)).ToString();
    }

    private void Render()
    {
        if (!ready) return;
        var query = Search.Text.Trim();
        var results = AppSort.Sort(apps.Where(a => a.In(current) && a.Matches(query)), sort, descending);
        visibleApps = results;
        Rows.ItemsSource = results;
        UpdateBatch();
        if (results.Count > 0) Rows.ScrollIntoView(results[0]);
        Summary.Text = FormatSummary(results);
        Empty.Visibility = Visible(results.Count == 0);
        EmptyText.Text = loading ? "正在读取应用…" : query.Length > 0 ? "没有匹配的应用" : "此分类暂无应用";
        Reset.Visibility = Visible(!loading && query.Length > 0);
    }

    internal static string FormatSummary(IReadOnlyList<InstalledApp> results)
    {
        if (results.Count == 0) return "0项，共0GB";
        var gb = results.Sum(a => a.Kilobytes) / 1048576d;
        if (gb <= 0) return $"{results.Count}项，大小未知";
        return gb < 0.01 ? $"{results.Count}项，共不足0.01GB" : $"{results.Count}项，共{gb:0.##}GB";
    }

    private static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private void ChangeSection(object sender, RoutedEventArgs e)
    {
        if (sender == Settings) Navigate(new(Screen.Settings, current));
        else Navigate(new(Screen.List, (Section)Array.IndexOf(sections, sender)));
    }

    private void SetCategory(Section category)
    {
        current = category;
        if (active.Page == Screen.List) Heading.Text = sectionTitles[(int)current];
        Summary.ToolTip = current switch
        {
            Section.Steam => "按 Steam AppID 合并游戏库和安装记录，卸载时需在 Steam 中确认",
            Section.Packaged => "当前用户的 MSIX 和 AppX 应用，含通过其他渠道安装的应用包",
            Section.System => "系统组件、更新及缺少卸载信息的记录，仅供查看",
            _ => "仅统计已登记的大小，未登记的项目显示为 —"
        };
    }

    private void Transition(RadioButton target, bool back)
    {
        var from = previous;
        previous = target;
        if (from == null || !SystemParameters.ClientAreaAnimation || !IsLoaded) return;
        var delta = from.TranslatePoint(new Point(), target);
        bool horizontal = Categories.Orientation == Orientation.Horizontal;
        double offset = horizontal ? delta.X : delta.Y;
        if (from != target && target.Template?.FindName("Indicator", target) is Border mark)
        {
            var slide = new TranslateTransform();
            mark.RenderTransform = slide;
            slide.BeginAnimation(horizontal ? TranslateTransform.XProperty : TranslateTransform.YProperty, Slide(offset));
        }
        if (horizontal && from != target) AnimatePage(back: offset > 0);
        else AnimatePage(back, from != target ? -Math.Sign(offset) : 0);
    }

    private static DoubleAnimation Slide(double offset) => new(offset, 0, TimeSpan.FromMilliseconds(260))
    {
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        FillBehavior = FillBehavior.Stop
    };

    private void AnimatePage(bool back = false, int vertical = 0)
    {
        if (!IsLoaded || !SystemParameters.ClientAreaAnimation) return;
        // A detail route keeps its sidebar selection. Give it its own direction and distance.
        var motion = new TranslateTransform();
        PageBody.RenderTransform = Heading.RenderTransform = motion;
        if (vertical == 0) motion.BeginAnimation(TranslateTransform.XProperty, Slide(back ? -36 : 36));
        else motion.BeginAnimation(TranslateTransform.YProperty, Slide(22 * vertical));
        var fade = new DoubleAnimation(.05, 1, TimeSpan.FromMilliseconds(205)) { FillBehavior = FillBehavior.Stop };
        PageBody.BeginAnimation(OpacityProperty, fade);
        Heading.BeginAnimation(OpacityProperty, fade);
    }

    private string PageTitle => active.Page switch
    {
        Screen.List => sectionTitles[(int)current],
        Screen.Settings => "设置",
        Screen.History => "历史记录",
        Screen.Details => "应用详情",
        Screen.Removal => RemovalView!.Title,
        _ => throw new InvalidOperationException()
    };

    private void SortByColumn(object sender, RoutedEventArgs e)
    {
        if (layout == LayoutMode.Compact) return;
        var key = Enum.Parse<Order>((string)((Button)sender).Tag);
        bool reverse = sort == key ? !descending : key is Order.Date or Order.Size;
        SortPicker.SelectedItem = SortPicker.Items.Cast<SortChoice>().Single(c => c.Key == key && c.Descending == reverse);
    }

    private static string HeaderLabel(Button header) => ((string)header.Content).TrimEnd(' ', '↑', '↓');

    private void SortFromPicker(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || SortPicker.SelectedItem is not SortChoice choice) return;
        sort = choice.Key;
        descending = choice.Descending;
        foreach (var header in sortHeaders)
            header.Content = HeaderLabel(header) + ((string)header.Tag == sort.ToString() ? descending ? " ↓" : " ↑" : "");
        Render();
    }

    private void UpdateBatch()
    {
        int available = visibleApps.Count(a => a.CanUninstall);
        selectedCount = visibleApps.Count(a => a.Selected && a.CanUninstall);
        SelectAll.IsEnabled = available > 0;
        SelectAll.IsChecked = selectedCount == 0 ? false : selectedCount == available ? true : null;
        Batch.IsEnabled = selectedCount > 0 && !loading;
        UpdateBatchLabel();
    }

    private void UpdateBatchLabel() => BatchLabel.Text = selectedCount == 0 ? "卸载所选" :
        tightActions ? $"卸载 ({selectedCount})" : $"卸载所选 ({selectedCount})";

    private void ToggleAll(object sender, RoutedEventArgs e)
    {
        foreach (var app in visibleApps) app.Selected = app.CanUninstall && SelectAll.IsChecked == true;
        Rows.Items.Refresh();
        UpdateBatch();
    }

    private void CheckRow(object sender, RoutedEventArgs e) => UpdateBatch();

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!ready) return;
        Hint.Visibility = Visible(Search.Text.Length == 0);
        ClearSearch.Visibility = Visible(Search.Text.Length > 0);
        Render();
    }

    private void Clear(object sender, RoutedEventArgs e)
    {
        Search.Clear();
        Search.Focus();
    }

    private async void Shortcuts(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.BrowserBack || (key == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt)
            || (key == Key.Escape && active.Page != Screen.List))
        {
            e.Handled = true;
            if (!e.IsRepeat) GoBack();
            return;
        }
        if (active.Page != Screen.List) return;
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            Search.Focus();
            Search.SelectAll();
        }
        else if (e.Key == Key.Escape) Search.Clear();
        else if (e.Key == Key.F5) await ReadAsync();
        else return;
        e.Handled = true;
    }

    private void IconChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        var image = (Image)sender;
        if (image.IsLoaded) LoadIcon(image);
    }

    private void IconLoaded(object sender, RoutedEventArgs e) => LoadIcon((Image)sender);

    private static async void LoadIcon(Image image)
    {
        image.Source = null;
        if (image.DataContext is not InstalledApp app) return;
        var icon = await Icons.LoadAsync(app);
        if (ReferenceEquals(image.DataContext, app)) image.Source = icon;
    }

    private void Details(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is InstalledApp app) ShowDetails(app);
    }

    private void OpenFromKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.OriginalSource is ListBoxItem && Rows.SelectedItem is InstalledApp app)
        {
            e.Handled = true;
            ShowDetails(app);
        }
    }

    private void ShowDetails(InstalledApp app) => Navigate(new(Screen.Details, current, app));
    private void History(object sender, RoutedEventArgs e) => Navigate(new(Screen.History, current));

    private DetailsPage CreateDetails(InstalledApp app)
    {
        var page = new DetailsPage(app);
        page.RemovalRequested += force =>
        {
            if (loading) page.Message.Text = "正在刷新列表，请稍后重试。";
            else if (!apps.Contains(app)) page.Message.Text = "安装记录已更新，请返回列表重新选择。";
            else StartRemoval([app], force);
        };
        return page;
    }

    private void UninstallSelected(object sender, RoutedEventArgs e) =>
        StartRemoval(visibleApps.Where(x => x.Selected && x.CanUninstall).ToArray(), false);

    private void StartRemoval(InstalledApp[] targets, bool force)
    {
        if (targets.Length == 0 || loading) return;
        ShowRemoval(new RemovalPage(targets, force, ConfirmAsync));
    }

    private void ShowRemoval(RemovalPage page)
    {
        page.ReturnRequested += GoBack;
        page.DismissEndConfirmation += () =>
        {
            if (pending != null && RemovalView == page) Answer(false);
        };
        page.StateChanged += UpdateNavigation;
        page.TitleChanged += () =>
        {
            Heading.Text = page.Title;
            AnimatePage();
        };
        Navigate(new(Screen.Removal, current), removal: page);
    }

    private HistoryPage CreateHistory()
    {
        var history = new HistoryPage(ConfirmAsync);
        history.RescanRequested += item => ShowRemoval(new RemovalPage(item, ConfirmAsync));
        return history;
    }

    private void Navigate(Destination next, bool back = false, RemovalPage? removal = null)
    {
        if (pending != null || RemovalView?.Busy == true || active == next) return;
        var refresh = RemovalView is { Started: true, FromHistory: false };
        // Never resurrect an old uninstall confirmation or a completed operation.
        if (!back)
        {
            if (active.Page != Screen.Removal) trail.Push(active);
            else
            {
                if (refresh && trail.TryPeek(out var origin) && origin.Page == Screen.Details) trail.Pop();
                if (trail.TryPeek(out var top) && top == next) trail.Pop();
            }
        }
        var categoryChanged = current != next.Category;
        var tabChanged = categoryChanged || active.Page == Screen.Settings || next.Page == Screen.Settings;
        active = next;
        if (categoryChanged) SetCategory(next.Category);
        // Clearing raises TextChanged, which renders the new category once.
        if (tabChanged && Search.Text.Length > 0) Search.Clear();
        else if (categoryChanged) Render();

        var button = next.Page == Screen.Settings ? Settings : sections[(int)current];
        button.IsChecked = true;
        InventoryPage.Visibility = Visible(next.Page == Screen.List);
        Preferences.Visibility = Visible(next.Page == Screen.Settings);
        SubPage.Content = next.Page switch
        {
            Screen.Details => CreateDetails(next.App!),
            Screen.History => CreateHistory(),
            Screen.Removal => removal,
            _ => null
        };
        SubPage.Visibility = Visible(SubPage.Content != null);
        Heading.Text = PageTitle;
        Transition(button, back);
        UpdateNavigation();
        if (refresh) _ = ReadAsync(preserveSelection: false);
    }

    private void UpdateNavigation()
    {
        bool busy = RemovalView?.Busy == true;
        Sidebar.IsEnabled = !busy && pending == null;
        BackButton.IsEnabled = pending != null || (!busy && trail.Count > 0);
    }

    private void BackClick(object sender, RoutedEventArgs e) => GoBack();

    private void PreviewButtons(object sender, MouseButtonEventArgs e)
    {
        // A second click from the previous page must not confirm a destructive action.
        if (e.ChangedButton == MouseButton.Left && e.ClickCount > 1 &&
            (Accept.IsMouseOver || RemovalView?.Run.IsMouseOver == true))
        {
            e.Handled = true;
            return;
        }
        if (e.ChangedButton != MouseButton.XButton1) return;
        e.Handled = true;
        if (e.RoutedEvent == Mouse.PreviewMouseDownEvent) GoBack();
    }

    private void GoBack()
    {
        if (pending != null) { Answer(false); return; }
        if (RemovalView?.Busy == true || RemovalView?.TryReturnToReview() == true) return;
        while (trail.TryPop(out var next))
        {
            if (next == active || (next.Category == Section.Steam && Steam.Visibility != Visibility.Visible)) continue;
            if (next.App != null && (RemovalView?.Started == true || !apps.Contains(next.App))) continue;
            Navigate(next, back: true);
            return;
        }
        UpdateNavigation();
    }

    internal Task<bool> ConfirmAsync(string title, string message, string action)
    {
        if (pending != null) return Task.FromResult(false);
        pending = new TaskCompletionSource<bool>();
        Heading.Text = title;
        Explanation.Text = message;
        Accept.Content = action;
        SubPage.Visibility = Visibility.Collapsed;
        Confirmation.Visibility = Visibility.Visible;
        UpdateNavigation();
        AnimatePage();
        Decline.Focus();
        return pending.Task;
    }

    private void AcceptClick(object sender, RoutedEventArgs e) => Answer(true);

    private void Answer(bool accepted)
    {
        var reply = pending;
        pending = null;
        Confirmation.Visibility = Visibility.Collapsed;
        SubPage.Visibility = Visibility.Visible;
        Heading.Text = PageTitle;
        AnimatePage(back: true);
        UpdateNavigation();
        reply?.SetResult(accepted);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (RemovalView is { Busy: true } page)
        {
            e.Cancel = true;
            page.Message.Text = "任务正在执行，请等待完成或先停止队列。";
        }
        else if (pending != null) Answer(false);
    }
}
