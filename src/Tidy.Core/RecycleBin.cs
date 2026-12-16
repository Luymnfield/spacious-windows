using System.Runtime.Versioning;
using System.Text;
using static Toolula.Tidy.Strings;

namespace Toolula.Tidy;

/// <summary>
/// 回收站: 移进去、找到它在回收站里的位置 (撤销用)、放回原处、查看大小、清空.
/// 不是 Windows 时 (在 Mac 上跑单元测试) 用一个普通文件夹代替.
/// </summary>
public static class RecycleBin
{
    /// <summary>不是 Windows 时代替回收站的文件夹; 假个人文件夹模式下「回收站」类别也只看它 (不碰真实回收站)</summary>
    public static string FallbackDir => Path.Combine(Env.UserProfile, ".tidy-recycle-bin");

    /// <summary>在 Windows 上也用代替回收站的文件夹 (截图用: 示例文件不进真的回收站)</summary>
    public static bool UseFallback { get; set; }

    /// <summary>代替回收站时, 每一项旁边记录原来位置的文件 (格式和 $I 文件一样)</summary>
    public const string FallbackInfo = "$I.info";

    /// <summary>
    /// 回收站里现在有什么 (当前用户、所有硬盘): 原来的位置、大小、删除时间.
    /// 只读 $I 记录, 不打开内容本身
    /// </summary>
    public static List<BinEntry> List()
    {
        var list = new List<BinEntry>();
        if (!OperatingSystem.IsWindows() || Env.IsFake)
        {
            foreach (var dir in SafeDirs(FallbackDir))
            {
                var info = Path.Combine(dir, FallbackInfo);
                var parsed = File.Exists(info) ? ParseFull(File.ReadAllBytes(info)) : null;
                var content = Fs.Children(dir).FirstOrDefault(c => !Path.GetFileName(c).Equals(FallbackInfo, StringComparison.Ordinal));
                if (parsed == null || content == null) continue;
                list.Add(new BinEntry(parsed.Value.Path, content, info, parsed.Value.Size, parsed.Value.DeletedUtc));
            }
            return list;
        }
        foreach (var drive in DriveInfo.GetDrives())
        {
            try { if (!drive.IsReady || drive.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue; }
            catch (Exception) { continue; }
            foreach (var sidDir in SafeDirs(Path.Combine(drive.RootDirectory.FullName, "$Recycle.Bin")))
            {
                List<string> infos;
                try { infos = Directory.EnumerateFiles(sidDir, "$I*", Fs.AllEntries).ToList(); }
                catch (Exception) { continue; }
                foreach (var info in infos)
                {
                    byte[] b;
                    try { b = File.ReadAllBytes(info); } catch (Exception) { continue; }
                    if (ParseFull(b) is not { } p) continue;
                    var r = Path.Combine(sidDir, "$R" + Path.GetFileName(info)[2..]);
                    if (!Fs.Exists(r)) continue;
                    list.Add(new BinEntry(p.Path, r, info, p.Size, p.DeletedUtc));
                }
            }
        }
        return list.OrderByDescending(e => e.DeletedUtc).ToList();
    }

    /// <summary>$I 记录里的路径、大小和删除时间</summary>
    public static (string Path, long Size, DateTime DeletedUtc)? ParseFull(byte[] b)
    {
        var path = ParseInfo(b);
        if (path == null || b.Length < 24) return null;
        long size = BitConverter.ToInt64(b, 8);
        DateTime t;
        try { t = DateTime.FromFileTimeUtc(BitConverter.ToInt64(b, 16)); } catch (Exception) { t = DateTime.MinValue; }
        return (path, size, t);
    }

    /// <summary>把回收站里的一项放回原处, 或放进指定的文件夹. 那里已经有同名的东西时不覆盖</summary>
    public static Failure? RestoreEntry(BinEntry e, string? toFolder = null)
    {
        var target = toFolder == null ? e.Original : Path.Combine(toFolder, Path.GetFileName(e.Original.TrimEnd('\\', '/')));
        if (Fs.Exists(target)) return new Failure(target, L("那里已经有同名的文件或文件夹"));
        if (!Fs.Exists(e.ContentPath)) return new Failure(e.Original, L("已经不在回收站里了"));
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Fs.Move(e.ContentPath, target);
            if (e.InfoPath is { } info) { try { File.Delete(info); } catch (Exception) { } }
            if (!OperatingSystem.IsWindows() || Env.IsFake)
            {
                var dir = Path.GetDirectoryName(e.ContentPath)!;
                try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch (Exception) { }
            }
            return null;
        }
        catch (Exception ex) { return Failure.From(target, ex); }
    }

    /// <summary>移到回收站. 返回它在回收站里的位置 (找不到时返回 null, 这一项就不能撤销)</summary>
    public static string? Recycle(string path)
    {
        if (!Fs.Exists(path)) throw new FileNotFoundException(path);
        if (!OperatingSystem.IsWindows() || UseFallback)
        {
            var dir = Path.Combine(FallbackDir, Guid.NewGuid().ToString("N")[..8]);
            var dest = Path.Combine(dir, Path.GetFileName(path));
            long size = Walker.Sizes([path]).Sum();
            Fs.Move(path, dest);
            // 和 $I 文件一样记下原来的位置、大小和删除时间 (「找回」页面用)
            File.WriteAllBytes(Path.Combine(dir, FallbackInfo), MakeInfo(Fs.Norm(path), size, DateTime.UtcNow));
            return dest;
        }
        return RecycleWindows(path);
    }

    [SupportedOSPlatform("windows")]
    static string? RecycleWindows(string path)
    {
        var full = Fs.Norm(path);
        var start = DateTime.UtcNow.AddSeconds(-2);
        var op = new Native.SHFILEOPSTRUCT
        {
            wFunc = Native.FO_DELETE,
            pFrom = full + "\0",   // 要以两个 \0 结尾 (封送时会再加一个)
            fFlags = (ushort)(Native.FOF_ALLOWUNDO | Native.FOF_NOCONFIRMATION | Native.FOF_SILENT
                              | Native.FOF_NOERRORUI | Native.FOF_WANTNUKEWARNING),
        };
        int r = Native.SHFileOperationW(ref op);
        if (r != 0) throw new TidyException(ErrorText(r), r is 5 or 0x78);
        if (op.fAnyOperationsAborted != 0) throw new TidyException(L("操作被取消了"));
        if (Fs.Exists(full)) throw new TidyException(L("没能移到回收站"));
        return Locate(full, start);
    }

    static string ErrorText(int code) => code switch
    {
        5 or 0x78 => L("没有权限（可能需要管理员权限，或者是系统保护的文件）"),
        32 or 33 => L("正在被使用"),
        2 or 3 or 0x7C => L("文件已经不存在了"),
        _ => L("没能移到回收站（错误代码 %@）", "0x" + code.ToString("X")),
    };

    /// <summary>
    /// 在 X:\$Recycle.Bin\&lt;SID&gt;\ 里找刚删的项目: 每一项有一个 $I 文件 (记录原来的路径) 和一个 $R 文件 (内容本身)
    /// </summary>
    public static string? Locate(string originalPath, DateTime deletedAfterUtc)
    {
        var root = Path.GetPathRoot(originalPath);
        if (string.IsNullOrEmpty(root)) return null;
        var bin = Path.Combine(root, "$Recycle.Bin");
        string? best = null;
        DateTime bestTime = DateTime.MinValue;
        foreach (var sidDir in SafeDirs(bin))
        {
            IEnumerable<string> infos;
            try { infos = Directory.EnumerateFiles(sidDir, "$I*", Fs.AllEntries).ToList(); }
            catch (Exception) { continue; }
            foreach (var info in infos)
            {
                DateTime t;
                try { t = File.GetLastWriteTimeUtc(info); }
                catch (Exception) { continue; }
                if (t < deletedAfterUtc || t < bestTime) continue;
                var orig = ReadInfo(info);
                if (orig == null || !Fs.SamePath(orig, originalPath)) continue;
                var r = Path.Combine(Path.GetDirectoryName(info)!, "$R" + Path.GetFileName(info)[2..]);
                if (!Fs.Exists(r)) continue;
                best = r;
                bestTime = t;
            }
        }
        return best;
    }

    static IEnumerable<string> SafeDirs(string dir)
    {
        try { return Directory.EnumerateDirectories(dir, "*", Fs.AllEntries).ToList(); }
        catch (Exception) { return []; }
    }

    /// <summary>
    /// 读 $I 文件里记录的原路径.
    /// 版本 2 (Windows 10 起): 8 字节版本 + 8 字节大小 + 8 字节删除时间 + 4 字节路径长度 (字符数) + UTF-16 路径;
    /// 版本 1: 前 24 字节一样, 后面是固定 520 字节的路径.
    /// </summary>
    public static string? ReadInfo(string infoFile)
    {
        try
        {
            var b = File.ReadAllBytes(infoFile);
            return ParseInfo(b);
        }
        catch (Exception) { return null; }
    }

    public static string? ParseInfo(byte[] b)
    {
        if (b.Length < 24) return null;
        long version = BitConverter.ToInt64(b, 0);
        if (version == 2)
        {
            if (b.Length < 28) return null;
            int chars = BitConverter.ToInt32(b, 24);
            int bytes = Math.Min(chars * 2, b.Length - 28);
            if (bytes <= 0) return null;
            return Encoding.Unicode.GetString(b, 28, bytes).TrimEnd('\0');
        }
        if (version == 1)
        {
            int bytes = Math.Min(520, b.Length - 24);
            var s = Encoding.Unicode.GetString(b, 24, bytes);
            int z = s.IndexOf('\0');
            return z >= 0 ? s[..z] : s;
        }
        return null;
    }

    /// <summary>生成 $I 文件内容 (测试用)</summary>
    public static byte[] MakeInfo(string originalPath, long size, DateTime deletedUtc)
    {
        var path = Encoding.Unicode.GetBytes(originalPath + "\0");
        var b = new byte[28 + path.Length];
        BitConverter.GetBytes(2L).CopyTo(b, 0);
        BitConverter.GetBytes(size).CopyTo(b, 8);
        BitConverter.GetBytes(deletedUtc.ToFileTimeUtc()).CopyTo(b, 16);
        BitConverter.GetBytes(originalPath.Length + 1).CopyTo(b, 24);
        path.CopyTo(b, 28);
        return b;
    }

    /// <summary>
    /// 把移到回收站的东西放回原处. 原来的位置已经有同名的东西 (例如应用已经重新生成了缓存) 时跳过, 并说明原因
    /// </summary>
    public static (int Restored, List<Failure> Failures) Restore(IEnumerable<Move> moves)
    {
        int restored = 0;
        var failures = new List<Failure>();
        foreach (var m in moves)
        {
            if (!Fs.Exists(m.To)) { failures.Add(new Failure(m.From, L("已经不在回收站里了"))); continue; }
            if (Fs.Exists(m.From)) { failures.Add(new Failure(m.From, L("原来的位置已经有同名的东西（可能已经重新生成）"))); continue; }
            try
            {
                Fs.Move(m.To, m.From);
                restored++;
                // 回收站里对应的 $I 记录也删掉, 否则回收站里会留下一个打不开的项目
                var name = Path.GetFileName(m.To);
                if (name.StartsWith("$R", StringComparison.Ordinal))
                {
                    var info = Path.Combine(Path.GetDirectoryName(m.To)!, "$I" + name[2..]);
                    try { if (File.Exists(info)) File.Delete(info); } catch (Exception) { }
                }
            }
            catch (Exception e) { failures.Add(Failure.From(m.From, e)); }
        }
        return (restored, failures);
    }

    /// <summary>回收站一共多大、有几项 (所有硬盘)</summary>
    public static (long Size, long Count) Query()
    {
        if (!OperatingSystem.IsWindows() || Env.IsFake)
        {
            var items = Fs.Children(FallbackDir);
            return (items.Count == 0 ? 0 : Walker.Sizes(items).Sum(), items.Count);
        }
        return QueryWindows();
    }

    [SupportedOSPlatform("windows")]
    static (long, long) QueryWindows()
    {
        var info = new Native.SHQUERYRBINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.SHQUERYRBINFO>() };
        return Native.SHQueryRecycleBinW(null, ref info) == 0 ? (info.i64Size, info.i64NumItems) : (0, 0);
    }

    /// <summary>清空回收站 (所有硬盘). 开着防误删保管区时, 先把和保管区同一个硬盘上的项目搬进去留 7 天</summary>
    public static void Empty()
    {
        if (Vault.Enabled) Vault.Keep(List());
        if (!OperatingSystem.IsWindows() || Env.IsFake)
        {
            foreach (var c in Fs.Children(FallbackDir)) Fs.DeleteTree(c);
            return;
        }
        EmptyWindows();
    }

    [SupportedOSPlatform("windows")]
    static void EmptyWindows()
    {
        int hr = Native.SHEmptyRecycleBinW(IntPtr.Zero, null,
            Native.SHERB_NOCONFIRMATION | Native.SHERB_NOPROGRESSUI | Native.SHERB_NOSOUND);
        // 回收站本来就是空的时候会返回 E_UNEXPECTED
        if (hr != 0 && hr != unchecked((int)0x8000FFFF))
            throw new TidyException(L("没能清空回收站（错误代码 %@）", "0x" + hr.ToString("X8")));
    }
}
