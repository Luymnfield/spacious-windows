using System.Collections.Concurrent;
using static Toolula.Tidy.Strings;

namespace Toolula.Tidy;

/// <summary>扫描每个清理类别</summary>
public static class Scanner
{
    public sealed record Known(string Path, string Name, bool Selected = true);
    public sealed record BrowserDef(string Name, string Process, string UserData, bool Firefox = false);

    /// <summary>「应用缓存」里单独列出的系统缓存</summary>
    public static List<Known> KnownCaches() =>
    [
        new(Path.Combine(Env.LocalAppData, "D3DSCache"), L("DirectX 着色器缓存")),
        new(Path.Combine(Env.LocalAppData, "NVIDIA", "DXCache"), L("NVIDIA 着色器缓存")),
        new(Path.Combine(Env.LocalAppData, "NVIDIA", "GLCache"), L("NVIDIA OpenGL 缓存")),
        new(Path.Combine(Env.LocalAppData, "AMD", "DxCache"), L("AMD 着色器缓存")),
        new(Path.Combine(Env.LocalAppData, "AMD", "DxcCache"), L("AMD 着色器缓存")),
        new(Path.Combine(Env.LocalAppData, "Microsoft", "Windows", "INetCache"), L("Internet 临时文件")),
    ];

    /// <summary>崩溃转储和 Windows 错误报告</summary>
    public static List<string> LogDirs() =>
    [
        Path.Combine(Env.LocalAppData, "CrashDumps"),
        Path.Combine(Env.LocalAppData, "Microsoft", "Windows", "WER", "ReportArchive"),
        Path.Combine(Env.LocalAppData, "Microsoft", "Windows", "WER", "ReportQueue"),
    ];

    /// <summary>开发者缓存 (每次现算: 切换语言后名字跟着变)</summary>
    public static List<Known> DevItems() =>
    [
        new(Path.Combine(Env.LocalAppData, "npm-cache"), L("npm 缓存")),
        new(Path.Combine(Env.LocalAppData, "pip", "Cache"), L("pip 缓存")),
        new(Path.Combine(Env.LocalAppData, "Yarn", "Cache"), L("Yarn 缓存")),
        new(Path.Combine(Env.LocalAppData, "pnpm-cache"), L("pnpm 缓存")),
        new(Path.Combine(Env.LocalAppData, "NuGet", "v3-cache"), L("NuGet 下载缓存")),
        new(Path.Combine(Env.UserProfile, ".nuget", "packages"), L("NuGet 包（下次编译会重新下载）"), false),
        new(Path.Combine(Env.UserProfile, ".gradle", "caches"), L("Gradle 缓存")),
        new(Path.Combine(Env.UserProfile, ".cargo", "registry", "cache"), L("Cargo 下载缓存")),
        new(Path.Combine(Env.LocalAppData, "go-build"), L("Go 编译缓存")),
        new(Path.Combine(Env.RoamingAppData, "Code", "CachedExtensionVSIXs"), L("VS Code 扩展安装包缓存")),
    ];

    public static readonly HashSet<string> BrowserCacheNames = new(Fs.PathComparer)
    {
        "Cache", "Code Cache", "GPUCache", "ShaderCache", "GrShaderCache", "DawnCache", "DawnGraphiteCache",
        "DawnWebGPUCache", "cache2", "startupCache",
    };

    public static List<BrowserDef> Browsers() =>
    [
        new("Google Chrome", "chrome", Path.Combine(Env.LocalAppData, "Google", "Chrome", "User Data")),
        new("Microsoft Edge", "msedge", Path.Combine(Env.LocalAppData, "Microsoft", "Edge", "User Data")),
        new("Brave", "brave", Path.Combine(Env.LocalAppData, "BraveSoftware", "Brave-Browser", "User Data")),
        new("Vivaldi", "vivaldi", Path.Combine(Env.LocalAppData, "Vivaldi", "User Data")),
        new("Opera", "opera", Path.Combine(Env.LocalAppData, "Opera Software", "Opera Stable")),
        new("Firefox", "firefox", Path.Combine(Env.LocalAppData, "Mozilla", "Firefox", "Profiles"), Firefox: true),
    ];

    /// <summary>「应用缓存」里不进去找的文件夹 (浏览器 / 开发者单独列出, 或者是系统和本程序的)</summary>
    static readonly HashSet<string> SkipAppDirs = new(Fs.PathComparer)
    {
        "Temp", "Microsoft", "Packages", "Programs", "Google", "BraveSoftware", "Mozilla", "Vivaldi", "Opera Software",
        "npm-cache", "pip", "Yarn", "pnpm-cache", "NuGet", "go-build", "JetBrains", "ToolulaTidy", "D3DSCache", "NVIDIA",
        "AMD", "CrashDumps", "Comms", "ConnectedDevicesPlatform", "PeerDistRepub", "PlaceholderTileLogoFolder",
        "Publishers", "VirtualStore", "History", "Application Data",
    };

    public static ScanOutput Scan(CategoryKind kind, ScanContext ctx)
    {
        var r = kind switch
        {
            CategoryKind.AppCaches => AppCaches(ctx),
            CategoryKind.Logs => Logs(),
            CategoryKind.Developer => Developer(),
            CategoryKind.Projects => ProjectJunk.Scan(),
            CategoryKind.SystemData => SystemData.Scan(),
            CategoryKind.Installers => Installers(),
            CategoryKind.Browser => Browser(ctx),
            CategoryKind.Downloads => Downloads(ctx),
            CategoryKind.RecycleBin => RecycleBinItems(),
            CategoryKind.LargeFiles => LargeFiles(ctx),
            _ => new ScanOutput([]),
        };
        r.Items.Sort((a, b) => b.Size.CompareTo(a.Size));
        return r;
    }

    // MARK: 应用缓存

    static ScanOutput AppCaches(ScanContext ctx)
    {
        var cands = new List<Candidate>();
        // 1. 临时文件夹里 24 小时前的东西 (正在用的临时文件一般是新的)
        var cutoff = DateTime.UtcNow.AddHours(-24);
        var oldTemp = Fs.Children(Env.Temp).Where(p => Fs.LastWriteUtc(p) < cutoff && !Fs.IsReparsePoint(p)).ToList();
        if (oldTemp.Count > 0)
            cands.Add(new Candidate(oldTemp, L("临时文件（24 小时前的）"), true, Env.Temp, Mode: CleanMode.Permanent,
                                    Id: "temp", Note: null));
        // 2. 系统和显卡驱动的缓存
        foreach (var k in KnownCaches().Where(k => Directory.Exists(k.Path)))
            cands.Add(new Candidate([k.Path], k.Name, k.Selected, k.Path));
        // 3. 每个应用文件夹里的 Cache / Code Cache / GPUCache …
        foreach (var b in new[] { Env.LocalAppData, Env.RoamingAppData, Env.LocalLow })
        {
            foreach (var app in Fs.ChildDirs(b))
            {
                var name = Path.GetFileName(app);
                if (SkipAppDirs.Contains(name)) continue;
                var found = FindNamed(app, Safety.CacheNames, 3);
                if (found.Count == 0) continue;
                bool running = IsRunning(name, ctx.RunningProcesses);
                cands.Add(new Candidate(found, name, !running, app, Note: running ? L("正在运行") : null));
            }
        }
        // 同一个应用在 Local 和 Roaming 里都有缓存时合成一项
        var merged = cands.GroupBy(c => c.Id ?? ("app:" + c.Name), Fs.PathComparer).Select(g =>
        {
            var first = g.First();
            return first with { Paths = g.SelectMany(c => c.Paths).Distinct(Fs.PathComparer).ToList(), Selected = g.All(c => c.Selected) };
        }).ToList();
        return new ScanOutput(Items(merged));
    }

    /// <summary>在文件夹里往下找名字对得上的子文件夹 (最多 maxDepth 层, 找到就不再往里找)</summary>
    public static List<string> FindNamed(string dir, HashSet<string> names, int maxDepth)
    {
        var result = new List<string>();
        void Walk(string d, int depth)
        {
            foreach (var c in Fs.ChildDirs(d))
            {
                if (names.Contains(Path.GetFileName(c))) { result.Add(c); continue; }
                if (depth < maxDepth) Walk(c, depth + 1);
            }
        }
        Walk(dir, 1);
        return result;
    }

    /// <summary>应用文件夹的名字和正在运行的程序对得上 (例如 Discord 文件夹 ↔ Discord.exe)</summary>
    public static bool IsRunning(string folderName, IReadOnlySet<string> running)
    {
        var n = Simplify(folderName);
        if (n.Length < 3) return false;
        return running.Any(p => { var s = Simplify(p); return s.Length >= 3 && (s == n || s.StartsWith(n, StringComparison.Ordinal) || n.StartsWith(s, StringComparison.Ordinal)); });
    }

    static string Simplify(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    // MARK: 日志

    static ScanOutput Logs()
    {
        var cands = new List<Candidate>();
        var dumps = Fs.Children(LogDirs()[0]);
        if (dumps.Count > 0) cands.Add(new Candidate(dumps, L("崩溃转储"), true, LogDirs()[0], Id: "crashdumps"));
        var wer = LogDirs().Skip(1).SelectMany(Fs.Children).ToList();
        if (wer.Count > 0) cands.Add(new Candidate(wer, L("Windows 错误报告"), true, LogDirs()[1], Id: "wer"));
        foreach (var b in new[] { Env.LocalAppData, Env.RoamingAppData })
        {
            foreach (var app in Fs.ChildDirs(b))
            {
                var name = Path.GetFileName(app);
                if (SkipAppDirs.Contains(name) && name != "JetBrains") continue;
                var found = FindNamed(app, Safety.LogNames, 2);
                if (found.Count > 0) cands.Add(new Candidate(found, L("%@ · 日志", name), true, app, Id: "log:" + name));
            }
        }
        var merged = cands.GroupBy(c => c.Id!, Fs.PathComparer).Select(g =>
            g.First() with { Paths = g.SelectMany(c => c.Paths).Distinct(Fs.PathComparer).ToList() }).ToList();
        return new ScanOutput(Items(merged));
    }

    // MARK: 开发者

    static ScanOutput Developer()
    {
        var cands = DevItems().Where(d => Directory.Exists(d.Path))
            .Select(d => new Candidate([d.Path], d.Name, d.Selected, d.Path)).ToList();
        foreach (var product in Fs.ChildDirs(Path.Combine(Env.LocalAppData, "JetBrains")))
        {
            var caches = Path.Combine(product, "caches");
            if (Directory.Exists(caches))
                cands.Add(new Candidate([caches], L("JetBrains 缓存 · %@", Path.GetFileName(product)), true, caches));
        }
        return new ScanOutput(Items(cands));
    }

    // MARK: 浏览器

    static ScanOutput Browser(ScanContext ctx)
    {
        var cands = new List<Candidate>();
        foreach (var b in Browsers())
        {
            if (!Directory.Exists(b.UserData)) continue;
            var found = new List<string>();
            // Chromium: User Data 本身和每个配置 (Default、Profile 1…) 里的缓存; Firefox: 每个配置里的 cache2
            var places = new List<string> { b.UserData };
            places.AddRange(Fs.ChildDirs(b.UserData));
            foreach (var place in places)
                foreach (var c in Fs.ChildDirs(place))
                    if (BrowserCacheNames.Contains(Path.GetFileName(c))) found.Add(c);
            if (found.Count == 0) continue;
            bool running = ctx.RunningProcesses.Contains(b.Process);
            cands.Add(new Candidate(found, b.Name, !running, b.UserData, Note: running ? L("正在运行，先退出") : null, Id: "browser:" + b.Process));
        }
        return new ScanOutput(Items(cands));
    }

    // MARK: 下载

    static ScanOutput Downloads(ScanContext ctx)
    {
        if (!Directory.Exists(Env.Downloads)) return new ScanOutput([]);
        var cutoff = DateTime.UtcNow.AddDays(-ctx.DownloadsDays);
        var cands = new List<Candidate>();
        foreach (var f in Fs.Children(Env.Downloads))
        {
            var name = Path.GetFileName(f);
            if (Fs.IsHidden(f) || string.Equals(name, "desktop.ini", Fs.Cmp)) continue;
            DateTime last;
            try
            {
                // 「创建时间」就是下载 / 复制进来的时间
                last = Directory.Exists(f)
                    ? Max(Directory.GetLastWriteTimeUtc(f), Directory.GetCreationTimeUtc(f))
                    : Max(File.GetLastWriteTimeUtc(f), File.GetCreationTimeUtc(f));
            }
            catch (Exception) { continue; }
            if (last >= cutoff) continue;
            int days = (int)(DateTime.UtcNow - last).TotalDays;
            cands.Add(new Candidate([f], name, false, f, Detail: L("%@ 天前 · %@", days, Env.Short(Path.GetDirectoryName(f)!))));
        }
        return new ScanOutput(Items(cands));
    }

    static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    // MARK: 安装包

    /// <summary>一定是安装包的类型</summary>
    public static readonly HashSet<string> InstallerExts = new(StringComparer.OrdinalIgnoreCase)
        { ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle", ".iso" };

    /// <summary>找安装包的位置: 下载、桌面、文档、公用下载</summary>
    public static List<string> InstallerDirs() =>
    [
        Env.Downloads, Env.Desktop, Path.Combine(Env.UserProfile, "Documents"),
        Path.Combine(Path.GetDirectoryName(Env.UserProfile) ?? Env.UserProfile, "Public", "Downloads"),
    ];

    /// <summary>
    /// 是不是安装包: .msi / .msix / .iso 等一定是; .exe 只有名字像安装程序时才算
    /// (setup、install、x64、win64…), 不会把绿色版程序当成安装包
    /// </summary>
    public static bool IsInstaller(string path)
    {
        var name = Path.GetFileName(path);
        var ext = Path.GetExtension(name);
        if (InstallerExts.Contains(ext)) return true;
        if (!string.Equals(ext, ".exe", Fs.Cmp)) return false;
        var n = Path.GetFileNameWithoutExtension(name).ToLowerInvariant();
        string[] hints = ["setup", "install", "-x64", "_x64", ".x64", "x64-", "win64", "win-x64", "-win", "_win", "amd64", "arm64", "redist"];
        return hints.Any(n.Contains);
    }

    static ScanOutput Installers()
    {
        var cands = new List<Candidate>();
        var seen = new HashSet<string>(Fs.PathComparer);
        foreach (var dir in InstallerDirs().Where(Directory.Exists))
        {
            // 第一层和第二层 (例如 下载 / 软件 / xxx.msi)
            var files = Fs.Children(dir).ToList();
            files.AddRange(Fs.ChildDirs(dir).Where(d => !Fs.IsHidden(d)).SelectMany(Fs.Children));
            foreach (var f in files)
            {
                if (!seen.Add(f) || Directory.Exists(f) || !IsInstaller(f)) continue;
                try
                {
                    var a = File.GetAttributes(f);
                    if ((a & Fs.CloudOnly) != 0 || (a & FileAttributes.ReparsePoint) != 0) continue;   // 只在云端的不读
                }
                catch (Exception) { continue; }
                var t = Max(File.GetLastWriteTimeUtc(f), File.GetCreationTimeUtc(f));
                int days = Math.Max(0, (int)(DateTime.UtcNow - t).TotalDays);
                cands.Add(new Candidate([f], Path.GetFileName(f), false, f, IconPath: f, IdleDays: days,
                                        Detail: L("%@ 天前 · %@", days, Env.Short(Path.GetDirectoryName(f)!))));
            }
        }
        return new ScanOutput(Items(cands));
    }


    // MARK: 回收站

    static ScanOutput RecycleBinItems()
    {
        // 假个人文件夹模式 / 不是 Windows: 只看代替用的文件夹, 一项一项列出
        if (!OperatingSystem.IsWindows() || Env.IsFake)
        {
            var names = RecycleBin.List().ToDictionary(e => Fs.Norm(Path.GetDirectoryName(e.ContentPath)!), e => Path.GetFileName(e.Original), StringComparer.OrdinalIgnoreCase);
            var cands = Fs.Children(RecycleBin.FallbackDir)
                .Select(p => new Candidate([p], names.GetValueOrDefault(Fs.Norm(p)) ?? Path.GetFileName(p), true, p, Mode: CleanMode.Permanent)).ToList();
            return new ScanOutput(Items(cands));
        }
        var (size, count) = RecycleBin.Query();
        if (count == 0) return new ScanOutput([]);
        var item = new CleanItem
        {
            Id = "recycle-bin", Paths = [], PathSizes = [], Name = L("回收站里的 %@ 项", count),
            Detail = L("所有硬盘"), Size = size, Selected = true, Mode = CleanMode.EmptyRecycleBin,
        };
        return new ScanOutput([item]);
    }

    // MARK: 大文件

    /// <summary>AI 模型文件 (可能正在被 Toolula AI / ComfyUI 使用, 标出来提醒)</summary>
    public static readonly HashSet<string> ModelExts = new(StringComparer.OrdinalIgnoreCase)
        { ".safetensors", ".gguf", ".ckpt", ".pth", ".pt", ".onnx", ".npz", ".bin" };

    /// <summary>个人文件夹里「你自己的文件」所在的第一层文件夹 (不含 AppData、隐藏文件夹、Toolula 数据)</summary>
    public static List<string> PersonalRoots()
    {
        string[] skip = ["AppData", "Toolula", "Application Data", "Local Settings", "NetHood", "PrintHood", "Recent",
                         "SendTo", "Start Menu", "Templates", "Cookies", "My Documents"];
        return Fs.ChildDirs(Env.UserProfile)
            .Where(d => !Fs.IsHidden(d) && !skip.Contains(Path.GetFileName(d), Fs.PathComparer)).ToList();
    }

    /// <summary>找大文件 / 重复文件的范围: 个人文件夹 + 其他本机硬盘上你自己的文件夹 (跳过系统 / 程序位置和隐藏的)</summary>
    public static List<string> UserDataRoots()
    {
        var list = PersonalRoots();
        foreach (var root in Safety.OtherDriveRoots())
            list.AddRange(Fs.ChildDirs(root).Where(d => !Fs.IsHidden(d) && !Fs.IsReparsePoint(d) && Safety.IsOtherDriveFile(d)));
        return list;
    }

    static ScanOutput LargeFiles(ScanContext ctx)
    {
        var found = new ConcurrentBag<(string, long)>();
        var o = new WalkOptions
        {
            SkipHidden = true,
            FileThreshold = ctx.LargeThreshold,
            OnFile = (_, path, size) => found.Add((path, size)),
        };
        Walker.Sizes(UserDataRoots(), o);
        var items = found.OrderByDescending(f => f.Item2).Take(300).Select(f =>
        {
            var (path, size) = f;
            var date = File.GetLastWriteTime(path).ToString("yyyy-MM-dd");
            var ext = Path.GetExtension(path);
            return new CleanItem
            {
                Id = path, Paths = [path], PathSizes = [size], Name = Path.GetFileName(path),
                Detail = $"{date} · {Env.Short(Path.GetDirectoryName(path)!)}", Size = size, Selected = false,
                Note = ModelExts.Contains(ext) && size > 50_000_000 ? L("AI 模型") : null, IconPath = path,
            };
        }).ToList();
        return new ScanOutput(items);
    }

    // MARK: 工具

    /// <summary>还没算大小的候选项</summary>
    public sealed record Candidate(List<string> Paths, string Name, bool Selected, string? DetailPath,
                                   CleanMode Mode = CleanMode.Normal, string? Id = null, string? Note = null,
                                   string? Detail = null, string? IconPath = null, int? IdleDays = null);

    /// <summary>一次性并行算出所有候选项的大小, 去掉空的</summary>
    public static List<CleanItem> Items(List<Candidate> cands)
    {
        var flat = cands.SelectMany(c => c.Paths).ToList();
        var sizes = Walker.Sizes(flat);
        var result = new List<CleanItem>();
        int k = 0;
        foreach (var c in cands)
        {
            var s = sizes.Skip(k).Take(c.Paths.Count).ToList();
            k += c.Paths.Count;
            long total = s.Sum();
            if (total <= 0) continue;
            result.Add(new CleanItem
            {
                Id = c.Id ?? c.Paths[0],
                Paths = c.Paths,
                PathSizes = s,
                Name = c.Name,
                Detail = c.Detail ?? (c.DetailPath != null ? Env.Short(c.DetailPath) : ""),
                Size = total,
                Selected = c.Selected,
                Safe = c.Selected,
                IdleDays = c.IdleDays,
                Note = c.Note,
                IconPath = c.IconPath,
                Mode = c.Mode,
            });
        }
        return result;
    }
}
