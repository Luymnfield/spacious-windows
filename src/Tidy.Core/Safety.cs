using static Toolula.Tidy.Strings;

namespace Toolula.Tidy;

/// <summary>删除前的最后一道保险: 每一项在删除前都再检查一次位置</summary>
public static class Safety
{
    /// <summary>应用缓存文件夹的名字 (Chromium / Electron / 常见程序)</summary>
    public static readonly HashSet<string> CacheNames = new(Fs.PathComparer)
    {
        "Cache", "Caches", "Code Cache", "GPUCache", "ShaderCache", "GrShaderCache", "DawnCache",
        "DawnGraphiteCache", "DawnWebGPUCache", "CachedData", "cache2",
    };

    public static readonly HashSet<string> LogNames = new(Fs.PathComparer) { "logs", "log" };

    /// <summary>这一项现在能不能删 (按类别)</summary>
    public static bool Allowed(string path, CategoryKind kind)
    {
        string p;
        try { p = Fs.Norm(path); }
        catch (Exception) { return false; }
        var leaf = Path.GetFileName(p);
        switch (kind)
        {
            case CategoryKind.AppCaches:
                if (Fs.IsInside(p, Env.Temp)) return true;
                if (Scanner.KnownCaches().Any(c => Fs.SamePath(p, c.Path) || Fs.IsInside(p, c.Path))) return true;
                return CacheNames.Contains(leaf) && AppDataBases().Any(b => Fs.Depth(p, b) >= 2);
            case CategoryKind.Logs:
                if (Scanner.LogDirs().Any(d => Fs.IsInside(p, d))) return true;
                return LogNames.Contains(leaf) && new[] { Env.LocalAppData, Env.RoamingAppData }.Any(b => Fs.Depth(p, b) >= 2);
            case CategoryKind.Developer:
                if (Scanner.DevItems().Any(d => Fs.SamePath(p, d.Path) || Fs.IsInside(p, d.Path))) return true;
                // JetBrains\<产品>\caches
                return string.Equals(leaf, "caches", Fs.Cmp) && Fs.Depth(p, Path.Combine(Env.LocalAppData, "JetBrains")) == 2;
            case CategoryKind.Projects:
                return ProjectJunk.Allowed(p);
            case CategoryKind.Browser:
                return Scanner.Browsers().Any(b => Fs.IsInside(p, b.UserData)) && Scanner.BrowserCacheNames.Contains(leaf);
            case CategoryKind.Downloads:
                return Fs.IsInside(p, Env.Downloads);
            case CategoryKind.SystemData:
                return SystemData.Allowed(p);
            case CategoryKind.Installers:
                return File.Exists(p) && Scanner.IsInstaller(p) && Scanner.InstallerDirs().Any(d => Fs.Depth(p, d) is 1 or 2)
                    && !Fs.IsReparsePoint(p) && !Fs.IsReparsePoint(Path.GetDirectoryName(p)!);
            case CategoryKind.RecycleBin:
                return Fs.IsInside(p, RecycleBin.FallbackDir);
            case CategoryKind.LargeFiles:
                return IsUserFile(p);
            default:
                return false;
        }
    }

    /// <summary>
    /// 个人文件夹里你自己的文件 (大文件 / 重复文件 / 空间地图可以删的): 不在 AppData 里, 不是第一层的文件夹本身
    /// </summary>
    public static bool IsPersonalFile(string path)
    {
        var p = Fs.Norm(path);
        return Fs.Depth(p, Env.UserProfile) >= 2
            && !Fs.IsInside(p, Env.AppDataRoot) && !Fs.SamePath(p, Env.AppDataRoot)
            && !Fs.IsInside(p, Path.Combine(Env.UserProfile, "Toolula"))
            && !Fs.IsInside(p, RecycleBin.FallbackDir);
    }

    /// <summary>你自己的文件: 个人文件夹里的, 或其他本机硬盘 (D:、E:…) 上的. 大文件 / 重复文件 / 空间地图用, 永远只移到回收站</summary>
    public static bool IsUserFile(string path) => IsPersonalFile(path) || IsOtherDriveFile(path);

    /// <summary>
    /// 其他本机硬盘的根目录 (不是系统盘的固定硬盘). U 盘、移动硬盘不算: 它们常常没有回收站, 删了就找不回来.
    /// 测试时可以换成临时文件夹.
    /// </summary>
    public static Func<IReadOnlyList<string>> OtherDriveRoots { get; set; } = DefaultOtherDriveRoots;

    static IReadOnlyList<string> DefaultOtherDriveRoots()
    {
        if (!OperatingSystem.IsWindows() || Env.IsFake) return [];
        var sys = Path.GetPathRoot(Environment.SystemDirectory) ?? "";
        var list = new List<string>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType == DriveType.Fixed && d.IsReady && !Fs.SamePath(d.RootDirectory.FullName, sys))
                    list.Add(d.RootDirectory.FullName);
            }
            catch (Exception) { }
        }
        return list;
    }

    /// <summary>其他硬盘上第一层的系统 / 程序位置: 整个都不碰</summary>
    public static readonly HashSet<string> DriveSystemNames = new(Fs.PathComparer)
    {
        "Windows", "Windows.old", "Program Files", "Program Files (x86)", "ProgramData", "Users", "Documents and Settings",
        "System Volume Information", "Recovery", "PerfLogs", "Config.Msi", "MSOCache", "Boot", "EFI",
        "WindowsApps", "WpSystem", "XboxGames", "OneDriveTemp",
        "pagefile.sys", "hiberfil.sys", "swapfile.sys", "bootmgr", "BOOTNXT", "DumpStack.log", "DumpStack.log.tmp",
    };

    /// <summary>
    /// 其他本机硬盘上你自己的文件: 不是盘的根目录本身, 不在系统 / 程序位置里 ($Recycle.Bin 等以 $ 开头的也不碰),
    /// 第一层不是系统属性的项目, 路径上没有链接 / 连接点.
    /// </summary>
    public static bool IsOtherDriveFile(string path)
    {
        string p;
        try { p = Fs.Norm(path); }
        catch (Exception) { return false; }
        var root = OtherDriveRoots().FirstOrDefault(r => Fs.IsInside(p, r));
        if (root == null) return false;
        var rel = p[Fs.Norm(root).TrimEnd('\\', '/').Length..].TrimStart('\\', '/');
        var parts = rel.Split('\\', '/');
        var top = parts[0];
        if (top.StartsWith('$') || DriveSystemNames.Contains(top)) return false;
        var topPath = Path.Combine(root, top);
        try
        {
            if ((File.GetAttributes(topPath) & FileAttributes.System) != 0) return false;
        }
        catch (Exception) { return false; }
        // 不经过链接 / 连接点 (指到别处的位置不碰); 项目本身是链接时, 移到回收站只移走链接
        var dir = topPath;
        for (int i = 1; i < parts.Length; i++)
        {
            if (Fs.IsReparsePoint(dir)) return false;
            dir = Path.Combine(dir, parts[i]);
        }
        return true;
    }

    static IEnumerable<string> AppDataBases() => [Env.LocalAppData, Env.RoamingAppData, Env.LocalLow];

    /// <summary>是不是权限问题</summary>
    public static bool IsPermission(Exception e) => e is UnauthorizedAccessException
        || (e is IOException io && (io.HResult & 0xFFFF) is 5);

    /// <summary>把系统的错误变成一句看得懂的原因</summary>
    public static string Reason(Exception e)
    {
        switch (e)
        {
            case TidyException t: return t.Message;
            case FileNotFoundException or DirectoryNotFoundException: return L("文件已经不存在了");
            case UnauthorizedAccessException: return L("没有权限（可能需要管理员权限，或者是系统保护的文件）");
        }
        var code = e.HResult & 0xFFFF;
        if (code is 32 or 33) return L("正在被使用");
        if (code is 5) return L("没有权限（可能需要管理员权限，或者是系统保护的文件）");
        if (code is 2 or 3) return L("文件已经不存在了");
        return e.Message;
    }
}

/// <summary>带可读原因的错误</summary>
public sealed class TidyException(string message, bool needsAdmin = false) : Exception(message)
{
    public bool NeedsAdmin { get; } = needsAdmin;
}
