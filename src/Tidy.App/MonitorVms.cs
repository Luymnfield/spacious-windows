using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using static Toolula.Tidy.App.Ui;

namespace Toolula.Tidy.App;

// MARK: 系统维护

public sealed class MaintenanceVm(MainVm main) : ObservableObject
{
    readonly HashSet<string> busy = [];
    readonly Dictionary<string, DateTime> done = [];
    readonly Dictionary<string, string> errors = [];

    public List<MaintenanceTask> Tasks => Maintenance.Tasks();
    public int AdminCount => Tasks.Count(t => t.RequiresAdmin);
    public bool IsBusy(string id) => busy.Contains(id);
    public DateTime? DoneAt(string id) => done.TryGetValue(id, out var d) ? d : null;
    public string? Error(string id) => errors.GetValueOrDefault(id);
    public event Action? Changed;

    public async Task Run(MaintenanceTask task)
    {
        if (busy.Contains(task.Id)) return;
        var ok = Dialogs.Confirm(L("运行「%@」？", task.Title), L("%@\n\n将运行以下命令：\n%@", task.Detail, task.Preview),
                                 task.RequiresAdmin ? L("授权并运行") : L("运行"), destructive: false);
        if (!ok) return;
        busy.Add(task.Id);
        errors.Remove(task.Id);
        Changed?.Invoke();
        try
        {
            if (Env.IsFake) await Task.Delay(200);   // 冒烟测试 / 假个人文件夹: 不碰真实系统
            else await Task.Run(() => Maintenance.Run(task));
            done[task.Id] = DateTime.Now;
            main.Show(L("已完成「%@」", task.Title));
        }
        catch (Exception e)
        {
            var reason = Safety.Reason(e);
            errors[task.Id] = reason;
            main.Report(L("没能完成「%@」：%@", task.Title, reason));
        }
        finally
        {
            busy.Remove(task.Id);
            Changed?.Invoke();
        }
    }
}

// MARK: 小工具: 防休眠、擦屏、演示模式、息屏

public sealed class UtilitiesVm : ObservableObject
{
    readonly MainVm main;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(20) };

    public UtilitiesVm(MainVm main)
    {
        this.main = main;
        timer.Tick += (_, _) => { if (KeepAwakeUntil is { } t && DateTime.Now >= t) SetKeepAwake(false); else Raise(nameof(KeepAwakeText)); };
    }

    bool keepAwake, presenting;
    DateTime? keepAwakeUntil;
    public bool KeepAwake { get => keepAwake; private set { if (Set(ref keepAwake, value)) { Raise(nameof(KeepAwakeText)); Raise(nameof(RailText)); } } }
    public DateTime? KeepAwakeUntil { get => keepAwakeUntil; private set { Set(ref keepAwakeUntil, value); Raise(nameof(KeepAwakeText)); } }
    public bool Presenting { get => presenting; private set { if (Set(ref presenting, value)) Raise(nameof(PresentText)); } }
    public string RailText => KeepAwake ? L("防休眠") : "";
    public string KeepAwakeText => !KeepAwake ? L("关闭：电脑会按电源设置正常休眠和关屏")
        : KeepAwakeUntil is { } t ? L("开启：到 %@ 前不会休眠和关屏", t.ToString("t", Loc.Culture)) : L("开启：不会休眠和关屏，直到你关掉");
    public string PresentText => Presenting ? L("开启：桌面图标已隐藏，电脑不会休眠") : L("关闭");

    /// <summary>冒烟测试 / 假个人文件夹: 只改状态, 不碰真实系统</summary>
    static bool Real => !Env.IsFake && OperatingSystem.IsWindows();

    // ---- 防休眠: SetThreadExecutionState (和视频播放器同一个做法, 程序退出就自动失效) ----

    [DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint flags);
    const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x1, ES_DISPLAY_REQUIRED = 0x2;

    public void SetKeepAwake(bool on, TimeSpan? duration = null)
    {
        if (Real) SetThreadExecutionState(on ? ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED : ES_CONTINUOUS);
        KeepAwake = on;
        KeepAwakeUntil = on && duration is { } d ? DateTime.Now + d : null;
        if (on) timer.Start(); else timer.Stop();
        if (!on && Presenting) SetPresenting(false);
    }

    public void ToggleKeepAwake() => SetKeepAwake(!KeepAwake);

    // ---- 演示模式: 隐藏桌面图标 (和桌面右键「查看 › 显示桌面图标」同一个开关) + 防休眠 ----

    bool hidIcons;

    public void SetPresenting(bool on)
    {
        if (on == Presenting) return;
        if (Real)
        {
            bool visible = DesktopIcons.Visible();
            if (on && visible) { DesktopIcons.Toggle(); hidIcons = true; }
            else if (!on && hidIcons && !DesktopIcons.Visible()) { DesktopIcons.Toggle(); hidIcons = false; }
        }
        Presenting = on;
        if (on && !KeepAwake) SetKeepAwake(true);
        main.Show(on ? L("演示模式已开启：桌面图标隐藏了，电脑不会休眠") : L("演示模式已关闭"));
    }

    /// <summary>退出程序时: 恢复桌面图标</summary>
    public void Restore()
    {
        if (Presenting) SetPresenting(false);
        if (KeepAwake) SetKeepAwake(false);
    }

    // ---- 息屏: 让显示器马上关掉 (动一下鼠标或按键就会亮) ----

    [DllImport("user32.dll")]
    static extern bool PostMessageW(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);

    public async Task ScreenOff()
    {
        main.Show(L("一秒后关掉屏幕，动一下鼠标或按任意键就会亮"));
        await Task.Delay(1200);   // 等手离开鼠标, 不然马上又亮了
        if (Real) PostMessageW((IntPtr)0xFFFF, 0x0112, (IntPtr)0xF170, (IntPtr)2);
    }

    // ---- 擦屏: 全黑的窗口盖住所有屏幕, 按住 Esc 1.5 秒退出, 最长 2 分钟自动退出 ----

    public void CleanScreen()
    {
        var w = new CleanScreenWindow();
        w.Show();
        w.Activate();
    }
}

/// <summary>桌面图标显示 / 隐藏 (找到桌面的文件夹视图, 发送和右键菜单一样的命令)</summary>
static class DesktopIcons
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowW(string? cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string? cls, string? title);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);

    static IntPtr DefView()
    {
        var progman = FindWindowW("Progman", null);
        var view = FindWindowExW(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (view != IntPtr.Zero) return view;
        // 有动态壁纸等时, 桌面视图在某个 WorkerW 下面
        IntPtr w = IntPtr.Zero;
        while ((w = FindWindowExW(IntPtr.Zero, w, "WorkerW", null)) != IntPtr.Zero)
        {
            view = FindWindowExW(w, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (view != IntPtr.Zero) return view;
        }
        return IntPtr.Zero;
    }

    public static bool Visible()
    {
        var list = FindWindowExW(DefView(), IntPtr.Zero, "SysListView32", "FolderView");
        return list == IntPtr.Zero || IsWindowVisible(list);
    }

    public static void Toggle()
    {
        var v = DefView();
        if (v != IntPtr.Zero) SendMessageW(v, 0x0111, (IntPtr)0x7402, IntPtr.Zero);   // WM_COMMAND: 显示桌面图标
    }
}

// MARK: 监控页 / 托盘面板的数据 (在 MemoryVm 里一起更新)

public sealed class CpuRow(CpuGroup g)
{
    public CpuGroup Group { get; } = g;
    public string Name => Group.Name;
    public string? ExePath => Group.ExePath;
    public string Value => Group.CpuText;
    public string Sub => (Group.Pids.Count == 1 ? L("1 个进程") : L("%@ 个进程", Group.Pids.Count)) + " · " + Bytes.Format(Group.Bytes);
}

public sealed class AgentRow(AgentSummary a, DateTime now)
{
    public string Label => a.Label;
    public string Last5h => AgentUsage.Compact(a.Last5h.All);
    public string Today => AgentUsage.Compact(a.Today.All);
    public string Sub => L("5 小时 %@ 次请求 · 今天 %@ · %@", a.Last5h.Requests, a.Today.Requests, AgentUsage.LastText(a.LastActivity, now));
    public bool Limited => a.RateLimited;
    public string LimitText => a.ResetsAt is { } r ? L("达到用量上限，%@ 恢复", r.ToString("t", Loc.Culture)) : L("达到用量上限");
}
