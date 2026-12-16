using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static Toolula.Tidy.App.Ui;

namespace Toolula.Tidy.App;

/// <summary>
/// 桌面悬浮窗: 内存环 (点一下整理内存)、网速、可清理大小.
/// 总在最前面, 不抢焦点 (点它时你正在用的程序还在最前面, 整理内存时会跳过它), 不出现在任务栏和 Alt+Tab 里.
/// 拖动可以换位置, 靠近屏幕左右边缘会贴边; 有程序全屏 (游戏、视频) 时自动藏起来.
/// </summary>
public partial class FloatWindow : Window
{
    readonly MainVm vm;
    readonly NetSpeed net = new();
    readonly DispatcherTimer timer;

    double shown;          // 环上正在显示的比例 (动画用)
    double target;         // 要显示的比例
    bool animating;
    DispatcherTimer? resultTimer;
    TrimResult? lastResult;
    Point downAt;
    bool dragging;
    bool hiddenForFullscreen;

    /// <summary>冒烟测试时不贴边、不检查全屏</summary>
    public bool Offscreen { get; init; }

    public FloatWindow(MainVm vm)
    {
        this.vm = vm;
        InitializeComponent();
        LogoButton.ToolTip = L("打开 Spacious");
        CleanTitle.Text = L("清理");
        shown = target = vm.Mem.UsedFraction;

        vm.PropertyChanged += OnVm;
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Tick();
        Closed += (_, _) =>
        {
            vm.PropertyChanged -= OnVm;
            timer.Stop();
            resultTimer?.Stop();
            CompositionTarget.Rendering -= Animate;
        };

        Ring.MouseEnter += (_, _) => Ring.ToolTip = RingTip();
        Capsule.ContextMenu = BuildMenu();
        Capsule.ContextMenuOpening += (_, _) => Capsule.ContextMenu = BuildMenu();

        SourceInitialized += (_, _) => MakeToolWindow();
        Loaded += (_, _) => { PlaceInitially(); net.Sample(); Refresh(); timer.Start(); };
        Refresh();
    }

    // MARK: 数据

    void OnVm(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainVm.Mem) or nameof(MainVm.RailCleanText) or "" or null) Refresh();
    }

    void Tick()
    {
        net.Sample();
        (UpText.Text, UpUnit.Text) = NetSpeed.Split(net.UpPerSecond);
        (DownText.Text, DownUnit.Text) = NetSpeed.Split(net.DownPerSecond);
        UpText.ToolTip = L("上传") + " " + NetSpeed.Short(net.UpPerSecond);
        DownText.ToolTip = L("下载") + " " + NetSpeed.Short(net.DownPerSecond);
        if (!Offscreen) HideWhenFullscreen();
    }

    void Refresh()
    {
        CleanButton.ToolTip = L("清理") + " · " + vm.RailCleanText;
        if (vm.Freeing) return;           // 整理中: 环在转, 结果出来再更新
        SetTarget(vm.Mem.UsedFraction);
        ColorArc();
        if (resultTimer == null) ShowPercent();
    }

    void ShowPercent()
    {
        BigText.FontFamily = (FontFamily)FindResource("Tidy.Font");
        BigText.FontSize = 11.5;
        BigText.Text = $"{Math.Round(shown * 100):0}";
        SmallText.Text = "";   // 只显示数字 (和任务栏小工具一样), 百分比和用量在提示里
        BigText.SetResourceReference(TextBlock.ForegroundProperty, "Tidy.Text");
    }

    void ColorArc()
    {
        var key = vm.Mem.Pressure switch
        {
            Pressure.Normal => "Tidy.Accent",
            Pressure.Elevated => "Tidy.Warn",
            _ => "Tidy.Danger",
        };
        Arc.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, key);
    }

    string RingTip()
    {
        var head = lastResult != null && resultTimer != null ? MainVm.FreedText(lastResult) : vm.MemText;
        return head + "\n" + L("点一下：让后台程序交还暂时不用的内存");
    }

    // MARK: 内存环

    void SetTarget(double f)
    {
        target = Math.Clamp(f, 0, 1);
        if (!animating && Math.Abs(target - shown) > 0.0005)
        {
            animating = true;
            CompositionTarget.Rendering += Animate;
        }
        DrawArc();
    }

    void Animate(object? sender, EventArgs e)
    {
        // 每帧走剩下距离的 12%: 开头快、结尾慢
        shown += (target - shown) * 0.12;
        if (Math.Abs(target - shown) < 0.002)
        {
            shown = target;
            animating = false;
            CompositionTarget.Rendering -= Animate;
        }
        DrawArc();
        if (resultTimer == null && !vm.Freeing) ShowPercent();
    }

    /// <summary>从 12 点方向开始, 顺时针画到 shown</summary>
    void DrawArc()
    {
        const double c = 17, r = 15.75;   // 环 34×34, 线宽 2.5
        double f = Math.Clamp(shown, 0, 1);
        if (f <= 0.001) { Arc.Data = null; return; }
        if (f >= 0.999) { Arc.Data = new EllipseGeometry(new Point(c, c), r, r); return; }
        double a = f * 2 * Math.PI;
        var start = new Point(c, c - r);
        var end = new Point(c + r * Math.Sin(a), c - r * Math.Cos(a));
        var fig = new PathFigure { StartPoint = start, IsClosed = false };
        fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, f > 0.5, SweepDirection.Clockwise, true));
        var g = new PathGeometry();
        g.Figures.Add(fig);
        g.Freeze();
        Arc.Data = g;
    }

    public async Task<TrimResult?> Free()
    {
        if (vm.Freeing) return null;
        resultTimer?.Stop();
        resultTimer = null;

        // 整理中: 环转起来, 外圈发光
        var spin = new RotateTransform(0, 17, 17);
        Arc.RenderTransform = spin;
        spin.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever });
        Halo.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.25)));
        Pop(0.9);
        BigText.FontFamily = (FontFamily)FindResource("Tidy.Icons");
        BigText.Text = "";    // 同步的圆箭头
        SmallText.Text = "";

        var r = await vm.FreeMemory();

        spin.BeginAnimation(RotateTransform.AngleProperty, null);
        Arc.RenderTransform = null;
        Halo.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromSeconds(0.6)));
        Pop(1.08);
        if (r == null) { Refresh(); return null; }
        lastResult = r;
        ColorArc();
        SetTarget(r.After.UsedFraction);

        // 结果: 腾出了多少 (量出来的), 停 3 秒再回到百分比
        if (r.Freed >= 32L * 1024 * 1024)
        {
            BigText.FontFamily = (FontFamily)FindResource("Tidy.Font");
            var (num, unit) = SplitSize(r.Freed);
            BigText.FontSize = num.Length >= 3 ? 9.5 : 11;   // 「−380」要放进细环里
            BigText.Text = "−" + num;
            SmallText.Text = unit;
        }
        else
        {
            BigText.Text = "";   // 对勾: 本来就很宽裕
            SmallText.Text = "";
        }
        BigText.SetResourceReference(TextBlock.ForegroundProperty, "Tidy.Accent");
        Ring.ToolTip = RingTip();
        resultTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        resultTimer.Tick += (_, _) => { resultTimer?.Stop(); resultTimer = null; ShowPercent(); };
        resultTimer.Start();
        return r;
    }

    /// <summary>「312 MB」拆成数字和单位, 数字放大显示</summary>
    static (string, string) SplitSize(long bytes)
    {
        var s = Bytes.Format(bytes);
        int i = s.LastIndexOf(' ');
        if (i <= 0) return (s, "");
        var num = s[..i];
        if (num.Length > 4 && double.TryParse(num, out var d)) num = Math.Round(d).ToString();
        return (num, s[(i + 1)..]);
    }

    void Pop(double to)
    {
        var a = new DoubleAnimation(to, TimeSpan.FromSeconds(0.14)) { AutoReverse = true, EasingFunction = new QuadraticEase() };
        RingScale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        RingScale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    // MARK: 拖动 / 点击

    void Drag_Down(object sender, MouseButtonEventArgs e)
    {
        downAt = e.GetPosition(this);
        dragging = false;
    }

    void Drag_Move(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || dragging) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - downAt.X) + Math.Abs(p.Y - downAt.Y) < 5) return;
        dragging = true;
        try { DragMove(); } catch (InvalidOperationException) { }
        SnapToEdge();
        SavePosition();
    }

    void Drag_Up(object sender, MouseButtonEventArgs e)
    {
        if (dragging) { dragging = false; return; }
        if (Ring.IsMouseOver) _ = Free();
    }

    void Open_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).OpenMain(null);

    void Clean_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).OpenMain(Section.Clean);

    ContextMenu BuildMenu()
    {
        var app = (App)Application.Current;
        var menu = new ContextMenu();
        var open = new MenuItem { Header = L("打开 Spacious") };
        open.Click += (_, _) => app.OpenMain(null);
        var free = new MenuItem { Header = L("整理内存"), IsEnabled = !vm.Freeing };
        free.Click += (_, _) => _ = Free();
        var hide = new MenuItem { Header = L("隐藏悬浮窗") };
        hide.Click += (_, _) => app.SetFloat(false);
        var quit = new MenuItem { Header = L("退出") };
        quit.Click += (_, _) => app.Quit();
        menu.Items.Add(open);
        menu.Items.Add(free);
        menu.Items.Add(new Separator());
        menu.Items.Add(hide);
        menu.Items.Add(quit);
        return menu;
    }

    // MARK: 位置

    void PlaceInitially()
    {
        if (Offscreen) { Left = -20000; Top = -20000; return; }
        var s = vm.Settings;
        if (s.FloatLeft is double l && s.FloatTop is double t)
        {
            Left = l; Top = t;
        }
        else
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Right;                      // 下面的 SnapToEdge 会把它贴到右边
            Top = wa.Top + wa.Height * 0.3;
        }
        SnapToEdge();
    }

    /// <summary>
    /// 放回所在屏幕的可用区域里; 胶囊离左右边缘 32 以内就贴过去.
    /// 按胶囊本身算, 不按窗口: 窗口外圈有放阴影的透明边, 而且 Windows 规定窗口最窄 136, 比胶囊宽.
    /// </summary>
    void SnapToEdge()
    {
        if (Offscreen) return;
        UpdateLayout();
        var wa = WorkAreaHere();
        const double snap = 32;
        var cap = Capsule.TransformToAncestor(this).TransformBounds(new Rect(Capsule.RenderSize));
        double capLeft = Left + cap.Left, capTop = Top + cap.Top;
        double minLeft = wa.Left, maxLeft = Math.Max(wa.Left, wa.Right - cap.Width);
        if (capLeft - wa.Left < snap) capLeft = minLeft;
        else if (wa.Right - (capLeft + cap.Width) < snap) capLeft = maxLeft;
        capLeft = Math.Clamp(capLeft, minLeft, maxLeft);
        capTop = Math.Clamp(capTop, wa.Top, Math.Max(wa.Top, wa.Bottom - cap.Height));
        Left = capLeft - cap.Left;
        Top = capTop - cap.Top;
    }

    void SavePosition()
    {
        if (Offscreen) return;
        vm.Settings.FloatLeft = Left;
        vm.Settings.FloatTop = Top;
        vm.SaveSettings();
    }

    /// <summary>窗口中心所在屏幕的可用区域 (不含任务栏), 换算成 WPF 单位</summary>
    Rect WorkAreaHere()
    {
        try
        {
            var src = PresentationSource.FromVisual(this);
            if (src?.CompositionTarget == null) return SystemParameters.WorkArea;
            var toDevice = src.CompositionTarget.TransformToDevice;
            var center = toDevice.Transform(new Point(Left + ActualWidth / 2, Top + ActualHeight / 2));
            var mon = MonitorFromPoint(new POINT { X = (int)center.X, Y = (int)center.Y }, MONITOR_DEFAULTTONEAREST);
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(mon, ref info)) return SystemParameters.WorkArea;
            var fromDevice = src.CompositionTarget.TransformFromDevice;
            var tl = fromDevice.Transform(new Point(info.rcWork.Left, info.rcWork.Top));
            var br = fromDevice.Transform(new Point(info.rcWork.Right, info.rcWork.Bottom));
            return new Rect(tl, br);
        }
        catch (Exception) { return SystemParameters.WorkArea; }
    }

    /// <summary>最前面的程序全屏 (游戏、视频、演示) 时藏起来, 退出全屏再出现</summary>
    void HideWhenFullscreen()
    {
        bool full = false;
        try
        {
            var fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && fg != new WindowInteropHelper(this).Handle && !IsShell(fg) && GetWindowRect(fg, out var r))
            {
                var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfo(MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST), ref info))
                    full = r.Left <= info.rcMonitor.Left && r.Top <= info.rcMonitor.Top
                        && r.Right >= info.rcMonitor.Right && r.Bottom >= info.rcMonitor.Bottom;
            }
        }
        catch (Exception) { }
        if (full == hiddenForFullscreen) return;
        hiddenForFullscreen = full;
        Visibility = full ? Visibility.Hidden : Visibility.Visible;
    }

    static bool IsShell(IntPtr hwnd)
    {
        var sb = new System.Text.StringBuilder(64);
        GetClassNameW(hwnd, sb, sb.Capacity);
        var name = sb.ToString();
        return name is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }

    void MakeToolWindow()
    {
        var h = new WindowInteropHelper(this).Handle;
        long ex = GetWindowLongPtrW(h, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtrW(h, GWL_EXSTYLE, new IntPtr(ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
    }

    // MARK: Windows 接口

    const int GWL_EXSTYLE = -20;
    const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    const uint MONITOR_DEFAULTTONEAREST = 2;

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

    [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtrW(IntPtr h, int index);
    [DllImport("user32.dll")] static extern IntPtr SetWindowLongPtrW(IntPtr h, int index, IntPtr value);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO info);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, System.Text.StringBuilder s, int max);
}
