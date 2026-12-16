using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static Toolula.Tidy.App.Ui;

namespace Toolula.Tidy.App;

public partial class CleanView : UserControl, IPage
{
    readonly MainVm vm;
    static readonly int[] LargeOptions = [100, 500, 1000, 5000];
    static readonly int[] DayOptions = [30, 90, 180, 365];
    bool filling;

    public CleanView(MainVm vm)
    {
        this.vm = vm;
        InitializeComponent();
        DataContext = vm;
        filling = true;
        foreach (var mb in LargeOptions) LargeCombo.Items.Add(mb >= 1000 ? $"{mb / 1000} GB" : $"{mb} MB");
        LargeCombo.SelectedIndex = Math.Max(0, Array.IndexOf(LargeOptions, vm.Settings.LargeThresholdMB));
        foreach (var d in DayOptions) DaysCombo.Items.Add(d switch { 180 => L("半年"), 365 => L("1 年"), _ => L("%@ 天", d) });
        DaysCombo.SelectedIndex = Math.Max(0, Array.IndexOf(DayOptions, vm.Settings.DownloadsDays));
        filling = false;
        vm.PropertyChanged += OnVmChanged;
        Unloaded += (_, _) => vm.PropertyChanged -= OnVmChanged;
        Loaded += (_, _) => { vm.PropertyChanged -= OnVmChanged; vm.PropertyChanged += OnVmChanged; UpdateMode(); };
    }

    public void OnShown() => UpdateMode();

    void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainVm.Current) or "") UpdateMode();
    }

    void UpdateMode() => ModeText.Text = vm.Permanent(vm.Current.Kind) ? L("永久删除") : L("移到回收站");

    void Category_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is CategoryVm c) vm.Category = c.Kind;
    }

    void FullScan_Click(object sender, RoutedEventArgs e) => _ = vm.ScanFull();

    void Rescan_Click(object sender, RoutedEventArgs e) => _ = vm.Scan([vm.Current.Kind]);

    void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        var c = vm.Current;
        c.SelectAll(c.SelectedCount != c.Items.Count);
    }

    void Clean_Click(object sender, RoutedEventArgs e) => _ = vm.RequestClean([vm.Current.Kind]);

    void Row_Click(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is CleanItem item) item.Selected = !item.Selected;
    }

    void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is CleanItem item) ShellUtil.Reveal(item.RevealPath);
    }

    /// <summary>右键: 在资源管理器中显示、以后不再显示、压缩 (NTFS 压缩, 文件不变, 占用变小)</summary>
    void Row_Menu(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CleanItem item) return;
        var kind = vm.Current.Kind;
        var menu = new ContextMenu();
        var reveal = new MenuItem { Header = L("在资源管理器中显示"), IsEnabled = item.RevealPath != null };
        reveal.Click += (_, _) => ShellUtil.Reveal(item.RevealPath);
        menu.Items.Add(reveal);
        if (vm.CanShrink(kind, item))
        {
            var shrink = new MenuItem { Header = L("压缩（不删除，占用变小）…") };
            shrink.Click += (_, _) => _ = vm.ShrinkItem(kind, item);
            menu.Items.Add(shrink);
        }
        menu.Items.Add(new Separator());
        var hide = new MenuItem { Header = L("以后不再显示") };
        hide.Click += (_, _) => vm.Hide(kind, item);
        menu.Items.Add(hide);
        menu.IsOpen = true;
        e.Handled = true;
    }

    void Unhide_Click(object sender, RoutedEventArgs e) => vm.UnhideAll(vm.Current.Kind);

    void Idle_Click(object sender, RoutedEventArgs e)
    {
        var kind = vm.Current.Kind;
        var menu = new ContextMenu { PlacementTarget = IdleButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        foreach (var days in new[] { 30, 90, 180, 365 })
        {
            var item = new MenuItem { Header = L("超过 %@ 天没用过的", days) };
            item.Click += (_, _) => vm.SelectIdle(kind, days);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    void Large_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!filling && LargeCombo.SelectedIndex >= 0) vm.SetLargeThreshold(LargeOptions[LargeCombo.SelectedIndex]);
    }

    void Days_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!filling && DaysCombo.SelectedIndex >= 0) vm.SetDownloadsDays(DayOptions[DaysCombo.SelectedIndex]);
    }
}
