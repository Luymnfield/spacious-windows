using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static Toolula.Tidy.App.Ui;

namespace Toolula.Tidy.App;

/// <summary>擦屏: 全黑窗口盖住所有屏幕 (虚拟屏幕区域), 吞掉键盘和鼠标.
/// 按住 Esc 1.5 秒退出, 最长 2 分钟自动退出, 不会把人锁在外面.</summary>
public sealed class CleanScreenWindow : Window
{
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly DateTime started = DateTime.Now;
    DateTime? escDown;
    readonly TextBlock hint;
    readonly ProgressBar progress;
    static readonly TimeSpan Hold = TimeSpan.FromSeconds(1.5), MaxTime = TimeSpan.FromMinutes(2);

    public CleanScreenWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Cursor = Cursors.None;
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
        Title = L("擦屏");

        hint = new TextBlock
        {
            Text = L("可以擦屏幕和键盘了。按住 Esc 1.5 秒退出，2 分钟后自动退出"),
            Foreground = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55)),
            FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center,
        };
        progress = new ProgressBar { Width = 220, Height = 3, Maximum = 1, Margin = new Thickness(0, 14, 0, 0), Visibility = Visibility.Hidden };
        // 提示放在主屏幕中间
        var primary = new Rect(-Left, -Top, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
        var panel = new StackPanel { Width = primary.Width, Margin = new Thickness(primary.X, primary.Y + primary.Height / 2 - 30, 0, 0),
                                     HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        panel.Children.Add(hint);
        panel.Children.Add(progress);
        Content = new Canvas { Children = { panel } };

        timer.Tick += (_, _) => Update();
        Loaded += (_, _) => { timer.Start(); Activate(); Keyboard.Focus(this); };
        Closed += (_, _) => timer.Stop();
        Deactivated += (_, _) => { if (IsVisible) Activate(); };
    }

    void Update()
    {
        if (DateTime.Now - started >= MaxTime) { Close(); return; }
        if (escDown is { } d)
        {
            var p = (DateTime.Now - d) / Hold;
            progress.Value = Math.Min(1, p);
            if (p >= 1) Close();
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && escDown == null) { escDown = DateTime.Now; progress.Visibility = Visibility.Visible; }
        e.Handled = true;   // 擦键盘时按到什么都不起作用
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { escDown = null; progress.Value = 0; progress.Visibility = Visibility.Hidden; }
        e.Handled = true;
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e) => e.Handled = true;
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e) => e.Handled = true;
}
