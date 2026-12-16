using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using static Toolula.Tidy.App.Ui;

namespace Toolula.Tidy.App;

public partial class HomeView : UserControl
{
    readonly MainVm vm;

    public HomeView(MainVm vm)
    {
        this.vm = vm;
        InitializeComponent();
        DataContext = vm;
        foreach (var c in vm.CatList)
            Cards.Children.Add(Card(c.Glyph, c.Title, c.Desc, c, nameof(CategoryVm.CardText), nameof(CategoryVm.CardSub), () => vm.ShowCategory(c.Kind)));
        void Tool(string glyph, string title, string desc, object source, string path, Section section) =>
            Tools.Children.Add(SmallCard(glyph, title, desc, source, path, () => vm.Page = section));
        Tool("\uE74D", L("卸载程序"), L("连同留下的设置一起清掉"), vm.Uninstall, nameof(UninstallVm.RailText), Section.Uninstall);
        Tool("\uE7E8", L("启动项"), L("登录时自动运行的程序"), vm.Startup, nameof(StartupVm.RailText), Section.Startup);
        Tool("\uE8C8", L("重复文件"), L("内容完全一样，每组留一份"), vm.Dups, nameof(DuplicatesVm.RailText), Section.Duplicates);
        Tool("\uE8A9", L("空间地图"), L("看看空间都被谁占了"), vm, nameof(MainVm.DiskFreeText), Section.Space);
        Tool("\uE90F", L("系统维护"), L("刷新 DNS、图标和缩略图缓存"), vm, "", Section.Maintenance);
        Tool("\uE9D9", L("系统监控"), L("CPU、内存、网络、电池"), vm.Memory, nameof(MemoryVm.MonitorRailText), Section.Memory);
        foreach (var s in new[] { L("只清理你个人文件夹里的缓存和垃圾，不碰系统文件"), L("默认移到回收站，后悔了还能拿回来"),
                                  L("正在运行的程序和浏览器会自动跳过"), L("下载和大文件是你自己的文件，默认不勾选") })
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var icon = Build.Glyph("", 13, "Tidy.Accent");
            icon.Margin = new Thickness(0, 1, 8, 0);
            icon.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            row.Children.Add(Build.Text(s, 12.5, "Tidy.Text2", wrap: true));
            SafetyList.Children.Add(row);
        }
        vm.PropertyChanged += OnVm;
        vm.TotalsChanged += UpdateBar;
        Unloaded += (_, _) => vm.TotalsChanged -= UpdateBar;
        Loaded += (_, _) => { vm.TotalsChanged -= UpdateBar; vm.TotalsChanged += UpdateBar; UpdateBar(); };
        Unloaded += (_, _) => vm.PropertyChanged -= OnVm;
        Loaded += (_, _) => { vm.PropertyChanged -= OnVm; vm.PropertyChanged += OnVm; };
    }

    void OnVm(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainVm.SafeTotal) or "" or null) UpdateBar();
    }

    void UpdateBar() =>
        Proportion.Update([(vm.SafeTotal, "Tidy.Accent"), (vm.ReviewTotal, "Tidy.Gold"), (vm.YourTotal, "Tidy.Mist")]);

    /// <summary>工具卡片: 图标 + 标题 + 一行说明 + 状态</summary>
    static Button SmallCard(string glyph, string title, string desc, object source, string path, Action click)
    {
        var dock = new DockPanel();
        var icon = Build.IconCircle(glyph, 34, 15);
        icon.Margin = new Thickness(0, 0, 12, 0);
        DockPanel.SetDock(icon, Dock.Left);
        dock.Children.Add(icon);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var head = new DockPanel();
        if (path.Length > 0)
        {
            var status = Build.Text("", 11.5, "Tidy.Text2");
            status.SetBinding(TextBlock.TextProperty, new Binding(path) { Source = source });
            DockPanel.SetDock(status, Dock.Right);
            head.Children.Add(status);
        }
        head.Children.Add(Build.Text(title, 13.5, null, FontWeights.SemiBold));
        texts.Children.Add(head);
        texts.Children.Add(Build.Text(desc, 11.5, "Tidy.Text3"));
        dock.Children.Add(texts);
        var border = new Border { Child = dock, Margin = new Thickness(6) };
        border.SetResourceReference(StyleProperty, "Tidy.CardBox");
        border.Padding = new Thickness(14, 12, 14, 12);
        var b = new Button { Content = border };
        b.SetResourceReference(StyleProperty, "Tidy.Plain");
        AutomationPropertiesHelper.Set(b, "tool-" + title, title);
        b.Click += (_, _) => click();
        b.MouseEnter += (_, _) => border.SetResourceReference(Border.BackgroundProperty, "Tidy.CardHover");
        b.MouseLeave += (_, _) => border.SetResourceReference(Border.BackgroundProperty, "Tidy.Card");
        return b;
    }

    void Safe_Click(object sender, RoutedEventArgs e) { vm.SelectSafeOnly(); vm.ShowClean(); }

    void Review_Click(object sender, RoutedEventArgs e) => vm.ShowCategory(vm.BiggestReviewKind);

    void Yours_Click(object sender, RoutedEventArgs e) => vm.ShowCategory(CategoryKind.Downloads);

    /// <summary>「腾出空间…」: 选一个目标, 按 放心删 → 看一眼 → 回收站 的顺序自动勾选</summary>
    void FreeUp_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = FreeUpButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var gb in new[] { 5, 10, 20, 50, 100 })
        {
            var item = new MenuItem { Header = L("腾出 %@ GB", gb) };
            item.Click += (_, _) => vm.SelectToFree(gb * 1_000_000_000L);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var safe = new MenuItem { Header = L("只选放心删的") };
        safe.Click += (_, _) => vm.SelectSafeOnly();
        menu.Items.Add(safe);
        menu.IsOpen = true;
    }

    /// <summary>主页上的卡片: 图标 + 标题 + 说明 + 右边的大小 / 状态</summary>
    static Button Card(string glyph, string title, string desc, object source, string trailingPath, string? subPath, Action click)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = Build.IconCircle(glyph, 42, 18);
        icon.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(icon);
        var texts = new StackPanel { Margin = new Thickness(14, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Build.Text(title, 15, null, FontWeights.SemiBold));
        var d = Build.Text(desc, 12.5, "Tidy.Text2", wrap: true);
        d.MaxHeight = 52;
        texts.Children.Add(d);
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        var main = Build.Text("", 14, null, FontWeights.SemiBold);
        main.HorizontalAlignment = HorizontalAlignment.Right;
        main.SetBinding(TextBlock.TextProperty, new Binding(trailingPath) { Source = source });
        right.Children.Add(main);
        if (subPath != null)
        {
            var sub = Build.Text("", 11.5, "Tidy.Text2");
            sub.HorizontalAlignment = HorizontalAlignment.Right;
            sub.SetBinding(TextBlock.TextProperty, new Binding(subPath) { Source = source });
            right.Children.Add(sub);
        }
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        var border = new Border { Child = grid, Padding = new Thickness(16), Margin = new Thickness(8), MinHeight = 84 };
        border.SetResourceReference(StyleProperty, "Tidy.CardBox");
        var b = new Button { Content = border };
        b.SetResourceReference(StyleProperty, "Tidy.Plain");
        AutomationPropertiesHelper.Set(b, "card-" + title, title);
        b.Click += (_, _) => click();
        b.MouseEnter += (_, _) => border.SetResourceReference(Border.BackgroundProperty, "Tidy.CardHover");
        b.MouseLeave += (_, _) => border.SetResourceReference(Border.BackgroundProperty, "Tidy.Card");
        return b;
    }

    void Machine_Click(object sender, RoutedEventArgs e) => vm.Page = Section.Memory;

    void CleanAll_Click(object sender, RoutedEventArgs e) => _ = vm.RequestClean(Categories.All);

    void FullScan_Click(object sender, RoutedEventArgs e) => _ = vm.ScanFull();

    void UndoRow_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is HistoryRow r) _ = vm.Undo(r.Record.Id);
    }
}
