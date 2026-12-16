using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using static Toolula.Tidy.App.Ui;

namespace Toolula.Tidy.App;

public partial class UninstallView : UserControl, IPage
{
    readonly MainVm vm;
    bool filling;

    public UninstallView(MainVm vm)
    {
        this.vm = vm;
        InitializeComponent();
        DataContext = vm;
        filling = true;
        SortCombo.Items.Add(L("按名称"));
        SortCombo.Items.Add(L("按大小"));
        SortCombo.Items.Add(L("按安装日期"));
        SortCombo.SelectedIndex = (int)vm.Uninstall.Sort;
        filling = false;
        BuildTabs();
    }

    public void OnShown() => vm.Uninstall.LoadIfNeeded();

    // MARK: 分段: 已安装 / 残留 / 装了两份

    FrameworkElement orphanPanel = null!, twicePanel = null!;
    StackPanel twiceList = null!;

    void BuildTabs()
    {
        Content = null;
        var root = new DockPanel();
        var bar = new Border { Padding = new Thickness(16, 10, 16, 10), BorderThickness = new Thickness(0, 0, 0, 1) };
        bar.SetResourceReference(Border.BorderBrushProperty, "Tidy.Stroke");
        var seg = new StackPanel { Orientation = Orientation.Horizontal };
        var segBox = new Border { CornerRadius = new CornerRadius(8), Child = seg, HorizontalAlignment = HorizontalAlignment.Left };
        segBox.SetResourceReference(Border.BackgroundProperty, "Tidy.Well");
        bar.Child = segBox;
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        var host = new Grid();
        root.Children.Add(host);
        host.Children.Add(InstalledPanel);
        orphanPanel = BuildOrphans();
        twicePanel = BuildTwice();
        host.Children.Add(orphanPanel);
        host.Children.Add(twicePanel);
        void Tab(string title, FrameworkElement panel, string id, Action? onShow = null)
        {
            var r = new RadioButton { Content = title, GroupName = "uninstall-tabs", IsChecked = panel == InstalledPanel };
            r.SetResourceReference(StyleProperty, "Tidy.Segment");
            System.Windows.Automation.AutomationProperties.SetAutomationId(r, id);
            r.Checked += (_, _) =>
            {
                foreach (UIElement c in host.Children) c.Visibility = c == panel ? Visibility.Visible : Visibility.Collapsed;
                onShow?.Invoke();
            };
            seg.Children.Add(r);
        }
        Tab(L("已安装"), InstalledPanel, "tab-installed");
        Tab(L("残留"), orphanPanel, "tab-orphans", () => { if (!vm.Uninstall.OrphansScanned) _ = vm.Uninstall.ScanOrphans(); });
        Tab(L("装了两份"), twicePanel, "tab-twice", () => { vm.Uninstall.LoadIfNeeded(); FillTwice(); });
        orphanPanel.Visibility = twicePanel.Visibility = Visibility.Collapsed;
        Content = root;
        vm.Uninstall.PropertyChanged += OnUninstallChanged;
        Unloaded += (_, _) => vm.Uninstall.PropertyChanged -= OnUninstallChanged;
        Loaded += (_, _) => { vm.Uninstall.PropertyChanged -= OnUninstallChanged; vm.Uninstall.PropertyChanged += OnUninstallChanged; };
    }

    void OnUninstallChanged(object? s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UninstallVm.Twice) && twicePanel.Visibility == Visibility.Visible) FillTwice();
    }

    FrameworkElement BuildOrphans()
    {
        var dock = new DockPanel { DataContext = vm.Uninstall };
        var head = new DockPanel { Margin = new Thickness(28, 18, 28, 10) };
        var rescan = new Button { Content = L("重新扫描"), Margin = new Thickness(10, 0, 0, 0) };
        rescan.SetResourceReference(StyleProperty, "Tidy.Button");
        rescan.Click += (_, _) => _ = vm.Uninstall.ScanOrphans();
        DockPanel.SetDock(rescan, Dock.Right);
        head.Children.Add(rescan);
        var titles = new StackPanel();
        titles.Children.Add(Build.Text(L("已卸载程序的残留"), 17, null, FontWeights.SemiBold));
        var desc = Build.Bound(nameof(UninstallVm.OrphanText), 12.5, "Tidy.Text2");
        desc.TextWrapping = TextWrapping.Wrap;
        titles.Children.Add(desc);
        head.Children.Add(titles);
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);

        var footer = new Border { Padding = new Thickness(28, 12, 28, 12), BorderThickness = new Thickness(0, 1, 0, 0) };
        footer.SetResourceReference(Border.BorderBrushProperty, "Tidy.Stroke");
        footer.SetResourceReference(Border.BackgroundProperty, "Tidy.Card");
        var fd = new DockPanel();
        var remove = new Button { Content = L("移到回收站"), MinWidth = 130 };
        remove.SetResourceReference(StyleProperty, "Tidy.Primary");
        remove.Click += (_, _) => _ = vm.Uninstall.RemoveOrphans();
        System.Windows.Automation.AutomationProperties.SetAutomationId(remove, "orphans-remove");
        DockPanel.SetDock(remove, Dock.Right);
        fd.Children.Add(remove);
        fd.Children.Add(Build.Bound(nameof(UninstallVm.OrphanSelectedText), 13, "Tidy.Text2"));
        footer.Child = fd;
        DockPanel.SetDock(footer, Dock.Bottom);
        dock.Children.Add(footer);

        var busy = new ProgressBar { IsIndeterminate = true, Width = 180, Height = 4, VerticalAlignment = VerticalAlignment.Center };
        busy.SetBinding(VisibilityProperty, new Binding(nameof(UninstallVm.OrphansScanning)) { Converter = (IValueConverter)FindResource("Vis") });
        var list = new ItemsControl { Margin = new Thickness(18, 0, 18, 8) };
        list.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(UninstallVm.Orphans)));
        list.ItemTemplate = OrphanTemplate();
        var grid = new Grid();
        grid.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        grid.Children.Add(busy);
        dock.Children.Add(grid);
        return dock;
    }

    DataTemplate OrphanTemplate()
    {
        var row = new FrameworkElementFactory(typeof(DockPanel));
        row.SetValue(MarginProperty, new Thickness(0, 3, 0, 3));
        var check = new FrameworkElementFactory(typeof(CheckBox));
        check.SetValue(DockPanel.DockProperty, Dock.Left);
        check.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        check.SetValue(MarginProperty, new Thickness(0, 0, 10, 0));
        check.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(CleanItem.Selected)) { Mode = BindingMode.TwoWay });
        row.AppendChild(check);
        var icon = new FrameworkElementFactory(typeof(Image));
        icon.SetValue(DockPanel.DockProperty, Dock.Left);
        icon.SetValue(WidthProperty, 26.0);
        icon.SetValue(HeightProperty, 26.0);
        icon.SetValue(MarginProperty, new Thickness(0, 0, 10, 0));
        icon.SetBinding(Image.SourceProperty, new Binding(nameof(CleanItem.RevealPath)) { Converter = (IValueConverter)FindResource("Icon") });
        row.AppendChild(icon);
        var size = new FrameworkElementFactory(typeof(TextBlock));
        size.SetValue(DockPanel.DockProperty, Dock.Right);
        size.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        size.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        size.SetValue(MinWidthProperty, 80.0);
        size.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
        size.SetBinding(TextBlock.TextProperty, new Binding(nameof(CleanItem.SizeText)));
        row.AppendChild(size);
        var reveal = new FrameworkElementFactory(typeof(Button));
        reveal.SetValue(DockPanel.DockProperty, Dock.Right);
        reveal.SetResourceReference(StyleProperty, "Tidy.SubtleButton");
        reveal.SetValue(ContentProperty, "\uE721");
        reveal.SetResourceReference(FontFamilyProperty, "Tidy.Icons");
        reveal.SetValue(ToolTipProperty, L("在资源管理器中显示"));
        reveal.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler(RevealLeftover_Click));
        row.AppendChild(reveal);
        var texts = new FrameworkElementFactory(typeof(StackPanel));
        texts.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, new Binding(nameof(CleanItem.Name)));
        name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        texts.AppendChild(name);
        var detail = new FrameworkElementFactory(typeof(TextBlock));
        detail.SetBinding(TextBlock.TextProperty, new Binding(nameof(CleanItem.Detail)));
        detail.SetResourceReference(StyleProperty, "Tidy.Caption");
        detail.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        texts.AppendChild(detail);
        row.AppendChild(texts);
        return new DataTemplate { VisualTree = row };
    }

    FrameworkElement BuildTwice()
    {
        var stack = new StackPanel { Margin = new Thickness(28, 18, 28, 28) };
        stack.Children.Add(Build.Text(L("装了两份的程序"), 17, null, FontWeights.SemiBold));
        var desc = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, DataContext = vm.Uninstall };
        desc.SetBinding(TextBlock.TextProperty, new Binding(nameof(UninstallVm.TwiceText)));
        desc.SetResourceReference(TextBlock.ForegroundProperty, "Tidy.Text2");
        stack.Children.Add(desc);
        twiceList = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        stack.Children.Add(twiceList);
        return new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    void FillTwice()
    {
        twiceList.Children.Clear();
        foreach (var g in vm.Uninstall.Twice)
        {
            var card = new StackPanel();
            card.Children.Add(Build.Text(g.Name, 14, null, FontWeights.SemiBold));
            bool first = true;
            foreach (var app in g.Apps)
            {
                var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
                var img = new Image { Width = 24, Height = 24, Margin = new Thickness(0, 0, 10, 0), Source = IconCache.Get(app.IconPath) };
                DockPanel.SetDock(img, Dock.Left);
                row.Children.Add(img);
                var b = new Button { Content = L("卸载这一份"), Padding = new Thickness(10, 4, 10, 4) };
                b.SetResourceReference(StyleProperty, "Tidy.Button");
                var target = app;
                b.Click += (_, _) => _ = vm.Uninstall.UninstallCopy(target);
                DockPanel.SetDock(b, Dock.Right);
                row.Children.Add(b);
                if (first)
                {
                    var keep = new Border { Child = Build.Text(L("建议留下"), 11.5, "Tidy.Good", FontWeights.SemiBold), Margin = new Thickness(0, 0, 8, 0) };
                    keep.SetResourceReference(StyleProperty, "Tidy.Badge");
                    DockPanel.SetDock(keep, Dock.Right);
                    row.Children.Add(keep);
                }
                var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                texts.Children.Add(Build.Text($"{app.Name} {app.Version}".Trim(), 13));
                var where = string.Join(" · ", new[] { app.Publisher, app.InstallDate?.ToString("d", Loc.Culture) ?? "", app.InstallLocation ?? "" }.Where(x => x.Length > 0));
                texts.Children.Add(Build.Text(where, 11.5, "Tidy.Text3"));
                row.Children.Add(texts);
                card.Children.Add(row);
                first = false;
            }
            var border = new Border { Child = card, Margin = new Thickness(0, 0, 0, 10) };
            border.SetResourceReference(StyleProperty, "Tidy.CardBox");
            twiceList.Children.Add(border);
        }
    }

    void Sort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!filling && SortCombo.SelectedIndex >= 0) vm.Uninstall.Sort = (AppSort)SortCombo.SelectedIndex;
    }

    void Reload_Click(object sender, RoutedEventArgs e) => _ = vm.Uninstall.Load();

    void App_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is InstalledApp a) vm.Uninstall.Selected = a;
    }

    void Uninstall_Click(object sender, RoutedEventArgs e) => _ = vm.Uninstall.UninstallSelected();

    void CancelWait_Click(object sender, RoutedEventArgs e) => vm.Uninstall.CancelWait();

    void OpenLocation_Click(object sender, RoutedEventArgs e)
    {
        if (vm.Uninstall.Selected?.InstallLocation is { } p) ShellUtil.Open(p);
    }

    void RevealLeftover_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is CleanItem item) ShellUtil.Reveal(item.RevealPath);
    }

    void AppsSettings_Click(object sender, RoutedEventArgs e) => ShellUtil.Open("ms-settings:appsfeatures");
}
