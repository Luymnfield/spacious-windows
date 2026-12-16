using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using static Toolula.Tidy.App.Ui;

namespace Toolula.Tidy.App;

/// <summary>
/// 找回: 误删的文件通常还在某个地方. 一次看完回收站 (标出 Spacious 清理的)、防误删保管区,
/// 再给出 Windows 文件历史记录 / 以前的版本, 和云盘自己的「最近删除」.
/// 只读回收站的 $I 记录, 不读硬盘底层; 放回时绝不覆盖已有的文件.
/// </summary>
public sealed class RecoveryView : ToolPage, IPage
{
    sealed record Found(string Name, string Original, long Size, DateTime DeletedUtc, string Source, BinEntry? Bin, Vault.Item? Kept);

    readonly TextBox search = new() { Padding = new Thickness(10, 7, 10, 7), MinWidth = 280 };
    readonly StackPanel list = new();
    readonly TextBlock status = new() { FontSize = 12, Margin = new Thickness(2, 0, 0, 8) };
    readonly TextBlock vaultInfo = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
    List<Found> found = [];
    bool loading;

    const int MaxRows = 200;

    public RecoveryView(MainVm vm) : base(vm, "", L("找回"), L("误删的文件通常还在：回收站、防误删保管区，或者 Windows 的文件历史记录"))
    {
        status.SetResourceReference(TextBlock.ForegroundProperty, "Tidy.Text2");
        vaultInfo.SetResourceReference(TextBlock.ForegroundProperty, "Tidy.Text2");

        // 搜索 + 刷新
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var refresh = Btn(L("刷新"), () => _ = Load());
        DockPanel.SetDock(refresh, Dock.Right);
        bar.Children.Add(refresh);
        System.Windows.Automation.AutomationProperties.SetAutomationId(search, "recovery-search");
        System.Windows.Automation.AutomationProperties.SetName(search, L("按名称或位置搜索"));
        search.SetResourceReference(BackgroundProperty, "Tidy.Well");
        search.SetResourceReference(ForegroundProperty, "Tidy.Text");
        search.SetResourceReference(BorderBrushProperty, "Tidy.Stroke");
        search.TextChanged += (_, _) => Render();
        var hint = Build.Text(L("按名称或位置搜索"), 12.5, "Tidy.Text3");
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(12, 0, 0, 0);
        hint.VerticalAlignment = VerticalAlignment.Center;
        search.TextChanged += (_, _) => hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var field = new Grid { Margin = new Thickness(0, 0, 10, 0) };
        field.Children.Add(search);
        field.Children.Add(hint);
        bar.Children.Add(field);
        Body.Children.Add(bar);

        Body.Children.Add(SectionTitle(L("找到的文件")));
        Body.Children.Add(status);
        Body.Children.Add(Card(list));

        // 防误删保管区
        Body.Children.Add(SectionTitle(L("防误删保管区")));
        var toggle = new ToggleButton { IsChecked = vm.Settings.KeepEmptiedBin };
        toggle.SetResourceReference(StyleProperty, "Tidy.Switch");
        System.Windows.Automation.AutomationProperties.SetAutomationId(toggle, "vault-toggle");
        toggle.Click += (_, _) => vm.SetKeepEmptiedBin(toggle.IsChecked == true);
        var vaultDetail = new StackPanel();
        vaultDetail.Children.Add(Build.Text(L("在 Spacious 里清空回收站时，里面的东西先在这里保留 7 天，到期才真的删除。只保留系统盘上的项目"), 12, "Tidy.Text2", wrap: true));
        vaultInfo.Margin = new Thickness(0, 6, 0, 0);
        vaultDetail.Children.Add(vaultInfo);
        var empty = Btn(L("立即清空"), EmptyVault);
        empty.Margin = new Thickness(0, 8, 0, 0);
        empty.HorizontalAlignment = HorizontalAlignment.Left;
        vaultDetail.Children.Add(empty);
        Body.Children.Add(Card(ToolRow("", L("清空回收站后保留 7 天"), vaultDetail, toggle)));

        // 文件历史记录 / 以前的版本
        Body.Children.Add(SectionTitle(L("Windows 的备份")));
        var history = new StackPanel();
        history.Children.Add(Build.Text(L("开着「文件历史记录」或系统还原时，可以在文件夹上点右键 › 属性 › 以前的版本，找回旧的文件"), 12, "Tidy.Text2", wrap: true));
        Body.Children.Add(Card(ToolRow("", L("文件历史记录和以前的版本"), history,
            Btn(L("打开备份设置"), () => ShellUtil.Open("ms-settings:backup")))));

        // 云盘的「最近删除」
        var places = Places();
        if (places.Count > 0)
        {
            Body.Children.Add(SectionTitle(L("其他地方的「最近删除」")));
            var stack = new StackPanel();
            for (int i = 0; i < places.Count; i++)
            {
                var (name, detail, url) = places[i];
                var row = ToolRow("", name, Build.Text(detail, 12, "Tidy.Text2", wrap: true), Btn(L("打开"), () => ShellUtil.Open(url)));
                if (i > 0) row.Margin = new Thickness(0, 14, 0, 0);
                stack.Children.Add(row);
            }
            Body.Children.Add(Card(stack));
        }
        Body.Children.Add(Build.Text(L("Spacious 不读取硬盘底层数据。从这些地方都删掉以后，就没有办法再找回了"), 11.5, "Tidy.Text3", wrap: true));
    }

    public void OnShown() => _ = Load();

    /// <summary>云盘自己的回收站 (只列出这台电脑上装了的)</summary>
    static List<(string Name, string Detail, string Url)> Places()
    {
        var p = new List<(string, string, string)>();
        var home = Env.UserProfile;
        if (Environment.GetEnvironmentVariable("OneDrive") is { Length: > 0 } || Directory.Exists(Path.Combine(home, "OneDrive")))
            p.Add(("OneDrive", L("从 OneDrive 文件夹删除的文件在网页版的回收站里保留 30 天"), "https://onedrive.live.com/?v=recyclebin"));
        if (Directory.Exists(Path.Combine(home, "Dropbox")))
            p.Add(("Dropbox", L("在网页版「已删除的文件」里找回"), "https://www.dropbox.com/deleted_files"));
        if (Directory.Exists(Path.Combine(home, "Google Drive")) || Directory.Exists(Path.Combine(Env.LocalAppData, "Google", "DriveFS")))
            p.Add(("Google Drive", L("在网页版的回收站里找回"), "https://drive.google.com/drive/trash"));
        if (Directory.Exists(Path.Combine(home, "iCloudDrive")))
            p.Add(("iCloud Drive", L("在 iCloud.com 的「最近删除」里找回"), "https://www.icloud.com/iclouddrive/"));
        return p;
    }

    async Task Load()
    {
        if (loading) return;
        loading = true;
        status.Text = L("正在查找…");
        var history = History.Load();
        var fromSpacious = new HashSet<string>(history.Where(r => !r.Undone).SelectMany(r => r.Moves).Select(m => Fs.Norm(m.To)), StringComparer.OrdinalIgnoreCase);
        var (bin, kept) = await Task.Run(() =>
        {
            Vault.PurgeExpired();
            return (RecycleBin.List(), Vault.Items());
        });
        found = bin.Select(b => new Found(Path.GetFileName(b.Original.TrimEnd('\\', '/')), b.Original, b.Size, b.DeletedUtc,
                                          fromSpacious.Contains(Fs.Norm(b.ContentPath)) ? L("Spacious 清理的") : L("回收站"), b, null))
            .Concat(kept.Select(k => new Found(Path.GetFileName(k.ContentPath), k.Original, k.Size, k.DeletedUtc,
                                               L("保管区 · 还剩 %@ 天", Math.Max(1, (int)Math.Ceiling((k.ExpiresUtc - DateTime.UtcNow).TotalDays))), null, k)))
            .OrderByDescending(f => f.DeletedUtc).ToList();
        vaultInfo.Text = kept.Count == 0 ? L("保管区现在是空的") : L("现在保管着 %@ 项，共 %@", kept.Count, Bytes.Format(kept.Sum(k => k.Size)));
        loading = false;
        Render();
    }

    void Render()
    {
        list.Children.Clear();
        var q = search.Text.Trim();
        var shown = q.Length == 0 ? found : found.Where(f => f.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || f.Original.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        status.Text = found.Count == 0 ? L("回收站和保管区里都没有东西")
            : shown.Count == 0 ? L("没有找到「%@」", q)
            : L("%@ 项，共 %@", shown.Count, Bytes.Format(shown.Sum(f => f.Size)));
        if (shown.Count == 0)
        {
            list.Children.Add(Build.Text(found.Count == 0 ? L("最近没有删除过文件") : L("换个名称试试"), 13, "Tidy.Text2"));
            return;
        }
        foreach (var (f, i) in shown.Take(MaxRows).Select((f, i) => (f, i)))
        {
            if (i > 0)
            {
                var line = new Border { Height = 1, Margin = new Thickness(0, 8, 0, 8) };
                line.SetResourceReference(Border.BackgroundProperty, "Tidy.StrokeSubtle");
                list.Children.Add(line);
            }
            list.Children.Add(Row(f));
        }
        if (shown.Count > MaxRows)
            list.Children.Add(Build.Text(L("只显示最近的 %@ 项，用搜索找更早的", MaxRows), 11.5, "Tidy.Text3"));
    }

    FrameworkElement Row(Found f)
    {
        var row = new DockPanel();
        var icon = Build.IconCircle(Directory.Exists(f.Bin?.ContentPath ?? f.Kept?.ContentPath ?? "") ? "" : "", 32, 14);
        icon.Margin = new Thickness(0, 0, 12, 0);
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var back = Btn(L("放回原处"), () => Restore(f, null), "Tidy.Primary");
        back.Padding = new Thickness(10, 4, 10, 4);
        var to = Btn(L("放到…"), () => RestoreTo(f));
        to.Padding = new Thickness(10, 4, 10, 4);
        to.Margin = new Thickness(6, 0, 0, 0);
        buttons.Children.Add(back);
        buttons.Children.Add(to);
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);

        var size = Build.Text(Bytes.Format(f.Size), 12.5, "Tidy.Text2");
        size.Margin = new Thickness(12, 0, 14, 0);
        size.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(size, Dock.Right);
        row.Children.Add(size);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = new DockPanel();
        var badge = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        badge.SetResourceReference(Border.BackgroundProperty, f.Kept != null ? "Tidy.WarnSoft" : "Tidy.AccentSoft");
        badge.Child = Build.Text(f.Source, 10.5, f.Kept != null ? "Tidy.Warn" : "Tidy.Text2");
        DockPanel.SetDock(badge, Dock.Right);
        var name = Build.Text(f.Name, 13.5, null, FontWeights.SemiBold);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        title.Children.Add(badge);
        title.Children.Add(name);
        text.Children.Add(title);
        var when = f.DeletedUtc > DateTime.MinValue.AddYears(1) ? f.DeletedUtc.ToLocalTime().ToString("g") + " · " : "";
        var where = Build.Text(when + Env.Short(Path.GetDirectoryName(f.Original) ?? f.Original), 11.5, "Tidy.Text3");
        where.TextTrimming = TextTrimming.CharacterEllipsis;
        where.ToolTip = f.Original;
        text.Children.Add(where);
        row.Children.Add(text);
        return row;
    }

    void RestoreTo(Found f)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = L("放到哪个文件夹") };
        if (dialog.ShowDialog() == true) Restore(f, dialog.FolderName);
    }

    void Restore(Found f, string? folder)
    {
        var fail = f.Bin != null ? RecycleBin.RestoreEntry(f.Bin, folder) : f.Kept != null ? Vault.Restore(f.Kept, folder) : null;
        if (fail != null) vm.Report(L("没能放回：%@", fail.Reason), failures: [fail]);
        else vm.Show(L("已放回：%@", folder == null ? Env.Short(f.Original) : Env.Short(Path.Combine(folder, f.Name))));
        _ = Load();
    }

    void EmptyVault()
    {
        var items = Vault.Items();
        if (items.Count == 0) { vm.Show(L("保管区现在是空的")); return; }
        if (!Dialogs.Confirm(L("立即清空保管区？"), L("%@ 项（%@）会被永久删除，不能撤销", items.Count, Bytes.Format(items.Sum(i => i.Size))), L("永久删除"), destructive: true)) return;
        Vault.EmptyNow();
        _ = Load();
    }
}
