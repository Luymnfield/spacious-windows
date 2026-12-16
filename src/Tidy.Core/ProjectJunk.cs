using System.Collections.Concurrent;
using static Toolula.Tidy.Strings;

namespace Toolula.Tidy;

/// <summary>
/// 开发项目里能重新生成的文件夹: 依赖包 (node_modules、.venv…) 和编译产物 (bin/obj、target、build…).
/// 只有旁边确实有对应的项目文件 (package.json、*.csproj…) 才算, 不会误把你自己叫 build 的文件夹当成垃圾.
/// </summary>
public static class ProjectJunk
{
    /// <param name="Markers">上一层 (项目文件夹) 里有其中之一才算. 可以用 *.csproj 这样的通配符</param>
    /// <param name="Inner">文件夹里面有其中之一才算 (Python 虚拟环境)</param>
    public sealed record Rule(string Name, string[] Markers, string[] Inner, string Label);

    static readonly string[] DotNet = ["*.csproj", "*.fsproj", "*.vbproj"];
    static readonly string[] Gradle = ["build.gradle", "build.gradle.kts", "settings.gradle", "settings.gradle.kts"];

    public static List<Rule> Rules() =>
    [
        new("node_modules", ["package.json"], [], L("Node 依赖包")),
        new(".next", ["package.json"], [], L("Next.js 编译缓存")),
        new(".nuxt", ["package.json"], [], L("Nuxt 编译缓存")),
        new(".venv", [], ["pyvenv.cfg"], L("Python 虚拟环境")),
        new("venv", [], ["pyvenv.cfg"], L("Python 虚拟环境")),
        new("bin", DotNet, [], L(".NET 编译产物")),
        new("obj", DotNet, [], L(".NET 编译产物")),
        new(".vs", ["*.sln", "*.slnx"], [], L("Visual Studio 缓存")),
        new("target", ["Cargo.toml", "pom.xml"], [], L("Rust / Maven 编译产物")),
        new(".build", ["Package.swift"], [], L("Swift 编译产物")),
        new("Pods", ["Podfile"], [], L("CocoaPods 依赖包")),
        new("build", [.. Gradle, "pubspec.yaml"], [], L("Gradle / Flutter 编译产物")),
        new(".gradle", Gradle, [], L("Gradle 项目缓存")),
        new(".dart_tool", ["pubspec.yaml"], [], L("Dart 工具缓存")),
    ];

    /// <summary>规则里的名字 (多线程里用, 不能每次都现算)</summary>
    public static readonly HashSet<string> Names = new(Fs.PathComparer)
    {
        "node_modules", ".next", ".nuxt", ".venv", "venv", "bin", "obj", ".vs", "target", ".build", "Pods", "build",
        ".gradle", ".dart_tool",
    };

    /// <summary>多少天没改过的项目算「旧项目」(默认勾选)</summary>
    public const int StaleDays = 30;

    /// <summary>各个硬盘根目录下常见的代码文件夹 (例如 D:\dev), 也一起找</summary>
    static readonly string[] DevRootNames = ["dev", "src", "code", "projects", "repos", "source", "work", "git", "github"];

    /// <summary>设置「也在其他硬盘上找开发项目」: 其他本机硬盘上你自己的文件夹也找</summary>
    public static bool IncludeOtherDrives { get; set; }

    public static List<string> Roots()
    {
        var roots = Scanner.PersonalRoots();
        if (IncludeOtherDrives)
            foreach (var root in Safety.OtherDriveRoots())
                roots.AddRange(Fs.ChildDirs(root).Where(d => !Fs.IsHidden(d) && Safety.IsOtherDriveFile(d) && !roots.Any(r => Fs.SamePath(r, d))));
        if (OperatingSystem.IsWindows() && !Env.IsFake)
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    foreach (var n in DevRootNames)
                    {
                        var p = Path.Combine(d.RootDirectory.FullName, n);
                        if (Directory.Exists(p) && !roots.Any(r => Fs.SamePath(r, p) || Fs.IsInside(p, r))) roots.Add(p);
                    }
                }
                catch (Exception) { }
            }
        }
        return roots;
    }

    /// <summary>parent\name 是不是一个可以删的项目文件夹, 是的话返回对应的规则</summary>
    public static Rule? Match(string name, string parent)
    {
        if (!Names.Contains(name)) return null;
        foreach (var r in Rules().Where(r => string.Equals(r.Name, name, Fs.Cmp)))
        {
            if (r.Markers.Any(m => HasFile(parent, m))) return r;
            if (r.Inner.Any(m => File.Exists(Path.Combine(parent, name, m)))) return r;
        }
        return null;
    }

    static bool HasFile(string dir, string pattern)
    {
        if (!pattern.Contains('*')) return File.Exists(Path.Combine(dir, pattern));
        try { return Directory.EnumerateFiles(dir, pattern, Fs.AllEntries).Any(); }
        catch (Exception) { return false; }
    }

    public static ScanOutput Scan()
    {
        var found = new ConcurrentBag<(string Path, string Project)>();
        var o = new WalkOptions
        {
            SkipDir = (name, _, parent) =>
            {
                if (Names.Contains(name))
                {
                    if (Match(name, parent) != null) found.Add((Path.Combine(parent, name), parent));
                    // 找到了就不再往里走 (node_modules 里面还有成千上万个文件夹); bin 这类名字没对上也照常往里找
                    return Match(name, parent) != null || string.Equals(name, "node_modules", Fs.Cmp);
                }
                if (name.StartsWith('.')) return true;   // .git 等隐藏文件夹
                return false;
            },
        };
        // 只要找文件夹; 大小在下面一次性算
        Walker.Sizes(Roots(), o);

        var now = DateTime.UtcNow;
        var cands = new List<Scanner.Candidate>();
        foreach (var (path, project) in found.OrderBy(f => f.Path, Fs.PathComparer))
        {
            var name = Path.GetFileName(path);
            var rule = Match(name, project);
            if (rule == null) continue;
            int days = (int)Math.Max(0, (now - LastChange(project)).TotalDays);
            bool stale = days >= StaleDays;
            cands.Add(new Scanner.Candidate([path], $"{Path.GetFileName(project)} · {rule.Label}", stale, null,
                Detail: L("%@ 天没改过 · %@", days, Env.Short(path)), Note: stale ? null : L("最近在用"), IdleDays: days));
        }
        return new ScanOutput(Scanner.Items(cands));
    }

    /// <summary>项目最后一次改动: 项目文件夹第一层里 (不算依赖和编译产物) 最新的修改时间, 包括 .git</summary>
    public static DateTime LastChange(string project)
    {
        var latest = Fs.LastWriteUtc(project);
        foreach (var e in Fs.Children(project))
        {
            var n = Path.GetFileName(e);
            if (Names.Contains(n)) continue;
            var paths = new List<string> { e };
            if (string.Equals(n, ".git", Fs.Cmp)) { paths.Add(Path.Combine(e, "index")); paths.Add(Path.Combine(e, "HEAD")); }
            foreach (var p in paths)
            {
                var t = Fs.LastWriteUtc(p);
                if (t > latest && t < DateTime.UtcNow.AddDays(1)) latest = t;
            }
        }
        return latest;
    }

    /// <summary>删除前的检查: 在个人文件夹 (不在 AppData / Toolula 里) 或代码文件夹里, 名字和项目文件都对得上</summary>
    public static bool Allowed(string path)
    {
        var p = Fs.Norm(path);
        bool inHome = Fs.Depth(p, Env.UserProfile) >= 2 && !Fs.IsInside(p, Env.AppDataRoot)
                      && !Fs.IsInside(p, Path.Combine(Env.UserProfile, "Toolula"));
        // 个人文件夹第一层的隐藏文件夹 (例如 ~\.cargo) 不算
        var rel = inHome ? p[(Fs.Norm(Env.UserProfile).Length + 1)..] : "";
        if (inHome && rel.StartsWith('.')) return false;
        bool inDevRoot = !inHome && Roots().Any(r => Fs.IsInside(p, r));
        if (!inHome && !inDevRoot) return false;
        return Match(Path.GetFileName(p), Path.GetDirectoryName(p)!) != null;
    }
}
