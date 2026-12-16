using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using static Toolula.Tidy.Strings;

namespace Toolula.Tidy;

/// <summary>一个已安装的程序 (来自注册表的「卸载」列表)</summary>
public sealed class InstalledApp : ObservableObject
{
    /// <summary>注册表位置: 例如 HKLM64\...\Uninstall\{GUID}</summary>
    public required string Key { get; init; }
    public required string Name { get; init; }
    public string Publisher { get; init; } = "";
    public string Version { get; init; } = "";
    public string? InstallLocation { get; init; }
    public string? UninstallString { get; init; }
    public string? QuietUninstallString { get; init; }
    public string? IconPath { get; init; }
    public DateTime? InstallDate { get; init; }
    /// <summary>为所有用户安装的 (卸载时一般要管理员权限)</summary>
    public bool ForAllUsers { get; init; }
    public long EstimatedBytes { get; init; }

    long? size;
    /// <summary>实际大小 (算出来之前用注册表里的估计值)</summary>
    public long? Size { get => size; set { if (Set(ref size, value)) Raise(nameof(SizeText)); } }
    public string SizeText => (Size ?? EstimatedBytes) > 0 ? Bytes.Format(Size ?? EstimatedBytes) : "—";
    public string Subtitle => string.Join(" · ", new[] { Publisher, Version }.Where(s => s.Length > 0));
}

public static class Uninstaller
{
    const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    /// <summary>注册表里所有可以卸载的程序 (去掉系统组件和更新补丁)</summary>
    public static List<InstalledApp> List()
    {
        if (!OperatingSystem.IsWindows()) return [];
        var apps = new List<InstalledApp>();
        ReadAll(apps);
        return apps
            .GroupBy(a => (a.Name.ToLowerInvariant(), a.Version))
            .Select(g => g.OrderByDescending(a => a.InstallLocation != null).First())
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    [SupportedOSPlatform("windows")]
    static void ReadAll(List<InstalledApp> apps)
    {
        (RegistryHive Hive, RegistryView View, string Tag)[] sources =
        [
            (RegistryHive.LocalMachine, RegistryView.Registry64, "HKLM64"),
            (RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM32"),
            (RegistryHive.CurrentUser, RegistryView.Registry64, "HKCU64"),
            (RegistryHive.CurrentUser, RegistryView.Registry32, "HKCU32"),
        ];
        foreach (var (hive, view, tag) in sources)
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(UninstallKey);
                if (key == null) continue;
                foreach (var sub in key.GetSubKeyNames())
                {
                    try
                    {
                        using var k = key.OpenSubKey(sub);
                        if (k == null) continue;
                        var app = FromKey(k, $"{tag}\\{sub}", hive == RegistryHive.LocalMachine);
                        if (app != null) apps.Add(app);
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
        }
    }

    [SupportedOSPlatform("windows")]
    static InstalledApp? FromKey(RegistryKey k, string id, bool machine)
    {
        var name = (k.GetValue("DisplayName") as string)?.Trim();
        var uninstall = (k.GetValue("UninstallString") as string)?.Trim();
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(uninstall)) return null;
        if (k.GetValue("SystemComponent") is int sc && sc == 1) return null;
        if (k.GetValue("ParentKeyName") != null) return null;   // 补丁 / 更新
        var release = k.GetValue("ReleaseType") as string ?? "";
        if (release.Contains("Update", StringComparison.OrdinalIgnoreCase) || release.Contains("Hotfix", StringComparison.OrdinalIgnoreCase)) return null;

        long est = k.GetValue("EstimatedSize") is int kb ? kb * 1024L : 0;
        DateTime? date = null;
        if (k.GetValue("InstallDate") is string d && DateTime.TryParseExact(d, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var dt)) date = dt;
        var location = (k.GetValue("InstallLocation") as string)?.Trim().Trim('"').TrimEnd('\\');
        return new InstalledApp
        {
            Key = id,
            Name = name,
            Publisher = (k.GetValue("Publisher") as string)?.Trim() ?? "",
            Version = (k.GetValue("DisplayVersion") as string)?.Trim() ?? "",
            InstallLocation = string.IsNullOrEmpty(location) ? null : location,
            UninstallString = uninstall,
            QuietUninstallString = (k.GetValue("QuietUninstallString") as string)?.Trim(),
            IconPath = IconFrom(k.GetValue("DisplayIcon") as string),
            InstallDate = date,
            ForAllUsers = machine,
            EstimatedBytes = est,
        };
    }

    /// <summary>DisplayIcon: "C:\...\app.exe,0" → 程序路径</summary>
    public static string? IconFrom(string? displayIcon)
    {
        if (string.IsNullOrWhiteSpace(displayIcon)) return null;
        var s = displayIcon.Trim();
        var comma = s.LastIndexOf(',');
        if (comma > 2 && int.TryParse(s[(comma + 1)..], out _)) s = s[..comma];
        return s.Trim().Trim('"');
    }

    /// <summary>
    /// 把命令行拆成程序和参数: "C:\Program Files\X\uninst.exe" /S → (C:\Program Files\X\uninst.exe, /S);
    /// 没有引号时找到第一个 .exe 为止 (路径里可以有空格)
    /// </summary>
    public static (string File, string Args) ParseCommand(string command)
    {
        var c = command.Trim();
        if (c.StartsWith('"'))
        {
            int end = c.IndexOf('"', 1);
            if (end > 0) return (c[1..end], c[(end + 1)..].Trim());
        }
        var m = Regex.Match(c, @"^(.+?\.(exe|cmd|bat|com))(\s+(.*))?$", RegexOptions.IgnoreCase);
        if (m.Success) return (m.Groups[1].Value.Trim(), m.Groups[4].Value.Trim());
        int sp = c.IndexOf(' ');
        return sp > 0 ? (c[..sp], c[(sp + 1)..].Trim()) : (c, "");
    }

    /// <summary>MsiExec.exe /I{GUID} 实际上是「修改」, 卸载要用 /X{GUID}</summary>
    public static (string File, string Args) UninstallCommand(InstalledApp app)
    {
        var (file, args) = ParseCommand(app.UninstallString ?? "");
        if (Path.GetFileName(file).StartsWith("msiexec", StringComparison.OrdinalIgnoreCase))
        {
            var guid = Regex.Match(args, @"\{[0-9A-Fa-f\-]{36}\}");
            if (guid.Success) return (file, "/X" + guid.Value);
        }
        return (file, args);
    }

    /// <summary>运行程序自带的卸载程序 (会弹出它自己的窗口; 需要时 Windows 会请求管理员权限)</summary>
    public static Process? RunUninstaller(InstalledApp app)
    {
        var (file, args) = UninstallCommand(app);
        var psi = new ProcessStartInfo(file, args) { UseShellExecute = true };
        return Process.Start(psi);
    }

    /// <summary>注册表里还有这个程序 (卸载程序还没完成, 或者被取消了)</summary>
    public static bool StillInstalled(InstalledApp app)
    {
        if (!OperatingSystem.IsWindows()) return false;
        return KeyExists(app.Key);
    }

    [SupportedOSPlatform("windows")]
    static bool KeyExists(string id)
    {
        var slash = id.IndexOf('\\');
        if (slash < 0) return false;
        var tag = id[..slash];
        var sub = id[(slash + 1)..];
        var hive = tag.StartsWith("HKLM", StringComparison.Ordinal) ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
        var view = tag.EndsWith("32", StringComparison.Ordinal) ? RegistryView.Registry32 : RegistryView.Registry64;
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var k = root.OpenSubKey($@"{UninstallKey}\{sub}");
            return k != null;
        }
        catch (Exception) { return false; }
    }

    // MARK: 残留文件

    /// <summary>太常见、不能当成某个程序专属文件夹的名字</summary>
    static readonly HashSet<string> Generic = new(Fs.PathComparer)
    {
        "Microsoft", "Windows", "Google", "Packages", "Temp", "Programs", "Common Files", "Intel", "NVIDIA", "AMD",
        "Apple", "Adobe", "Mozilla", "Steam", "Microsoft Corporation", "Package Cache", "Installer", "Downloaded Installations",
        "Application Data", "Desktop", "Documents", "Start Menu", "Startup", "Updater", "Update", "Uninstall", "Setup",
        "Software", "Tools", "Data", "Cache", "Logs", "Config", "Settings", "Users", "Public",
    };

    /// <summary>"Visual Studio Code 1.95.0 (x64)" → "Visual Studio Code"</summary>
    public static string CleanName(string name)
    {
        var s = Regex.Replace(name, @"\s*\((x64|x86|arm64|64-bit|32-bit|User|Machine)\)", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\s+v?\d+(\.\d+)+.*$", "");
        return s.Trim();
    }

    /// <summary>"Discord Inc." → "Discord"</summary>
    public static string CleanPublisher(string publisher) =>
        Regex.Replace(publisher, @",?\s+(Inc\.?|LLC|Ltd\.?|Limited|Corporation|Corp\.?|GmbH|Co\.?|S\.A\.|AG|B\.V\.)$", "", RegexOptions.IgnoreCase).Trim();

    /// <summary>可能是这个程序留下的文件夹的名字</summary>
    public static List<string> CandidateNames(InstalledApp app)
    {
        var names = new List<string> { app.Name, CleanName(app.Name) };
        if (!string.IsNullOrEmpty(app.InstallLocation)) names.Add(Path.GetFileName(app.InstallLocation.TrimEnd('\\', '/')));
        return names.Where(n => n.Length >= 3 && !Generic.Contains(n)).Distinct(Fs.PathComparer).ToList();
    }

    static IEnumerable<(string Dir, string Label)> LeftoverBases() =>
    [
        (Env.RoamingAppData, L("应用数据")),
        (Env.LocalAppData, L("本地数据")),
        (Env.LocalLow, L("本地数据")),
        (Path.Combine(Env.LocalAppData, "Programs"), L("安装文件夹")),
        (Env.ProgramData, L("共享数据（所有用户）")),
        (Env.StartMenuPrograms, L("开始菜单")),
        (Env.CommonStartMenuPrograms, L("开始菜单（所有用户）")),
        (Env.Desktop, L("桌面快捷方式")),
    ];

    /// <summary>
    /// 找程序留在 AppData / ProgramData / 开始菜单 / 桌面上的东西. 只按名字完全对得上来找,
    /// 还装着的其他程序也用这个名字时跳过 (保守, 宁可漏掉也不误删)
    /// </summary>
    public static List<CleanItem> Leftovers(InstalledApp app, IEnumerable<InstalledApp> others)
    {
        var names = CandidateNames(app);
        var otherNames = new HashSet<string>(others.Where(o => o.Key != app.Key).SelectMany(CandidateNames), Fs.PathComparer);
        names = names.Where(n => !otherNames.Contains(n)).ToList();
        var publisher = CleanPublisher(app.Publisher);
        var found = new List<(string Path, string Label)>();
        foreach (var (dir, label) in LeftoverBases())
        {
            foreach (var n in names)
            {
                foreach (var p in new[] { Path.Combine(dir, n), Path.Combine(dir, n + ".lnk") })
                    if (Fs.Exists(p)) found.Add((p, label));
                if (publisher.Length >= 3 && !Generic.Contains(publisher) && !string.Equals(publisher, n, Fs.Cmp))
                {
                    var p = Path.Combine(dir, publisher, n);
                    if (Directory.Exists(p)) found.Add((p, label));
                }
            }
        }
        // 卸载程序没删掉的安装文件夹
        if (!string.IsNullOrEmpty(app.InstallLocation) && Directory.Exists(app.InstallLocation) && AllowedInstallDir(app.InstallLocation))
            found.Add((app.InstallLocation, L("安装文件夹")));

        var unique = found.DistinctBy(f => Fs.Norm(f.Path), Fs.PathComparer).ToList();
        var sizes = Walker.Sizes(unique.Select(f => f.Path).ToList());
        // 空文件夹也列出来 (卸载后留下的空壳)
        return unique.Select((f, i) => new CleanItem
        {
            Id = f.Path, Paths = [f.Path], PathSizes = [sizes[i]], Name = Path.GetFileName(f.Path),
            Detail = $"{f.Label} · {Env.Short(f.Path)}", Size = sizes[i], Selected = true, IconPath = f.Path,
        }).OrderByDescending(i => i.Size).ToList();
    }

    /// <summary>安装文件夹只在 Program Files 或个人的 Programs 里才允许删 (第一层的文件夹本身不行)</summary>
    static bool AllowedInstallDir(string dir)
    {
        var roots = new List<string> { Path.Combine(Env.LocalAppData, "Programs") };
        if (OperatingSystem.IsWindows() && !Env.IsFake)
        {
            roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        }
        return roots.Where(r => r.Length > 0).Any(r => Fs.IsInside(dir, r))
               && !Generic.Contains(Path.GetFileName(dir.TrimEnd('\\', '/')));
    }

    /// <summary>删除前的检查: 只允许上面那些位置下面一两层的东西</summary>
    public static bool AllowedLeftover(string path)
    {
        var p = Fs.Norm(path);
        if (Generic.Contains(Path.GetFileName(p))) return false;
        if (LeftoverBases().Any(b => Fs.Depth(p, b.Dir) is 1 or 2)) return true;
        return Directory.Exists(p) && AllowedInstallDir(p);
    }

    /// <summary>把残留移到回收站</summary>
    public static Cleaner.Result RemoveLeftovers(IEnumerable<CleanItem> items)
    {
        var r = new Cleaner.Result();
        foreach (var item in items)
        {
            foreach (var path in item.Paths)
            {
                try
                {
                    if (!AllowedLeftover(path)) throw new TidyException(L("不在允许清理的位置：%@", path));
                    var to = RecycleBin.Recycle(path);
                    if (to != null) r.Moves.Add(new Move(path, to));
                    r.Freed += item.Size;
                    r.Done++;
                }
                catch (Exception e)
                {
                    r.Failures.Add(e is TidyException t ? new Failure(path, t.Message, t.NeedsAdmin) : Failure.From(path, e));
                }
            }
        }
        return r;
    }

    /// <summary>安装文件夹的实际大小</summary>
    public static long? MeasureSize(InstalledApp app) =>
        !string.IsNullOrEmpty(app.InstallLocation) && Directory.Exists(app.InstallLocation) ? Walker.Size(app.InstallLocation) : null;
}
