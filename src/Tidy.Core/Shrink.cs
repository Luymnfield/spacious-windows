using System.Diagnostics;
using System.Runtime.InteropServices;
using static Toolula.Tidy.Strings;

namespace Toolula.Tidy;

/// <summary>
/// 压缩而不删除: 把一个只会被读取的文件夹 (旧项目的依赖、旧版本的开发工具、NuGet 包…)
/// 用 Windows 自带的透明压缩 (NTFS 的 compact /exe:lzx, 和系统「压缩操作系统」同一种) 重新存一遍.
/// 文件一个不少, 位置和打开方式都不变, 只是占的空间变小; 以后某个文件被改写时, Windows 会自动把它解压.
/// 只在 NTFS 硬盘上做; 正在使用的文件会跳过.
/// </summary>
public static class Shrink
{
    public const long MinSize = 50_000_000;

    /// <summary>能压缩的: 项目里的依赖和编译产物 (7 天以上没动)、旧版本的开发工具、安卓 SDK、NuGet 包</summary>
    public static bool Eligible(CleanItem item, CategoryKind kind)
    {
        if (item.Command != null || item.Size < MinSize || item.Paths.Count != 1 || !Directory.Exists(item.Paths[0])) return false;
        var p = item.Paths[0].Replace('/', '\\');
        return kind switch
        {
            CategoryKind.Projects => (item.IdleDays ?? 0) >= 7,
            CategoryKind.SystemData => new[] { @"\nvm\", @"\fnm\node-versions\", @"\.rustup\toolchains\", @"\pyenv-win\versions\",
                                               @"\uv\python\", @"\.gradle\jdks\", @"\Android\Sdk\" }.Any(x => p.Contains(x, Fs.Cmp)),
            CategoryKind.Developer => p.EndsWith(@"\.nuget\packages", Fs.Cmp),
            _ => false,
        };
    }

    public sealed record Outcome(long Before, long After)
    {
        public long Saved => Math.Max(0, Before - After);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetCompressedFileSizeW(string path, out uint high);

    /// <summary>文件夹在硬盘上实际占的空间 (压缩后的大小), 不进入链接 / 连接点</summary>
    public static long OnDisk(string dir)
    {
        long total = 0;
        var stack = new Stack<string>([dir]);
        while (stack.Count > 0)
        {
            var d = stack.Pop();
            foreach (var e in Fs.Children(d))
            {
                if (Fs.IsReparsePoint(e)) continue;
                if (Directory.Exists(e)) { stack.Push(e); continue; }
                if (OperatingSystem.IsWindows())
                {
                    uint lo = GetCompressedFileSizeW(@"\\?\" + e, out var hi);
                    if (lo != 0xFFFFFFFF || Marshal.GetLastWin32Error() == 0) { total += ((long)hi << 32) | lo; continue; }
                }
                try { total += new FileInfo(e).Length; } catch (Exception) { }
            }
        }
        return total;
    }

    /// <summary>这个位置所在的硬盘是不是 NTFS (透明压缩只有 NTFS 支持)</summary>
    public static bool IsNtfs(string path)
    {
        try { return string.Equals(new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).DriveFormat, "NTFS", Fs.Cmp); }
        catch (Exception) { return false; }
    }

    /// <summary>压缩 (在后台线程调用). 位置会先按类别再检查一次</summary>
    public static Outcome Run(string dir, CategoryKind kind)
    {
        if (!Safety.Allowed(dir, kind) || Fs.IsReparsePoint(dir)) throw new TidyException(L("不在允许清理的位置：%@", dir));
        if (!Commands.Enabled) throw new TidyException(L("测试模式下不运行系统命令"));
        if (!IsNtfs(dir)) throw new TidyException(L("这个硬盘不是 NTFS 格式，不能透明压缩"));
        long before = OnDisk(dir);
        // 在文件夹里运行, 文件名用 *: 不用把路径写进参数, 不会有引号和空格的问题
        var psi = new ProcessStartInfo(Commands.Sys("compact.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = dir,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in new[] { "/c", "/s", "/a", "/i", "/q", "/exe:lzx", "*" }) psi.ArgumentList.Add(a);
        using (var p = Process.Start(psi) ?? throw new TidyException(L("压缩没成功：%@", "compact.exe")))
        {
            _ = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(30 * 60_000)) { try { p.Kill(true); } catch (Exception) { } throw new TidyException(L("超时")); }
        }
        long after = OnDisk(dir);
        if (before - after < 1_000_000) throw new TidyException(L("已经压缩过了，或者里面的文件压缩不了"));
        return new Outcome(before, after);
    }
}
