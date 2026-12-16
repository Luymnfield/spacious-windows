using System.Text.RegularExpressions;
using System.Xml.Linq;
using static Toolula.Tidy.Strings;

namespace Toolula.Tidy;

/// <summary>
/// 系统数据: 平时看不到里面是什么、却很占地方的大东西.
/// AI 模型、iPhone / iPad 备份、虚拟机、安卓模拟器、旧版本的开发工具、各种下载缓存.
/// 只看下面列出的固定位置, 删除也只允许这些位置 (<see cref="Allowed"/> 用同一张表).
/// </summary>
public static class SystemData
{
    /// <summary>删掉后会自动重新生成 / 重新下载 (默认勾选), 还是删了有代价 (默认不勾选)</summary>
    public enum Level { Safe, Review }

    /// <param name="Path">绝对路径</param>
    /// <param name="Depth">0 = 这个文件夹本身是一项; 1 = 里面每个东西是一项; 2 = 再往下一层</param>
    public sealed record Spot(string Path, int Depth, Func<string> Group, Level Level, Func<string> Note,
                              Func<string, bool>? Accept = null, Func<string, string>? Name = null)
    {
        public bool Accepts(string name) => Accept?.Invoke(name) ?? true;
    }

    static string H(params string[] parts) => System.IO.Path.Combine([Env.UserProfile, .. parts]);
    static string Local(params string[] parts) => System.IO.Path.Combine([Env.LocalAppData, .. parts]);
    static string Roaming(params string[] parts) => System.IO.Path.Combine([Env.RoamingAppData, .. parts]);
    static string Leaf(string p) => System.IO.Path.GetFileName(p);
    static Func<string, bool> Ext(string e) => n => n.EndsWith("." + e, Fs.Cmp);
    static string NoExt(string p) => System.IO.Path.GetFileNameWithoutExtension(p);

    public static List<Spot> Spots()
    {
        Func<string> ai = () => L("AI 模型"), vm = () => L("虚拟机"), dev = () => L("开发工具"), cache = () => L("下载缓存");
        Func<string> android = () => "Android", backup = () => L("iPhone / iPad 备份");
        Func<string> redownload = () => L("删掉后要用时会重新下载");
        Func<string> reinstall = () => L("这个版本的开发工具，删掉后要用时需要重新安装");
        Func<string> auto = () => L("会自动重新下载");
        Func<string> wholeVm = () => L("整台虚拟机和里面的所有文件");
        Func<string> backupNote = () => L("这台设备的本地备份，删掉后无法恢复");
        return
        [
            // AI 模型
            new(H(".cache", "huggingface", "hub"), 1, ai, Level.Review, redownload,
                n => n.StartsWith("models--", Fs.Cmp) || n.StartsWith("datasets--", Fs.Cmp),
                p => "Hugging Face · " + string.Join("/", Leaf(p).Split("--").Skip(1))),
            new(H(".lmstudio", "models"), 2, ai, Level.Review, redownload, null,
                p => "LM Studio · " + Leaf(p).Replace("models--", "").Replace("--", "/")),
            new(H(".cache", "lm-studio", "models"), 2, ai, Level.Review, redownload, null, p => "LM Studio · " + Leaf(p)),
            new(H(".ollama", "models"), 0, ai, Level.Review, () => L("全部 Ollama 模型，删掉后要用时需要重新 ollama pull"),
                null, _ => L("Ollama 模型（全部）")),
            new(H(".cache", "torch", "hub"), 0, ai, Level.Review, redownload, null, _ => L("PyTorch 下载的模型")),
            new(Local("Google", "Chrome", "User Data", "OptGuideOnDeviceModel"), 0, ai, Level.Review,
                () => L("Chrome 内置的 AI 模型，Chrome 需要时会重新下载"), null, _ => L("Chrome 内置 AI 模型")),
            new(Local("Microsoft", "Edge", "User Data", "EdgeLLMOnDeviceModel"), 0, ai, Level.Review,
                () => L("Edge 内置的 AI 模型，Edge 需要时会重新下载"), null, _ => L("Edge 内置 AI 模型")),
            // iPhone / iPad 备份 (iTunes 桌面版和 Microsoft Store 版 / Apple 设备 App 的位置)
            new(Roaming("Apple Computer", "MobileSync", "Backup"), 1, backup, Level.Review, backupNote, null, BackupName),
            new(H("Apple", "MobileSync", "Backup"), 1, backup, Level.Review, backupNote, null, BackupName),
            // 虚拟机
            new(H("VirtualBox VMs"), 1, vm, Level.Review, wholeVm, null, p => "VirtualBox · " + Leaf(p)),
            new(H("Documents", "Virtual Machines"), 1, vm, Level.Review, wholeVm, null, p => "VMware · " + Leaf(p)),
            new(H(".vagrant.d", "boxes"), 1, vm, Level.Review, redownload, null, p => "Vagrant · " + Leaf(p).Replace("-VAGRANTSLASH-", "/")),
            // 安卓
            new(H(".android", "avd"), 1, android, Level.Review, () => L("安卓模拟器和里面的数据"), Ext("avd"),
                p => L("安卓模拟器 · %@", NoExt(p))),
            new(Local("Android", "Sdk", "system-images"), 3, android, Level.Review, () => L("需要时在 Android Studio 里重新下载"), null,
                p => L("安卓系统镜像 · %@", string.Join(" / ", p.Split('\\', '/').TakeLast(3)))),
            new(H(".android", "cache"), 0, android, Level.Safe, auto, null, _ => L("安卓 SDK 缓存")),
            // 旧版本的开发工具 (nvm-windows、fnm、rustup、pyenv-win、.NET SDK 不在这里: 它装在 Program Files)
            new(Roaming("nvm"), 1, dev, Level.Review, reinstall, n => Regex.IsMatch(n, @"^v?\d+\.\d+\.\d+$"), p => "Node.js " + Leaf(p)),
            new(Roaming("fnm", "node-versions"), 1, dev, Level.Review, reinstall, null, p => "Node.js " + Leaf(p)),
            new(H(".rustup", "toolchains"), 1, dev, Level.Review, reinstall, null, p => "Rust " + Leaf(p)),
            new(H(".pyenv", "pyenv-win", "versions"), 1, dev, Level.Review, reinstall, null, p => "Python " + Leaf(p)),
            new(Roaming("uv", "python"), 1, dev, Level.Review, reinstall, null, p => "Python · uv " + Leaf(p)),
            new(H(".gradle", "jdks"), 1, dev, Level.Review, reinstall, null, p => "JDK · " + Leaf(p)),
            // 下载缓存 (都能自动重新下载)
            new(H(".bun", "install", "cache"), 0, cache, Level.Safe, auto, null, _ => L("Bun 缓存")),
            new(Local("uv", "cache"), 0, cache, Level.Safe, auto, null, _ => L("uv 缓存")),
            new(Local("pnpm", "store"), 0, cache, Level.Safe, auto, null, _ => L("pnpm 缓存")),
            new(H(".m2", "repository"), 0, cache, Level.Safe, auto, null, _ => L("Maven 缓存")),
            new(H("go", "pkg", "mod"), 0, cache, Level.Safe, auto, null, _ => L("Go 模块缓存")),
            new(H(".gradle", "wrapper", "dists"), 0, cache, Level.Safe, auto, null, _ => L("Gradle 版本")),
            new(H(".cache", "puppeteer"), 0, cache, Level.Safe, auto, null, _ => L("Puppeteer 浏览器")),
            new(Local("ms-playwright"), 0, cache, Level.Safe, auto, null, _ => L("Playwright 浏览器")),
            new(H("miniconda3", "pkgs"), 0, cache, Level.Safe, auto, null, _ => L("Conda 下载缓存")),
            new(H("anaconda3", "pkgs"), 0, cache, Level.Safe, auto, null, _ => L("Conda 下载缓存")),
            new(Local("Yarn", "Berry", "cache"), 0, cache, Level.Safe, auto, null, _ => L("Yarn 缓存")),
        ];
    }

    /// <summary>iPhone 备份: 从 Info.plist (XML) 读设备名字</summary>
    static string BackupName(string dir)
    {
        string? device = null;
        try
        {
            var plist = System.IO.Path.Combine(dir, "Info.plist");
            if (File.Exists(plist) && new FileInfo(plist).Length < 2_000_000)
            {
                var keys = XDocument.Load(plist).Descendants("dict").FirstOrDefault()?.Elements().ToList() ?? [];
                for (int i = 0; i + 1 < keys.Count; i++)
                    if (keys[i].Name == "key" && keys[i].Value is "Device Name" or "Display Name") { device = keys[i + 1].Value; break; }
            }
        }
        catch (Exception) { }
        return L("设备备份 · %@", device ?? Leaf(dir));
    }

    /// <summary>某个位置下面的所有项 (按 Depth 往下数), 不跟随链接 / 连接点</summary>
    public static List<string> Entries(Spot s)
    {
        if (Fs.IsReparsePoint(s.Path)) return [];
        if (s.Depth == 0) return Fs.Exists(s.Path) ? [s.Path] : [];
        var level = new List<string> { s.Path };
        for (int d = 1; d <= s.Depth; d++)
        {
            bool last = d == s.Depth;
            level = level.SelectMany(p => last ? Fs.Children(p) : Fs.ChildDirs(p))
                .Where(p => !Leaf(p).StartsWith('.') && !Fs.IsReparsePoint(p)).ToList();
        }
        return level.Where(p => s.Accepts(Leaf(p))).ToList();
    }

    public static long MinSize { get; set; } = 1_000_000;

    public static ScanOutput Scan()
    {
        var cands = new List<Scanner.Candidate>();
        var idle = new Dictionary<string, int?>(Fs.PathComparer);
        var seen = new HashSet<string>(Fs.PathComparer);
        foreach (var s in Spots())
        {
            foreach (var p in Entries(s))
            {
                if (!seen.Add(p)) continue;
                var days = IdleDays(p);
                idle[p] = days;
                var detail = s.Group();
                if (days is >= 14) detail += " · " + L("%@ 天没动过", days);
                detail += " · " + Env.Short(System.IO.Path.GetDirectoryName(p)!);
                cands.Add(new Scanner.Candidate([p], s.Name?.Invoke(p) ?? Leaf(p), s.Level == Level.Safe, p,
                                                Note: s.Note(), Detail: detail, IdleDays: days));
            }
        }
        var files = Scanner.Items(cands).Where(i => i.Size >= MinSize).ToList();
        // 要用命令清理的: Docker、Ollama
        var cmds = Commands.ScanAll();
        // Ollama 能一个个模型删时, 就不再列「全部 Ollama 模型」那一整个文件夹
        if (cmds.Any(c => c.Name.StartsWith("Ollama · ", StringComparison.Ordinal)))
            files.RemoveAll(i => i.Paths.Count == 1 && Fs.SamePath(i.Paths[0], H(".ollama", "models")));
        return new ScanOutput([.. files, .. cmds]);
    }

    /// <summary>多少天没改动过 (文件夹本身和第一层里最新的改动时间)</summary>
    public static int? IdleDays(string path)
    {
        var dates = new List<DateTime>();
        var self = Fs.LastWriteUtc(path);
        if (self > DateTime.MinValue) dates.Add(self);
        if (Directory.Exists(path))
            foreach (var c in Fs.Children(path).Take(200))
            {
                var d = Fs.LastWriteUtc(c);
                if (d > DateTime.MinValue) dates.Add(d);
            }
        if (dates.Count == 0) return null;
        return Math.Max(0, (int)(DateTime.UtcNow - dates.Max()).TotalDays);
    }

    /// <summary>删除前的保险: 只能是上面列出的位置里的项 (和扫描时用的同一张表)</summary>
    public static bool Allowed(string path)
    {
        string p;
        try { p = Fs.Norm(path); }
        catch (Exception) { return false; }
        if (Fs.IsReparsePoint(p)) return false;
        return Spots().Any(s =>
        {
            if (s.Depth == 0) return Fs.SamePath(p, s.Path);
            if (Fs.Depth(p, s.Path) != s.Depth || !s.Accepts(Leaf(p))) return false;
            // 中间的每一层都不能是链接
            var dir = System.IO.Path.GetDirectoryName(p)!;
            while (Fs.IsInside(dir, s.Path))
            {
                if (Fs.IsReparsePoint(dir)) return false;
                dir = System.IO.Path.GetDirectoryName(dir)!;
            }
            return true;
        });
    }
}
