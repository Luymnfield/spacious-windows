using System.Text.Json;

namespace Toolula.Tidy;

/// <summary>设置 (存在 %LOCALAPPDATA%\ToolulaTidy\settings.json)</summary>
public sealed class Settings
{
    public string Language { get; set; } = Loc.System;
    /// <summary>system / light / dark</summary>
    public string Theme { get; set; } = "system";
    /// <summary>清理时直接删除 (不经过回收站). 你自己的文件永远只移到回收站</summary>
    public bool DeleteDirectly { get; set; }
    public int LargeThresholdMB { get; set; } = 500;
    public int DownloadsDays { get; set; } = 90;
    public int DuplicateMinSizeMB { get; set; } = 1;
    /// <summary>显示桌面悬浮窗 (内存球)</summary>
    public bool ShowFloat { get; set; }
    /// <summary>悬浮窗位置 (与 DPI 无关的单位); 没有记录时放在主屏幕右侧</summary>
    public double? FloatLeft { get; set; }
    public double? FloatTop { get; set; }
    /// <summary>在任务栏通知区域显示 Spacious (托盘图标 + 点开的小面板)</summary>
    public bool ShowTray { get; set; } = true;
    /// <summary>托盘面板里显示 AI 编程助手用量</summary>
    public bool ShowAgentUsage { get; set; } = true;
    /// <summary>硬盘空间不足时提醒</summary>
    public bool LowSpaceAlert { get; set; }
    public bool LowSpaceFired { get; set; }
    /// <summary>记住变化 (只存在这台电脑上)</summary>
    public bool RememberChanges { get; set; } = true;
    /// <summary>每周总结 (多占了 2 GB 以上时通知)</summary>
    public bool WeeklySummary { get; set; }
    /// <summary>每周自动清理会重新生成的缓存</summary>
    public bool WeeklyAutoClean { get; set; }
    /// <summary>也在其他硬盘上找开发项目</summary>
    public bool ExternalProjects { get; set; }
    /// <summary>防误删保管区: 在 Spacious 里清空回收站时先保留 7 天</summary>
    public bool KeepEmptiedBin { get; set; } = true;
    /// <summary>关掉主窗口后在后台继续运行 (托盘图标和面板随时可以打开, 只占很少的内存)</summary>
    public bool RunInBackground { get; set; } = true;
    /// <summary>托盘面板的透明度 (0 = 不透明, 最高 0.9)</summary>
    public double TrayTransparency { get; set; }
    /// <summary>自动检查更新 (每天一次, 从 GitHub 上的最新版本)</summary>
    public bool AutoUpdate { get; set; } = true;
    public DateTime? LastUpdateCheck { get; set; }
    /// <summary>隐藏的项目 ("类别|ID"), 以后扫描不再显示 (例如想留着的模型)</summary>
    public List<string> Hidden { get; set; } = [];

    static string FilePath => Path.Combine(Env.AppDataDir, "settings.json");

    public static Settings Load() => Json.Read<Settings>(FilePath) ?? new Settings();
    public void Save() => Json.Write(FilePath, this);
}

/// <summary>清理记录 (最多 50 条)</summary>
public static class History
{
    static string FilePath => Path.Combine(Env.AppDataDir, "history.json");

    public static List<CleanRecord> Load() => Json.Read<List<CleanRecord>>(FilePath) ?? [];

    public static void Save(List<CleanRecord> records) => Json.Write(FilePath, records.Take(50).ToList());
}

static class Json
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static T? Read<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) : null; }
        catch (Exception) { return null; }
    }

    public static void Write<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception) { }
    }
}
