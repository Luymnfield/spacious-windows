using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using static Toolula.Tidy.App.Ui;

namespace Toolula.Tidy.App;

/// <summary>任务栏通知区域图标 (Mac 版菜单栏图标的 Windows 对应): 左键打开小面板, 右键菜单, 气泡通知</summary>
public sealed class TrayIcon : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIconW(uint msg, ref NOTIFYICONDATA data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint ExtractIconExW(string file, int index, IntPtr[]? large, IntPtr[] small, uint n);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessageW(string name);

    const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10;
    const uint WM_APP_TRAY = 0x8000 + 77, WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205, NIN_BALLOONUSERCLICK = 0x0405;
    static readonly uint WM_TASKBARCREATED = RegisterWindowMessageW("TaskbarCreated");

    readonly HwndSource source;
    readonly IntPtr icon;
    bool added;

    public event Action? LeftClick, RightClick, BalloonClick;

    public TrayIcon()
    {
        source = new HwndSource(new HwndSourceParameters("SpaciousTray") { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) });
        source.AddHook(Hook);
        var small = new IntPtr[1];
        if (Environment.ProcessPath is { } exe) ExtractIconExW(exe, 0, null, small, 1);
        icon = small[0];
        Add();
    }

    NOTIFYICONDATA Data(uint flags) => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(), hWnd = source.Handle, uID = 1, uFlags = flags,
        uCallbackMessage = WM_APP_TRAY, hIcon = icon, szTip = "Spacious", szInfo = "", szInfoTitle = "",
    };

    void Add()
    {
        var d = Data(NIF_MESSAGE | NIF_ICON | NIF_TIP);
        added = Shell_NotifyIconW(NIM_ADD, ref d);
        d.uVersion = 4;
        Shell_NotifyIconW(NIM_SETVERSION, ref d);
    }

    public void SetTip(string tip)
    {
        if (!added) return;
        var d = Data(NIF_TIP);
        d.szTip = tip.Length > 120 ? tip[..120] : tip;
        Shell_NotifyIconW(NIM_MODIFY, ref d);
    }

    /// <summary>气泡 / 通知中心里的通知 (系统设置里关掉了通知就不会显示)</summary>
    public void Balloon(string title, string body)
    {
        if (!added) return;
        var d = Data(NIF_INFO);
        d.szInfoTitle = title.Length > 60 ? title[..60] : title;
        d.szInfo = body.Length > 250 ? body[..250] : body;
        d.dwInfoFlags = 0x4 | 0x20;   // NIIF_USER | NIIF_LARGE_ICON: 用程序自己的图标
        d.hBalloonIcon = icon;
        Shell_NotifyIconW(NIM_MODIFY, ref d);
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == WM_APP_TRAY)
        {
            uint ev = (uint)(l.ToInt64() & 0xFFFF);   // NOTIFYICON_VERSION_4: 低位是事件
            if (ev == WM_LBUTTONUP) LeftClick?.Invoke();
            else if (ev == WM_RBUTTONUP) RightClick?.Invoke();
            else if (ev == NIN_BALLOONUSERCLICK) BalloonClick?.Invoke();
            handled = true;
        }
        else if (msg == WM_TASKBARCREATED) Add();   // 资源管理器重启后重新加上图标
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (added) { var d = Data(0); Shell_NotifyIconW(NIM_DELETE, ref d); added = false; }
        if (icon != IntPtr.Zero) DestroyIcon(icon);
        source.Dispose();
    }
}

/// <summary>点托盘图标弹出的小面板: 磁盘、内存、CPU、网速, 常用操作</summary>
public sealed class TrayPanel : Window
{
    readonly MainVm vm;

    public TrayPanel(MainVm vm)
    {
        this.vm = vm;
        DataContext = vm;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        // Windows 11 (22H2 起): 用系统自己的弹出面板外观 — 系统圆角、细边框、阴影和亚克力磨砂背景.
        // 更早的系统: 自己画圆角卡片 (分层窗口)
        if (Frame.SupportsBackdrop)
        {
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
            {
                GlassFrameThickness = new Thickness(-1), CaptionHeight = 0, ResizeBorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false,
            });
            SourceInitialized += (_, _) => Frame.ApplyPopup(this, "Tidy.Stroke");
        }
        else AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        Width = 300;
        SizeToContent = SizeToContent.Height;
        SetResourceReference(FontFamilyProperty, "Tidy.Font");
        FontSize = 13;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Title = "Spacious";

        var stack = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        head.Children.Add(Build.Text("Spacious", 15, "Tidy.Text", FontWeights.SemiBold));
        stack.Children.Add(head);

        stack.Children.Add(Row("", L("硬盘"), nameof(MainVm.DiskText), "Disk.UsedFraction", "Tidy.Accent"));
        stack.Children.Add(Row("", L("内存"), nameof(MainVm.MemText), "Mem.UsedFraction", "Tidy.Warn"));
        stack.Children.Add(Row("", "CPU", "Memory.CpuText", "Memory.Cpu", "Tidy.Gold"));
        var net = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var down = Build.Bound("Memory.NetDownText", 12, "Tidy.Text2");
        var up = Build.Bound("Memory.NetUpText", 12, "Tidy.Text2");
        up.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(up, Dock.Right);
        net.Children.Add(up);
        net.Children.Add(down);
        stack.Children.Add(net);
        var junk = Build.Bound(nameof(MainVm.RailCleanText), 12, "Tidy.Text2");
        stack.Children.Add(Labeled(L("可清理"), junk));

        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(Btn(L("打开 Spacious"), () => { Hide(); ((App)Application.Current).OpenMain(null); }, primary: true));
        buttons.Children.Add(Btn(L("整理内存"), async () => { var r = await vm.FreeMemory(); if (r != null) vm.Show(MainVm.FreedText(r)); }));
        var awake = Btn("", () => vm.Utilities.ToggleKeepAwake());
        awake.SetBinding(ContentProperty, new Binding("Utilities.KeepAwake") { Converter = new AwakeLabel() });
        buttons.Children.Add(awake);
        stack.Children.Add(buttons);

        // 底部: 透明度、退出 (真的退出, 不在后台运行)
        var line = new Border { Height = 1, Margin = new Thickness(0, 8, 0, 8) };
        line.SetResourceReference(Border.BackgroundProperty, "Tidy.StrokeSubtle");
        stack.Children.Add(line);
        var foot = new DockPanel();
        var quit = FootBtn(L("退出 Spacious"), () => ((App)Application.Current).Quit());
        DockPanel.SetDock(quit, Dock.Right);
        foot.Children.Add(quit);
        foot.Children.Add(FootBtn(L("透明度…"), () => { Hide(); TrayOpacityWindow.Open(vm); }));
        stack.Children.Add(foot);

        card = Frame.SupportsBackdrop
            ? new Border { Child = stack, Padding = new Thickness(16, 14, 16, 12) }
            : new Border
            {
                // 和 Windows 11 弹出面板一样: 8 像素圆角、1 像素细边框、柔和的阴影
                Child = stack, Padding = new Thickness(16, 14, 16, 12), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
                Margin = new Thickness(12),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = 0.16 },
            };
        if (!Frame.SupportsBackdrop) card.SetResourceReference(Border.BorderBrushProperty, "Tidy.Stroke");
        SetResourceReference(ForegroundProperty, "Tidy.Text");
        Content = card;
        ApplyOpacity();

        Deactivated += (_, _) => { if (Pinned) return; HiddenAt = DateTime.Now; Hide(); };
        IsVisibleChanged += (_, _) => vm.TrayOpen = IsVisible;
    }

    readonly Border card;

    /// <summary>调透明度时面板一直开着 (不因失去焦点藏起来)</summary>
    public bool Pinned { get; set; }

    /// <summary>
    /// 按设置的透明度画背景: 0 = 不透明, 最高 90%. Windows 11 上透出的是系统的亚克力磨砂,
    /// 旧系统上直接透出桌面. 文字和按钮始终不透明
    /// </summary>
    public void ApplyOpacity(double? preview = null)
    {
        double t = Math.Clamp(preview ?? vm.Settings.TrayTransparency, 0, MaxTransparency);
        var c = ThemeManager.Brush("Tidy.Bg") is SolidColorBrush b ? b.Color : Colors.White;
        // 旧系统上没有磨砂, 留一点底色, 文字还能看清
        double alpha = Frame.SupportsBackdrop ? 1 - t : 1 - t * 0.85;
        card.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(alpha * 255), c.R, c.G, c.B));
        if (IsLoaded && Frame.SupportsBackdrop) Frame.ApplyPopup(this, "Tidy.Stroke");
    }

    public const double MaxTransparency = 0.9;

    static Button FootBtn(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(6, 3, 6, 3), FontSize = 12 };
        b.SetResourceReference(StyleProperty, "Tidy.Plain");
        b.SetResourceReference(ForegroundProperty, "Tidy.Text2");
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>点托盘图标时面板先失去焦点自己藏起来了: 紧接着的这次点击不要再把它打开</summary>
    public DateTime HiddenAt { get; private set; }

    sealed class AwakeLabel : IValueConverter
    {
        public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c) => value is true ? L("关闭防休眠") : L("防休眠");
        public object ConvertBack(object value, Type t, object p, System.Globalization.CultureInfo c) => Binding.DoNothing;
    }

    static FrameworkElement Row(string glyph, string title, string textPath, string valuePath, string brush)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
        var top = new DockPanel();
        var g = Build.Glyph(glyph, 13, "Tidy.Text2");
        g.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(g, Dock.Left);
        top.Children.Add(g);
        var value = Build.Bound(textPath, 12, "Tidy.Text2");
        DockPanel.SetDock(value, Dock.Right);
        top.Children.Add(value);
        top.Children.Add(Build.Text(title, 13));
        panel.Children.Add(top);
        var bar = new ProgressBar { Height = 4, Maximum = 1, BorderThickness = new Thickness(0), Margin = new Thickness(0, 5, 0, 0) };
        bar.SetBinding(System.Windows.Controls.Primitives.RangeBase.ValueProperty, new Binding(valuePath) { Mode = BindingMode.OneWay });
        bar.SetResourceReference(ForegroundProperty, brush);
        bar.SetResourceReference(BackgroundProperty, "Tidy.Track");
        panel.Children.Add(bar);
        return panel;
    }

    static FrameworkElement Labeled(string title, FrameworkElement value)
    {
        var d = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(value, Dock.Right);
        d.Children.Add(value);
        d.Children.Add(Build.Text(title, 12, "Tidy.Text2"));
        return d;
    }

    static Button Btn(string text, Action click, bool primary = false)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 5, 10, 5) };
        b.SetResourceReference(StyleProperty, primary ? "Tidy.Primary" : "Tidy.Button");
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>放在任务栏通知区域旁边 (工作区的右下角; 任务栏在别的边时贴着那一边)</summary>
    public void ShowNearTray()
    {
        ApplyOpacity();
        Show();
        UpdateLayout();
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 4;
        Top = area.Bottom - ActualHeight - 4;
        if (area.Top > 0) Top = area.Top + 4;     // 任务栏在上面
        if (area.Left > 0) Left = area.Left + 4;  // 任务栏在左边
        Activate();
    }
}

/// <summary>设置 › 托盘面板透明度: 滑动条 (0–90%, 每格 5%), 拖动时托盘面板跟着变</summary>
public sealed class TrayOpacityWindow : Window
{
    static TrayOpacityWindow? current;

    public static void Open(MainVm vm)
    {
        if (current != null) { current.Activate(); return; }
        current = new TrayOpacityWindow(vm);
        current.Closed += (_, _) => current = null;
        current.Show();
        current.Activate();
    }

    TrayOpacityWindow(MainVm vm)
    {
        var app = (App)Application.Current;
        Title = L("托盘面板透明度");
        Width = 380;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Tidy.Bg");
        SetResourceReference(ForegroundProperty, "Tidy.Text");
        SetResourceReference(FontFamilyProperty, "Tidy.Font");
        FontSize = 13;
        SourceInitialized += (_, _) => Frame.Apply(this);

        double original = vm.Settings.TrayTransparency;
        var stack = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
        stack.Children.Add(Build.Text(L("托盘面板透明度"), 15, null, FontWeights.SemiBold));
        var hint = Build.Text(L("拖动时托盘面板会跟着变化。文字和按钮始终清楚可见"), 12, "Tidy.Text2", wrap: true);
        hint.Margin = new Thickness(0, 4, 0, 14);
        stack.Children.Add(hint);

        var value = Build.Text("", 13, "Tidy.Text", FontWeights.SemiBold);
        value.Width = 44;
        value.TextAlignment = TextAlignment.Right;
        var slider = new Slider
        {
            Minimum = 0, Maximum = TrayPanel.MaxTransparency, TickFrequency = 0.05, IsSnapToTickEnabled = true,
            Value = original, VerticalAlignment = VerticalAlignment.Center,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(slider, "tray-opacity");
        System.Windows.Automation.AutomationProperties.SetName(slider, L("托盘面板透明度"));
        void Update()
        {
            value.Text = $"{Math.Round(slider.Value * 100)}%";
            app.PreviewTrayOpacity(slider.Value);
        }
        slider.ValueChanged += (_, _) => Update();
        var row = new DockPanel();
        DockPanel.SetDock(value, Dock.Right);
        row.Children.Add(value);
        row.Children.Add(slider);
        stack.Children.Add(row);
        var scale = new DockPanel { Margin = new Thickness(0, 2, 52, 0) };
        var right = Build.Text("90%", 11, "Tidy.Text3");
        DockPanel.SetDock(right, Dock.Right);
        scale.Children.Add(right);
        scale.Children.Add(Build.Text(L("不透明"), 11, "Tidy.Text3"));
        stack.Children.Add(scale);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var reset = new Button { Content = L("恢复不透明"), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
        reset.SetResourceReference(StyleProperty, "Tidy.Button");
        reset.Click += (_, _) => slider.Value = 0;
        var done = new Button { Content = L("完成"), Padding = new Thickness(16, 5, 16, 5), IsDefault = true };
        done.SetResourceReference(StyleProperty, "Tidy.Primary");
        bool saved = false;
        done.Click += (_, _) =>
        {
            saved = true;
            vm.Settings.TrayTransparency = Math.Round(slider.Value, 2);
            vm.SaveSettings();
            Close();
        };
        buttons.Children.Add(reset);
        buttons.Children.Add(done);
        stack.Children.Add(buttons);
        Content = stack;

        Loaded += (_, _) => { app.ShowTrayPreview(true); Update(); };
        // 关掉窗口但没点「完成」: 改回原来的透明度
        Closed += (_, _) => app.ShowTrayPreview(false, saved ? null : original);
    }
}
