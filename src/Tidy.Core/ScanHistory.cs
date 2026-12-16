namespace Toolula.Tidy;

/// <summary>某一天各类别和较大项目的大小</summary>
public sealed class ScanSnapshot
{
    public DateTime Date { get; set; }
    /// <summary>类别 → 总大小</summary>
    public Dictionary<string, long> Totals { get; set; } = [];
    /// <summary>"类别|项目 ID" → 大小 (只记 50 MB 以上的, 文件不会太大)</summary>
    public Dictionary<string, long> Items { get; set; } = [];
}

public sealed class ScanHistoryFile
{
    public List<ScanSnapshot> Snapshots { get; set; } = [];
    /// <summary>"类别|项目 ID" → 最近一次清理的时间</summary>
    public Dictionary<string, DateTime> Cleaned { get; set; } = [];
    public DateTime? LastSummary { get; set; }
    public DateTime? LastAutoClean { get; set; }
}

/// <summary>
/// 记住变化: 每天记一次各类别和较大项目的大小, 以及清理过什么.
/// 这样就能说出「这周涨了多少」「清理后又长回来了」. 只存在这台电脑上 (%LOCALAPPDATA%\ToolulaTidy\changes.json),
/// 设置里可以关掉 (关掉时删除记录).
/// </summary>
public sealed class ScanHistory
{
    public const long MinItem = 50_000_000;

    public static ScanHistory Shared { get; } = new();

    ScanHistoryFile? file;
    string? loadedFor;

    /// <summary>设置里的开关 (默认开). 关掉时删掉记录</summary>
    public bool Enabled { get; private set; } = true;

    static string FilePath => Path.Combine(Env.AppDataDir, "changes.json");

    /// <summary>跟着个人文件夹走: 测试用假个人文件夹时, 不会碰到真实的记录</summary>
    public ScanHistoryFile File
    {
        get
        {
            if (file == null || loadedFor != Env.AppDataDir)
            {
                loadedFor = Env.AppDataDir;
                file = Json.Read<ScanHistoryFile>(FilePath) ?? new ScanHistoryFile();
            }
            return file;
        }
    }

    public void SetEnabled(bool on)
    {
        Enabled = on;
        if (!on)
        {
            file = new ScanHistoryFile();
            try { System.IO.File.Delete(FilePath); } catch (Exception) { }
        }
    }

    void Save()
    {
        if (Enabled) Json.Write(FilePath, File);
    }

    public static string Key(CategoryKind k, string id) => k + "|" + id;

    /// <summary>扫描完一个类别: 更新今天的记录 (一天只留一条, 最多 90 天)</summary>
    public void Record(CategoryKind k, IEnumerable<CleanItem> items, DateTime? now = null)
    {
        if (!Enabled) return;
        var t = now ?? DateTime.Now;
        var f = File;
        if (f.Snapshots.Count == 0 || f.Snapshots[^1].Date.Date != t.Date) f.Snapshots.Add(new ScanSnapshot { Date = t });
        var s = f.Snapshots[^1];
        s.Date = t;
        var list = items.ToList();
        s.Totals[k.ToString()] = list.Sum(i => i.Size);
        foreach (var key in s.Items.Keys.Where(x => x.StartsWith(k + "|", StringComparison.Ordinal)).ToList()) s.Items.Remove(key);
        foreach (var i in list.Where(i => i.Size >= MinItem)) s.Items[Key(k, i.Id)] = i.Size;
        if (f.Snapshots.Count > 90) f.Snapshots.RemoveRange(0, f.Snapshots.Count - 90);
        Save();
    }

    public void MarkCleaned(CategoryKind k, IEnumerable<string> ids, DateTime? now = null)
    {
        if (!Enabled) return;
        var t = now ?? DateTime.Now;
        foreach (var id in ids) File.Cleaned[Key(k, id)] = t;
        foreach (var old in File.Cleaned.Where(c => (t - c.Value).TotalDays >= 180).Select(c => c.Key).ToList()) File.Cleaned.Remove(old);
        Save();
    }

    /// <summary>大约 7 天前的那次记录 (没有那么久的, 用最早一条至少隔了一天的)</summary>
    public ScanSnapshot? Baseline(DateTime? now = null, int days = 7)
    {
        var t = now ?? DateTime.Now;
        var target = t.AddDays(-days);
        return File.Snapshots.LastOrDefault(s => s.Date <= target)
            ?? File.Snapshots.FirstOrDefault(s => (t - s.Date).TotalDays >= 1);
    }

    /// <summary>给这次扫描的结果加上「涨了多少」「新出现的」「清理后又长回来了」</summary>
    public void Annotate(CategoryKind k, IEnumerable<CleanItem> items, DateTime? now = null)
    {
        if (!Enabled) return;
        var t = now ?? DateTime.Now;
        var b = Baseline(t);
        foreach (var i in items)
        {
            var key = Key(k, i.Id);
            if (b != null && b.Items.TryGetValue(key, out var old)) i.Growth = i.Size - old;
            else if (b != null && i.Size >= MinItem && b.Totals.GetValueOrDefault(k.ToString()) > 0) i.IsNew = true;
            if (File.Cleaned.TryGetValue(key, out var c) && c < t) i.CameBack = true;
        }
    }

    /// <summary>所有类别加起来, 比 7 天前多了多少 (主页和每周总结用)</summary>
    public long? WeeklyGrowth(DateTime? now = null)
    {
        var b = Baseline(now);
        if (b == null || File.Snapshots.Count == 0) return null;
        var cur = File.Snapshots[^1];
        var keys = b.Totals.Keys.Intersect(cur.Totals.Keys).ToList();
        if (keys.Count == 0) return null;
        return keys.Sum(k => cur.Totals[k] - b.Totals[k]);
    }

    public sealed record Change(CategoryKind Kind, string Name, long Delta, long Size);

    /// <summary>这周涨得最多的 (和 7 天前比)</summary>
    public List<Change> TopGrowth(IEnumerable<(CategoryKind Kind, IEnumerable<CleanItem> Items)> states, int limit = 8)
    {
        var b = Baseline();
        if (b == null) return [];
        return states.SelectMany(s => s.Items.Where(i => i.Size >= MinItem).Select(i =>
                new Change(s.Kind, i.Name, i.Size - b.Items.GetValueOrDefault(Key(s.Kind, i.Id)), i.Size)))
            .Where(c => c.Delta >= 100_000_000).OrderByDescending(c => c.Delta).Take(limit).ToList();
    }

    public void SetLastSummary(DateTime d) { File.LastSummary = d; Save(); }
    public void SetLastAutoClean(DateTime d) { File.LastAutoClean = d; Save(); }

    /// <summary>距离上次做这件事满一周了 (没做过也算)</summary>
    public static bool Due(DateTime? last, DateTime? now = null) => last == null || ((now ?? DateTime.Now) - last.Value).TotalDays >= 7;
}

/// <summary>硬盘快满时提醒: 掉到线以下时提醒一次, 回到线以上 5 GB 之后才会再提醒, 不会反复打扰</summary>
public static class LowSpace
{
    /// <summary>提醒线: 剩下不到 20 GB, 或者不到总量的 5%</summary>
    public static long Threshold(long total) => Math.Max(20_000_000_000, total / 20);

    /// <summary>这次要不要提醒 (纯逻辑, 方便测试)</summary>
    public static (bool Fire, bool Fired) ShouldFire(long free, long total, bool alreadyFired)
    {
        var line = Threshold(total);
        if (free < line) return (!alreadyFired, true);
        if (free > line + 5_000_000_000) return (false, false);
        return (false, alreadyFired);
    }
}
