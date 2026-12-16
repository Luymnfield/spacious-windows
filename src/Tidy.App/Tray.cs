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
        AllowsTransparency = true;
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

        var border = new Border
        {
            Child = stack, Padding = new Thickness(16, 14, 16, 14), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1),
            Margin = new Thickness(10),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.2 },
        };
        border.SetResourceReference(Border.BackgroundProperty, "Tidy.Bg");
        border.SetResourceReference(Border.BorderBrushProperty, "Tidy.Stroke");
        SetResourceReference(ForegroundProperty, "Tidy.Text");
        Content = border;

        Deactivated += (_, _) => { HiddenAt = DateTime.Now; Hide(); };
        IsVisibleChanged += (_, _) => vm.TrayOpen = IsVisible;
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
