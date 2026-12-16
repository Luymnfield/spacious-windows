using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using static Toolula.Tidy.App.Ui;

namespace Toolula.Tidy.App;

public partial class MainWindow : Window
{
    readonly MainVm vm;
    readonly Dictionary<Section, Button> rail = [];
    readonly Dictionary<Section, FrameworkElement> pages = [];

    public MainWindow(MainVm vm)
    {
        this.vm = vm;
        InitializeComponent();
        DataContext = vm;
        BuildRail();
        vm.PageChanged += ShowPage;
        Closed += (_, _) => { vm.PageChanged -= ShowPage; vm.WindowActive = null; };
        Closing += OnClosing;
        SourceInitialized += (_, _) => Frame.Apply(this);
        ShowPage();
        PreviewKeyDown += OnKey;
        vm.WindowActive = () => IsActive;
    }

    /// <summary>
    /// 真的关掉 (换语言重建、进入后台、退出). 否则点关闭时: 开着「后台运行」就进入后台
    /// (托盘图标和悬浮窗继续工作, 窗口释放掉, 只占很少的内存), 关着就退出
    /// </summary>
    public bool ForceClose { get; set; }

    void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (ForceClose) return;
        var app = (App)Application.Current;
        e.Cancel = true;
        Dispatcher.BeginInvoke(app.CanRunInBackground ? app.GoBackground : app.Quit);
    }

    static readonly Section[] Order =
        [Section.Home, Section.Clean, Section.Uninstall, Section.Startup, Section.Duplicates, Section.Space, Section.Maintenance, Section.Memory, Section.Utilities, Section.Recovery];

    void OnKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.Z && vm.ToastUndo is { } id) { _ = vm.Undo(id); e.Handled = true; }
        else if (e.Key == Key.R) { _ = vm.ScanFull(); e.Handled = true; }
        else if (e.Key is >= Key.D1 and <= Key.D9 or >= Key.NumPad1 and <= Key.NumPad9)
        {
            int n = e.Key >= Key.NumPad1 ? e.Key - Key.NumPad1 : e.Key - Key.D1;
            vm.Page = Order[n];
            e.Handled = true;
        }
    }

    // MARK: 左侧栏

    void BuildRail()
    {
        AddRail(Section.Home, "", L("概览"), "", "rail-home");
        AddRail(Section.Clean, "", L("清理"), nameof(MainVm.RailCleanText), "rail-clean");
        AddRail(Section.Uninstall, "", L("卸载"), "Uninstall.RailText", "rail-uninstall");
        AddRail(Section.Startup, "", L("启动项"), "Startup.RailText", "rail-startup");
        AddRail(Section.Duplicates, "", L("重复项"), "Dups.RailText", "rail-duplicates");
        AddRail(Section.Space, "", L("空间"), nameof(MainVm.DiskFreeText), "rail-space");
        AddRail(Section.Maintenance, "", L("维护"), "", "rail-maintenance");
        AddRail(Section.Memory, "", L("监控"), "Memory.MonitorRailText", "rail-memory");
        AddRail(Section.Utilities, "", L("工具"), "Utilities.RailText", "rail-utilities");
        AddRail(Section.Recovery, "\uE81C", L("找回"), "", "rail-recovery");
    }

    void AddRail(Section section, string glyph, string title, string subPath, string automationId)
    {
        var indicator = new Border { Width = 3, Height = 16, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 0, 9, 0), Background = Brushes.Transparent };
        var icon = new TextBlock { Text = glyph, FontSize = 15, Width = 22, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(StyleProperty, "Tidy.Glyph");
        var name = new TextBlock { Text = title, FontSize = 13, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var sub = new TextBlock { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 76, Margin = new Thickness(6, 0, 0, 0) };
        if (subPath.Length > 0) sub.SetBinding(TextBlock.TextProperty, new Binding(subPath));
        sub.SetResourceReference(TextBlock.ForegroundProperty, "Tidy.RailMuted");
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(indicator, Dock.Left); DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(sub, Dock.Right);
        row.Children.Add(indicator); row.Children.Add(icon); row.Children.Add(sub); row.Children.Add(name);
        var border = new Border { Height = 36, CornerRadius = new CornerRadius(9), Child = row, Background = Brushes.Transparent, Padding = new Thickness(0, 0, 10, 0) };
        int n = Array.IndexOf(Order, section) + 1;
        var b = new Button { Content = border, Margin = new Thickness(0, 1, 0, 1), HorizontalContentAlignment = HorizontalAlignment.Stretch, ToolTip = n <= 9 ? $"{title}  (Ctrl+{n})" : title };
        b.SetResourceReference(StyleProperty, "Tidy.Plain");
        AutomationPropertiesHelper.Set(b, automationId, title);
        b.Click += (_, _) => vm.Page = section;
        b.MouseEnter += (_, _) => { if (vm.Page != section) border.SetResourceReference(Border.BackgroundProperty, "Tidy.RailHover"); };
        b.MouseLeave += (_, _) => { if (vm.Page != section) border.Background = Brushes.Transparent; };
        RailButtons.Children.Add(b);
        rail[section] = b;
    }

    void UpdateRail()
    {
        foreach (var (section, b) in rail)
        {
            var border = (Border)b.Content;
            var row = (DockPanel)border.Child;
            bool on = vm.Page == section;
            if (on) border.SetResourceReference(Border.BackgroundProperty, "Tidy.RailSelected");
            else border.Background = Brushes.Transparent;
            var indicator = (Border)row.Children[0];
            if (on) indicator.SetResourceReference(Border.BackgroundProperty, "Tidy.RailAccent"); else indicator.Background = Brushes.Transparent;
            ((TextBlock)row.Children[1]).SetResourceReference(TextBlock.ForegroundProperty, on ? "Tidy.RailAccent" : "Tidy.RailMuted");
            var name = (TextBlock)row.Children[3];
            name.SetResourceReference(TextBlock.ForegroundProperty, on ? "Tidy.RailTextOn" : "Tidy.RailText");
            name.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    // MARK: 页面

    void ShowPage()
    {
        if (!pages.TryGetValue(vm.Page, out var page))
        {
            page = vm.Page switch
            {
                Section.Clean => new CleanView(vm),
                Section.Uninstall => new UninstallView(vm),
                Section.Startup => new StartupView(vm),
                Section.Duplicates => new DuplicatesView(vm),
                Section.Space => new SpaceView(vm),
                Section.Maintenance => new MaintenanceView(vm),
                Section.Memory => new MemoryView(vm),
                Section.Utilities => new UtilitiesView(vm),
                Section.Recovery => new RecoveryView(vm),
                _ => new HomeView(vm),
            };
            pages[vm.Page] = page;
        }
        PageHost.Content = page;
        if (page is IPage p) p.OnShown();
        UpdateRail();
    }

    void Logo_Click(object sender, RoutedEventArgs e) => vm.Page = Section.Home;

    void Disk_Click(object sender, RoutedEventArgs e) => vm.Page = Section.Space;

    void Toast_Click(object sender, MouseButtonEventArgs e) => vm.HideToast();

    void ToastDetails_Click(object sender, RoutedEventArgs e) => vm.ShowFailures();

    void ToastUndo_Click(object sender, RoutedEventArgs e)
    {
        if (vm.ToastUndo is { } id) _ = vm.Undo(id);
    }

    // MARK: 设置菜单

    MenuItem Toggle(string header, bool value, Action<bool> set, string? tip = null)
    {
        var item = new MenuItem { Header = header, IsCheckable = true, IsChecked = value, ToolTip = tip };
        item.Click += (_, _) => set(item.IsChecked);
        return item;
    }

    void Settings_Click(object sender, RoutedEventArgs e)
    {
        var s = vm.Settings;
        var app = (App)Application.Current;
        var menu = new ContextMenu { PlacementTarget = SettingsButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };

        menu.Items.Add(Toggle(L("清理时直接删除（不经过回收站）"), s.DeleteDirectly, vm.SetDeleteDirectly));
        menu.Items.Add(new MenuItem { Header = L("下载和大文件永远只移到回收站"), IsEnabled = false });
        menu.Items.Add(new Separator());

        menu.Items.Add(Toggle(L("记住每次扫描的变化"), s.RememberChanges, vm.SetRemember, L("只记大小，用来显示哪里变大了。存在这台电脑上")));
        menu.Items.Add(Toggle(L("空间不够时提醒"), s.LowSpaceAlert, on => { s.LowSpaceAlert = on; s.LowSpaceFired = false; vm.SaveSettings(); },
                              L("系统盘剩余不到 20 GB（或 5%）时，从通知区域图标弹出提醒")));
        menu.Items.Add(Toggle(L("每周总结"), s.WeeklySummary, on => { s.WeeklySummary = on; vm.SaveSettings(); },
                              L("每周在后台扫描一次，告诉你可以腾出多少")));
        menu.Items.Add(Toggle(L("每周自动清理放心删的项"), s.WeeklyAutoClean, on => { s.WeeklyAutoClean = on; if (on) s.WeeklySummary = true; vm.SaveSettings(); },
                              L("只清理缓存这类放心删的项，移到回收站，可以撤销")));
        menu.Items.Add(Toggle(L("扫描其他磁盘上的项目"), s.ExternalProjects, on => { s.ExternalProjects = on; ProjectJunk.IncludeOtherDrives = on; vm.SaveSettings(); }));
        menu.Items.Add(new Separator());

        var theme = new MenuItem { Header = L("外观") };
        foreach (var (code, label) in new[] { ("system", L("跟随系统")), ("light", L("白天模式")), ("dark", L("夜间模式")) })
        {
            var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = s.Theme == code };
            item.Click += (_, _) => { s.Theme = code; vm.SaveSettings(); ThemeManager.Apply(code); };
            theme.Items.Add(item);
        }
        menu.Items.Add(theme);
        menu.Items.Add(Toggle(L("关掉窗口后在后台运行"), s.RunInBackground, on => { s.RunInBackground = on; vm.SaveSettings(); },
                              L("托盘图标和面板随时可以打开，只占很少的内存。要完全退出，在托盘面板或菜单里点「退出」")));
        menu.Items.Add(Toggle(L("登录 Windows 时打开"), LoginItem.Enabled, on =>
        {
            try { LoginItem.Set(on); }
            catch (Exception ex) { vm.Report(L("没能更改登录时打开：%@", Safety.Reason(ex))); }
        }, L("只在后台打开托盘图标，不显示窗口")));
        menu.Items.Add(Toggle(L("在任务栏通知区域显示图标"), app.TrayShown, on => app.SetTray(on)));
        var opacity = new MenuItem { Header = L("托盘面板透明度…") };
        opacity.Click += (_, _) => TrayOpacityWindow.Open(vm);
        menu.Items.Add(opacity);
        menu.Items.Add(Toggle(L("显示 AI 编程助手用量"), s.ShowAgentUsage, on => { s.ShowAgentUsage = on; vm.SaveSettings(); if (on) _ = vm.Memory.RefreshAgents(); },
                              L("读取 Claude Code、Codex、Gemini 在这台电脑上的会话记录，只在本机统计")));
        menu.Items.Add(Toggle(L("显示悬浮窗"), app.FloatShown, on => app.SetFloat(on)));

        // 「语言」后面总带上英文 Language, 看不懂当前语言的人也能找到
        var lang = new MenuItem { Header = Loc.Language == "en" ? "Language" : L("语言") + " · Language" };
        var sys = new MenuItem { Header = L("跟随系统"), IsCheckable = true, IsChecked = s.Language == Loc.System };
        sys.Click += (_, _) => app.ChangeLanguage(Loc.System);
        lang.Items.Add(sys);
        lang.Items.Add(new Separator());
        foreach (var (code, name) in Loc.Supported)
        {
            var item = new MenuItem { Header = name, IsCheckable = true, IsChecked = s.Language == code };
            item.Click += (_, _) => app.ChangeLanguage(code);
            lang.Items.Add(item);
        }
        menu.Items.Add(lang);
        menu.Items.Add(new Separator());
        menu.Items.Add(Toggle(L("自动检查更新"), s.AutoUpdate, on => { s.AutoUpdate = on; vm.SaveSettings(); },
                              L("每天从 GitHub 检查一次。下载的新版本要验证签名才会安装")));
        var update = new MenuItem { Header = L("检查更新…") };
        update.Click += (_, _) => _ = app.CheckForUpdates(manual: true);
        menu.Items.Add(update);
        var site = new MenuItem { Header = L("访问网站") };
        site.Click += (_, _) => ShellUtil.Open("https://github.com/Luymnfield/spacious-windows");
        menu.Items.Add(site);
        var about = new MenuItem { Header = L("关于 Spacious") };
        about.Click += (_, _) => vm.Show($"Spacious {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)} · {Environment.OSVersion.VersionString}");
        menu.Items.Add(about);
        var quit = new MenuItem { Header = L("退出") };
        quit.Click += (_, _) => app.Quit();
        menu.Items.Add(quit);
        menu.IsOpen = true;
    }
}

/// <summary>页面显示出来时要做的事 (例如第一次进入时扫描)</summary>
public interface IPage
{
    void OnShown();
}

public static class AutomationPropertiesHelper
{
    public static void Set(DependencyObject o, string id, string name)
    {
        System.Windows.Automation.AutomationProperties.SetAutomationId(o, id);
        System.Windows.Automation.AutomationProperties.SetName(o, name);
    }
}
