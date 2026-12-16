using static Toolula.Tidy.Strings;

namespace Toolula.Tidy;

/// <summary>真正删除 (清理) 的地方</summary>
public static class Cleaner
{
    public sealed record Job(CategoryKind Kind, CleanItem Item, bool Permanent);

    public sealed class Result
    {
        public long Freed;
        public int Done;
        public List<Move> Moves { get; } = [];
        public List<Failure> Failures { get; } = [];
        /// <summary>清理成功的项 (「记住变化」用来发现清理后又长回来的)</summary>
        public List<(CategoryKind Kind, string Id)> Cleaned { get; } = [];
        /// <summary>正在使用、跳过的临时文件数量 (不算失败)</summary>
        public int SkippedInUse;
    }

    /// <summary>删除 / 移到回收站一项 (检查位置后). 移到回收站时返回它在回收站里的位置</summary>
    public static string? Remove(string path, CategoryKind kind, bool permanent)
    {
        if (!Safety.Allowed(path, kind))
            throw new TidyException(L("不在允许清理的位置：%@", path));
        if (permanent)
        {
            // 代替回收站的文件夹 (测试、假个人文件夹) 里的一项: 和真的回收站一样先进防误删保管区
            if (kind == CategoryKind.RecycleBin && Vault.Enabled
                && RecycleBin.List().FirstOrDefault(e => Fs.SamePath(Path.GetDirectoryName(e.ContentPath)!, path)) is { } entry
                && Vault.Keep([entry]).Count > 0)
            {
                Fs.DeleteTree(path);
                return null;
            }
            Fs.DeleteTree(path);
            return null;
        }
        return RecycleBin.Recycle(path);
    }

    public static Result Clean(IEnumerable<Job> jobs)
    {
        var r = new Result();
        foreach (var job in jobs)
        {
            var item = job.Item;
            if (item.Mode == CleanMode.EmptyRecycleBin)
            {
                try { RecycleBin.Empty(); r.Freed += item.Size; r.Done++; }
                catch (Exception e) { r.Failures.Add(new Failure(L("回收站"), Safety.Reason(e))); }
                continue;
            }
            if (item.Command is { } cmd)
            {
                // 用它自己的命令清理 (Docker、Ollama): 只运行白名单里的命令, 不能撤销
                try { Commands.Execute(cmd); r.Freed += item.Size; r.Done++; r.Cleaned.Add((job.Kind, item.Id)); }
                catch (Exception e) { r.Failures.Add(new Failure(item.Name, Safety.Reason(e), e is TidyException { NeedsAdmin: true })); }
                continue;
            }
            bool permanent = job.Permanent || item.Mode == CleanMode.Permanent;
            bool bestEffort = item.Id == "temp";   // 临时文件: 正在用的跳过, 不算失败
            int ok = 0;
            for (int i = 0; i < item.Paths.Count; i++)
            {
                var path = item.Paths[i];
                try
                {
                    var to = Remove(path, job.Kind, permanent);
                    if (to != null) r.Moves.Add(new Move(path, to));
                    r.Freed += i < item.PathSizes.Count ? item.PathSizes[i] : 0;
                    ok++;
                }
                catch (Exception e) when (bestEffort && e is not TidyException)
                {
                    r.SkippedInUse++;
                }
                catch (Exception e)
                {
                    r.Failures.Add(e is TidyException t ? new Failure(path, t.Message, t.NeedsAdmin) : Failure.From(path, e));
                }
            }
            if (ok > 0) { r.Done++; r.Cleaned.Add((job.Kind, item.Id)); }
        }
        return r;
    }
}
