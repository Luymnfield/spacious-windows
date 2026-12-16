using System.Windows;
using System.Windows.Threading;

namespace Toolula.Tidy.App;

public partial class App : Application
{
    MainVm? vm;

    /// <summary>出错日志: %LOCALAPPDATA%\ToolulaTidy\crash.log</summary>
    static string CrashLog => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ToolulaTidy", "crash.log");

    static App()
    {
        // 在任何界面创建之前就挂上: 启动时 (包括读取界面文件时) 出的错也能记下来, 不会无声无息地退出
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Crash(e.ExceptionObject as Exception, fatal: true);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log(e.Exception); e.SetObserved(); };
    }

    static void Log(Exception? e)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashLog)!);
            File.AppendAllText(CrashLog, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {Environment.OSVersion} {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}\n{e}\n\n");
        }
        catch (Exception) { }
    }

    static void Crash(Exception? e, bool fatal)
    {
        Log(e);
        try
        {
            MessageBox.Show($"Spacious {(fatal ? "无法启动 / could not start" : "出错了 / error")}:\n\n{e?.GetBaseException().GetType().Name}: {e?.GetBaseException().Message}\n\n{CrashLog}",
                            "Spacious", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (Exception) { }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        try { Start(e.Args); }
        catch (Exception ex)
        {
            Crash(ex, fatal: true);
            Shutdown(1);
        }
    }

    void Start(string[] args)
    {
        // 命令行: Spacious.exe status | scan | clean | maintenance (不打开窗口)
        if (Cli.IsCli(args))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(Cli.Run(args));
            return;
        }

        // 冒烟测试: Spacious.exe --smoke-test <输出文件>  (CI 用: 打开所有页面、所有语言, 在假个人文件夹里清理再撤销)
        int smoke = Array.IndexOf(args, "--smoke-test");
        if (smoke >= 0)
        {
            var output = smoke + 1 < args.Length ? args[smoke + 1] : Path.Combine(Path.GetTempPath(), "tidy-smoke.txt");
            SmokeTest.Run(this, output);
            return;
        }

        // README 截图: Spacious.exe --screenshots <文件夹> [语言]  (示例数据, 在假个人文件夹里)
        int shots = Array.IndexOf(args, "--screenshots");
        if (shots >= 0 && shots + 1 < args.Length)
        {
            Screenshots.Run(this, args[shots + 1], shots + 2 < args.Length ? args[shots + 2] : "en");
            return;
        }

        // 手动测试: --fake-home <文件夹>  把这个文件夹当成个人文件夹 (只接受系统临时文件夹里的)
        int fake = Array.IndexOf(args, "--fake-home");
        if (fake >= 0 && fake + 1 < args.Length)
        {
            var dir = Fs.Norm(args[fake + 1]);
            if (!Fs.IsInside(dir, Path.GetTempPath()))
            {
                MessageBox.Show("--fake-home 只能用系统临时文件夹里的文件夹");
                Shutdown(2);
                return;
            }
            Env.UseFakeHome(dir);
            global::Toolula.Tidy.Startup.UserBase = @"Software\ToolulaTidyFake\CurrentVersion";
            global::Toolula.Tidy.Startup.IncludeMachine = false;
        }

        Loc.SetLanguage(Settings.Load().Language);   // 先定语言, 电脑信息等文字一开始就用对的语言
        vm = new MainVm();
        ThemeManager.Apply(vm.Settings.Theme);
        var w = new MainWindow(vm);
        MainWindow = w;
        w.Show();
        if (vm.Settings.ShowFloat) SetFloat(true, save: false);
        if (vm.Settings.ShowTray) SetTray(true, save: false);
        vm.Notify += (title, body) => tray?.Balloon(title, body);
        _ = vm.Scan(Categories.Quick);
    }

    // MARK: 托盘图标

    TrayIcon? tray;
    TrayPanel? trayPanel;
    public bool TrayShown => tray != null;

    public void SetTray(bool on, bool save = true)
    {
        if (vm == null) return;
        if (save) { vm.Settings.ShowTray = on; vm.SaveSettings(); }
        if (on && tray == null)
        {
            try
            {
                tray = new TrayIcon();
                tray.LeftClick += ToggleTrayPanel;
                tray.RightClick += ShowTrayMenu;
                tray.BalloonClick += () => OpenMain(null);
            }
            catch (Exception e) { Log(e); tray = null; }
        }
        else if (!on && tray != null)
        {
            tray.Dispose();
            tray = null;
            trayPanel?.Close();
            trayPanel = null;
            if (MainWindow is { IsVisible: false } && floatWin == null) Quit();
        }
    }

    void ToggleTrayPanel()
    {
        if (vm == null) return;
        trayPanel ??= new TrayPanel(vm);
        if (trayPanel.IsVisible) trayPanel.Hide();
        else if ((DateTime.Now - trayPanel.HiddenAt).TotalMilliseconds > 400) trayPanel.ShowNearTray();
    }

    void ShowTrayMenu()
    {
        if (vm == null) return;
        var menu = new System.Windows.Controls.ContextMenu();
        void Add(string header, Action click)
        {
            var item = new System.Windows.Controls.MenuItem { Header = header };
            item.Click += (_, _) => click();
            menu.Items.Add(item);
        }
        Add(Loc.T("打开 Spacious"), () => OpenMain(null));
        Add(Loc.T("扫描"), () => { OpenMain(Section.Home); _ = vm.ScanFull(); });
        Add(vm.Utilities.KeepAwake ? Loc.T("关闭防休眠") : Loc.T("防休眠"), vm.Utilities.ToggleKeepAwake);
        menu.Items.Add(new System.Windows.Controls.Separator());
        Add(Loc.T("退出"), Quit);
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    // MARK: 悬浮窗

    FloatWindow? floatWin;
    public bool FloatShown => floatWin != null;

    public void SetFloat(bool on, bool save = true, bool offscreen = false)
    {
        if (vm == null) return;
        if (save) { vm.Settings.ShowFloat = on; vm.SaveSettings(); }
        if (on && floatWin == null)
        {
            floatWin = new FloatWindow(vm) { Offscreen = offscreen };
            floatWin.Closed += (_, _) => floatWin = null;
            floatWin.Show();
        }
        else if (!on && floatWin != null)
        {
            floatWin.Close();
            // 主窗口已经关了 (只剩悬浮窗在运行): 一起退出
            if (MainWindow is { IsVisible: false }) Quit();
        }
    }

    internal FloatWindow? Float => floatWin;

    /// <summary>从悬浮窗打开主窗口 (关掉后藏起来的也能再显示出来)</summary>
    public void OpenMain(Section? page)
    {
        if (vm == null || MainWindow is not MainWindow w) return;
        if (page is Section s) vm.Page = s;
        if (!w.IsVisible) w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }

    public void Quit()
    {
        if (MainWindow is MainWindow w) w.ForceClose = true;
        floatWin?.Close();
        vm?.Utilities.Restore();
        tray?.Dispose();
        tray = null;
        Shutdown();
    }

    /// <summary>换语言: 用新语言重建窗口 (位置和大小不变), 已经扫描的结果重新整理</summary>
    public void ChangeLanguage(string code)
    {
        if (vm == null) return;
        vm.Settings.Language = code;
        vm.SaveSettings();
        Loc.SetLanguage(code);
        RebuildWindow();
        vm.Relocalize();
    }

    public void RebuildWindow()
    {
        if (vm == null || MainWindow is not MainWindow old) return;
        var w = new MainWindow(vm)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = old.Left, Top = old.Top, Width = old.Width, Height = old.Height, WindowState = old.WindowState,
        };
        MainWindow = w;
        if (old.IsVisible) w.Show();
        old.ForceClose = true;
        old.Close();
        // 悬浮窗也用新语言重建 (位置不变)
        if (floatWin != null)
        {
            bool off = floatWin.Offscreen;
            floatWin.Close();
            SetFloat(true, save: false, offscreen: off);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { vm?.Utilities.Restore(); tray?.Dispose(); tray = null; } catch (Exception) { }
        base.OnExit(e);
    }

    internal void AttachForSmokeTest(MainVm model) => vm = model;

    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // 不让一个意外的错误把整个程序关掉: 记下来, 提示原因, 继续运行
        e.Handled = true;
        Log(e.Exception);
        if (MainVm.Instance == null) { Crash(e.Exception, fatal: true); Shutdown(1); return; }
        try { MainVm.Instance?.Report(Loc.T("出错了：%@", e.Exception.GetBaseException().Message)); }
        catch (Exception) { }
    }
}
