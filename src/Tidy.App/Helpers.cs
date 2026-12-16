using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Toolula.Tidy.App;

public sealed class BoolToVisibility : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool b = value is bool v && v;
        if (Invert) b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>有文字时显示</summary>
public sealed class TextToVisibility : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string s && s.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>路径 → 系统图标</summary>
public sealed class PathToIcon : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) => IconCache.Get(value as string);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>文件 / 程序图标 (取一次就记住, 滚动列表时不重复取)</summary>
public static class IconCache
{
    static readonly ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    const uint SHGFI_ICON = 0x100, SHGFI_LARGEICON = 0x0, SHGFI_USEFILEATTRIBUTES = 0x10;
    const uint FILE_ATTRIBUTE_DIRECTORY = 0x10, FILE_ATTRIBUTE_NORMAL = 0x80;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SHGetFileInfoW(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool DestroyIcon(IntPtr icon);

    /// <summary>后台运行时释放图标 (窗口再打开时重新读取)</summary>
    public static void Clear() => Cache.Clear();

    public static ImageSource? Get(string? path)
    {
        var key = string.IsNullOrEmpty(path) ? "<folder>" : path;
        return Cache.GetOrAdd(key, k => Load(k == "<folder>" ? null : k));
    }

    static ImageSource? Load(string? path)
    {
        try
        {
            var info = new SHFILEINFO();
            uint flags = SHGFI_ICON | SHGFI_LARGEICON;
            uint attrs = 0;
            string query = path ?? "folder";
            if (path == null || !(File.Exists(path) || Directory.Exists(path)))
            {
                // 不存在的路径: 按类型给一个通用图标
                flags |= SHGFI_USEFILEATTRIBUTES;
                bool looksLikeFile = path != null && Path.HasExtension(path);
                attrs = looksLikeFile ? FILE_ATTRIBUTE_NORMAL : FILE_ATTRIBUTE_DIRECTORY;
                query = looksLikeFile ? Path.GetFileName(path!) : "folder";
            }
            SHGetFileInfoW(query, attrs, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), flags);
            if (info.hIcon == IntPtr.Zero) return null;
            try
            {
                var img = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                img.Freeze();
                return img;
            }
            finally { DestroyIcon(info.hIcon); }
        }
        catch (Exception) { return null; }
    }
}

public static class ShellUtil
{
    /// <summary>在资源管理器中显示</summary>
    public static void Reveal(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            if (Fs.Exists(path)) Process.Start("explorer.exe", $"/select,\"{path}\"");
            else if (Path.GetDirectoryName(path) is { } dir && Directory.Exists(dir)) Process.Start("explorer.exe", $"\"{dir}\"");
        }
        catch (Exception) { }
    }

    public static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception) { }
    }
}

/// <summary>白天 / 夜间模式: 换一整组颜色 (所有颜色都用 DynamicResource, 马上生效)</summary>
public static class ThemeManager
{
    // 墨蓝香槟配色 (和 Mac 版 Spacious 1.6 一样). 左侧栏白天和夜间都是深墨蓝.
    // 夜间: 底色是偏暖的深灰 (不用纯黑), 文字是暖米白 (不用纯白), 主色换成柔和的香槟色 (按钮上用深色字), 看久了不累眼
    static readonly Dictionary<string, string> Light = new()
    {
        ["Tidy.Bg"] = "#F8F6F1", ["Tidy.Rail"] = "#171C28", ["Tidy.Column"] = "#F2EFE8", ["Tidy.Card"] = "#FFFFFF",
        ["Tidy.CardHover"] = "#FDFBF8", ["Tidy.Well"] = "#F2EEE7", ["Tidy.Subtle"] = "#0B000000", ["Tidy.Stroke"] = "#E8E2D7",
        ["Tidy.StrokeSubtle"] = "#EFEAE2", ["Tidy.Text"] = "#1A1F2B", ["Tidy.Text2"] = "#7F786B", ["Tidy.Text3"] = "#A9A296",
        ["Tidy.Accent"] = "#1C2436", ["Tidy.AccentSoft"] = "#F0ECE4", ["Tidy.TintBorder"] = "#DDD6C9", ["Tidy.OnAccent"] = "#FAF8F4",
        ["Tidy.Gold"] = "#BC9663", ["Tidy.Display"] = "#1C2436", ["Tidy.Mist"] = "#DCD5C8", ["Tidy.Warn"] = "#94672F",
        ["Tidy.WarnSoft"] = "#1F94672F", ["Tidy.Danger"] = "#A4503A", ["Tidy.Good"] = "#4E8A5B", ["Tidy.Track"] = "#52C9C1B3",
        ["Tidy.RailText"] = "#B8B5AD", ["Tidy.RailTextOn"] = "#EEEAE2", ["Tidy.RailMuted"] = "#808289", ["Tidy.RailAccent"] = "#D9C29C",
        ["Tidy.RailSelected"] = "#13FFFFFF", ["Tidy.RailHover"] = "#0BFFFFFF", ["Tidy.RailCard"] = "#0DFFFFFF", ["Tidy.RailStroke"] = "#14FFFFFF",
        ["Tidy.RailTrack"] = "#24FFFFFF",
    };

    static readonly Dictionary<string, string> Dark = new()
    {
        ["Tidy.Bg"] = "#1B1D21", ["Tidy.Rail"] = "#121418", ["Tidy.Column"] = "#1E2024", ["Tidy.Card"] = "#222429",
        ["Tidy.CardHover"] = "#26292F", ["Tidy.Well"] = "#18191D", ["Tidy.Subtle"] = "#0FFFFFFF", ["Tidy.Stroke"] = "#2F3238",
        ["Tidy.StrokeSubtle"] = "#2A2D33", ["Tidy.Text"] = "#D9D4CA", ["Tidy.Text2"] = "#99948A", ["Tidy.Text3"] = "#6E6B66",
        ["Tidy.Accent"] = "#CDB892", ["Tidy.AccentSoft"] = "#2C2F36", ["Tidy.TintBorder"] = "#3D414A", ["Tidy.OnAccent"] = "#1B1D21",
        ["Tidy.Gold"] = "#BDA27B", ["Tidy.Display"] = "#D6C29E", ["Tidy.Mist"] = "#3A3E46", ["Tidy.Warn"] = "#C9A774",
        ["Tidy.WarnSoft"] = "#26C9A774", ["Tidy.Danger"] = "#C98F7E", ["Tidy.Good"] = "#7FB08A", ["Tidy.Track"] = "#523A3E46",
        ["Tidy.RailText"] = "#B8B5AD", ["Tidy.RailTextOn"] = "#EEEAE2", ["Tidy.RailMuted"] = "#7D7F86", ["Tidy.RailAccent"] = "#D9C29C",
        ["Tidy.RailSelected"] = "#13FFFFFF", ["Tidy.RailHover"] = "#0BFFFFFF", ["Tidy.RailCard"] = "#0BFFFFFF", ["Tidy.RailStroke"] = "#12FFFFFF",
        ["Tidy.RailTrack"] = "#20FFFFFF",
    };

    public static bool IsDark { get; private set; }

    /// <summary>theme: system / light / dark</summary>
    public static void Apply(string theme)
    {
        IsDark = theme == "dark" || (theme != "light" && SystemUsesDark());
        var res = Application.Current.Resources;
        foreach (var (k, v) in IsDark ? Dark : Light)
        {
            var color = (Color)ColorConverter.ConvertFromString(v);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            res[k] = brush;
        }
        ApplyFluent(IsDark);
        foreach (Window w in Application.Current.Windows) Frame.Apply(w);
    }

    /// <summary>
    /// 系统自带控件 (复选框、下拉框、滚动条…) 用 .NET 的 Fluent 主题, 和 Windows 11 一致.
    /// 加载失败 (旧系统) 就用经典样式, 不影响使用.
    /// </summary>
    static void ApplyFluent(bool dark)
    {
        var merged = Application.Current.Resources.MergedDictionaries;
        var old = merged.FirstOrDefault(d => d.Source?.OriginalString.Contains("PresentationFramework.Fluent", StringComparison.OrdinalIgnoreCase) == true);
        try
        {
            var dict = new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.{(dark ? "Dark" : "Light")}.xaml", UriKind.Absolute),
            };
            if (old != null) merged.Remove(old);
            merged.Insert(0, dict);
        }
        catch (Exception) { }
    }

    static bool SystemUsesDark()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch (Exception) { return false; }
    }

    public static Brush Brush(string key) => Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;
}

/// <summary>主页 / 列表里的小工具</summary>
public static class Ui
{
    public static string L(string key, params object?[] args) => Loc.T(key, args);
}

/// <summary>true ↔ false</summary>
public sealed class Negate : IValueConverter
{
    public static readonly Negate Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => !(value is bool b && b);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => !(value is bool b && b);
}

/// <summary>用代码搭界面时的小工具</summary>
public static class Build
{
    public static TextBlock Glyph(string glyph, double size, string? brushKey = null)
    {
        var t = new TextBlock { Text = glyph, FontSize = size };
        t.SetResourceReference(FrameworkElement.StyleProperty, "Tidy.Glyph");
        if (brushKey != null) t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        return t;
    }

    public static TextBlock Text(string text, double size = 13, string? brushKey = null, FontWeight? weight = null, bool wrap = false)
    {
        var t = new TextBlock
        {
            Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
        };
        if (brushKey != null) t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        return t;
    }

    public static TextBlock Bound(string path, double size = 13, string? brushKey = null, FontWeight? weight = null)
    {
        var t = Text("", size, brushKey, weight);
        t.SetBinding(TextBlock.TextProperty, new Binding(path));
        return t;
    }

    /// <summary>圆角方块淡底里的图标 (和 Mac 版的 IconBadge 一样)</summary>
    public static Border IconCircle(string glyph, double size, double fontSize)
    {
        var b = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.28), Child = Glyph(glyph, fontSize, "Tidy.Accent"),
                             BorderThickness = new Thickness(1) };
        b.SetResourceReference(Border.BackgroundProperty, "Tidy.AccentSoft");
        b.SetResourceReference(Border.BorderBrushProperty, "Tidy.TintBorder");
        return b;
    }
}

/// <summary>字节数 → 文字</summary>
public sealed class BytesText : IValueConverter
{
    public static readonly BytesText Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        long l => Bytes.Format(l),
        int i => Bytes.Format(i),
        _ => "",
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>
/// 窗口标题栏跟着配色走 (Windows 11): 夜间用深色标题栏, 标题栏底色和页面底色一样;
/// 圆角用系统的圆角. Windows 10 不支持这些设置, 调用会被忽略.
/// </summary>
public static class Frame
{
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_WINDOW_CORNER_PREFERENCE = 33,
              DWMWA_BORDER_COLOR = 34, DWMWA_CAPTION_COLOR = 35, DWMWA_TEXT_COLOR = 36;
    public const int CornerRound = 2, CornerRoundSmall = 3;
    const int DWMWA_SYSTEMBACKDROP_TYPE = 38, BackdropTransient = 3;

    /// <summary>Windows 11 22H2 (版本 22621) 起: 系统亚克力背景、圆角和边框都可以用</summary>
    public static bool SupportsBackdrop => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) && !ForceClassic;

    /// <summary>截图、冒烟测试用经典画法 (截图拍不到系统画的背景)</summary>
    public static bool ForceClassic { get; set; }

    static int ColorRef(string key) =>
        ThemeManager.Brush(key) is System.Windows.Media.SolidColorBrush b ? b.Color.R | (b.Color.G << 8) | (b.Color.B << 16) : 0;

    static void Set(IntPtr h, int attr, int value) { try { DwmSetWindowAttribute(h, attr, ref value, sizeof(int)); } catch (Exception) { } }

    /// <summary>有标题栏的普通窗口: 深色模式 + 标题栏颜色</summary>
    public static void Apply(Window w)
    {
        var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        if (h == IntPtr.Zero || w.WindowStyle == WindowStyle.None) return;
        Set(h, DWMWA_USE_IMMERSIVE_DARK_MODE, ThemeManager.IsDark ? 1 : 0);
        Set(h, DWMWA_CAPTION_COLOR, ColorRef("Tidy.Bg"));
        Set(h, DWMWA_TEXT_COLOR, ColorRef("Tidy.Text"));
    }

    /// <summary>无边框的小面板 (托盘面板): 系统圆角 + 系统细边框 + 系统阴影, 和 Windows 11 的弹出菜单一样</summary>
    public static void ApplyPopup(Window w, string borderKey)
    {
        var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        if (h == IntPtr.Zero) return;
        Set(h, DWMWA_USE_IMMERSIVE_DARK_MODE, ThemeManager.IsDark ? 1 : 0);
        Set(h, DWMWA_WINDOW_CORNER_PREFERENCE, CornerRound);
        Set(h, DWMWA_BORDER_COLOR, ColorRef(borderKey));
        Set(h, DWMWA_SYSTEMBACKDROP_TYPE, BackdropTransient);
        if (System.Windows.Interop.HwndSource.FromHwnd(h) is { CompositionTarget: { } target }) target.BackgroundColor = Colors.Transparent;
    }
}
