using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using static Toolula.Tidy.App.Ui;

namespace Toolula.Tidy.App;

/// <summary>页面共用: 标题 + 可以滚动的内容</summary>
public abstract class ToolPage : UserControl
{
    protected readonly MainVm vm;
    protected readonly PageHeader Header = new();
    protected readonly StackPanel Body = new() { Margin = new Thickness(28, 18, 28, 28) };

    protected ToolPage(MainVm vm, string glyph, string title, string desc)
    {
        this.vm = vm;
        DataContext = vm;
        Header.Glyph = glyph;
        Header.Title = title;
        Header.Desc = desc;
        var dock = new DockPanel();
        DockPanel.SetDock(Header, Dock.Top);
        dock.Children.Add(Header);
        dock.Children.Add(new ScrollViewer { Content = Body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Content = dock;
    }

    protected static Border Card(UIElement child, Thickness? margin = null)
    {
        var b = new Border { Child = child, Margin = margin ?? new Thickness(0, 0, 0, 12) };
        b.SetResourceReference(StyleProperty, "Tidy.CardBox");
        return b;
    }

    protected static TextBlock SectionTitle(string text)
    {
        var t = new TextBlock { Text = text, Margin = new Thickness(2, 6, 0, 8) };
        t.SetResourceReference(StyleProperty, "Tidy.Section");
        return t;
    }

    protected static Button Btn(string text, Action click, string style = "Tidy.Button")
    {
        var b = new Button { Content = text, Padding = new Thickness(14, 6, 14, 6), VerticalAlignment = VerticalAlignment.Center };
        b.SetResourceReference(StyleProperty, style);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>一行: 图标方块 + 标题 / 说明 + 右边的控件</summary>
    protected static DockPanel ToolRow(string glyph, string title, FrameworkElement detail, FrameworkElement? right)
    {
        var row = new DockPanel();
        var icon = Build.IconCircle(glyph, 38, 17);
        icon.Margin = new Thickness(0, 0, 14, 0);
        icon.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        if (right != null)
        {
            right.Margin = new Thickness(14, 0, 0, 0);
            right.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
        }
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Build.Text(title, 14, null, FontWeights.SemiBold));
        detail.Margin = new Thickness(0, 3, 0, 0);
        text.Children.Add(detail);
        row.Children.Add(text);
        return row;
    }
}

// MARK: 系统维护

public sealed class MaintenanceView : ToolPage
{
    readonly Dictionary<string, (Button Run, TextBlock Status)> rows = [];

    public MaintenanceView(MainVm vm) : base(vm, "", L("系统维护"), L("刷新 Windows 自带的缓存和服务。每一项都会先显示要运行的命令，由你确认"))
    {
        var admin = vm.Maint.AdminCount;
        Header.Bar = Build.Text(L("只运行 Windows 自带的命令，不删除你的文件。带盾牌的项需要管理员确认（会弹出系统的确认框）。"), 12, "Tidy.Text2", wrap: true);
        foreach (var group in vm.Maint.Tasks.GroupBy(t => t.Group))
        {
            Body.Children.Add(SectionTitle(Maintenance.GroupTitle(group.Key)));
            var list = new StackPanel();
            bool first = true;
            foreach (var task in group)
            {
                var detail = new StackPanel();
                detail.Children.Add(Build.Text(task.Detail, 12, "Tidy.Text2", wrap: true));
                var cmd = new Border { Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
                                       Child = new TextBlock { Text = task.Preview, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 11, TextWrapping = TextWrapping.Wrap } };
                cmd.SetResourceReference(StyleProperty, "Tidy.WellBox");
                ((TextBlock)cmd.Child).SetResourceReference(TextBlock.ForegroundProperty, "Tidy.Text2");
                detail.Children.Add(cmd);
                var status = Build.Text("", 11.5, "Tidy.Good");
                status.Margin = new Thickness(0, 4, 0, 0);
                detail.Children.Add(status);

                var run = new Button { Padding = new Thickness(14, 6, 14, 6) };
                var content = new StackPanel { Orientation = Orientation.Horizontal };
                if (task.RequiresAdmin)
                {
                    var shield = Build.Glyph("", 12);
                    shield.Margin = new Thickness(0, 0, 6, 0);
                    content.Children.Add(shield);
                }
                content.Children.Add(new TextBlock { Text = L("运行") });
                run.Content = content;
                run.SetResourceReference(StyleProperty, "Tidy.Button");
                run.Click += async (_, _) => await vm.Maint.Run(task);
                System.Windows.Automation.AutomationProperties.SetAutomationId(run, "maint-" + task.Id);
                var row = ToolRow(task.Glyph, task.Title, detail, run);
                row.Margin = new Thickness(0, first ? 0 : 14, 0, 0);
                first = false;
                list.Children.Add(row);
                rows[task.Id] = (run, status);
            }
            Body.Children.Add(Card(list));
        }
        vm.Maint.Changed += Update;
        Unloaded += (_, _) => vm.Maint.Changed -= Update;
        Loaded += (_, _) => { vm.Maint.Changed -= Update; vm.Maint.Changed += Update; Update(); };
    }

    void Update()
    {
        foreach (var (id, (run, status)) in rows)
        {
            bool busy = vm.Maint.IsBusy(id);
            run.IsEnabled = !busy;
            if (busy) { status.Text = L("正在运行…"); status.SetResourceReference(TextBlock.ForegroundProperty, "Tidy.Text2"); }
            else if (vm.Maint.Error(id) is { } err) { status.Text = err; status.SetResourceReference(TextBlock.ForegroundProperty, "Tidy.Danger"); }
            else if (vm.Maint.DoneAt(id) is { } at) { status.Text = L("%@ 完成", at.ToString("t", Loc.Culture)); status.SetResourceReference(TextBlock.ForegroundProperty, "Tidy.Good"); }
            else status.Text = "";
        }
    }
}

// MARK: 小工具

public sealed class UtilitiesView : ToolPage
{
    public UtilitiesView(MainVm vm) : base(vm, "", L("工具"), L("防休眠、擦屏、演示模式和息屏"))
    {
        var u = vm.Utilities;

        // 防休眠
        var awakeSwitch = new ToggleButton();
        awakeSwitch.SetResourceReference(StyleProperty, "Tidy.Switch");
        awakeSwitch.SetBinding(ToggleButton.IsCheckedProperty, new Binding("Utilities.KeepAwake") { Mode = BindingMode.OneWay });
        awakeSwitch.Click += (_, _) => u.SetKeepAwake(awakeSwitch.IsChecked == true);
        System.Windows.Automation.AutomationProperties.SetAutomationId(awakeSwitch, "keep-awake");
        var awakeDetail = new StackPanel();
        awakeDetail.Children.Add(Build.Bound("Utilities.KeepAwakeText", 12, "Tidy.Text2"));
        var durations = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var (label, span) in new (string, TimeSpan?)[] { (L("30 分钟"), TimeSpan.FromMinutes(30)), (L("1 小时"), TimeSpan.FromHours(1)),
                                                                 (L("2 小时"), TimeSpan.FromHours(2)), (L("一直"), null) })
        {
            var b = new Button { Content = label, Margin = new Thickness(0, 0, 6, 0) };
            b.SetResourceReference(StyleProperty, "Tidy.Pill");
            b.Click += (_, _) => u.SetKeepAwake(true, span);
            durations.Children.Add(b);
        }
        awakeDetail.Children.Add(durations);
        var awake = ToolRow("", L("防休眠"), awakeDetail, awakeSwitch);

        // 演示模式
        var presentSwitch = new ToggleButton();
        presentSwitch.SetResourceReference(StyleProperty, "Tidy.Switch");
        presentSwitch.SetBinding(ToggleButton.IsCheckedProperty, new Binding("Utilities.Presenting") { Mode = BindingMode.OneWay });
        presentSwitch.Click += (_, _) => u.SetPresenting(presentSwitch.IsChecked == true);
        var presentDetail = new StackPanel();
        presentDetail.Children.Add(Build.Text(L("隐藏桌面图标，同时防休眠。适合共享屏幕或投影。关掉时恢复桌面图标"), 12, "Tidy.Text2", wrap: true));
        presentDetail.Children.Add(Build.Bound("Utilities.PresentText", 11.5, "Tidy.Text3"));
        var present = ToolRow("", L("演示模式"), presentDetail, presentSwitch);
        present.Margin = new Thickness(0, 16, 0, 0);

        var top = new StackPanel();
        top.Children.Add(awake);
        top.Children.Add(present);
        Body.Children.Add(SectionTitle(L("保持亮屏")));
        Body.Children.Add(Card(top));

        // 擦屏、息屏
        var clean = ToolRow("", L("擦屏"), Build.Text(L("屏幕全黑，键盘和鼠标暂时不起作用，方便擦屏幕和键盘。按住 Esc 1.5 秒退出"), 12, "Tidy.Text2", wrap: true),
                            Btn(L("开始"), u.CleanScreen));
        var off = ToolRow("", L("息屏"), Build.Text(L("马上关掉显示器，电脑继续运行。动一下鼠标或按任意键就会亮"), 12, "Tidy.Text2", wrap: true),
                          Btn(L("关掉屏幕"), () => _ = u.ScreenOff()));
        off.Margin = new Thickness(0, 16, 0, 0);
        var screen = new StackPanel();
        screen.Children.Add(clean);
        screen.Children.Add(off);
        Body.Children.Add(SectionTitle(L("屏幕")));
        Body.Children.Add(Card(screen));
    }
}
