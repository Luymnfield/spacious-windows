using System.Text.Json;
using static Toolula.Tidy.Strings;

namespace Toolula.Tidy;

/// <summary>回收站里的一项: 原来的位置、回收站里的内容、删除时间</summary>
public sealed record BinEntry(string Original, string ContentPath, string? InfoPath, long Size, DateTime DeletedUtc);

/// <summary>
/// 防误删保管区: Spacious 清空回收站时, 先把里面的东西搬到这里再留 7 天, 过期才真的删掉.
/// 只搬和保管区在同一个硬盘上的项目 (同一个硬盘里搬动是改名, 一瞬间完成、不占额外空间), 别的硬盘照常清空.
/// 位置: %LOCALAPPDATA%\ToolulaTidy\Vault\&lt;时间&gt;\  (每个项目一个文件夹, 里面是内容和 meta.json)
/// </summary>
public static class Vault
{
    public const int KeepDays = 7;

    /// <summary>设置里「清空回收站后保留 7 天」(默认开); 程序启动时按设置填进来</summary>
    public static bool Enabled { get; set; } = true;

    public static string Root => Path.Combine(Env.AppDataDir, "Vault");

    public sealed record Item(string Dir, string ContentPath, string Original, long Size, DateTime DeletedUtc, DateTime KeptUtc)
    {
        public DateTime ExpiresUtc => KeptUtc.AddDays(KeepDays);
    }

    sealed class Meta
    {
        public string Original { get; set; } = "";
        public string Name { get; set; } = "";
        public long Size { get; set; }
        public DateTime DeletedUtc { get; set; }
        public DateTime KeptUtc { get; set; }
    }

    /// <summary>把回收站里的项目搬进保管区. 返回搬进来的数量和大小</summary>
    public static (int Count, long Bytes) Keep(IEnumerable<BinEntry> entries, DateTime? now = null)
    {
        var kept = now ?? DateTime.UtcNow;
        var rootDrive = Path.GetPathRoot(Path.GetFullPath(Root));
        int count = 0;
        long bytes = 0;
        foreach (var e in entries)
        {
            if (!string.Equals(Path.GetPathRoot(Path.GetFullPath(e.ContentPath)), rootDrive, StringComparison.OrdinalIgnoreCase)) continue;
            if (!Fs.Exists(e.ContentPath)) continue;
            var name = Path.GetFileName(e.Original.TrimEnd('\\', '/'));
            if (string.IsNullOrEmpty(name)) name = Path.GetFileName(e.ContentPath);
            var dir = Path.Combine(Root, $"{kept:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}");
            try
            {
                Directory.CreateDirectory(dir);
                Fs.Move(e.ContentPath, Path.Combine(dir, name));
                File.WriteAllText(Path.Combine(dir, "meta.json"), JsonSerializer.Serialize(new Meta
                {
                    Original = e.Original, Name = name, Size = e.Size, DeletedUtc = e.DeletedUtc, KeptUtc = kept,
                }));
                if (e.InfoPath is { } info) { try { File.Delete(info); } catch (Exception) { } }
                count++;
                bytes += e.Size;
            }
            catch (Exception)
            {
                // 搬不动的 (正在用、没权限) 留在回收站里, 接下来照常清空
                try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch (Exception) { }
            }
        }
        return (count, bytes);
    }

    public static List<Item> Items()
    {
        var list = new List<Item>();
        if (!Directory.Exists(Root)) return list;
        foreach (var dir in SafeDirs(Root))
        {
            var meta = Read(dir);
            if (meta == null) continue;
            var content = Path.Combine(dir, meta.Name);
            if (!Fs.Exists(content)) continue;
            list.Add(new Item(dir, content, meta.Original, meta.Size, meta.DeletedUtc, meta.KeptUtc));
        }
        return list.OrderByDescending(i => i.KeptUtc).ToList();
    }

    public static long TotalSize() => Items().Sum(i => i.Size);

    /// <summary>过期的 (保留满 7 天) 真的删掉</summary>
    public static int PurgeExpired(DateTime? now = null)
    {
        var t = now ?? DateTime.UtcNow;
        int n = 0;
        foreach (var dir in SafeDirs(Root))
        {
            var meta = Read(dir);
            // 没有记录的残留文件夹 (搬到一半出错) 也清掉
            if (meta != null && meta.KeptUtc.AddDays(KeepDays) > t && Fs.Exists(Path.Combine(dir, meta.Name))) continue;
            try { Fs.DeleteTree(dir); n++; } catch (Exception) { }
        }
        return n;
    }

    /// <summary>马上清空保管区 (不能撤销)</summary>
    public static void EmptyNow()
    {
        foreach (var dir in SafeDirs(Root)) { try { Fs.DeleteTree(dir); } catch (Exception) { } }
    }

    /// <summary>放回原处, 或放进指定的文件夹. 那里已经有同名的东西时不覆盖</summary>
    public static Failure? Restore(Item item, string? toFolder = null)
    {
        var target = toFolder == null ? item.Original : Path.Combine(toFolder, Path.GetFileName(item.ContentPath));
        if (Fs.Exists(target)) return new Failure(target, L("那里已经有同名的文件或文件夹"));
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Fs.Move(item.ContentPath, target);
            Fs.DeleteTree(item.Dir);
            return null;
        }
        catch (Exception e) { return Failure.From(target, e); }
    }

    static Meta? Read(string dir)
    {
        try { return JsonSerializer.Deserialize<Meta>(File.ReadAllText(Path.Combine(dir, "meta.json"))); }
        catch (Exception) { return null; }
    }

    static IEnumerable<string> SafeDirs(string dir)
    {
        try { return Directory.Exists(dir) ? Directory.EnumerateDirectories(dir).ToList() : []; }
        catch (Exception) { return []; }
    }
}
