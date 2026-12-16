using System.Runtime.InteropServices;
using System.Text.Json;

namespace Toolula.Tidy.App;

/// <summary>
/// 命令行 (和 Mac 版的 spacious 命令一样): Spacious.exe status | scan | clean | maintenance | help.
/// 默认只预览 (dry run); 加 --yes 才真的执行. 清理只动「放心删」的项, 而且只移到回收站, 可以在程序里撤销.
/// </summary>
public static class Cli
{
    public static readonly string[] Commands = ["status", "scan", "clean", "maintenance", "help", "--help", "-h", "/?"];

    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
    [DllImport("kernel32.dll")] static extern bool AllocConsole();

    static TextWriter Out = Console.Out;

    public static bool IsCli(string[] args) => args.Length > 0 && Commands.Contains(args[0], StringComparer.OrdinalIgnoreCase);

    public static int Run(string[] args)
    {
        // WPF 程序默认没有控制台: 从终端启动时接到它的控制台上
        if (OperatingSystem.IsWindows() && !AttachConsole(-1)) AllocConsole();
        Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Loc.SetLanguage(Settings.Load().Language);
        bool json = args.Contains("--json"), yes = args.Contains("--yes") || args.Contains("-y");
        try
        {
            int code = args[0].ToLowerInvariant() switch
            {
                "status" => Status(json),
                "scan" => Scan(json, args.Contains("--full")),
                "clean" => Clean(json, yes),
                "maintenance" => Maint(args, json, yes),
                _ => Help(),
            };
            Out.WriteLine();
            return code;
        }
        catch (Exception e)
        {
            Out.WriteLine(Loc.T("出错了：%@", e.Message));
            return 1;
        }
    }

    static void Json(object o) => Out.WriteLine(JsonSerializer.Serialize(o, new JsonSerializerOptions { WriteIndented = true }));

    static int Help()
    {
        Out.WriteLine($"""

        Spacious {typeof(Cli).Assembly.GetName().Version?.ToString(3)}

          Spacious.exe status                  {Loc.T("硬盘、内存和电脑信息")}
          Spacious.exe scan [--full]           {Loc.T("扫描可以清理的东西（不删除）")}
          Spacious.exe clean [--yes]           {Loc.T("清理放心删的项，移到回收站（不加 --yes 只预览）")}
          Spacious.exe maintenance             {Loc.T("列出系统维护项")}
          Spacious.exe maintenance <id> [--yes] {Loc.T("运行一项系统维护")}

          --json   {Loc.T("输出 JSON")}
        """);
        return 0;
    }

    static int Status(bool json)
    {
        var m = SystemInfo.Read();
        var disk = SystemInfo.SystemDisk();
        var mem = MemoryInfo.Read();
        if (json) { Json(new { machine = m, disk, memory = new { mem.Total, mem.Used } }); return 0; }
        Out.WriteLine();
        Out.WriteLine($"{m.Model} · {m.Cpu} · {m.MemoryText}");
        Out.WriteLine(m.Os);
        if (disk != null) Out.WriteLine(Loc.T("%@ 可用，共 %@", Bytes.Format(disk.Free), Bytes.Format(disk.Total)));
        Out.WriteLine(Loc.T("已用 %@ / %@", Bytes.Format(mem.Used), Bytes.Format(mem.Total)));
        return 0;
    }

    static List<(CategoryKind Kind, List<CleanItem> Items)> ScanAll(bool full)
    {
        var s = Settings.Load();
        ProjectJunk.IncludeOtherDrives = s.ExternalProjects;
        var ctx = new ScanContext(MemoryInfo.RunningProcessNames(), s.LargeThresholdMB * 1_000_000L, s.DownloadsDays, s.ExternalProjects);
        var hidden = s.Hidden.ToHashSet();
        var list = new List<(CategoryKind, List<CleanItem>)>();
        foreach (var k in full ? Categories.Full : Categories.Quick)
        {
            Out.Write(".");
            var r = Scanner.Scan(k, ctx);
            list.Add((k, r.Items.Where(i => !hidden.Contains($"{k}|{i.Id}")).ToList()));
        }
        Out.WriteLine();
        return list;
    }

    static int Scan(bool json, bool full)
    {
        var all = ScanAll(full);
        if (json)
        {
            Json(all.Select(c => new
            {
                category = c.Kind.ToString(), title = c.Kind.Title(), total = c.Items.Sum(i => i.Size),
                items = c.Items.Select(i => new { i.Name, i.Size, i.Safe, i.Detail, paths = i.Paths }),
            }));
            return 0;
        }
        foreach (var (kind, items) in all)
        {
            if (items.Count == 0) continue;
            Out.WriteLine($"{kind.Title(),-24} {Bytes.Format(items.Sum(i => i.Size)),10}   {Loc.T("放心删")} {Bytes.Format(items.Where(i => i.Safe).Sum(i => i.Size))}");
        }
        long safe = all.Where(c => !c.Kind.IsYours()).SelectMany(c => c.Items).Where(i => i.Safe).Sum(i => i.Size);
        Out.WriteLine();
        Out.WriteLine(Loc.T("放心删的共 %@。运行 Spacious.exe clean --yes 把它们移到回收站", Bytes.Format(safe)));
        return 0;
    }

    static int Clean(bool json, bool yes)
    {
        var all = ScanAll(false);
        // 只清理放心删的、不是你自己文件的项; 不运行外部命令; 永远移到回收站
        var jobs = all.Where(c => !c.Kind.IsYours())
                      .SelectMany(c => c.Items.Where(i => i.Safe && i.Command == null && i.Mode != CleanMode.EmptyRecycleBin).Select(i => new Cleaner.Job(c.Kind, i, false)))
                      .ToList();
        long total = jobs.Sum(j => j.Item.Size);
        if (!yes)
        {
            if (json) { Json(jobs.Select(j => new { category = j.Kind.ToString(), j.Item.Name, j.Item.Size })); return 0; }
            foreach (var j in jobs) Out.WriteLine($"  {Bytes.Format(j.Item.Size),10}  {j.Kind.Title()} · {j.Item.Name}");
            Out.WriteLine();
            Out.WriteLine(Loc.T("预览：会把 %@ 项（%@）移到回收站。加 --yes 才会真的清理", jobs.Count, Bytes.Format(total)));
            return 0;
        }
        var r = Cleaner.Clean(jobs);
        foreach (var g in r.Cleaned.GroupBy(x => x.Kind)) ScanHistory.Shared.MarkCleaned(g.Key, g.Select(x => x.Id));
        if (r.Done > 0)
        {
            var history = History.Load();
            history.Insert(0, new CleanRecord { Bytes = r.Freed, Count = r.Done, Kinds = jobs.Select(j => j.Kind.Title()).Distinct().ToList(), Moves = r.Moves, Registry = [] });
            History.Save(history);
        }
        if (json) { Json(new { done = r.Done, freed = r.Freed, failures = r.Failures.Select(f => new { f.Path, f.Reason }) }); return r.Failures.Count > 0 ? 2 : 0; }
        Out.WriteLine(Loc.T("已清理 %@ 项，%@", r.Done, Bytes.Format(r.Freed)) + Loc.T("（在回收站里，清空后才真正腾出空间）"));
        foreach (var f in r.Failures) Out.WriteLine($"  ! {f.Path}: {f.Reason}");
        Out.WriteLine(Loc.T("可以在 Spacious 的「清理记录」里撤销"));
        return r.Failures.Count > 0 ? 2 : 0;
    }

    static int Maint(string[] args, bool json, bool yes)
    {
        var tasks = Maintenance.Tasks();
        var id = args.Skip(1).FirstOrDefault(a => !a.StartsWith('-'));
        if (id == null)
        {
            if (json) { Json(tasks.Select(t => new { t.Id, t.Title, t.Detail, command = t.Preview, admin = t.RequiresAdmin })); return 0; }
            foreach (var t in tasks) Out.WriteLine($"  {t.Id,-12} {t.Title}{(t.RequiresAdmin ? " (admin)" : "")}\n  {"",-12} {t.Preview}");
            return 0;
        }
        var task = tasks.FirstOrDefault(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (task == null) { Out.WriteLine(Loc.T("没有这一项：%@", id)); return 1; }
        if (!yes) { Out.WriteLine(Loc.T("预览：会运行 %@。加 --yes 才会运行", task.Preview)); return 0; }
        Maintenance.Run(task);
        Out.WriteLine(Loc.T("已完成「%@」", task.Title));
        return 0;
    }
}
