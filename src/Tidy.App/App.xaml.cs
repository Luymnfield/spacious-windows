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

        // 只运行一个: 已经有一个在运行 (例如在后台) 时, 叫它显示窗口
        bool updated = args.Contains("--updated");
        if (!Env.IsFake)
        {
            if (!SingleInstance.Claim(wait: updated))
            {
                SingleInstance.SignalOther();
                Shutdown(0);
                return;
            }
            SingleInstance.Listen(() => OpenMain(null));
            if (Environment.ProcessPath is { } exe) Updater.CleanupOld(exe);
            LoginItem.Refresh();
        }

        var settings = Settings.Load();
        Loc.SetLanguage(settings.Language);   // 先定语言, 电脑信息等文字一开始就用对的语言
        vm = new MainVm();
        ThemeManager.Apply(vm.Settings.Theme);
        if (vm.Settings.ShowFloat) SetFloat(true, save: false);
        if (vm.Settings.ShowTray) SetTray(true, save: false);
        vm.Notify += (title, body) => tray?.Balloon(title, body);
        // --background: 登录 Windows 时只在后台打开 (有托盘图标或悬浮窗才行, 否则没法打开窗口)
        bool background = args.Contains("--background") && (tray != null || floatWin != null);
        if (background)
        {
            MainWindow = null;
            Dispatcher.BeginInvoke(MemoryTrim.Now, DispatcherPriority.ApplicationIdle);
        }
        else
        {
            var w = new MainWindow(vm);
            MainWindow = w;
            w.Show();
            _ = vm.Scan(Categories.Quick);
        }
        if (updated) vm.Show(L("已更新到 %@", AppVersion.ToString(3)));
        StartUpdateTimer();
    }

    static string L(string key, params object?[] args) => Loc.T(key, args);

    public static Version AppVersion => typeof(App).Assembly.GetName().Version ?? new Version(0, 0, 0);

    // MARK: 后台运行

    /// <summary>主窗口 (后台运行时没有)</summary>
    MainWindow? Window => MainWindow as MainWindow;

    /// <summary>点关闭时可以进入后台: 设置里开着, 而且有托盘图标或悬浮窗可以再打开窗口</summary>
    public bool CanRunInBackground => vm?.Settings.RunInBackground == true && (tray != null || floatWin != null);

    /// <summary>
    /// 进入后台: 关掉并释放主窗口 (页面、图标、图表都不留), 只剩托盘图标 / 悬浮窗和每 2 秒一次的内存读数.
    /// 再打开时重新建窗口, 扫描结果还在
    /// </summary>
    public void GoBackground()
    {
        if (Window is { } w)
        {
            w.ForceClose = true;
            w.Close();
        }
        MainWindow = null;
        if (tray == null && floatWin == null) { Quit(); return; }
        Dispatcher.BeginInvoke(MemoryTrim.Now, DispatcherPriority.ApplicationIdle);
    }

    // MARK: 自动更新

    DispatcherTimer? updateTimer;
    Updater.Manifest? pendingUpdate;
    bool checkingUpdate, installing;

    /// <summary>每小时看一次是不是该检查了 (每天检查一次; 打开 1 分钟后第一次)</summary>
    void StartUpdateTimer()
    {
        updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        updateTimer.Tick += (_, _) =>
        {
            updateTimer.Interval = TimeSpan.FromHours(1);
            if (vm is { Settings.AutoUpdate: true } && (vm.Settings.LastUpdateCheck is not { } last || DateTime.Now - last > TimeSpan.FromHours(20)))
                _ = CheckForUpdates(manual: false);
        };
        updateTimer.Start();
    }

    /// <summary>只有发布的 Spacious.exe 才能自动更新 (开发时运行的、假个人文件夹模式不更新)</summary>
    static bool CanSelfUpdate => !Env.IsFake && Environment.ProcessPath is { } p
        && Path.GetFileName(p).Equals("Spacious.exe", StringComparison.OrdinalIgnoreCase)
        && !File.Exists(Path.Combine(Path.GetDirectoryName(p)!, "Toolula.Tidy.Core.dll"));

    public async Task CheckForUpdates(bool manual)
    {
        if (vm == null || checkingUpdate || installing) return;
        if (pendingUpdate != null) { if (manual) PromptUpdate(); return; }
        checkingUpdate = true;
        try
        {
            var m = await Updater.Check(AppVersion);
            vm.Settings.LastUpdateCheck = DateTime.Now;
            vm.SaveSettings();
            if (m == null)
            {
                if (manual) vm.Show(L("已经是最新版本（%@）", AppVersion.ToString(3)));
                return;
            }
            pendingUpdate = m;
            if (manual || Window is { IsVisible: true }) PromptUpdate();
            else tray?.Balloon(L("Spacious %@ 可以更新了", m.Version), L("点这里更新"));
        }
        catch (Exception e)
        {
            if (manual) vm.Report(L("没能检查更新：%@", Safety.Reason(e)));
        }
        finally { checkingUpdate = false; }
    }

    void PromptUpdate()
    {
        if (vm == null || pendingUpdate is not { } m) return;
        if (Window is not { IsVisible: true }) OpenMain(null);
        var notes = string.IsNullOrWhiteSpace(m.Notes) ? "" : "\n\n" + (m.Notes.Length > 600 ? m.Notes[..600] + "…" : m.Notes);
        if (!CanSelfUpdate)
        {
            if (Dialogs.Confirm(L("Spacious %@ 可以更新了", m.Version), L("现在用的是 %@。", AppVersion.ToString(3)) + notes, L("打开下载页面"), destructive: false))
                ShellUtil.Open(Updater.ReleasesPage);
            return;
        }
        if (Dialogs.Confirm(L("Spacious %@ 可以更新了", m.Version), L("现在用的是 %@。下载后会验证签名，然后重新打开 Spacious。", AppVersion.ToString(3)) + notes,
                            L("更新并重新打开"), destructive: false))
            _ = InstallUpdate(m);
    }

    async Task InstallUpdate(Updater.Manifest m)
    {
        if (vm == null || Environment.ProcessPath is not { } exe || installing) return;
        installing = true;
        var temp = Path.Combine(Path.GetDirectoryName(exe)!, "Spacious.download");
        try
        {
            vm.Show(L("正在下载 Spacious %@…", m.Version));
            await Updater.Download(m, temp);
            Updater.Install(exe, temp);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, Window is { IsVisible: true } ? "--updated" : "--updated --background") { UseShellExecute = false });
            Quit();
        }
        catch (Exception e)
        {
            installing = false;
            try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception) { }
            Log(e);
            // 文件夹没有写入权限 (例如放在 Program Files 里): 请用户自己下载
            if (Dialogs.Confirm(L("没能自动更新"), Safety.Reason(e) + "\n\n" + L("可以从下载页面下载新版本，替换现在的 Spacious.exe。"), L("打开下载页面"), destructive: false))
                ShellUtil.Open(Updater.ReleasesPage);
        }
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
                tray.BalloonClick += () => { if (pendingUpdate != null) PromptUpdate(); else OpenMain(null); };
            }
            catch (Exception e) { Log(e); tray = null; }
        }
        else if (!on && tray != null)
        {
            tray.Dispose();
            tray = null;
            trayPanel?.Close();
            trayPanel = null;
            if (Window == null && floatWin == null) Quit();
        }
    }

    void ToggleTrayPanel()
    {
        if (vm == null) return;
        trayPanel ??= new TrayPanel(vm);
        if (trayPanel.IsVisible) trayPanel.Hide();
        else if ((DateTime.Now - trayPanel.HiddenAt).TotalMilliseconds > 400) trayPanel.ShowNearTray();
    }

    /// <summary>调透明度时: 托盘面板一直开着, 跟着滑动条变化. 关掉时 restore 不为空就改回原来的值</summary>
    public void ShowTrayPreview(bool on, double? restore = null)
    {
        if (vm == null) return;
        trayPanel ??= new TrayPanel(vm);
        trayPanel.Pinned = on;
        if (on) trayPanel.ShowNearTray();
        else
        {
            trayPanel.ApplyOpacity(restore);
            trayPanel.Hide();
        }
    }

    public void PreviewTrayOpacity(double t) => trayPanel?.ApplyOpacity(t);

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
            // 主窗口已经关了, 也没有托盘图标 (只剩悬浮窗在运行): 一起退出
            if (Window == null && tray == null) Quit();
        }
    }

    internal FloatWindow? Float => floatWin;

    /// <summary>从悬浮窗打开主窗口 (关掉后藏起来的也能再显示出来)</summary>
    public void OpenMain(Section? page)
    {
        if (vm == null) return;
        if (page is Section s) vm.Page = s;
        if (Window is not { } w)
        {
            // 从后台回来: 重新建窗口
            w = new MainWindow(vm);
            MainWindow = w;
            w.Show();
            if (vm.CatList.All(c => !c.Scanned && !c.Scanning)) _ = vm.Scan(Categories.Quick);
        }
        if (!w.IsVisible) w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }

    public void Quit()
    {
        if (Window is { } w) w.ForceClose = true;
        floatWin?.Close();
        vm?.Utilities.Restore();
        tray?.Dispose();
        tray = null;
        SingleInstance.Release();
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
        if (vm == null) return;
        if (Window is { } old)
        {
            var w = new MainWindow(vm)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = old.Left, Top = old.Top, Width = old.Width, Height = old.Height, WindowState = old.WindowState,
            };
            MainWindow = w;
            if (old.IsVisible) w.Show();
            old.ForceClose = true;
            old.Close();
        }
        // 托盘面板也用新语言重建
        trayPanel?.Close();
        trayPanel = null;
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
        try { vm?.Utilities.Restore(); tray?.Dispose(); tray = null; SingleInstance.Release(); } catch (Exception) { }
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
