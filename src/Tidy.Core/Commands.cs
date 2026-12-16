using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Toolula.Tidy.Strings;

namespace Toolula.Tidy;

/// <summary>要运行的一条命令. Admin = 要管理员权限 (Windows 会弹出用户账户控制的确认框)</summary>
public sealed record Command(string[] Args, bool Admin = false)
{
    public string Text => (Admin ? L("以管理员身份：") : "") + string.Join(" ", Args.Select((a, i) => Commands.Quote(i == 0 ? Path.GetFileName(a) : a)));

    public bool Equals(Command? other) => other != null && Admin == other.Admin && Args.SequenceEqual(other.Args, StringComparer.OrdinalIgnoreCase);
    public override int GetHashCode() => HashCode.Combine(Admin, string.Join("\u0001", Args).ToLowerInvariant());
}

/// <summary>
/// 有些东西不能直接删文件, 要用它自己的命令清理: Docker (docker prune)、Ollama 模型 (ollama rm);
/// 系统维护也是固定的几条命令 (ipconfig /flushdns 等).
/// 只会运行 <see cref="Allowed"/> 认得的命令, 确认框里把完整的命令写出来; 这些清理不能撤销.
/// </summary>
public static class Commands
{
    public sealed record Result(int Status, string Out, string Err);

    static string System32 => Environment.GetFolderPath(Environment.SpecialFolder.System);
    public static string Sys(string exe) => Path.Combine(System32, exe);

    public static string Quote(string s) =>
        s.Length > 0 && s.All(c => char.IsLetterOrDigit(c) || "-_./:=@{}\\".Contains(c)) ? s : "\"" + s.Replace("\"", "\\\"") + "\"";

    /// <summary>只在真实的个人文件夹、真的 Windows 上运行外部命令 (测试用假个人文件夹时不碰真实电脑)</summary>
    public static bool Enabled => OperatingSystem.IsWindows() && !Env.IsFake;

    /// <summary>运行一个程序 (不显示窗口), 超时就结束它 (例如 Docker 没开时 docker 命令会卡住)</summary>
    public static Result? Run(string[] args, int timeoutMs = 20_000)
    {
        if (args.Length == 0 || !File.Exists(args[0])) return null;
        try
        {
            var psi = new ProcessStartInfo(args[0])
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            };
            foreach (var a in args.Skip(1)) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p == null) return null;
            p.StandardInput.Close();
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs))
            {
                try { p.Kill(true); } catch (Exception) { }
                return new Result(-1, "", L("超时"));
            }
            return new Result(p.ExitCode, outTask.Result, errTask.Result);
        }
        catch (Exception) { return null; }
    }

    /// <summary>清理 / 维护时运行: 先检查是不是认得的命令. 失败时抛出带原因的错误</summary>
    public static void Execute(Command c)
    {
        if (!Allowed(c)) throw new TidyException(L("不认得的命令，没有运行：%@", c.Text));
        if (c.Admin)
        {
            try
            {
                var psi = new ProcessStartInfo(c.Args[0]) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
                psi.Arguments = string.Join(" ", c.Args.Skip(1).Select(Quote));
                using var p = Process.Start(psi) ?? throw new TidyException(L("没能运行：%@", c.Text));
                if (!p.WaitForExit(300_000)) throw new TidyException(L("超时"));
                if (p.ExitCode != 0) throw new TidyException(L("命令没有成功（代码 %@）", p.ExitCode));
            }
            catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223)
            {
                throw new TidyException(L("取消了管理员确认"), needsAdmin: true);
            }
            return;
        }
        var r = Run(c.Args, 600_000) ?? throw new TidyException(L("没能运行：%@", c.Text));
        if (r.Status != 0)
        {
            var msg = (r.Err.Trim().Length > 0 ? r.Err : r.Out).Trim();
            throw new TidyException(msg.Length > 0 ? msg[..Math.Min(200, msg.Length)] : L("命令没有成功（代码 %@）", r.Status));
        }
    }

    static bool Matches(string s, string pattern) => Regex.IsMatch(s, "^" + pattern + "$");

    static bool Same(string[] a, params string[] b) => a.SequenceEqual(b, StringComparer.OrdinalIgnoreCase);

    /// <summary>只运行认得的命令 (完整的参数都要对得上)</summary>
    public static bool Allowed(Command c)
    {
        var a = c.Args;
        if (a.Length == 0) return false;
        var exe = a[0];
        bool Is(string name) => string.Equals(exe, Sys(name), Fs.Cmp);
        if (Is("ipconfig.exe")) return !c.Admin && Same(a, exe, "/flushdns");
        if (Is("ie4uinit.exe")) return !c.Admin && Same(a, exe, "-show");
        if (Is("WSReset.exe")) return !c.Admin && Same(a, exe);
        if (Is("netsh.exe")) return c.Admin && Same(a, exe, "interface", "ip", "delete", "arpcache");
        if (Tool("docker") is { } docker && string.Equals(exe, docker, Fs.Cmp) && !c.Admin)
            return new[] { new[] { "builder", "prune", "-af" }, ["image", "prune", "-af"], ["container", "prune", "-f"], ["volume", "prune", "-af"] }
                .Any(x => a.Skip(1).SequenceEqual(x));
        if (Tool("ollama") is { } ollama && string.Equals(exe, ollama, Fs.Cmp) && !c.Admin)
            return a.Length == 3 && a[1] == "rm" && Matches(a[2], "[A-Za-z0-9._:/-]+");
        return false;
    }

    /// <summary>命令行工具装在哪 (PATH 里, 或 Docker Desktop、Ollama 自带的位置)</summary>
    public static string? Tool(string name)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var dirs = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Docker", "Docker", "resources", "bin"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama"),
        };
        dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        foreach (var d in dirs)
        {
            try
            {
                var p = Path.Combine(d, name + ".exe");
                if (File.Exists(p)) return Path.GetFullPath(p);
            }
            catch (Exception) { }
        }
        return null;
    }

    // MARK: 找出能清理的

    public static List<CleanItem> ScanAll()
    {
        if (!Enabled) return [];
        var parts = new Func<List<CleanItem>>[] { Docker, Ollama };
        var results = new List<CleanItem>[parts.Length];
        Parallel.For(0, parts.Length, i =>
        {
            try { results[i] = parts[i](); }
            catch (Exception) { results[i] = []; }
        });
        return results.SelectMany(r => r).ToList();
    }

    static CleanItem Item(string name, string detail, long size, Command command, string note, string? icon = null) => new()
    {
        Id = "cmd:" + string.Join(" ", command.Args.Skip(1)) + "|" + Path.GetFileName(command.Args[0]),
        Paths = [], PathSizes = [], Name = name, Detail = detail, Size = size, Selected = false, Note = note,
        IconPath = icon, Command = command,
    };

    /// <summary>Docker: 构建缓存、没用的镜像、停了的容器、没用的数据卷</summary>
    static List<CleanItem> Docker()
    {
        if (Tool("docker") is not { } d) return [];
        var r = Run([d, "system", "df", "--format", "{{json .}}"], 15_000);
        if (r == null || r.Status != 0) return [];
        var desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Docker", "Docker", "Docker Desktop.exe");
        var icon = File.Exists(desktop) ? desktop : d;
        var list = new List<CleanItem>();
        foreach (var line in r.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string type, reclaim;
            try
            {
                using var doc = JsonDocument.Parse(line);
                type = doc.RootElement.GetProperty("Type").GetString() ?? "";
                reclaim = doc.RootElement.TryGetProperty("Reclaimable", out var v) ? v.GetString() ?? "" : "";
            }
            catch (Exception) { continue; }
            var size = ParseSize(reclaim.Split(' ').FirstOrDefault() ?? "");
            if (size <= 0) continue;
            switch (type)
            {
                case "Images":
                    list.Add(Item(L("Docker 没在用的镜像"), L("没有容器在用的镜像，要用时会重新下载或构建"), size,
                                  new([d, "image", "prune", "-af"]), L("要重新下载"), icon));
                    break;
                case "Containers":
                    list.Add(Item(L("Docker 停了的容器"), L("已经停止的容器和它们里面改过的文件"), size,
                                  new([d, "container", "prune", "-f"]), L("请确认不再需要"), icon));
                    break;
                case "Local Volumes":
                    list.Add(Item(L("Docker 没在用的数据卷"), L("数据库之类的数据常放在这里，删了就没了"), size,
                                  new([d, "volume", "prune", "-af"]), L("可能有你的数据"), icon));
                    break;
                case "Build Cache":
                    list.Add(Item(L("Docker 构建缓存"), L("下次构建会重新生成，只是会慢一些"), size,
                                  new([d, "builder", "prune", "-af"]), L("可以放心删"), icon));
                    break;
            }
        }
        return list;
    }

    /// <summary>Ollama: 每个模型一项 (用 ollama rm 删, 不直接删它的文件)</summary>
    static List<CleanItem> Ollama()
    {
        if (Tool("ollama") is not { } o) return [];
        var r = Run([o, "list"], 10_000);
        if (r == null || r.Status != 0) return [];
        return ParseOllamaList(r.Out).Select(m =>
            Item("Ollama · " + m.Name, L("删掉后要用时需要重新 ollama pull"), m.Size, new([o, "rm", m.Name]), L("要重新下载"), o)).ToList();
    }

    /// <summary>ollama list 的输出 → (名字, 大小)</summary>
    public static List<(string Name, long Size)> ParseOllamaList(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(line =>
        {
            var cols = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return cols.Length >= 4 ? (cols[0], ParseSize(cols[2] + cols[3])) : ("", 0L);
        }).Where(x => x.Item1.Length > 0 && Matches(x.Item1, "[A-Za-z0-9._:/-]+")).ToList();

    /// <summary>"1.23GB"、"512 MB"、"4.7 GB" → 字节</summary>
    public static long ParseSize(string s)
    {
        var t = s.Replace(" ", "").ToUpperInvariant();
        var m = Regex.Match(t, @"^[0-9.]+");
        if (!m.Success || !double.TryParse(m.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) return 0;
        var unit = t[m.Length..];
        double mult = unit.StartsWith('T') ? 1e12 : unit.StartsWith('G') ? 1e9 : unit.StartsWith('M') ? 1e6 : unit.StartsWith('K') ? 1e3 : 1;
        return (long)(v * mult);
    }
}
