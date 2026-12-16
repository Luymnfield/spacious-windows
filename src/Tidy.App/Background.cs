using System.Runtime;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;

namespace Toolula.Tidy.App;

/// <summary>
/// 只运行一个 Spacious: 再打开一次时 (双击 exe、开始菜单) 叫已经在运行的那个把窗口显示出来, 自己退出.
/// 后台运行时用户找不到窗口, 这样不会出现两个托盘图标
/// </summary>
public static class SingleInstance
{
    const string MutexName = @"Local\Toolula.Spacious";
    const string ShowName = @"Local\Toolula.Spacious.Show";
    static Mutex? mutex;
    static EventWaitHandle? show;

    /// <summary>成为唯一的实例. wait: 刚更新完重新打开时, 等旧版本退出</summary>
    public static bool Claim(bool wait)
    {
        mutex = new Mutex(true, MutexName, out bool created);
        if (!created)
        {
            try { created = mutex.WaitOne(wait ? TimeSpan.FromSeconds(15) : TimeSpan.Zero); }
            catch (AbandonedMutexException) { created = true; }
        }
        if (!created) { mutex.Dispose(); mutex = null; return false; }
        show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);
        return true;
    }

    /// <summary>叫已经在运行的实例显示窗口</summary>
    public static void SignalOther()
    {
        try { using var e = EventWaitHandle.OpenExisting(ShowName); e.Set(); }
        catch (Exception) { }
    }

    /// <summary>等别的实例来叫 (一个后台线程, 平时什么都不做)</summary>
    public static void Listen(Action onShow)
    {
        if (show == null) return;
        var t = new Thread(() =>
        {
            while (show.WaitOne()) Application.Current?.Dispatcher.BeginInvoke(onShow);
        }) { IsBackground = true, Name = "Spacious single instance" };
        t.Start();
    }

    public static void Release()
    {
        try { mutex?.ReleaseMutex(); } catch (Exception) { }
        mutex?.Dispose();
        mutex = null;
    }
}

/// <summary>登录 Windows 时打开 Spacious (只在后台运行托盘图标): 当前用户的 Run 注册表项, 不需要管理员权限</summary>
public static class LoginItem
{
    const string Name = "Spacious";
    static string Key => global::Toolula.Tidy.Startup.UserBase + @"\Run";
    static string Command => $"\"{Environment.ProcessPath}\" --background";

    public static bool Enabled
    {
        get
        {
            try { using var k = Registry.CurrentUser.OpenSubKey(Key); return k?.GetValue(Name) is string; }
            catch (Exception) { return false; }
        }
    }

    public static void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Key);
        if (on) k.SetValue(Name, Command);
        else k.DeleteValue(Name, false);
    }

    /// <summary>exe 换了位置 (或更新后): 开着时把登录项改成现在的位置</summary>
    public static void Refresh()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            if (k?.GetValue(Name) is string v && v != Command) Set(true);
        }
        catch (Exception) { }
    }
}

/// <summary>后台运行时尽量少占内存: 关掉窗口后回收内存, 把不用的内存还给系统</summary>
public static class MemoryTrim
{
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    public static void Now()
    {
        try
        {
            IconCache.Clear();
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect();
            SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
        }
        catch (Exception) { }
    }
}
