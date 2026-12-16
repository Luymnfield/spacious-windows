using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using static Toolula.Tidy.Strings;

namespace Toolula.Tidy;

/// <summary>属性变化时通知界面</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }

    /// <summary>所有属性都刷新一遍 (换语言后)</summary>
    public void RaiseAll() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

/// <summary>清理的类别</summary>
public enum CategoryKind { AppCaches, Logs, Developer, Projects, SystemData, Browser, Downloads, Installers, RecycleBin, LargeFiles }

public static class Categories
{
    public static readonly CategoryKind[] All = Enum.GetValues<CategoryKind>();
    /// <summary>打开程序时自动扫描的 (快, 不会弹出授权)</summary>
    public static readonly CategoryKind[] Quick = [CategoryKind.AppCaches, CategoryKind.Logs, CategoryKind.Developer, CategoryKind.Browser, CategoryKind.RecycleBin];
    /// <summary>「全面扫描」(大文件较慢, 进入它的页面才扫)</summary>
    public static readonly CategoryKind[] Full = [CategoryKind.AppCaches, CategoryKind.Logs, CategoryKind.Developer, CategoryKind.Projects, CategoryKind.SystemData, CategoryKind.Browser, CategoryKind.Downloads, CategoryKind.Installers, CategoryKind.RecycleBin];
    /// <summary>主页三档里的「你自己的文件」</summary>
    public static readonly CategoryKind[] Yours = [CategoryKind.Downloads, CategoryKind.Installers, CategoryKind.LargeFiles, CategoryKind.RecycleBin];

    public static bool IsYours(this CategoryKind k) => Yours.Contains(k);

    /// <summary>左侧栏、清理页列表用的短名字</summary>
    public static string ShortTitle(this CategoryKind k) => k switch
    {
        CategoryKind.AppCaches => L("应用缓存"),
        CategoryKind.Logs => L("日志"),
        CategoryKind.Developer => L("开发者"),
        CategoryKind.Projects => L("项目"),
        CategoryKind.SystemData => L("系统数据"),
        CategoryKind.Browser => L("浏览器"),
        CategoryKind.Downloads => L("下载"),
        CategoryKind.Installers => L("安装包"),
        CategoryKind.RecycleBin => L("回收站"),
        CategoryKind.LargeFiles => L("大文件"),
        _ => k.ToString(),
    };

    public static string Title(this CategoryKind k) => k switch
    {
        CategoryKind.AppCaches => L("应用缓存"),
        CategoryKind.Logs => L("日志与崩溃报告"),
        CategoryKind.Developer => L("开发者垃圾"),
        CategoryKind.Projects => L("开发项目里的垃圾"),
        CategoryKind.SystemData => L("系统数据"),
        CategoryKind.Browser => L("浏览器缓存"),
        CategoryKind.Downloads => L("下载里的旧文件"),
        CategoryKind.Installers => L("安装包"),
        CategoryKind.RecycleBin => L("回收站"),
        CategoryKind.LargeFiles => L("大文件"),
        _ => k.ToString(),
    };

    /// <summary>Segoe Fluent Icons / Segoe MDL2 Assets 的图标</summary>
    public static string Glyph(this CategoryKind k) => k switch
    {
        CategoryKind.AppCaches => "",
        CategoryKind.Logs => "",
        CategoryKind.Developer => "",
        CategoryKind.Projects => "",
        CategoryKind.Browser => "",
        CategoryKind.Downloads => "",
        CategoryKind.RecycleBin => "",
        CategoryKind.LargeFiles => "",
        _ => "",
    };

    public static string Desc(this CategoryKind k) => k switch
    {
        CategoryKind.AppCaches => L("应用为加速保存的临时文件，删了会自动重新生成"),
        CategoryKind.Logs => L("应用日志、崩溃转储和 Windows 错误报告，只用来排查问题"),
        CategoryKind.Developer => L("npm、pip、NuGet、Gradle、Go 等下载和编译缓存"),
        CategoryKind.Projects => L("项目里的 node_modules、.venv、bin/obj、target 等文件夹，需要时能重新安装、重新编译"),
        CategoryKind.SystemData => L("AI 模型、iPhone 备份、虚拟机、安卓模拟器、旧版本的开发工具等，平时看不到却很占地方"),
        CategoryKind.Browser => L("Chrome、Edge、Firefox 等浏览器的网页缓存，不动书签和密码"),
        CategoryKind.Downloads => L("下载文件夹里很久没碰过的文件，需要你自己挑"),
        CategoryKind.Installers => L("下载、桌面、文档等常见位置留下的安装包（.exe、.msi、.iso 等），装完通常就不需要了"),
        CategoryKind.RecycleBin => L("清空回收站，才会真正腾出空间"),
        CategoryKind.LargeFiles => L("找出个人文件夹和其他硬盘上占地方的大文件"),
        _ => "",
    };

    public static string Notice(this CategoryKind k) => k switch
    {
        CategoryKind.AppCaches => L("缓存删掉后应用会自动重新生成。正在运行的应用已自动取消勾选。临时文件夹里只清理 24 小时前的文件。"),
        CategoryKind.Logs => L("日志和崩溃报告只用来排查问题，可以放心清理。"),
        CategoryKind.Developer => L("删除后下次编译或安装会重新下载。NuGet 包文件夹默认不勾选。"),
        CategoryKind.Projects => L("只列出能重新生成的依赖包和编译产物，不动源代码。超过 30 天没改过的项目默认勾选。"),
        CategoryKind.SystemData => L("只有会自动重新下载的缓存默认勾选。模型、备份、虚拟机删了有代价，请看清再选。删除的东西会移到回收站。"),
        CategoryKind.Browser => L("只清理网页缓存，不会动书签、密码、历史记录和登录状态。正在运行的浏览器需要先退出。"),
        CategoryKind.Downloads => L("这些是你自己下载的文件，默认都不勾选，请看清楚再选。删除的文件会移到回收站。"),
        CategoryKind.Installers => L("这些是你下载或保存的安装包，默认都不勾选，请确认程序已经装好后再清理。删除的文件会移到回收站。"),
        CategoryKind.RecycleBin => L("清空后无法恢复，请确认里面没有还要用的东西。"),
        CategoryKind.LargeFiles => L("只找个人文件夹和其他硬盘上你自己的文件（不含 AppData、系统和程序文件夹、隐藏文件夹）。默认不勾选，删除的文件会移到回收站。"),
        _ => "",
    };

    /// <summary>你自己的文件: 默认不勾选, 永远只移到回收站</summary>
    public static bool IsUserData(this CategoryKind k) => k is CategoryKind.Downloads or CategoryKind.LargeFiles or CategoryKind.Installers or CategoryKind.SystemData;
}

/// <summary>怎么删一项</summary>
public enum CleanMode
{
    /// <summary>移到回收站 (或在设置里选了直接删除时永久删除)</summary>
    Normal,
    /// <summary>总是永久删除 (临时文件)</summary>
    Permanent,
    /// <summary>清空回收站</summary>
    EmptyRecycleBin,
}

/// <summary>可以清理的一项. 可以包含几个文件夹 (例如一个浏览器的几个缓存文件夹)</summary>
public sealed class CleanItem : ObservableObject
{
    public required string Id { get; init; }
    public required IReadOnlyList<string> Paths { get; init; }
    /// <summary>每个路径的大小 (和 Paths 一一对应)</summary>
    public required IReadOnlyList<long> PathSizes { get; init; }
    public required string Name { get; init; }
    public string Detail { get; init; } = "";
    public long Size { get; init; }
    public string? Note { get; init; }
    /// <summary>取图标用的路径 (例如对应的程序)</summary>
    public string? IconPath { get; init; }
    public CleanMode Mode { get; init; } = CleanMode.Normal;
    /// <summary>扫描时默认勾选的 (= 删了会自动重新生成, 没什么代价). 「腾出空间」先选这些</summary>
    public bool Safe { get; init; }
    /// <summary>不是删文件, 而是运行这个命令清理 (Docker、Ollama…). 不能撤销</summary>
    public Command? Command { get; init; }
    public bool IsCommand => Command != null;
    /// <summary>多少天没动过 (项目、系统数据): 「选中很久没动的」用</summary>
    public int? IdleDays { get; init; }
    /// <summary>和大约 7 天前比涨了多少 / 新出现的 / 清理过又长回来了 (「记住变化」打开时才有)</summary>
    public long? Growth { get; set; }
    public bool IsNew { get; set; }
    public bool CameBack { get; set; }

    /// <summary>增长的提示 (清理页每一行右边的小标签)</summary>
    public string? ChangeText => CameBack ? L("清理后又长回来了")
        : IsNew ? L("新出现的")
        : Growth is long g && g >= 100_000_000 ? L("一周多了 %@", Bytes.Format(g)) : null;
    public bool HasChange => ChangeText != null;

    bool selected;
    public bool Selected { get => selected; set => Set(ref selected, value); }

    public string SizeText => Bytes.Format(Size);
    public bool HasNote => !string.IsNullOrEmpty(Note);
    /// <summary>在资源管理器里显示用的路径</summary>
    public string? RevealPath => Paths.Count > 0 ? Paths[0] : null;
}

public sealed record ScanContext(IReadOnlySet<string> RunningProcesses, long LargeThreshold, int DownloadsDays, bool ExternalProjects = false);

public sealed record ScanOutput(List<CleanItem> Items, string? Error = null);

/// <summary>一次移动: 原来的位置 → 回收站里的位置 (撤销时搬回去)</summary>
public sealed record Move(string From, string To);

/// <summary>删除的注册表值 (撤销时写回去)</summary>
public sealed record RegBackup(string Hive, string Key, string Name, string Kind, string Data);

/// <summary>没能处理的一项和原因</summary>
public sealed record Failure(string Path, string Reason, bool NeedsAdmin = false)
{
    public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : Path;

    public static Failure From(string path, Exception e) => new(path, Safety.Reason(e), Safety.IsPermission(e));
}

/// <summary>一次清理 / 卸载的记录 (主页「清理记录」里显示, 可以撤销)</summary>
public sealed class CleanRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime Date { get; set; } = DateTime.Now;
    public long Bytes { get; set; }
    public int Count { get; set; }
    public List<string> Kinds { get; set; } = [];
    public List<Move> Moves { get; set; } = [];
    public List<RegBackup> Registry { get; set; } = [];
    public bool Undone { get; set; }

    /// <summary>还能撤销: 没撤销过, 而且至少有一项还在回收站里 (或有注册表备份)</summary>
    [JsonIgnore]
    public bool CanUndo => !Undone && (Registry.Count > 0 || Moves.Any(m => Fs.Exists(m.To)));
}
