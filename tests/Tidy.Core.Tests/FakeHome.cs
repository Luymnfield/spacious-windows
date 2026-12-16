using System.Text;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Toolula.Tidy.Tests;

/// <summary>只在 Windows 上运行的测试 (注册表、真实回收站)</summary>
public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "只在 Windows 上运行";
    }
}

/// <summary>
/// 每个测试都在一个临时的「假个人文件夹」里进行, 永远不碰真实文件.
/// 测试里移到回收站的东西, 测试结束时从回收站里删掉.
/// </summary>
public abstract class FakeHome : IDisposable
{
    protected readonly string Home;
    protected readonly List<string> Recycled = [];

    protected FakeHome()
    {
        Home = Path.Combine(Path.GetTempPath(), "TidyTests-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(Home);
        Home = Fs.Norm(new DirectoryInfo(Home).FullName);
        Env.UseFakeHome(Home);
        Loc.SetLanguage("zh-Hans");
        RecycleBin.UseFallback = false;
        Vault.Enabled = true;
    }

    public void Dispose()
    {
        foreach (var r in Recycled)
        {
            try
            {
                if (Fs.Exists(r)) Fs.DeleteTree(r);
                var name = Path.GetFileName(r);
                if (name.StartsWith("$R", StringComparison.Ordinal))
                {
                    var info = Path.Combine(Path.GetDirectoryName(r)!, "$I" + name[2..]);
                    if (System.IO.File.Exists(info)) System.IO.File.Delete(info);
                }
            }
            catch (Exception) { }
        }
        try { Fs.DeleteTree(Home); } catch (Exception) { }
        GC.SuppressFinalize(this);
    }

    protected string P(string rel) => Path.Combine(Home, rel.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>在假个人文件夹里建一个文件 (内容不是全零)</summary>
    protected string File(string rel, int bytes = 1000, DateTime? modified = null)
    {
        var p = P(rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        var data = new byte[bytes];
        for (int i = 0; i < bytes; i++) data[i] = (byte)(i * 31 + 7);
        System.IO.File.WriteAllBytes(p, data);
        if (modified is { } m)
        {
            System.IO.File.SetLastWriteTimeUtc(p, m);
            System.IO.File.SetCreationTimeUtc(p, m);
        }
        return p;
    }

    protected string Text(string rel, string content)
    {
        var p = P(rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllText(p, content, Encoding.UTF8);
        return p;
    }

    protected string Dir(string rel)
    {
        var p = P(rel);
        Directory.CreateDirectory(p);
        return p;
    }

    protected static DateTime DaysAgo(double d) => DateTime.UtcNow.AddDays(-d);

    protected static ScanContext Ctx(params string[] running) =>
        new(new HashSet<string>(running, StringComparer.OrdinalIgnoreCase), 1_000_000, 90);

    protected static long SumLengths(string dir) =>
        Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
                 .Sum(f => new FileInfo(f).Length);
}
