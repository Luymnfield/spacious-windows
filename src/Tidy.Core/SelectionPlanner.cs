using static Toolula.Tidy.Strings;

namespace Toolula.Tidy;

/// <summary>「腾出空间」: 选出代价最小、加起来够数的一组 (纯逻辑, 方便测试)</summary>
public static class SelectionPlanner
{
    /// <summary>
    /// 先选删了会自动重新生成的 (从大到小), 不够再加要确认的 (项目垃圾、系统数据…), 最后才是回收站.
    /// 下载、安装包、大文件是你自己的文件, 永远不自动选; 正在运行的程序的缓存也不选.
    /// 返回 "类别|ID" 的集合.
    /// </summary>
    public static HashSet<string> Plan(IEnumerable<(CategoryKind Kind, IEnumerable<CleanItem> Items)> states, long target, out long sum)
    {
        var running = L("正在运行");
        var tiers = new List<(CategoryKind, CleanItem)>[] { [], [], [] };
        foreach (var (k, items) in states)
        {
            if (k is CategoryKind.Downloads or CategoryKind.Installers or CategoryKind.LargeFiles) continue;
            foreach (var i in items)
            {
                if (k == CategoryKind.RecycleBin) { tiers[2].Add((k, i)); continue; }
                if ((i.Note ?? "").Contains(running, StringComparison.Ordinal)) continue;
                tiers[i.Safe ? 0 : 1].Add((k, i));
            }
        }
        var picked = new HashSet<string>();
        sum = 0;
        foreach (var t in tiers)
        {
            foreach (var (k, i) in t.OrderByDescending(x => x.Item2.Size))
            {
                if (sum >= target) return picked;
                picked.Add(k + "|" + i.Id);
                sum += i.Size;
            }
        }
        return picked;
    }
}
