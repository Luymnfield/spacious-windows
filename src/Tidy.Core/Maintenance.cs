using System.Diagnostics;
using static Toolula.Tidy.Strings;

namespace Toolula.Tidy;

/// <summary>维护操作里的一步: 运行一条白名单命令, 或者本程序自己做的一件固定的事</summary>
public sealed record MaintenanceStep(Command? Command = null, MaintenanceBuiltin? Builtin = null)
{
    public bool Admin => Command?.Admin == true;

    public string Text => Command?.Text ?? Builtin switch
    {
        MaintenanceBuiltin.StopExplorer => "taskkill /f /im explorer.exe",
        MaintenanceBuiltin.StartExplorer => "explorer.exe",
        MaintenanceBuiltin.DeleteThumbnails => L("删除 %@ 里的 thumbcache_*.db", @"%LOCALAPPDATA%\Microsoft\Windows\Explorer"),
        _ => "",
    };
}

/// <summary>本程序自己做的固定操作 (不接受任何参数)</summary>
public enum MaintenanceBuiltin { StopExplorer, StartExplorer, DeleteThumbnails }

/// <summary>一项系统服务与缓存维护操作 (只包含固定的白名单命令)</summary>
public sealed record MaintenanceTask(string Id, MaintenanceGroup Group, string Glyph, string Title, string Detail, List<MaintenanceStep> Steps)
{
    public bool RequiresAdmin => Steps.Any(s => s.Admin);
    public string Preview => string.Join("\n", Steps.Select(s => s.Text));
}

public enum MaintenanceGroup { NetworkAndServices, CachesAndUI }

public static class Maintenance
{
    public static string GroupTitle(MaintenanceGroup g) => g == MaintenanceGroup.NetworkAndServices ? L("网络与系统服务") : L("界面与缓存刷新");

    static string WindowsDir => Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    /// <summary>所有允许的维护操作 (每次计算, 跟着界面语言变)</summary>
    public static List<MaintenanceTask> Tasks() =>
    [
        new("dns", MaintenanceGroup.NetworkAndServices, "", L("刷新 DNS 缓存"),
            L("清空本机的域名解析缓存，解决网页打不开、解析慢或指向旧地址的问题"),
            [new(new Command([Commands.Sys("ipconfig.exe"), "/flushdns"]))]),
        new("arp", MaintenanceGroup.NetworkAndServices, "", L("清除 ARP 缓存"),
            L("清空局域网设备地址表，换了路由器或局域网里的设备连不上时有用"),
            [new(new Command([Commands.Sys("netsh.exe"), "interface", "ip", "delete", "arpcache"], Admin: true))]),
        new("store", MaintenanceGroup.NetworkAndServices, "", L("重置 Microsoft Store 缓存"),
            L("清空应用商店的缓存，解决商店打不开、下载卡住的问题；完成后会打开商店"),
            [new(new Command([Commands.Sys("WSReset.exe")]))]),
        new("icons", MaintenanceGroup.CachesAndUI, "", L("刷新图标缓存"),
            L("让资源管理器重新读取图标，修复桌面和文件夹里图标空白或显示成旧图标"),
            [new(new Command([Commands.Sys("ie4uinit.exe"), "-show"]))]),
        new("thumbnails", MaintenanceGroup.CachesAndUI, "", L("重置缩略图缓存"),
            L("暂时关闭资源管理器，删掉缩略图缓存再重新打开，修复图片和视频预览空白或错乱"),
            [new(Builtin: MaintenanceBuiltin.StopExplorer), new(Builtin: MaintenanceBuiltin.DeleteThumbnails), new(Builtin: MaintenanceBuiltin.StartExplorer)]),
        new("explorer", MaintenanceGroup.CachesAndUI, "", L("重启资源管理器"),
            L("重新启动桌面、任务栏和资源管理器，刷新图标、托盘和卡住的窗口；打开的文件夹窗口会关掉"),
            [new(Builtin: MaintenanceBuiltin.StopExplorer), new(Builtin: MaintenanceBuiltin.StartExplorer)]),
    ];

    public static MaintenanceTask? Task(string id) => Tasks().FirstOrDefault(t => t.Id == id);

    /// <summary>运行前逐条检查白名单, 绝不运行别的命令. 测试时可以换掉执行器</summary>
    public static void Run(MaintenanceTask task, Action<MaintenanceStep>? executor = null)
    {
        if (task.Steps.Count == 0 || task.Steps.Any(s => s.Command != null && !Commands.Allowed(s.Command)))
            throw new TidyException(L("包含未在白名单内的命令，已拒绝执行"));
        executor ??= Execute;
        foreach (var s in task.Steps) executor(s);
    }

    static void Execute(MaintenanceStep s)
    {
        if (!Commands.Enabled) throw new TidyException(L("测试模式下不运行系统命令"));
        if (s.Command != null) { Commands.Execute(s.Command); return; }
        switch (s.Builtin)
        {
            case MaintenanceBuiltin.StopExplorer:
                var sid = Process.GetCurrentProcess().SessionId;
                foreach (var p in Process.GetProcessesByName("explorer"))
                {
                    using (p)
                    {
                        try { if (p.SessionId == sid) { p.Kill(); p.WaitForExit(5000); } }
                        catch (Exception) { }
                    }
                }
                Thread.Sleep(800);
                break;
            case MaintenanceBuiltin.DeleteThumbnails:
                var dir = Path.Combine(Env.LocalAppData, "Microsoft", "Windows", "Explorer");
                foreach (var f in Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "thumbcache_*.db") : [])
                {
                    try { File.Delete(f); } catch (Exception) { }   // 还被占用的留着, 下次再说
                }
                break;
            case MaintenanceBuiltin.StartExplorer:
                if (Process.GetProcessesByName("explorer").Length == 0)
                    Process.Start(new ProcessStartInfo(Path.Combine(WindowsDir, "explorer.exe")) { UseShellExecute = true });
                break;
        }
    }
}
