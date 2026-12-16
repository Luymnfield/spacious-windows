using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Threading;
using static Toolula.Tidy.App.Ui;

namespace Toolula.Tidy.App;

public enum Section { Home, Clean, Uninstall, Startup, Duplicates, Space, Maintenance, Memory, Utilities, Recovery }

/// <summary>一个清理类别的状态</summary>
public sealed class CategoryVm(CategoryKind kind) : ObservableObject
{
    public CategoryKind Kind { get; } = kind;
    public ObservableCollection<CleanItem> Items { get; } = [];

    bool isCurrent;
    /// <summary>清理页面左边列表里选中的那个</summary>
    public bool IsCurrent { get => isCurrent; set => Set(ref isCurrent, value); }

    bool scanning, scanned;
    string? error;
    public bool Scanning { get => scanning; set { if (Set(ref scanning, value)) RaiseState(); } }
    public bool Scanned { get => scanned; set { if (Set(ref scanned, value)) RaiseState(); } }
    public string? Error { get => error; set { if (Set(ref error, value)) RaiseState(); } }

    public long Total { get; private set; }
    public long SelectedSize { get; private set; }
    public int SelectedCount { get; private set; }

    public string Title => Kind.Title();
    public string ShortTitle => Kind.ShortTitle();
    int hiddenCount;
    /// <summary>隐藏了几项 (以后扫描不再显示)</summary>
    public int HiddenCount { get => hiddenCount; set { if (Set(ref hiddenCount, value)) RaiseState(); } }
    public string HiddenText => L("显示 %@ 个隐藏的项目", HiddenCount);
    public bool HasHidden => HiddenCount > 0;
    /// <summary>项目、系统数据: 可以「选中很久没动过的」</summary>
    public bool CanSelectIdle => Kind is CategoryKind.Projects or CategoryKind.SystemData or CategoryKind.Installers && Items.Any(i => i.IdleDays != null);
    public long SafeSize => Items.Where(i => i.Safe).Sum(i => i.Size);
    public string Glyph => Kind.Glyph();
    public string Desc => Kind.Desc();
    public string Notice => Kind.Notice();
    public bool IsWarning => Kind == CategoryKind.RecycleBin || Kind.IsUserData();
    public string ModeHint => Kind == CategoryKind.SystemData && Items.Any(i => i.Command != null) ? L("带「命令」标记的项会运行它自己的清理命令，不能撤销") : "";
    public string NoticeGlyph => IsWarning ? "" : "";
    public string TotalText => Scanned ? Bytes.Format(Total) : "—";
    public string CountText => Scanned ? L("共 %@ 项", Items.Count) : " ";
    public string ListText => Scanning ? L("扫描中") : Error != null ? L("需要授权") : !Scanned ? L("未扫描") : Total > 0 ? Bytes.Format(Total) : L("很干净");
    public bool ListDim => !Scanned || Total == 0;
    public bool ShowSpinner => Scanning && Items.Count == 0;
    public bool ShowClean => Scanned && !Scanning && Items.Count == 0 && Error == null;
    public bool ShowError => Error != null && !Scanning;
    public bool ShowList => Items.Count > 0;
    public bool ShowFooter => Items.Count > 0;
    public string ScanningText => Kind is CategoryKind.LargeFiles or CategoryKind.Projects or CategoryKind.SystemData ? L("正在查找，文件多时需要一两分钟…") : L("正在扫描…");
    public string SelectedText => L("已选 %@ 项 · %@", SelectedCount, Bytes.Format(SelectedSize));
    public string SelectAllText => SelectedCount == Items.Count && Items.Count > 0 ? L("全不选") : L("全选");
    public string CleanText => Kind == CategoryKind.RecycleBin ? L("清空所选") : L("清理所选");
    public bool IsLargeFiles => Kind == CategoryKind.LargeFiles;
    public bool IsDownloads => Kind == CategoryKind.Downloads;
    /// <summary>主页卡片右边</summary>
    public string CardText => Scanning ? L("扫描中…") : Error != null ? L("需要授权") : !Scanned ? L("未扫描") : Total > 0 ? Bytes.Format(Total) : L("很干净");
    public string CardSub => Scanned && Total > 0 && SelectedSize != Total ? (SelectedSize == 0 ? L("未勾选") : L("已选 %@", Bytes.Format(SelectedSize))) : "";

    public void SetItems(List<CleanItem> items)
    {
        foreach (var i in Items) i.PropertyChanged -= OnItemChanged;
        Items.Clear();
        foreach (var i in items)
        {
            i.PropertyChanged += OnItemChanged;
            Items.Add(i);
        }
        Recount();
    }

    void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CleanItem.Selected)) Recount();
    }

    public void SelectAll(bool on)
    {
        foreach (var i in Items) i.PropertyChanged -= OnItemChanged;
        foreach (var i in Items) i.Selected = on;
        foreach (var i in Items) i.PropertyChanged += OnItemChanged;
        Recount();
    }

    public void SelectWhere(Func<CleanItem, bool> pick)
    {
        foreach (var i in Items) i.PropertyChanged -= OnItemChanged;
        foreach (var i in Items) i.Selected = pick(i);
        foreach (var i in Items) i.PropertyChanged += OnItemChanged;
        Recount();
    }

    void Recount()
    {
        Total = Items.Sum(i => i.Size);
        SelectedSize = Items.Where(i => i.Selected).Sum(i => i.Size);
        SelectedCount = Items.Count(i => i.Selected);
        RaiseState();
        MainVm.Instance?.RaiseTotals();
    }

    void RaiseState() => RaiseAll();
}

public sealed class HistoryRow(CleanRecord r)
{
    public CleanRecord Record { get; } = r;
    public string Text => string.Join(L("、"), Record.Kinds);
    public string BytesText => Bytes.Format(Record.Bytes);
    public string DateText => Record.Date.ToString("d", Loc.Culture);
    public bool CanUndo => Record.CanUndo;
    public bool Undone => Record.Undone;
}

/// <summary>整个程序的状态 (左侧栏、主页、清理页面、提示条)</summary>
public sealed class MainVm : ObservableObject
{
    public static MainVm? Instance { get; private set; }

    public Settings Settings { get; }
    public Dictionary<CategoryKind, CategoryVm> Cats { get; }
    public List<CategoryVm> CatList { get; }
    public ObservableCollection<HistoryRow> HistoryRows { get; } = [];
    List<CleanRecord> history;

    public UninstallVm Uninstall { get; }
    public StartupVm Startup { get; }
    public DuplicatesVm Dups { get; }
    public SpaceVm Space { get; }
    public MemoryVm Memory { get; }
    public MaintenanceVm Maint { get; }
    public UtilitiesVm Utilities { get; }

    readonly DispatcherTimer timer;

    public MainVm()
    {
        Instance = this;
        Settings = Settings.Load();
        Vault.Enabled = Settings.KeepEmptiedBin;
        Cats = Categories.All.ToDictionary(k => k, k => new CategoryVm(k));
        CatList = [.. Cats.Values];
        Cats[category].IsCurrent = true;
        history = History.Load();
        RefreshHistory();
        Uninstall = new UninstallVm(this);
        Startup = new StartupVm(this);
        Dups = new DuplicatesVm(this);
        Space = new SpaceVm(this);
        Memory = new MemoryVm(this);
        Maint = new MaintenanceVm(this);
        Utilities = new UtilitiesVm(this);
        ScanHistory.Shared.SetEnabled(Settings.RememberChanges);
        ProjectJunk.IncludeOtherDrives = Settings.ExternalProjects;
        foreach (var c in CatList) c.HiddenCount = HiddenIds(c.Kind).Count;
        Machine = SystemInfo.Read();
        Disk = SystemInfo.SystemDisk();
        Disks = Disk != null ? [new DiskRow(Disk)] : [];
        _ = RefreshDisks();
        Mem = MemoryInfo.Read();
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        int ticks = 0;
        timer.Tick += (_, _) =>
        {
            Mem = MemoryInfo.Read();
            Memory.Tick(Page == Section.Memory, TrayOpen);
            if (++ticks % 15 == 0) _ = RefreshDisks();
            if (ticks % 10800 == 45) WeeklyTick();   // 打开 90 秒后看一次, 之后每 6 小时
            Raise(nameof(Mem));
            Raise(nameof(PressureText));
            Raise(nameof(MemText));
        };
        timer.Start();
    }

    // MARK: 页面

    Section page = Section.Home;
    CategoryKind category = CategoryKind.AppCaches;

    public Section Page
    {
        get => page;
        set
        {
            if (!Set(ref page, value)) return;
            if (value == Section.Clean && !Current.Scanned && !Current.Scanning) _ = Scan([category]);
            PageChanged?.Invoke();
        }
    }

    public event Action? PageChanged;

    /// <summary>托盘面板开着 (监控数据也要更新)</summary>
    public bool TrayOpen { get; set; }

    /// <summary>上次打开的清理类别 (左侧栏「清理」回到这里)</summary>
    public void ShowClean() => ShowCategory(category);

    public CategoryKind Category
    {
        get => category;
        set
        {
            Set(ref category, value);
            foreach (var c in CatList) c.IsCurrent = c.Kind == value;
            Raise(nameof(Current));
            if (!Current.Scanned && !Current.Scanning) _ = Scan([value]);
        }
    }

    public CategoryVm Current => Cats[category];

    public void ShowCategory(CategoryKind k)
    {
        Category = k;
        Page = Section.Clean;
        PageChanged?.Invoke();
    }

    // MARK: 电脑信息

    MachineInfo machine = null!;
    DiskUsage? disk;
    MemorySnapshot mem = null!;
    public MachineInfo Machine { get => machine; private set => Set(ref machine, value); }
    public DiskUsage? Disk
    {
        get => disk;
        private set { if (Set(ref disk, value)) { Raise(nameof(DiskText)); Raise(nameof(DiskFreeText)); } }
    }
    public MemorySnapshot Mem { get => mem; private set => Set(ref mem, value); }
    public string MachineTitle => $"{Machine.Model} · {Machine.MemoryText}";
    public string MachineSub => string.Join(" · ", new[] { Machine.Cpu, Machine.Cores }.Where(s => s.Length > 0));
    public string MachineOs => string.Join(" · ", new[] { Machine.Os, Machine.Gpu }.Where(s => s.Length > 0));
    public string DiskText => Disk == null ? "" : L("%@ 可用，共 %@", Bytes.Format(Disk.Free), Bytes.Format(Disk.Total));
    public string DiskFreeText => Disk == null ? "" : L("剩 %@", Bytes.Format(Disk.Free));
    /// <summary>侧栏硬盘卡片</summary>
    public string DiskFreeBig => Disk == null ? "—" : Bytes.Format(Disk.Free);
    public string DiskTotalText => Disk == null ? "" : L("可用 · 共 %@", Bytes.Format(Disk.Total));
    public string DiskUsedText => Disk == null ? "" : $"{Math.Round(Disk.UsedFraction * 100)}%";
    public string MachineLine => string.Join(" · ", new[] { Machine.ShortCpu, Machine.MemoryText }.Where(x => !string.IsNullOrEmpty(x)));
    public string MemText => L("已用 %@ / %@", Bytes.Format(Mem.Used), Bytes.Format(Mem.Total));
    public string PressureText => L("内存压力：%@", Mem.Pressure.Title());

    // MARK: 所有硬盘

    List<DiskRow> disks = [];
    /// <summary>所有硬盘 (主页卡片): 系统盘在最前面</summary>
    public List<DiskRow> Disks { get => disks; private set => Set(ref disks, value); }

    /// <summary>在后台读 (睡着的机械硬盘、U 盘可能要等一下才回应, 不卡界面)</summary>
    public async Task RefreshDisks()
    {
        var all = await Task.Run(SystemInfo.AllDisks);
        if (all.Count == 0) return;
        Disk = all[0];
        Disks = all.Select(d => new DiskRow(d)).ToList();
        CheckLowSpace();
        Raise(nameof(DiskUsedText)); Raise(nameof(DiskTotalText));
    }

    /// <summary>打开某个盘 (或文件夹) 的空间地图</summary>
    public void OpenSpace(string root)
    {
        Space.SetRoot(root);
        Page = Section.Space;
    }

    // MARK: 整理内存 (悬浮窗和内存页共用)

    bool freeing;
    public bool Freeing { get => freeing; private set => Set(ref freeing, value); }

    /// <summary>让后台程序交还暂时不用的内存. 正在整理时再点没有反应 (返回 null)</summary>
    public async Task<TrimResult?> FreeMemory()
    {
        if (Freeing) return null;
        Freeing = true;
        try
        {
            var r = await Task.Run(MemoryInfo.Trim);
            Mem = r.After;
            Memory.Tick(false);
            Raise(nameof(PressureText));
            Raise(nameof(MemText));
            return r;
        }
        finally { Freeing = false; }
    }

    /// <summary>腾出不到 32 MB 就说「已经很宽裕」, 不夸大效果</summary>
    public static string FreedText(TrimResult r) =>
        r.Freed < 32L * 1024 * 1024 ? L("内存已经很宽裕了") : L("腾出了 %@ 内存", Bytes.Format(r.Freed));

    public void ReloadMachine()
    {
        Machine = SystemInfo.Read();
        Raise(nameof(MachineTitle)); Raise(nameof(MachineSub)); Raise(nameof(MachineOs));
    }

    // MARK: 合计

    public long JunkTotal => CatList.Where(c => !c.Kind.IsUserData()).Sum(c => c.Total);
    // 主页的三档: 放心删 / 看一眼再删 / 你自己的文件
    public long SafeTotal => CatList.Where(c => !c.Kind.IsYours()).Sum(c => c.Items.Where(i => i.Safe).Sum(i => i.Size));
    public long ReviewTotal => CatList.Where(c => !c.Kind.IsYours()).Sum(c => c.Items.Where(i => !i.Safe).Sum(i => i.Size));
    public long YourTotal => CatList.Where(c => c.Kind.IsYours()).Sum(c => c.Total);
    public string HeroText => AnyScanned ? Bytes.Format(SafeTotal + ReviewTotal) : "—";
    public string HeroLabel => AnyScanned ? L("可以腾出") : L("还没有扫描");
    public string SafeText => AnyScanned ? Bytes.Format(SafeTotal) : "—";
    public string ReviewText => AnyScanned ? Bytes.Format(ReviewTotal) : "—";
    public string YourText => AnyScanned ? Bytes.Format(YourTotal) : "—";
    public string CleanButtonText => Cleaning ? L("正在清理…") : SelectedTotal > 0 ? L("清理 %@", Bytes.Format(SelectedTotal)) : L("清理所选");
    /// <summary>和上周比 (「记住变化」打开、有一周前的记录时)</summary>
    public string WeeklyText => ScanHistory.Shared.WeeklyGrowth() is long g && Math.Abs(g) >= 500_000_000
        ? (g > 0 ? L("比上周多 %@", Bytes.Format(g)) : L("比上周少 %@", Bytes.Format(-g))) : "";
    public bool WeeklyUp => ScanHistory.Shared.WeeklyGrowth() is > 0;
    /// <summary>「看一眼再删」最多的类别</summary>
    public CategoryKind BiggestReviewKind => CatList.Where(c => !c.Kind.IsYours())
        .OrderByDescending(c => c.Items.Where(i => !i.Safe).Sum(i => i.Size)).Select(c => c.Kind).FirstOrDefault(CategoryKind.SystemData);
    public string HeaderStatus => IsScanning ? L("正在扫描 %@…", CatList.First(c => c.Scanning).Title)
        : LastScan is { } d ? L("上次扫描 %@", d.ToString("t", Loc.Culture)) : L("先扫描给你看，确认了才清理，默认移到回收站");
    public long SelectedTotal => CatList.Sum(c => c.SelectedSize);
    public int SelectedCount => CatList.Sum(c => c.SelectedCount);
    public bool IsScanning => CatList.Any(c => c.Scanning);
    public bool AnyScanned => CatList.Any(c => c.Scanned);
    public string JunkText => Bytes.Format(JunkTotal);
    public string ScanTitle => IsScanning ? L("正在扫描 %@…", CatList.First(c => c.Scanning).Title) : L("可清理");
    public string SelectionText => SelectedCount > 0 ? L("已勾选 %@ 项，共 %@", SelectedCount, Bytes.Format(SelectedTotal))
                                 : AnyScanned && !IsScanning ? L("没有勾选要清理的项目") : " ";
    public string StatusText => IsScanning ? L("正在扫描…") : LastScan is { } d ? L("上次扫描 %@", d.ToString("t", Loc.Culture)) : L("准备就绪");
    public string RailCleanText => IsScanning ? L("扫描中") : !AnyScanned ? L("未扫描") : JunkTotal > 0 ? Bytes.Format(JunkTotal) : L("很干净");
    public bool CanCleanAll => SelectedCount > 0 && !Cleaning && !IsScanning;
    public string TotalCleanedText => history.Sum(h => h.Bytes) is > 0 and var t ? L("累计 %@", Bytes.Format(t)) : "";
    public bool HasHistory => HistoryRows.Count > 0;

    DateTime? lastScan;
    public DateTime? LastScan { get => lastScan; private set => Set(ref lastScan, value); }

    bool cleaning;
    public bool Cleaning { get => cleaning; private set { if (Set(ref cleaning, value)) RaiseTotals(); } }

    public event Action? TotalsChanged;

    public void RaiseTotals()
    {
        TotalsChanged?.Invoke();
        foreach (var n in new[] { nameof(JunkTotal), nameof(SelectedTotal), nameof(SelectedCount), nameof(IsScanning), nameof(AnyScanned),
                                  nameof(JunkText), nameof(ScanTitle), nameof(SelectionText), nameof(StatusText), nameof(RailCleanText),
                                  nameof(CanCleanAll), nameof(SafeTotal), nameof(ReviewTotal), nameof(YourTotal), nameof(HeroText),
                                  nameof(HeroLabel), nameof(SafeText), nameof(ReviewText), nameof(YourText), nameof(CleanButtonText),
                                  nameof(WeeklyText), nameof(WeeklyUp), nameof(HeaderStatus) })
            Raise(n);
    }

    // MARK: 扫描

    ScanContext Context() => new(MemoryInfo.RunningProcessNames(), Settings.LargeThresholdMB * 1_000_000L, Settings.DownloadsDays, Settings.ExternalProjects);

    public async Task Scan(IEnumerable<CategoryKind> kinds)
    {
        var ctx = Context();
        var tasks = new List<Task>();
        foreach (var k in kinds.Distinct())
        {
            var c = Cats[k];
            if (c.Scanning) continue;
            c.Scanning = true;
            RaiseTotals();
            tasks.Add(Task.Run(() => Scanner.Scan(k, ctx)).ContinueWith(t =>
            {
                c.Error = t.IsFaulted ? Safety.Reason(t.Exception!.GetBaseException()) : t.Result.Error;
                var found = t.IsFaulted ? [] : t.Result.Items;
                var hidden = HiddenIds(k);
                var items = found.Where(i => !hidden.Contains(i.Id)).ToList();
                c.HiddenCount = found.Count - items.Count;
                ScanHistory.Shared.Annotate(k, items);
                if (!t.IsFaulted && c.Error == null) ScanHistory.Shared.Record(k, items);
                c.SetItems(items);
                c.Scanned = true;
                c.Scanning = false;
                if (!IsScanning) LastScan = DateTime.Now;
                RaiseTotals();
            }, TaskScheduler.FromCurrentSynchronizationContext()));
        }
        await Task.WhenAll(tasks);
    }

    public Task ScanFull() => Scan(Categories.Full);

    // MARK: 清理

    /// <summary>是否永久删除: 回收站总是永久; 你自己的文件永远只移到回收站</summary>
    public bool Permanent(CategoryKind k) => k == CategoryKind.RecycleBin || (Settings.DeleteDirectly && !k.IsUserData());

    public async Task RequestClean(IEnumerable<CategoryKind> kinds)
    {
        var ks = kinds.Where(k => Cats[k].SelectedCount > 0).ToList();
        if (ks.Count == 0 || Cleaning) return;
        var items = ks.SelectMany(k => Cats[k].Items.Where(i => i.Selected)).ToList();
        var soft = ks.Where(k => !Permanent(k)).ToList();
        var perm = ks.Where(Permanent).ToList();
        var lines = new List<string> { L("共 %@ 项，%@", items.Count, Bytes.Format(items.Sum(i => i.Size))) };
        if (soft.Count > 0) lines.Add(L("移到回收站：%@", string.Join(L("、"), soft.Select(k => k.Title()))));
        if (perm.Count > 0) lines.Add(L("永久删除（无法恢复）：%@", string.Join(L("、"), perm.Select(k => k.Title()))));
        var cmds = items.Where(i => i.Command != null).Select(i => i.Command!).ToList();
        if (cmds.Count > 0) lines.Add(L("会运行这些命令（不能撤销）：") + "\n" + string.Join("\n", cmds.Select(c => "  " + c.Text)));
        var ok = Dialogs.Confirm(L("确认清理？"), string.Join("\n", lines),
                                 perm.Count > 0 ? L("清理（含永久删除）") : L("清理"), destructive: true);
        if (ok) await Clean(ks);
    }

    public async Task Clean(List<CategoryKind> ks)
    {
        var jobs = ks.SelectMany(k => Cats[k].Items.Where(i => i.Selected).Select(i => new Cleaner.Job(k, i, Permanent(k)))).ToList();
        if (jobs.Count == 0) return;
        Cleaning = true;
        var r = await Task.Run(() => Cleaner.Clean(jobs));
        Cleaning = false;
        foreach (var g in r.Cleaned.GroupBy(x => x.Kind)) ScanHistory.Shared.MarkCleaned(g.Key, g.Select(x => x.Id));
        Guid? id = null;
        if (r.Done > 0) id = AddRecord(r.Freed, r.Done, ks.Select(k => k.Title()).ToList(), r.Moves, []);
        var msg = L("已清理 %@ 项，%@", r.Done, Bytes.Format(r.Freed));
        if (r.Moves.Count > 0) msg += L("（在回收站里，清空后才真正腾出空间）");
        if (r.SkippedInUse > 0) msg += L("；%@ 个临时文件正在使用，已跳过", r.SkippedInUse);
        if (r.Failures.Count > 0) msg += L("；%@ 项没能处理", r.Failures.Count);
        Report(msg, r.Moves.Count > 0 ? id : null, r.Failures);
        await Scan(ks.Append(CategoryKind.RecycleBin));
    }

    /// <summary>记一笔清理记录 (主页「清理记录」里显示), 返回它的 ID (撤销用)</summary>
    public Guid AddRecord(long bytes, int count, List<string> kinds, List<Move> moves, List<RegBackup> registry)
    {
        var r = new CleanRecord { Bytes = bytes, Count = count, Kinds = kinds, Moves = moves, Registry = registry };
        history.Insert(0, r);
        if (history.Count > 50) history = history.Take(50).ToList();
        History.Save(history);
        RefreshHistory();
        return r.Id;
    }

    public void RefreshHistory()
    {
        HistoryRows.Clear();
        foreach (var r in history.Take(4)) HistoryRows.Add(new HistoryRow(r));
        Raise(nameof(TotalCleanedText));
        Raise(nameof(HasHistory));
    }

    // MARK: 撤销

    public async Task Undo(Guid id)
    {
        var rec = history.FirstOrDefault(h => h.Id == id);
        if (rec == null || rec.Undone) return;
        HideToast();
        var (restored, failures) = await Task.Run(() =>
        {
            var (n, f) = RecycleBin.Restore(rec.Moves);
            var rf = global::Toolula.Tidy.Startup.RestoreRegistry(rec.Registry);
            f.AddRange(rf);
            return (n + rec.Registry.Count - rf.Count, f);
        });
        rec.Undone = true;
        History.Save(history);
        RefreshHistory();
        var msg = L("已放回 %@ 项", Math.Max(0, restored));
        if (failures.Count > 0) msg += L("；%@ 项没能处理", failures.Count);
        Report(msg, null, failures);
        _ = Scan(CatList.Where(c => c.Scanned).Select(c => c.Kind));
        Uninstall.OnUndo();
        Startup.OnUndo();
        Dups.OnUndo();
        Space.OnUndo();
    }

    // MARK: 提示条

    string toastText = "";
    bool toastVisible, toastHasFailures;
    Guid? toastUndo;
    DispatcherTimer? toastTimer;
    public string ToastText { get => toastText; private set => Set(ref toastText, value); }
    public bool ToastVisible { get => toastVisible; private set => Set(ref toastVisible, value); }
    public bool ToastHasFailures { get => toastHasFailures; private set => Set(ref toastHasFailures, value); }
    public Guid? ToastUndo { get => toastUndo; private set { Set(ref toastUndo, value); Raise(nameof(ToastCanUndo)); } }
    public bool ToastCanUndo => ToastUndo != null;
    public string ToastGlyph => ToastHasFailures ? "" : "";
    public List<Failure> LastFailures { get; private set; } = [];

    public void Show(string text) => Report(text);

    /// <summary>显示结果提示. 有撤销 / 失败时多停留一会儿</summary>
    public void Report(string text, Guid? undo = null, List<Failure>? failures = null)
    {
        LastFailures = failures ?? [];
        ToastText = text;
        ToastUndo = undo;
        ToastHasFailures = LastFailures.Count > 0;
        Raise(nameof(ToastGlyph));
        ToastVisible = true;
        toastTimer?.Stop();
        toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(undo != null || ToastHasFailures ? 12 : 6) };
        toastTimer.Tick += (_, _) => HideToast();
        toastTimer.Start();
    }

    public void HideToast()
    {
        toastTimer?.Stop();
        ToastVisible = false;
    }

    public void ShowFailures() => Dialogs.Failures(LastFailures);

    // MARK: 设置

    public void SaveSettings() => Settings.Save();

    public void SetKeepEmptiedBin(bool on)
    {
        Settings.KeepEmptiedBin = on;
        Vault.Enabled = on;
        SaveSettings();
    }

    public void SetDeleteDirectly(bool on) { Settings.DeleteDirectly = on; SaveSettings(); }

    public void SetLargeThreshold(int mb)
    {
        if (Settings.LargeThresholdMB == mb) return;
        Settings.LargeThresholdMB = mb; SaveSettings(); _ = Scan([CategoryKind.LargeFiles]);
    }

    public void SetDownloadsDays(int days)
    {
        if (Settings.DownloadsDays == days) return;
        Settings.DownloadsDays = days; SaveSettings(); _ = Scan([CategoryKind.Downloads]);
    }

    // MARK: 腾出空间 / 只选放心删的

    /// <summary>只勾选「放心删」的 (删了会自动重新生成)</summary>
    public void SelectSafeOnly()
    {
        foreach (var c in CatList) c.SelectWhere(i => i.Safe && !c.Kind.IsYours());
        Show(L("只勾选了会自己重新生成的"));
    }

    /// <summary>
    /// 「我要腾出 20 GB」: 自动勾选代价最小的一组, 加起来够这么多. 只勾选, 不删除 (还要点清理、确认).
    /// 先选删了会自动重新生成的 (从大到小), 不够再加要确认的, 最后才是回收站. 下载、安装包和大文件是你自己的文件, 永远不自动选.
    /// </summary>
    public void SelectToFree(long target)
    {
        var need = Categories.Full.Where(k => !Cats[k].Scanned).ToList();
        if (need.Count > 0)
        {
            _ = Scan(need);
            Show(L("先把所有类别扫描一遍，扫描完再选一次"));
            return;
        }
        var picked = SelectionPlanner.Plan(CatList.Select(c => (c.Kind, (IEnumerable<CleanItem>)c.Items)), target, out long sum);
        foreach (var c in CatList) c.SelectWhere(i => picked.Contains(c.Kind + "|" + i.Id));
        Show(sum >= target ? L("已勾选 %@，够腾出 %@。看一眼再点「清理所选」", Bytes.Format(sum), Bytes.Format(target))
                           : L("能自动选的加起来只有 %@，还差 %@", Bytes.Format(sum), Bytes.Format(target - sum)));
    }

    /// <summary>选中很久没动过的 (项目、系统数据、安装包)</summary>
    public void SelectIdle(CategoryKind k, int days)
    {
        var c = Cats[k];
        c.SelectWhere(i => (i.IdleDays ?? -1) >= days);
        Show(c.SelectedCount > 0 ? L("选中了 %@ 项超过 %@ 天没动过的", c.SelectedCount, days) : L("没有超过 %@ 天没动过的", days));
    }

    // MARK: 隐藏 (以后扫描不再显示, 例如想留着的模型)

    public HashSet<string> HiddenIds(CategoryKind k) =>
        Settings.Hidden.Where(h => h.StartsWith(k + "|", StringComparison.Ordinal)).Select(h => h[(k.ToString().Length + 1)..]).ToHashSet();

    public void Hide(CategoryKind k, CleanItem item)
    {
        var key = k + "|" + item.Id;
        if (!Settings.Hidden.Contains(key)) Settings.Hidden.Add(key);
        SaveSettings();
        var c = Cats[k];
        c.SetItems(c.Items.Where(i => i != item).ToList());
        c.HiddenCount++;
        Show(L("「%@」以后不再显示", item.Name));
    }

    public void UnhideAll(CategoryKind k)
    {
        Settings.Hidden.RemoveAll(h => h.StartsWith(k + "|", StringComparison.Ordinal));
        SaveSettings();
        Cats[k].HiddenCount = 0;
        _ = Scan([k]);
    }

    // MARK: 压缩而不删除

    public bool CanShrink(CategoryKind k, CleanItem item) => Shrink.Eligible(item, k);

    public async Task ShrinkItem(CategoryKind k, CleanItem item)
    {
        var ok = Dialogs.Confirm(L("压缩「%@」？", item.Name),
            L("用 Windows 自带的透明压缩重新存一遍：文件一个不少，打开方式不变，只是占的空间变小。以后某个文件被改写时，Windows 会自动把它解压。大的文件夹要几分钟。"),
            L("压缩"), destructive: false);
        if (!ok) return;
        Show(L("正在压缩「%@」…", item.Name));
        try
        {
            var o = await Task.Run(() => Shrink.Run(item.Paths[0], k));
            Report(L("「%@」压缩好了：从 %@ 变成 %@，省下 %@", item.Name, Bytes.Format(o.Before), Bytes.Format(o.After), Bytes.Format(o.Saved)));
            _ = RefreshDisks();
        }
        catch (Exception e)
        {
            Report(L("没能压缩「%@」", item.Name), null, [new Failure(item.Paths[0], Safety.Reason(e))]);
        }
    }

    // MARK: 每周 / 空间不足 (通知用托盘图标的气泡)

    public event Action<string, string>? Notify;

    void CheckLowSpace()
    {
        if (!Settings.LowSpaceAlert || Disk == null || Env.IsFake) return;
        var (fire, fired) = LowSpace.ShouldFire(Disk.Free, Disk.Total, Settings.LowSpaceFired);
        if (fired != Settings.LowSpaceFired) { Settings.LowSpaceFired = fired; SaveSettings(); }
        if (fire) Notify?.Invoke(L("硬盘空间快不够了"), L("只剩 %@。打开 Spacious，用「腾出空间」挑一组可以安全删除的东西。", Bytes.Format(Disk.Free)));
    }

    static readonly CategoryKind[] AutoKinds = [CategoryKind.AppCaches, CategoryKind.Logs, CategoryKind.Developer, CategoryKind.Browser];

    /// <summary>每周总结和自动清理. 自动清理只动「删了会自动重新生成」的, 不动正在运行的程序、不运行命令、不在你用窗口时做</summary>
    public async void WeeklyTick()
    {
        if (Env.IsFake) return;
        var h = ScanHistory.Shared;
        if (Settings.WeeklySummary && ScanHistory.Due(h.File.LastSummary) && h.WeeklyGrowth() is long g && h.Baseline() != null)
        {
            h.SetLastSummary(DateTime.Now);
            if (g >= 2_000_000_000)
            {
                var top = h.TopGrowth(CatList.Select(c => (c.Kind, (IEnumerable<CleanItem>)c.Items)), 1).FirstOrDefault();
                var body = L("和上周比多占了 %@。", Bytes.Format(g));
                if (top != null) body += L("涨得最多的是「%@」（+%@）。", top.Name, Bytes.Format(top.Delta));
                Notify?.Invoke(L("这周的变化"), body);
            }
        }
        if (!Settings.WeeklyAutoClean || !ScanHistory.Due(h.File.LastAutoClean) || Cleaning || IsScanning || WindowActive?.Invoke() == true) return;
        await Scan(AutoKinds);
        if (Cleaning || WindowActive?.Invoke() == true) return;
        int n = 0;
        foreach (var c in CatList)
        {
            c.SelectWhere(i => AutoKinds.Contains(c.Kind) && i.Safe && i.Command == null && i.Note == null);
            n += c.SelectedCount;
        }
        h.SetLastAutoClean(DateTime.Now);
        if (n == 0) return;
        long size = SelectedTotal;
        await Clean(AutoKinds.ToList());
        Notify?.Invoke(L("每周自动清理"), L("清理了 %@ 项会自动重新生成的缓存，腾出 %@。", n, Bytes.Format(size)));
    }

    /// <summary>主窗口正在前台 (自动清理时不打扰)</summary>
    public Func<bool>? WindowActive { get; set; }

    public void SetRemember(bool on) { Settings.RememberChanges = on; SaveSettings(); ScanHistory.Shared.SetEnabled(on); RaiseTotals(); }

    public void SetExternalProjects(bool on)
    {
        Settings.ExternalProjects = on; SaveSettings();
        ProjectJunk.IncludeOtherDrives = on;
        if (Cats[CategoryKind.Projects].Scanned) _ = Scan([CategoryKind.Projects]);
    }

    /// <summary>换语言后: 已经扫描过的类别重新扫一遍 (名字、提示用新语言), 其他页面的文字也刷新</summary>
    public void Relocalize()
    {
        ReloadMachine();
        RaiseAll();
        foreach (var c in CatList) c.RaiseAll();
        RefreshHistory();
        _ = Scan(CatList.Where(c => c.Scanned).Select(c => c.Kind));
        Uninstall.RaiseAll();
        Startup.Relocalize();
        Dups.RaiseAll();
        Space.Relocalize();
        Memory.RaiseAll();
        Maint.RaiseAll();
        Utilities.RaiseAll();
    }
}

/// <summary>主页卡片里的一个硬盘</summary>
public sealed class DiskRow(DiskUsage d)
{
    public DiskUsage Disk { get; } = d;
    public string Name => Disk.Name;
    public string Root => Disk.Root;
    public double UsedFraction => Disk.UsedFraction;
    public string Text => Ui.L("%@ 可用，共 %@", Bytes.Format(Disk.Free), Bytes.Format(Disk.Total));
    /// <summary>快满了用橙色</summary>
    public string BarBrush => Disk.AlmostFull ? "Tidy.Warn" : "Tidy.Accent";
}
