using System.Collections.ObjectModel;
using System.ComponentModel;
using static Toolula.Tidy.App.Ui;

namespace Toolula.Tidy.App;

// MARK: 卸载

public enum AppSort { Name, Size, Date }

public sealed class UninstallVm(MainVm main) : ObservableObject
{
    List<InstalledApp> all = [];
    public List<InstalledApp> Visible { get; private set; } = [];
    public ObservableCollection<CleanItem> Leftovers { get; } = [];

    bool loading, loaded, leftoversLoading, busy;
    string search = "", busyText = "";
    AppSort sort = AppSort.Name;
    InstalledApp? selected;
    bool cancelWait;

    public bool Loading { get => loading; private set => Set(ref loading, value); }
    public bool Loaded { get => loaded; private set => Set(ref loaded, value); }
    public bool LeftoversLoading { get => leftoversLoading; private set => Set(ref leftoversLoading, value); }
    public bool Busy { get => busy; private set { Set(ref busy, value); Raise(nameof(CanUninstall)); } }
    public string BusyText { get => busyText; private set => Set(ref busyText, value); }
    public string Search { get => search; set { if (Set(ref search, value)) Filter(); } }
    public AppSort Sort { get => sort; set { if (Set(ref sort, value)) Filter(); } }

    public InstalledApp? Selected
    {
        get => selected;
        set
        {
            if (!Set(ref selected, value)) return;
            Raise(nameof(HasSelection)); Raise(nameof(NoSelection)); Raise(nameof(SelectedDate)); Raise(nameof(SelectedLocation));
            _ = LoadLeftovers();
        }
    }

    public bool HasSelection => Selected != null;
    public bool NoSelection => Selected == null;
    public bool CanUninstall => Selected != null && !Busy;
    public string CountText => L("%@ 个程序", all.Count);
    public string RailText => Loaded ? L("%@ 个", all.Count) : L("程序");
    public bool IsEmpty => Loaded && all.Count == 0;
    public string SelectedDate => Selected?.InstallDate is { } d ? L("安装于 %@", d.ToString("d", Loc.Culture)) : "";
    public string SelectedLocation => Selected?.InstallLocation ?? "";
    public long LeftoverSelectedSize => Leftovers.Where(l => l.Selected).Sum(l => l.Size);
    public string LeftoverText => LeftoversLoading ? L("正在查找残留文件…")
        : Leftovers.Count == 0 ? L("没有找到它留下的设置或数据")
        : L("找到 %@ 项（%@），卸载后一起移到回收站", Leftovers.Count, Bytes.Format(Leftovers.Sum(l => l.Size)));

    public void LoadIfNeeded() { if (!Loaded && !Loading) _ = Load(); }

    public async Task Load()
    {
        Loading = true;
        all = await Task.Run(Uninstaller.List);
        Loading = false;
        Loaded = true;
        Filter();
        Raise(nameof(CountText)); Raise(nameof(RailText)); Raise(nameof(IsEmpty)); Raise(nameof(Twice)); Raise(nameof(TwiceText));
        // 在后台算实际大小 (有安装文件夹的)
        var list = all.ToList();
        await Task.Run(() =>
        {
            foreach (var a in list)
            {
                var s = Uninstaller.MeasureSize(a);
                if (s is > 0) System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => { a.Size = s; if (Sort == AppSort.Size) Filter(); });
            }
        });
    }

    void Filter()
    {
        IEnumerable<InstalledApp> q = all;
        if (Search.Trim().Length > 0)
            q = q.Where(a => a.Name.Contains(Search.Trim(), StringComparison.CurrentCultureIgnoreCase)
                          || a.Publisher.Contains(Search.Trim(), StringComparison.CurrentCultureIgnoreCase));
        q = Sort switch
        {
            AppSort.Size => q.OrderByDescending(a => a.Size ?? a.EstimatedBytes),
            AppSort.Date => q.OrderByDescending(a => a.InstallDate ?? DateTime.MinValue),
            _ => q.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
        };
        Visible = q.ToList();
        Raise(nameof(Visible));
    }

    async Task LoadLeftovers()
    {
        foreach (var l in Leftovers) l.PropertyChanged -= OnLeftoverChanged;
        Leftovers.Clear();
        var app = Selected;
        if (app == null) { Raise(nameof(LeftoverText)); return; }
        LeftoversLoading = true;
        Raise(nameof(LeftoverText));
        var others = all.ToList();
        var found = await Task.Run(() => Uninstaller.Leftovers(app, others));
        if (Selected != app) return;
        foreach (var l in found) { l.PropertyChanged += OnLeftoverChanged; Leftovers.Add(l); }
        LeftoversLoading = false;
        Raise(nameof(LeftoverText));
        Raise(nameof(LeftoverSelectedSize));
    }

    void OnLeftoverChanged(object? s, PropertyChangedEventArgs e) => Raise(nameof(LeftoverSelectedSize));

    public async Task UninstallSelected()
    {
        var app = Selected;
        if (app == null || Busy) return;
        int n = Leftovers.Count(l => l.Selected);
        var ok = Dialogs.Confirm(L("卸载「%@」？", app.Name),
            L("会先运行它自带的卸载程序。卸载完成后，勾选的 %@ 个残留文件（%@）移到回收站，需要时可以放回去。", n, Bytes.Format(LeftoverSelectedSize)),
            L("卸载"), destructive: true);
        if (!ok) return;
        Busy = true;
        cancelWait = false;
        BusyText = L("正在运行「%@」的卸载程序，请在它的窗口里完成卸载…", app.Name);
        try
        {
            System.Diagnostics.Process? p;
            try { p = Uninstaller.RunUninstaller(app); }
            catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223)
            {
                main.Show(L("已取消"));   // 在管理员权限的提示里点了「否」
                return;
            }
            if (p != null) await p.WaitForExitAsync();
            // 有的卸载程序会把自己复制到临时文件夹再运行, 原来的进程马上就退出了: 等注册表里的记录消失
            var until = DateTime.Now.AddMinutes(10);
            while (Uninstaller.StillInstalled(app) && DateTime.Now < until && !cancelWait)
            {
                BusyText = L("等待卸载程序完成…");
                await Task.Delay(1500);
            }
            if (Uninstaller.StillInstalled(app))
            {
                main.Report(L("「%@」还没有卸载（可能被取消了）", app.Name));
                return;
            }
            var items = Leftovers.Where(l => l.Selected && l.Paths.All(Fs.Exists)).ToList();
            var r = await Task.Run(() => Uninstaller.RemoveLeftovers(items));
            var id = main.AddRecord((app.Size ?? app.EstimatedBytes) + r.Freed, 1 + r.Done, [L("卸载 %@", app.Name)], r.Moves, []);
            var msg = L("已卸载「%@」", app.Name);
            if (r.Done > 0) msg += L("，残留文件 %@ 项已移到回收站", r.Done);
            if (r.Failures.Count > 0) msg += L("；%@ 项没能处理", r.Failures.Count);
            main.Report(msg, r.Moves.Count > 0 ? id : null, r.Failures);
            all.Remove(app);
            Selected = null;
            Filter();
            Raise(nameof(CountText)); Raise(nameof(RailText));
        }
        catch (Exception e)
        {
            main.Report(L("没能卸载「%@」", app.Name), null, [new Failure(app.Name, Safety.Reason(e))]);
        }
        finally
        {
            Busy = false;
        }
    }

    public void CancelWait() => cancelWait = true;

    public void OnUndo() { if (Loaded) _ = LoadLeftovers(); if (OrphansScanned) _ = ScanOrphans(); }

    // ---- 残留: 已经卸载的程序留下的文件夹、失效的快捷方式 ----

    public ObservableCollection<CleanItem> Orphans { get; } = [];
    bool orphansScanning, orphansScanned;
    public bool OrphansScanning { get => orphansScanning; private set { Set(ref orphansScanning, value); Raise(nameof(OrphanText)); } }
    public bool OrphansScanned { get => orphansScanned; private set { Set(ref orphansScanned, value); Raise(nameof(OrphanText)); } }
    public long OrphanSelectedSize => Orphans.Where(o => o.Selected).Sum(o => o.Size);
    public int OrphanSelectedCount => Orphans.Count(o => o.Selected);
    public string OrphanSelectedText => L("已选 %@ 项 · %@", OrphanSelectedCount, Bytes.Format(OrphanSelectedSize));
    public string OrphanText => OrphansScanning ? L("正在查找残留…")
        : !OrphansScanned ? "" : Orphans.Count == 0 ? L("没有找到残留")
        : L("找到 %@ 项（%@）。文件夹默认不勾选，请确认不再需要", Orphans.Count, Bytes.Format(Orphans.Sum(o => o.Size)));

    public async Task ScanOrphans()
    {
        if (OrphansScanning) return;
        if (!Loaded) await Load();
        OrphansScanning = true;
        var apps = all.ToList();
        var running = MemoryInfo.RunningProcessNames();
        var found = await Task.Run(() => global::Toolula.Tidy.Orphans.Scan(apps, running));
        foreach (var o in Orphans) o.PropertyChanged -= OnOrphanChanged;
        Orphans.Clear();
        foreach (var o in found) { o.PropertyChanged += OnOrphanChanged; Orphans.Add(o); }
        OrphansScanning = false;
        OrphansScanned = true;
        RaiseOrphans();
    }

    void OnOrphanChanged(object? s, PropertyChangedEventArgs e) => RaiseOrphans();

    void RaiseOrphans()
    {
        Raise(nameof(OrphanSelectedSize)); Raise(nameof(OrphanSelectedCount)); Raise(nameof(OrphanSelectedText)); Raise(nameof(OrphanText));
    }

    public async Task RemoveOrphans()
    {
        var items = Orphans.Where(o => o.Selected).ToList();
        if (items.Count == 0) return;
        var ok = Dialogs.Confirm(L("移除 %@ 项残留？", items.Count),
            L("会移到回收站（%@），需要时可以放回去。", Bytes.Format(items.Sum(i => i.Size))), L("移到回收站"), destructive: true);
        if (!ok) return;
        var r = await Task.Run(() => global::Toolula.Tidy.Orphans.Remove(items));
        var id = main.AddRecord(r.Freed, r.Done, [L("残留")], r.Moves, []);
        var msg = L("已把 %@ 项残留移到回收站", r.Done);
        if (r.Failures.Count > 0) msg += L("；%@ 项没能处理", r.Failures.Count);
        main.Report(msg, r.Moves.Count > 0 ? id : null, r.Failures);
        foreach (var i in items.Where(i => !i.Paths.Any(Fs.Exists))) { i.PropertyChanged -= OnOrphanChanged; Orphans.Remove(i); }
        RaiseOrphans();
    }

    // ---- 装了两份: 同一个程序在列表里出现好几次 ----

    public List<global::Toolula.Tidy.Orphans.TwiceGroup> Twice => global::Toolula.Tidy.Orphans.InstalledTwice(all);
    public string TwiceText => !Loaded ? "" : Twice.Count == 0 ? L("没有装了两份的程序") : L("%@ 个程序装了不止一份。通常留下版本最新的那一份", Twice.Count);

    /// <summary>卸载某一份 (运行它自带的卸载程序, 不清理残留: 另一份还在用)</summary>
    public async Task UninstallCopy(InstalledApp app)
    {
        if (Busy) return;
        var ok = Dialogs.Confirm(L("卸载「%@」？", $"{app.Name} {app.Version}".Trim()),
            L("会运行它自带的卸载程序。另一份还装着，所以不会清理它的设置和数据。"), L("卸载"), destructive: true);
        if (!ok) return;
        Busy = true;
        BusyText = L("正在运行「%@」的卸载程序，请在它的窗口里完成卸载…", app.Name);
        try
        {
            var p = Uninstaller.RunUninstaller(app);
            if (p != null) await p.WaitForExitAsync();
            var until = DateTime.Now.AddMinutes(10);
            while (Uninstaller.StillInstalled(app) && DateTime.Now < until && !cancelWait) await Task.Delay(1500);
            if (!Uninstaller.StillInstalled(app))
            {
                all.Remove(app);
                Filter();
                main.Show(L("已卸载「%@」", app.Name));
            }
            else main.Report(L("「%@」还没有卸载（可能被取消了）", app.Name));
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { main.Show(L("已取消")); }
        catch (Exception e) { main.Report(L("没能卸载「%@」", app.Name), null, [new Failure(app.Name, Safety.Reason(e))]); }
        finally
        {
            Busy = false;
            Raise(nameof(Twice)); Raise(nameof(TwiceText)); Raise(nameof(CountText)); Raise(nameof(RailText));
        }
    }
}

// MARK: 启动项

public sealed class StartupVm(MainVm main) : ObservableObject
{
    public ObservableCollection<StartupEntry> UserItems { get; } = [];
    public ObservableCollection<StartupEntry> MachineItems { get; } = [];
    bool loading, loaded, suppress;
    public bool Loading { get => loading; private set => Set(ref loading, value); }
    public bool Loaded { get => loaded; private set => Set(ref loaded, value); }
    public int EnabledCount => UserItems.Concat(MachineItems).Count(e => e.Enabled);
    public string CountText => Loaded ? EnabledCount.ToString(Loc.Culture) : "—";
    public string RailText => Loaded ? L("%@ 个开启", EnabledCount) : L("登录时");
    public bool HasUser => UserItems.Count > 0;
    public bool HasMachine => MachineItems.Count > 0;
    public bool IsEmpty => Loaded && UserItems.Count == 0 && MachineItems.Count == 0;

    public void LoadIfNeeded() { if (!Loaded && !Loading) _ = Load(); }

    public async Task Load()
    {
        Loading = true;
        var list = await Task.Run(global::Toolula.Tidy.Startup.List);
        foreach (var e in UserItems.Concat(MachineItems)) e.PropertyChanged -= OnEntryChanged;
        UserItems.Clear();
        MachineItems.Clear();
        foreach (var e in list)
        {
            e.PropertyChanged += OnEntryChanged;
            (e.ForAllUsers ? MachineItems : UserItems).Add(e);
        }
        Loading = false;
        Loaded = true;
        RaiseAll();
    }

    /// <summary>开关被点了: 开关直接改的是 Enabled, 这里写进系统; 失败时改回去</summary>
    void OnEntryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (suppress || e.PropertyName != nameof(StartupEntry.Enabled) || sender is not StartupEntry entry) return;
        _ = Toggle(entry, entry.Enabled);
    }

    async Task Toggle(StartupEntry entry, bool on)
    {
        entry.Busy = true;
        var err = await Task.Run(() => global::Toolula.Tidy.Startup.SetEnabled(entry, on));
        entry.Busy = false;
        if (err != null)
        {
            suppress = true;
            entry.Enabled = !on;
            suppress = false;
            main.Report(L("没能更改「%@」", entry.Name), null, [new Failure(entry.Name, err)]);
        }
        else
        {
            main.Show(on ? L("已打开「%@」", entry.Name) : L("已关掉「%@」，下次登录不会再自动运行", entry.Name));
        }
        Raise(nameof(EnabledCount)); Raise(nameof(CountText)); Raise(nameof(RailText));
    }

    public async Task Remove(StartupEntry entry)
    {
        if (!entry.CanRemove) return;
        var ok = Dialogs.Confirm(L("删除「%@」的启动项？", entry.Name),
            L("它要运行的程序已经不存在了。删除后可以在提示里撤销。"), L("删除"), destructive: true);
        if (!ok) return;
        var (moves, backups, error) = await Task.Run(() => global::Toolula.Tidy.Startup.Remove(entry));
        if (error != null)
        {
            main.Report(L("没能删除「%@」", entry.Name), null, [new Failure(entry.Name, error)]);
            return;
        }
        var id = main.AddRecord(0, 1, [L("启动项 %@", entry.Name)], moves, backups);
        main.Report(L("已删除「%@」的启动项", entry.Name), id);
        await Load();
    }

    public void OnUndo() { if (Loaded) _ = Load(); }

    public void Relocalize() { if (Loaded) _ = Load(); else RaiseAll(); }
}

// MARK: 重复文件

public sealed class DuplicatesVm(MainVm main) : ObservableObject
{
    public ObservableCollection<DupGroup> Groups { get; } = [];
    bool scanning, scanned, cleaning, suppress;
    public bool Scanning { get => scanning; private set { Set(ref scanning, value); RaiseState(); } }
    public bool Scanned { get => scanned; private set { Set(ref scanned, value); RaiseState(); } }
    public bool Cleaning { get => cleaning; private set { Set(ref cleaning, value); RaiseState(); } }

    public int MinSizeMB
    {
        get => main.Settings.DuplicateMinSizeMB;
        set
        {
            if (main.Settings.DuplicateMinSizeMB == value) return;
            main.Settings.DuplicateMinSizeMB = value;
            main.SaveSettings();
            Raise();
            if (Scanned) _ = Scan();
        }
    }

    public long Wasted => Groups.Sum(g => g.Wasted);
    public List<DupFile> SelectedFiles => Groups.SelectMany(g => g.Files.Where(f => f.Selected)).ToList();
    public string WastedText => Scanned ? Bytes.Format(Wasted) : "—";
    public string GroupsText => Scanned ? L("%@ 组重复", Groups.Count) : " ";
    public string RailText => Scanning ? L("扫描中") : !Scanned ? L("未扫描") : Wasted > 0 ? Bytes.Format(Wasted) : L("很干净");
    public string SelectedText => L("已选 %@ 个 · %@", SelectedFiles.Count, Bytes.Format(SelectedFiles.Sum(f => f.Size)));
    public bool ShowStart => !Scanned && !Scanning;
    public bool ShowSpinner => Scanning;
    public bool ShowClean => Scanned && !Scanning && Groups.Count == 0;
    public bool ShowList => !Scanning && Groups.Count > 0;
    public bool CanClean => SelectedFiles.Count > 0 && !Cleaning;
    public string ScanText => Scanned ? L("重新查找") : L("开始查找");

    void RaiseState()
    {
        foreach (var n in new[] { nameof(WastedText), nameof(GroupsText), nameof(RailText), nameof(SelectedText), nameof(ShowStart),
                                  nameof(ShowSpinner), nameof(ShowClean), nameof(ShowList), nameof(CanClean), nameof(ScanText) })
            Raise(n);
    }

    public async Task Scan()
    {
        if (Scanning) return;
        Scanning = true;
        long min = MinSizeMB * 1_000_000L;
        var groups = await Task.Run(() => Duplicates.Find(min));
        SetGroups(groups);
        Scanning = false;
        Scanned = true;
    }

    void SetGroups(List<DupGroup> groups)
    {
        foreach (var f in Groups.SelectMany(g => g.Files)) f.PropertyChanged -= OnFileChanged;
        Groups.Clear();
        foreach (var g in groups)
        {
            foreach (var f in g.Files) f.PropertyChanged += OnFileChanged;
            Groups.Add(g);
        }
        RaiseState();
    }

    /// <summary>每组至少要留一个不勾选</summary>
    void OnFileChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (suppress || e.PropertyName != nameof(DupFile.Selected) || sender is not DupFile f) return;
        var g = Groups.FirstOrDefault(x => x.Files.Contains(f));
        if (g != null && f.Selected && !g.KeepsOne)
        {
            suppress = true;
            f.Selected = false;
            suppress = false;
            main.Show(L("每组至少要留下一个文件"));
        }
        RaiseState();
    }

    public void SelectAllButOne()
    {
        suppress = true;
        foreach (var g in Groups)
            for (int i = 0; i < g.Files.Count; i++) g.Files[i].Selected = i > 0 && !g.Files[i].InProject;
        suppress = false;
        RaiseState();
    }

    public void SelectNone()
    {
        suppress = true;
        foreach (var f in Groups.SelectMany(g => g.Files)) f.Selected = false;
        suppress = false;
        RaiseState();
    }

    public async Task Clean()
    {
        // 最后再检查一次: 每组都留着至少一个
        var files = Groups.Where(g => g.KeepsOne).SelectMany(g => g.Files.Where(f => f.Selected)).ToList();
        if (files.Count == 0 || Cleaning) return;
        var ok = Dialogs.Confirm(L("把重复的文件移到回收站？"),
            L("共 %@ 个文件，%@。每组都会留下一份，需要时可以从回收站放回去。", files.Count, Bytes.Format(files.Sum(f => f.Size))),
            L("移到回收站"), destructive: true);
        if (!ok) return;
        Cleaning = true;
        var r = await Task.Run(() =>
        {
            var res = new Cleaner.Result();
            foreach (var f in files)
            {
                try
                {
                    if (!Safety.IsUserFile(f.Path)) throw new TidyException(L("不在允许清理的位置：%@", f.Path));
                    var to = RecycleBin.Recycle(f.Path);
                    if (to != null) res.Moves.Add(new Move(f.Path, to));
                    res.Freed += f.Size;
                    res.Done++;
                }
                catch (Exception e) { res.Failures.Add(e is TidyException t ? new Failure(f.Path, t.Message) : Failure.From(f.Path, e)); }
            }
            return res;
        });
        Cleaning = false;
        var done = new HashSet<string>(r.Moves.Select(m => m.From), Fs.PathComparer);
        var remaining = Groups.Select(g => new DupGroup { Id = g.Id, Files = g.Files.Where(f => !done.Contains(f.Path) && Fs.Exists(f.Path)).ToList() })
                              .Where(g => g.Files.Count > 1).ToList();
        SetGroups(remaining);
        Guid? id = r.Done > 0 ? main.AddRecord(r.Freed, r.Done, [L("重复文件")], r.Moves, []) : null;
        var msg = L("已把 %@ 个重复文件移到回收站，%@", r.Done, Bytes.Format(r.Freed));
        if (r.Failures.Count > 0) msg += L("；%@ 项没能处理", r.Failures.Count);
        main.Report(msg, r.Moves.Count > 0 ? id : null, r.Failures);
    }

    public void OnUndo() { if (Scanned) _ = Scan(); }
}

// MARK: 空间地图

public sealed class SpaceVm(MainVm main) : ObservableObject
{
    public ObservableCollection<string> Trail { get; } = [];
    List<MapNode> nodes = [];
    public List<MapNode> Nodes { get => nodes; private set { nodes = value; Raise(); Raise(nameof(TotalText)); } }
    bool loading;
    public bool Loading { get => loading; private set => Set(ref loading, value); }
    readonly Dictionary<string, List<MapNode>> cache = new(Fs.PathComparer);
    readonly HashSet<string> prefetched = new(Fs.PathComparer);

    public string Current => Trail.Count > 0 ? Trail[^1] : Env.UserProfile;
    public string TotalText => Loading && Nodes.Count == 0 ? "—" : Bytes.Format(Nodes.Sum(n => n.Size));
    /// <summary>正在看的这个盘还剩多少 (看 E 盘时显示 E 盘的)</summary>
    public string FreeText =>
        (main.Disks.Select(r => r.Disk).FirstOrDefault(d => d.Root.Length > 0 && Fs.SamePath(d.Root, Path.GetPathRoot(Current) ?? "")) ?? main.Disk) is { } d
            ? L("%@ 还剩 %@", d.Name, Bytes.Format(d.Free)) : " ";

    /// <summary>可以选的起点: 个人文件夹和每个硬盘</summary>
    public List<(string Name, string Path)> Roots()
    {
        var list = new List<(string, string)> { (L("个人文件夹"), Env.UserProfile) };
        if (OperatingSystem.IsWindows() && !Env.IsFake)
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                try { if (d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable) list.Add((d.Name.TrimEnd('\\') + (d.VolumeLabel.Length > 0 ? $" {d.VolumeLabel}" : ""), d.RootDirectory.FullName)); }
                catch (Exception) { }
            }
        }
        return list;
    }

    public string NameOf(string path) =>
        Fs.SamePath(path, Env.UserProfile) ? L("个人文件夹") : Path.GetFileName(path.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : path;

    public void Start() { if (Trail.Count == 0) SetRoot(Env.UserProfile); }

    public void SetRoot(string path)
    {
        Trail.Clear();
        Trail.Add(path);
        _ = Load(path);
    }

    public void Open(MapNode n)
    {
        if (!n.IsDir || n.Others > 0) return;
        Trail.Add(n.Path);
        _ = Load(n.Path);
    }

    public void Back(int index)
    {
        if (index < 0 || index >= Trail.Count - 1) return;
        while (Trail.Count > index + 1) Trail.RemoveAt(Trail.Count - 1);
        _ = Load(Current);
    }

    public void Refresh()
    {
        cache.Clear();
        prefetched.Clear();
        _ = Load(Current);
    }

    async Task Load(string path)
    {
        Raise(nameof(Current));
        Raise(nameof(FreeText));
        if (cache.TryGetValue(path, out var c))
        {
            Loading = false;
            Nodes = c;
            Prefetch(path);
            return;
        }
        Loading = true;
        Nodes = [];
        var (list, next) = await Task.Run(() => DiskMap.TwoLevels(path));
        cache[path] = list;
        foreach (var (k, v) in next) cache.TryAdd(k, v);
        if (!Fs.SamePath(Current, path)) return;   // 已经点到别处了
        Nodes = list;
        Loading = false;
    }

    /// <summary>显示的是缓存里的一层时, 在后台把它的下一层也准备好</summary>
    void Prefetch(string path)
    {
        if (!prefetched.Add(path)) return;
        var dirs = (cache.GetValueOrDefault(path) ?? []).Where(n => n.IsDir && !cache.ContainsKey(n.Path)).Take(12).Select(n => n.Path).ToList();
        if (dirs.Count == 0) return;
        _ = Task.Run(() => dirs.Select(d => (d, DiskMap.Children(d))).ToList()).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully) foreach (var (d, list) in t.Result) cache.TryAdd(d, list);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>可以从空间地图里直接移到回收站的: 和「大文件」一样, 只限个人文件夹里你自己的文件</summary>
    public bool CanTrash(MapNode n) => n.Others == 0 && n.Path.Length > 0 && Safety.IsUserFile(n.Path);

    public async Task Trash(MapNode n)
    {
        if (!CanTrash(n)) return;
        var ok = Dialogs.Confirm(L("把「%@」移到回收站？", n.Name), L("%@，需要时可以从回收站放回去。", Bytes.Format(n.Size)),
                                 L("移到回收站"), destructive: true);
        if (!ok) return;
        try
        {
            var to = await Task.Run(() => RecycleBin.Recycle(n.Path));
            cache.Clear();
            prefetched.Clear();
            Nodes = Nodes.Where(x => x.Path != n.Path).ToList();
            var id = main.AddRecord(n.Size, 1, [L("空间地图")], to != null ? [new Move(n.Path, to)] : [], []);
            main.Report(L("已把「%@」移到回收站，%@", n.Name, Bytes.Format(n.Size)), to != null ? id : null);
        }
        catch (Exception e)
        {
            main.Report(L("没能处理「%@」", n.Name), null, [Failure.From(n.Path, e)]);
        }
    }

    public void OnUndo() { if (Trail.Count > 0) Refresh(); }

    public void Relocalize() { RaiseAll(); if (Trail.Count > 0) Refresh(); }
}

// MARK: 内存

public sealed class MemoryVm(MainVm main) : ObservableObject
{
    public List<double> LoadHistory { get; } = [];
    List<ProcessGroup> groups = [];
    public List<ProcessGroup> Groups { get => groups; private set { groups = value; Raise(); } }
    int ticks;

    public MemorySnapshot Snap => main.Mem;
    public string PressureTitle => Snap.Pressure.Title();
    public string PressureDesc => Snap.Pressure switch
    {
        Pressure.Normal => L("内存够用。Windows 会把空闲的内存拿来做缓存，用得多不代表不够。"),
        Pressure.Elevated => L("内存用得比较多。可以退出暂时不用的程序。"),
        _ => L("内存紧张，系统会变慢。建议退出占用多的程序。"),
    };
    public string UsedText => L("已用 %@", Bytes.Format(Snap.Used));
    public string AvailText => L("可用 %@", Bytes.Format(Snap.Available));
    public string TotalText => L("共 %@", Bytes.Format(Snap.Total));
    public string LoadText => $"{Snap.LoadPercent}%";
    public string CommitText => L("已提交 %@ / %@（含虚拟内存）", Bytes.Format(Snap.CommitUsed), Bytes.Format(Snap.CommitLimit));
    public double UsedFraction => Snap.UsedFraction;
    public string RailText => L("压力%@", PressureTitle);
    public string MonitorRailText => $"CPU {CpuText}";

    // ---- 系统监控 (CPU、磁盘、网络、GPU、电池、处理器速度、麦克风 / 摄像头、高负载进程、AI 编程助手用量) ----

    readonly SystemMonitor monitor = new();
    public NetSpeed Net { get; } = new();
    readonly AgentUsage agents = new();
    public List<double> CpuHistory { get; } = [];
    public List<double> NetHistory { get; } = [];
    public List<double> DiskHistory { get; } = [];
    public double Cpu => monitor.Cpu;
    public string CpuText => $"{Math.Round(monitor.Cpu * 100)}%";
    public string CpuSub => L("%@ 个逻辑处理器", Environment.ProcessorCount);
    public string DiskReadText => L("读 %@", NetSpeed.Short(monitor.DiskReadPerSecond));
    public string DiskWriteText => L("写 %@", NetSpeed.Short(monitor.DiskWritePerSecond));
    public string NetDownText => L("下载 %@", NetSpeed.Short(Net.DownPerSecond));
    public string NetUpText => L("上传 %@", NetSpeed.Short(Net.UpPerSecond));
    public bool HasGpu => monitor.Gpu != null;
    public double GpuValue => monitor.Gpu ?? 0;
    public string GpuText => monitor.Gpu is double g ? $"{Math.Round(g * 100)}%" : "—";
    public string GpuSub => monitor.GpuMemory is long m && m > 0 ? L("显存 %@", Bytes.Format(m)) : L("显卡占用");
    BatteryInfo? battery;
    CpuSpeed? speed;
    PrivacyStatus privacy = PrivacyStatus.None;
    public bool HasBattery => battery != null;
    public string BatteryTitle => battery?.Title ?? L("没有电池（台式机）");
    public string BatterySub => battery?.Sub ?? "";
    public double BatteryValue => (battery?.Percent ?? 0) / 100.0;
    public string SpeedTitle => speed?.Title ?? L("处理器状态");
    public string SpeedDetail => speed?.Detail ?? L("读不到处理器速度");
    public bool Throttled => speed?.Throttled == true;
    public PrivacyStatus Privacy => privacy;
    public string PrivacyText => privacy.Summary;
    public string PrivacyApps => string.Join(L("、"), privacy.Microphone.Concat(privacy.Camera).Distinct());
    public bool PrivacyInUse => privacy.MicInUse || privacy.CamInUse;
    List<CpuRow> cpuRows = [];
    public List<CpuRow> CpuRows { get => cpuRows; private set { cpuRows = value; Raise(); } }
    AgentSnapshot agentSnap = AgentSnapshot.Empty;
    List<AgentRow> agentRows = [];
    public List<AgentRow> AgentRows => agentRows;
    public bool HasAgents => agentSnap.Detected;
    public string AgentTotal => L("5 小时 %@ · 今天 %@ tokens", AgentUsage.Compact(agentSnap.Last5h.All), AgentUsage.Compact(agentSnap.Today.All));
    List<DiskHealth> diskHealth = [];
    public List<DiskHealth> DiskHealthList => diskHealth;
    public bool HasDiskHealth => diskHealth.Count > 0;
    public event Action? Sampled;

    static void Push(List<double> list, double v) { list.Add(v); if (list.Count > 60) list.RemoveAt(0); }

    /// <summary>每 2 秒一次. 在监控页面时每 4 秒刷新一次进程列表</summary>
    public void Tick(bool visible, bool trayOpen = false)
    {
        LoadHistory.Add(Snap.LoadPercent);
        if (LoadHistory.Count > 60) LoadHistory.RemoveAt(0);
        bool live = visible || trayOpen;
        try { monitor.Sample(processes: live && ticks % 2 == 0); } catch (Exception) { }
        Net.Sample();
        Push(CpuHistory, monitor.Cpu);
        Push(NetHistory, Net.DownPerSecond + Net.UpPerSecond);
        Push(DiskHistory, monitor.DiskReadPerSecond + monitor.DiskWritePerSecond);
        if (live && ticks % 2 == 0) CpuRows = monitor.TopCpu.Select(g => new CpuRow(g)).ToList();
        if (ticks % 5 == 0 && !slowBusy) _ = SampleSlow();
        if (live && ticks % 15 == 0 && main.Settings.ShowAgentUsage) _ = RefreshAgents();
        RaiseAll();
        Sampled?.Invoke();
        if (visible && ticks % 2 == 0) _ = RefreshGroups();
        ticks++;
    }

    bool slowBusy;

    /// <summary>电池 (WMI)、处理器速度、麦克风 / 摄像头: 读得慢, 放到后台</summary>
    async Task SampleSlow()
    {
        slowBusy = true;
        try
        {
            var (b, sp, pr) = await Task.Run(() => (SystemMonitor.Battery(), SystemMonitor.Speed(), SystemMonitor.Privacy()));
            battery = b; speed = sp; privacy = pr;
            RaiseAll();
        }
        catch (Exception) { }
        finally { slowBusy = false; }
    }

    bool agentsBusy;
    public async Task RefreshAgents()
    {
        if (agentsBusy) return;
        agentsBusy = true;
        try
        {
            agentSnap = await Task.Run(() => agents.Scan());
            agentRows = agentSnap.Agents.Select(a => new AgentRow(a, agentSnap.ScannedAt)).ToList();
        }
        catch (Exception) { }
        finally { agentsBusy = false; }
        Raise(nameof(AgentRows)); Raise(nameof(HasAgents)); Raise(nameof(AgentTotal));
    }

    public async Task RefreshDiskHealth()
    {
        diskHealth = await Task.Run(DiskHealth.Read);
        Raise(nameof(DiskHealthList)); Raise(nameof(HasDiskHealth));
    }

    public async Task QuitCpu(CpuGroup g, bool force)
    {
        var pg = new ProcessGroup { Key = g.Key, Name = g.Name, ExePath = g.ExePath, Bytes = g.Bytes, HasWindow = true };
        pg.Pids.AddRange(g.Pids);
        await Quit(pg, force);
    }

    public async Task RefreshGroups()
    {
        Groups = await Task.Run(() => MemoryInfo.TopGroups(14));
    }

    public async Task Quit(ProcessGroup g, bool force)
    {
        if (force)
        {
            var ok = Dialogs.Confirm(L("强制结束「%@」？", g.Name), L("没有保存的内容会丢失。"), L("强制结束"), destructive: true);
            if (!ok) return;
        }
        var err = await Task.Run(() => MemoryInfo.Quit(g, force));
        if (err != null) main.Report(L("没能结束「%@」", g.Name), null, [new Failure(g.Name, err)]);
        else main.Show(force ? L("已结束「%@」", g.Name) : L("已请求「%@」退出", g.Name));
        await Task.Delay(800);
        await RefreshGroups();
    }
}
