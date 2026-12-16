using System.Text;
using System.Text.RegularExpressions;
using static Toolula.Tidy.Strings;

namespace Toolula.Tidy;

/// <summary>
/// 已经卸载的程序留下的东西 (对应 Mac 版「卸载 › 残留」), 和装了两份的程序 (对应 Mac 版「重复的应用」).
/// 残留有两种:
/// 1. 开始菜单 / 桌面上指向已经不存在的程序的快捷方式 (很确定);
/// 2. AppData 里对不上任何已安装程序、正在运行的程序、也很久没动过的文件夹 (要你看一眼, 默认不勾选).
/// 都只移到回收站, 可以撤销.
/// </summary>
public static class Orphans
{
    /// <summary>不是某个程序专属的、或本程序其他地方已经管着的文件夹 (缓存、开发工具、浏览器…)</summary>
    static readonly HashSet<string> Skip = new(Fs.PathComparer)
    {
        "Microsoft", "Packages", "Programs", "Temp", "Comms", "ConnectedDevicesPlatform", "D3DSCache", "CrashDumps",
        "PeerDistRepub", "PlaceholderTileLogoFolder", "Publishers", "VirtualStore", "History", "Application Data",
        "ToolulaTidy", "Toolula", "Spacious", "Google", "Mozilla", "BraveSoftware", "Vivaldi", "Opera Software", "npm-cache",
        "npm", "pip", "Yarn", "pnpm", "pnpm-cache", "NuGet", "go-build", "JetBrains", "NVIDIA", "NVIDIA Corporation", "AMD",
        "Intel", "Apple", "Apple Computer", "Adobe", "Package Cache", "SquirrelTemp", "IsolatedStorage", "Downloaded Installations",
        "Sun", "Oracle", "Macromedia", "Identities", "Media Center Programs", "Windows", "WindowsApps", "Diagnostics",
        "ElevatedDiagnostics", "Unity", "uv", "fnm", "nvm", "ms-playwright", "Android", "Code", "Docker", "Docker Desktop",
        "GitHubDesktop", "Python", "pypoetry", "virtualenv", "Jedi", "pylint", "fontconfig", "gtk-3.0", "Steam", "Epic",
        "EpicGamesLauncher", "Battle.net", "Blizzard Entertainment", "Riot Games", "Razer", "Logitech", "LGHUB", "Realtek",
        "Dell", "HP", "Lenovo", "ASUS", "Acer", "MSI", "Samsung", "Huawei", "Xiaomi", "OneDrive", "Teams", "Slack",
        "Zoom", "Spotify", "Discord", "WhatsApp", "Telegram Desktop", "Postman", "cache", "Caches", "log", "logs",
    };

    public const int IdleDays = 90;
    public const long MinSize = 5_000_000;

    static IEnumerable<string> Words(InstalledApp a)
    {
        foreach (var n in Uninstaller.CandidateNames(a)) yield return n;
        var pub = Uninstaller.CleanPublisher(a.Publisher);
        if (pub.Length >= 3) yield return pub;
        if (!string.IsNullOrEmpty(a.InstallLocation)) yield return Path.GetFileName(a.InstallLocation.TrimEnd('\\', '/'));
        if (!string.IsNullOrEmpty(a.IconPath)) yield return Path.GetFileNameWithoutExtension(a.IconPath);
    }

    static string Simple(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>名字是不是对得上某个还装着的程序 / 正在运行的程序 (比较时去掉空格和符号, 一方包含另一方也算)</summary>
    public static bool Claimed(string folder, IReadOnlyCollection<string> simpleWords)
    {
        var n = Simple(folder);
        if (n.Length < 3) return true;   // 太短, 无法判断: 当成有人在用
        return simpleWords.Any(w => w == n || (w.Length >= 4 && n.Contains(w, StringComparison.Ordinal)) || (n.Length >= 4 && w.Contains(n, StringComparison.Ordinal)));
    }

    /// <summary>扫描残留 (在后台线程调用)</summary>
    public static List<CleanItem> Scan(IEnumerable<InstalledApp> installed, IReadOnlySet<string> running)
    {
        var words = installed.SelectMany(Words).Concat(running).Select(Simple).Where(w => w.Length >= 3).ToHashSet();
        var cands = new List<Scanner.Candidate>();
        // 1. 失效的快捷方式
        foreach (var (dir, depth, label) in new[] { (Env.StartMenuPrograms, 2, L("开始菜单")), (Env.Desktop, 1, L("桌面快捷方式")) })
        {
            foreach (var lnk in Shortcuts(dir, depth))
            {
                var target = ShellLink.Target(lnk);
                if (target == null || !BrokenTarget(target)) continue;
                cands.Add(new Scanner.Candidate([lnk], Path.GetFileNameWithoutExtension(lnk), true, lnk,
                    Id: "lnk:" + lnk, Note: L("指向的程序已经不在了"), Detail: $"{label} · {L("原来指向 %@", Env.Short(target))}"));
            }
        }
        // 2. 对不上任何程序的 AppData 文件夹
        var protectedPaths = Protected();
        foreach (var (b, label) in new[] { (Env.RoamingAppData, L("应用数据")), (Env.LocalAppData, L("本地数据")), (Env.LocalLow, L("本地数据")),
                                            (Path.Combine(Env.LocalAppData, "Programs"), L("安装文件夹")) })
        {
            foreach (var d in Fs.ChildDirs(b))
            {
                var name = Path.GetFileName(d);
                if (Skip.Contains(name) || name.StartsWith('.') || name.StartsWith('{') || Claimed(name, words)) continue;
                if (protectedPaths.Any(p => Fs.SamePath(p, d) || Fs.IsInside(p, d))) continue;
                var idle = SystemData.IdleDays(d);
                if (idle is not >= IdleDays) continue;
                cands.Add(new Scanner.Candidate([d], name, false, d, Id: "dir:" + d, IdleDays: idle,
                    Note: L("请确认不再需要"), Detail: $"{label} · {L("%@ 天没动过", idle)} · {Env.Short(d)}"));
            }
        }
        var items = Scanner.Items(cands.Where(c => c.Id!.StartsWith("dir:", StringComparison.Ordinal)).ToList()).Where(i => i.Size >= MinSize).ToList();
        // 快捷方式很小, 也要列出来
        foreach (var c in cands.Where(c => c.Id!.StartsWith("lnk:", StringComparison.Ordinal)))
        {
            long size = 0;
            try { size = new FileInfo(c.Paths[0]).Length; } catch (Exception) { }
            items.Add(new CleanItem { Id = c.Id!, Paths = c.Paths, PathSizes = [size], Name = c.Name, Detail = c.Detail ?? "", Size = size,
                                      Selected = true, Safe = true, Note = c.Note, IconPath = c.Paths[0] });
        }
        return items.OrderByDescending(i => i.Size).ToList();
    }

    /// <summary>删除前再检查一次: 失效的快捷方式 (开始菜单两层内 / 桌面), 或应用数据下面一层的文件夹; 不经过链接</summary>
    public static bool Allowed(string path)
    {
        var p = Fs.Norm(path);
        if (Fs.IsReparsePoint(p)) return false;
        if (p.EndsWith(".lnk", Fs.Cmp) && File.Exists(p))
        {
            bool place = Fs.Depth(p, Env.StartMenuPrograms) is 1 or 2 || Fs.Depth(p, Env.Desktop) == 1;
            return place && ShellLink.Target(p) is { } t && BrokenTarget(t);
        }
        if (!Directory.Exists(p) || Skip.Contains(Path.GetFileName(p))) return false;
        return new[] { Env.RoamingAppData, Env.LocalAppData, Env.LocalLow, Path.Combine(Env.LocalAppData, "Programs") }
            .Any(b => Fs.Depth(p, b) == 1);
    }

    /// <summary>把选中的残留移到回收站 (可以撤销)</summary>
    public static Cleaner.Result Remove(IEnumerable<CleanItem> items)
    {
        var r = new Cleaner.Result();
        foreach (var item in items)
            foreach (var path in item.Paths)
            {
                try
                {
                    if (!Allowed(path)) throw new TidyException(L("不在允许清理的位置：%@", path));
                    var to = RecycleBin.Recycle(path);
                    if (to != null) r.Moves.Add(new Move(path, to));
                    r.Freed += item.Size;
                    r.Done++;
                }
                catch (Exception e)
                {
                    r.Failures.Add(e is TidyException t ? new Failure(path, t.Message, t.NeedsAdmin) : Failure.From(path, e));
                }
            }
        return r;
    }

    /// <summary>本程序其他地方管着的位置 (开发者缓存、系统数据、浏览器…), 它们所在的文件夹不当成残留</summary>
    static List<string> Protected() =>
    [
        .. Scanner.DevItems().Select(d => d.Path), .. Scanner.KnownCaches().Select(c => c.Path),
        .. Scanner.Browsers().Select(b => b.UserData), .. SystemData.Spots().Select(s => s.Path), .. Scanner.LogDirs(),
    ];

    static IEnumerable<string> Shortcuts(string dir, int depth)
    {
        if (!Directory.Exists(dir)) yield break;
        foreach (var e in Fs.Children(dir))
        {
            if (e.EndsWith(".lnk", Fs.Cmp) && File.Exists(e)) yield return e;
            else if (depth > 1 && Directory.Exists(e) && !Fs.IsReparsePoint(e))
                foreach (var x in Shortcuts(e, depth - 1)) yield return x;
        }
    }

    /// <summary>
    /// 快捷方式指向的程序确实不在了: 只看本机固定硬盘上的 .exe (U 盘、网络位置、没插上的盘不算, 免得误判);
    /// 环境变量 (%ProgramFiles% 等) 会先展开
    /// </summary>
    public static bool BrokenTarget(string target)
    {
        var t = Environment.ExpandEnvironmentVariables(target).Trim().Trim('"');
        if (!t.EndsWith(".exe", Fs.Cmp) || t.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        string? root;
        try { root = Path.GetPathRoot(Path.GetFullPath(t)); }
        catch (Exception) { return false; }
        if (string.IsNullOrEmpty(root)) return false;
        if (OperatingSystem.IsWindows() && !Env.IsFake)
        {
            try
            {
                var d = new DriveInfo(root);
                if (d.DriveType != DriveType.Fixed || !d.IsReady) return false;
            }
            catch (Exception) { return false; }
        }
        else if (!Directory.Exists(root)) return false;
        return !File.Exists(t);
    }

    // MARK: 装了两份的程序

    public sealed record TwiceGroup(string Name, List<InstalledApp> Apps);

    /// <summary>
    /// 同一个程序在「卸载」列表里出现了好几次 (例如给自己装了一份、又给所有用户装了一份, 或旧版本没卸干净).
    /// 名字去掉版本号和 (x64) 之类以后相同才算. 每组里版本最新的排在前面 (建议留下)
    /// </summary>
    public static List<TwiceGroup> InstalledTwice(IEnumerable<InstalledApp> apps) =>
        apps.GroupBy(a => Uninstaller.CleanName(a.Name).ToLowerInvariant())
            .Where(g => g.Key.Length >= 3 && g.Count() > 1 && g.Select(a => a.Key).Distinct().Count() > 1)
            .Select(g => new TwiceGroup(Uninstaller.CleanName(g.First().Name),
                g.OrderByDescending(a => ParseVersion(a.Version)).ThenByDescending(a => a.InstallDate ?? DateTime.MinValue).ToList()))
            .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    public static Version ParseVersion(string s)
    {
        var m = Regex.Match(s ?? "", @"\d+(\.\d+){0,3}");
        return m.Success && Version.TryParse(m.Value.Contains('.') ? m.Value : m.Value + ".0", out var v) ? v : new Version(0, 0);
    }
}

/// <summary>读 .lnk 快捷方式指向的位置 (按微软公开的 Shell Link 文件格式解析, 不用 COM, 不会运行任何东西)</summary>
public static class ShellLink
{
    public static string? Target(string lnk)
    {
        try
        {
            var b = File.ReadAllBytes(lnk);
            return Parse(b);
        }
        catch (Exception) { return null; }
    }

    public static string? Parse(byte[] b)
    {
        if (b.Length < 0x4C || BitConverter.ToUInt32(b, 0) != 0x4C) return null;
        uint flags = BitConverter.ToUInt32(b, 0x14);
        int pos = 0x4C;
        if ((flags & 0x1) != 0)   // HasLinkTargetIDList
        {
            pos += 2 + BitConverter.ToUInt16(b, pos);
        }
        string? local = null;
        if ((flags & 0x2) != 0 && pos + 0x1C <= b.Length)   // HasLinkInfo
        {
            int start = pos;
            uint infoSize = BitConverter.ToUInt32(b, start);
            uint headerSize = BitConverter.ToUInt32(b, start + 4);
            uint infoFlags = BitConverter.ToUInt32(b, start + 8);
            if ((infoFlags & 0x1) != 0)   // VolumeIDAndLocalBasePath
            {
                if (headerSize >= 0x24 && start + 0x20 <= b.Length)
                {
                    int uoff = (int)BitConverter.ToUInt32(b, start + 0x1C);
                    if (uoff > 0) local = ReadUnicode(b, start + uoff);
                }
                if (string.IsNullOrEmpty(local))
                {
                    int off = (int)BitConverter.ToUInt32(b, start + 0x10);
                    local = ReadAnsi(b, start + off);
                }
            }
            pos = start + (int)infoSize;
        }
        if (!string.IsNullOrEmpty(local)) return local;
        // 没有 LinkInfo 时: 用 StringData 里的相对路径 / 工作文件夹 (常见于安装程序生成的快捷方式里没有; 这里不猜)
        return null;
    }

    static string ReadAnsi(byte[] b, int at)
    {
        int end = at;
        while (end < b.Length && b[end] != 0) end++;
        return Encoding.Latin1.GetString(b, at, end - at);
    }

    static string ReadUnicode(byte[] b, int at)
    {
        int end = at;
        while (end + 1 < b.Length && (b[end] != 0 || b[end + 1] != 0)) end += 2;
        return Encoding.Unicode.GetString(b, at, end - at);
    }
}
