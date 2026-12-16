using System.Windows.Data;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using static Toolula.Tidy.App.Ui;

namespace Toolula.Tidy.App;

public partial class MemoryView : UserControl, IPage
{
    readonly MainVm vm;

    public MemoryView(MainVm vm)
    {
        this.vm = vm;
        InitializeComponent();
        DataContext = vm;
        Header.Glyph = "";
        Header.Title = L("监控");
        var desc = Build.Bound(nameof(MemoryVm.PressureDesc), 13, "Tidy.Text2");
        desc.TextWrapping = TextWrapping.Wrap;
        Header.Desc = "";
        Header.Bar = desc;
        var right = new StackPanel();
        var big = Build.Bound(nameof(MemoryVm.PressureTitle), 30, null, FontWeights.Bold);
        big.HorizontalAlignment = HorizontalAlignment.Right;
        right.Children.Add(big);
        var sub = Build.Text(L("内存压力"), 12, "Tidy.Text2");
        sub.HorizontalAlignment = HorizontalAlignment.Right;
        right.Children.Add(sub);
        Header.Right = right;
        vm.Memory.PropertyChanged += OnMemChanged;
        Unloaded += (_, _) => vm.Memory.PropertyChanged -= OnMemChanged;
        Loaded += (_, _) => { vm.Memory.PropertyChanged -= OnMemChanged; vm.Memory.PropertyChanged += OnMemChanged; DrawSpark(); };
        BuildMonitor();
        vm.Memory.Sampled += DrawMonitor;
        Unloaded += (_, _) => vm.Memory.Sampled -= DrawMonitor;
        Loaded += (_, _) => { vm.Memory.Sampled -= DrawMonitor; vm.Memory.Sampled += DrawMonitor; };
    }

    // MARK: 系统监控卡片

    readonly Sparkline cpuSpark = new() { Height = 34, BrushKey = "Tidy.Gold", Max = 1 };
    readonly Sparkline diskSpark = new() { Height = 34, BrushKey = "Tidy.Accent" };
    readonly Sparkline netSpark = new() { Height = 34, BrushKey = "Tidy.Good" };

    static Border Tile(string glyph, string title, FrameworkElement big, FrameworkElement? sub, FrameworkElement? extra = null, string? visiblePath = null)
    {
        var stack = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        var g = Build.Glyph(glyph, 12, "Tidy.Text2");
        g.Margin = new Thickness(0, 0, 6, 0);
        head.Children.Add(g);
        head.Children.Add(Build.Text(title, 12, "Tidy.Text2", FontWeights.SemiBold));
        stack.Children.Add(head);
        big.Margin = new Thickness(0, 6, 0, 0);
        stack.Children.Add(big);
        if (sub != null) stack.Children.Add(sub);
        if (extra != null) { extra.Margin = new Thickness(0, 8, 0, 0); stack.Children.Add(extra); }
        var b = new Border { Child = stack, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(14, 12, 14, 12), Width = 180 };
        b.SetResourceReference(StyleProperty, "Tidy.CardBox");
        b.Padding = new Thickness(14, 12, 14, 12);
        if (visiblePath != null) b.SetBinding(VisibilityProperty, new Binding(visiblePath) { Converter = (System.Windows.Data.IValueConverter)Application.Current.FindResource("Vis") });
        return b;
    }

    static TextBlock BigBound(string path)
    {
        var t = Build.Bound(path, 22, "Tidy.Display", FontWeights.SemiBold);
        return t;
    }

    void BuildMonitor()
    {
        var grid = new WrapPanel { Margin = new Thickness(0, 0, -10, 0) };
        grid.Children.Add(Tile("\uE9D9", "CPU", BigBound(nameof(MemoryVm.CpuText)), Build.Bound(nameof(MemoryVm.CpuSub), 11, "Tidy.Text3"), cpuSpark));
        var io = new StackPanel();
        io.Children.Add(Build.Bound(nameof(MemoryVm.DiskReadText), 14, "Tidy.Display", FontWeights.SemiBold));
        io.Children.Add(Build.Bound(nameof(MemoryVm.DiskWriteText), 14, "Tidy.Display", FontWeights.SemiBold));
        grid.Children.Add(Tile("\uEDA2", L("硬盘读写"), io, null, diskSpark));
        var net = new StackPanel();
        net.Children.Add(Build.Bound(nameof(MemoryVm.NetDownText), 14, "Tidy.Display", FontWeights.SemiBold));
        net.Children.Add(Build.Bound(nameof(MemoryVm.NetUpText), 14, "Tidy.Display", FontWeights.SemiBold));
        grid.Children.Add(Tile("\uE968", L("网络"), net, null, netSpark));
        grid.Children.Add(Tile("\uE7F8", L("显卡"), BigBound(nameof(MemoryVm.GpuText)), Build.Bound(nameof(MemoryVm.GpuSub), 11, "Tidy.Text3"), visiblePath: nameof(MemoryVm.HasGpu)));
        var bat = Build.Bound(nameof(MemoryVm.BatteryTitle), 14, "Tidy.Display", FontWeights.SemiBold);
        bat.TextWrapping = TextWrapping.Wrap;
        var batSub = Build.Bound(nameof(MemoryVm.BatterySub), 11, "Tidy.Text3");
        batSub.TextWrapping = TextWrapping.Wrap;
        grid.Children.Add(Tile("\uE83F", L("电池"), bat, batSub, visiblePath: nameof(MemoryVm.HasBattery)));
        var speed = Build.Bound(nameof(MemoryVm.SpeedTitle), 14, "Tidy.Display", FontWeights.SemiBold);
        speed.TextWrapping = TextWrapping.Wrap;
        var speedSub = Build.Bound(nameof(MemoryVm.SpeedDetail), 11, "Tidy.Text3");
        speedSub.TextWrapping = TextWrapping.Wrap;
        grid.Children.Add(Tile("\uEC4A", L("处理器速度"), speed, speedSub));
        var priv = Build.Bound(nameof(MemoryVm.PrivacyText), 14, "Tidy.Display", FontWeights.SemiBold);
        priv.TextWrapping = TextWrapping.Wrap;
        var privSub = Build.Bound(nameof(MemoryVm.PrivacyApps), 11, "Tidy.Warn");
        privSub.TextWrapping = TextWrapping.Wrap;
        grid.Children.Add(Tile("\uE720", L("麦克风和摄像头"), priv, privSub));
        MonitorHost.Children.Add(grid);

        // AI 编程助手用量 (Claude Code、Codex、Gemini; 只读本机的会话记录)
        var agents = new StackPanel();
        var agentHead = new DockPanel();
        var total = Build.Bound(nameof(MemoryVm.AgentTotal), 11.5, "Tidy.Text2");
        DockPanel.SetDock(total, Dock.Right);
        agentHead.Children.Add(total);
        agentHead.Children.Add(Build.Text(L("AI 编程助手用量"), 14, null, FontWeights.SemiBold));
        agents.Children.Add(agentHead);
        var list = new ItemsControl { Margin = new Thickness(0, 6, 0, 0) };
        list.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(MemoryVm.AgentRows)));
        list.ItemTemplate = AgentTemplate();
        agents.Children.Add(list);
        var agentCard = new Border { Child = agents };
        agentCard.SetResourceReference(StyleProperty, "Tidy.CardBox");
        agentCard.SetBinding(VisibilityProperty, new Binding(nameof(MemoryVm.HasAgents)) { Converter = (System.Windows.Data.IValueConverter)Application.Current.FindResource("Vis") });
        MonitorHost.Children.Add(agentCard);

        // 硬盘健康 (存储空间的健康状态, 和「设置 › 存储 › 磁盘和卷」里一样)
        var health = new StackPanel();
        health.Children.Add(Build.Text(L("硬盘健康"), 14, null, FontWeights.SemiBold));
        var hl = new ItemsControl { Margin = new Thickness(0, 6, 0, 0) };
        hl.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(MemoryVm.DiskHealthList)));
        hl.ItemTemplate = HealthTemplate();
        health.Children.Add(hl);
        var healthCard = new Border { Child = health, Margin = new Thickness(0, 10, 0, 0) };
        healthCard.SetResourceReference(StyleProperty, "Tidy.CardBox");
        healthCard.SetBinding(VisibilityProperty, new Binding(nameof(MemoryVm.HasDiskHealth)) { Converter = (System.Windows.Data.IValueConverter)Application.Current.FindResource("Vis") });
        MonitorHost.Children.Add(healthCard);
    }

    static DataTemplate AgentTemplate()
    {
        var row = new FrameworkElementFactory(typeof(DockPanel));
        row.SetValue(MarginProperty, new Thickness(0, 4, 0, 4));
        var value = new FrameworkElementFactory(typeof(TextBlock));
        value.SetValue(DockPanel.DockProperty, Dock.Right);
        value.SetBinding(TextBlock.TextProperty, new Binding(nameof(AgentRow.Last5h)));
        value.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        row.AppendChild(value);
        var text = new FrameworkElementFactory(typeof(StackPanel));
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, new Binding(nameof(AgentRow.Label)));
        text.AppendChild(name);
        var sub = new FrameworkElementFactory(typeof(TextBlock));
        sub.SetBinding(TextBlock.TextProperty, new Binding(nameof(AgentRow.Sub)));
        sub.SetValue(TextBlock.FontSizeProperty, 11.0);
        sub.SetResourceReference(TextBlock.ForegroundProperty, "Tidy.Text3");
        text.AppendChild(sub);
        var limit = new FrameworkElementFactory(typeof(TextBlock));
        limit.SetBinding(TextBlock.TextProperty, new Binding(nameof(AgentRow.LimitText)));
        limit.SetBinding(VisibilityProperty, new Binding(nameof(AgentRow.Limited)) { Converter = (System.Windows.Data.IValueConverter)Application.Current.FindResource("Vis") });
        limit.SetValue(TextBlock.FontSizeProperty, 11.0);
        limit.SetResourceReference(TextBlock.ForegroundProperty, "Tidy.Warn");
        text.AppendChild(limit);
        row.AppendChild(text);
        return new DataTemplate { VisualTree = row };
    }

    static DataTemplate HealthTemplate()
    {
        var row = new FrameworkElementFactory(typeof(DockPanel));
        row.SetValue(MarginProperty, new Thickness(0, 3, 0, 3));
        var value = new FrameworkElementFactory(typeof(TextBlock));
        value.SetValue(DockPanel.DockProperty, Dock.Right);
        value.SetBinding(TextBlock.TextProperty, new Binding(nameof(DiskHealth.StatusText)));
        value.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        row.AppendChild(value);
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, new Binding(nameof(DiskHealth.Name)));
        name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        row.AppendChild(name);
        return new DataTemplate { VisualTree = row };
    }

    void DrawMonitor()
    {
        var m = vm.Memory;
        cpuSpark.Update([.. m.CpuHistory]);
        double dmax = Math.Max(1_000_000, m.DiskHistory.DefaultIfEmpty(0).Max());
        diskSpark.Max = dmax;
        diskSpark.Update([.. m.DiskHistory]);
        double nmax = Math.Max(100_000, m.NetHistory.DefaultIfEmpty(0).Max());
        netSpark.Max = nmax;
        netSpark.Update([.. m.NetHistory]);
    }

    void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (CpuList == null || MemList == null) return;
        bool cpu = ByCpu.IsChecked == true;
        CpuList.Visibility = cpu ? Visibility.Visible : Visibility.Collapsed;
        MemList.Visibility = cpu ? Visibility.Collapsed : Visibility.Visible;
        ListTitle.Text = cpu ? L("占用 CPU 最多的程序") : L("占用内存最多的程序");
    }

    void ForceCpu_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is CpuRow r) _ = vm.Memory.QuitCpu(r.Group, true);
    }

    public void OnShown()
    {
        _ = vm.Memory.RefreshGroups();
        UpdateFloatButton();
        if (!vm.Memory.HasDiskHealth) _ = vm.Memory.RefreshDiskHealth();
        if (vm.Settings.ShowAgentUsage) _ = vm.Memory.RefreshAgents();
    }

    void UpdateFloatButton() =>
        FloatButton.Content = ((App)Application.Current).FloatShown ? L("隐藏悬浮窗") : L("显示悬浮窗");

    async void Free_Click(object sender, RoutedEventArgs e)
    {
        FreeButton.IsEnabled = false;
        try
        {
            // 悬浮窗开着就经过它, 让环也播放动画
            var r = ((App)Application.Current).Float is { } f ? await f.Free() : await vm.FreeMemory();
            if (r != null) vm.Show(MainVm.FreedText(r));
        }
        finally
        {
            FreeButton.IsEnabled = true;
            _ = vm.Memory.RefreshGroups();
        }
    }

    void Float_Click(object sender, RoutedEventArgs e)
    {
        var app = (App)Application.Current;
        app.SetFloat(!app.FloatShown);
        UpdateFloatButton();
    }

    void OnMemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is "" or null) DrawSpark();
    }

    /// <summary>最近 2 分钟的内存使用率折线</summary>
    void DrawSpark()
    {
        Spark.Children.Clear();
        double w = SparkHost.ActualWidth, h = SparkHost.ActualHeight;
        var data = vm.Memory.LoadHistory;
        if (w < 10 || data.Count < 2) return;
        var line = new Polyline { StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
        line.SetResourceReference(Shape.StrokeProperty, "Tidy.Accent");
        for (int i = 0; i < data.Count; i++)
        {
            double x = w * i / 59.0;
            double y = h - 6 - (h - 12) * Math.Clamp(data[i] / 100.0, 0, 1);
            line.Points.Add(new Point(x, y));
        }
        Spark.Children.Add(line);
    }

    void Refresh_Click(object sender, RoutedEventArgs e) => _ = vm.Memory.RefreshGroups();

    void Quit_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ProcessGroup g) _ = vm.Memory.Quit(g, false);
    }

    void Force_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ProcessGroup g) _ = vm.Memory.Quit(g, true);
    }
}
