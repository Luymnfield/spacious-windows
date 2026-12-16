using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace Toolula.Tidy.App;

/// <summary>
/// 冒烟测试 (CI 在真正的 Windows 上运行): 在临时的假个人文件夹里放一些测试文件,
/// 打开每一个页面、每一种语言、白天和夜间模式, 扫描 → 清理 → 撤销, 出任何错误都记下来并以失败结束.
/// 用法: Spacious.exe --smoke-test &lt;结果文件&gt;
/// </summary>
public static class SmokeTest
{
    public static void Run(App app, string output)
    {
        var log = new StringBuilder();
        int failed = 0;
        void Check(bool ok, string what) { log.AppendLine((ok ? "PASS " : "FAIL ") + what); if (!ok) failed++; }

        var home = Path.Combine(Path.GetTempPath(), "tidy-smoke-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(home);
            Env.UseFakeHome(home);
            Startup.UserBase = @"Software\ToolulaTidySmoke\CurrentVersion";
            Startup.IncludeMachine = false;
            Dialogs.AutoAnswer = true;
            Seed(home);

            var vm = new MainVm();
            app.AttachForSmokeTest(vm);
            Loc.SetLanguage("zh-Hans");
            ThemeManager.Apply("light");
            var w = new MainWindow(vm) { Left = -20000, Top = -20000, ShowActivated = false };
            app.MainWindow = w;
            w.Show();
            Pump();

            // 1. 扫描所有类别
            Wait(vm.Scan(Categories.All));
            Check(vm.CatList.All(c => c.Scanned), "all categories scanned");
            Check(vm.Cats[CategoryKind.AppCaches].Items.Any(i => i.Name == "SmokeApp"), "app cache found");
            Check(vm.Cats[CategoryKind.Projects].Items.Count == 1, "project junk found");

            // 2. 清理 → 撤销
            var cache = Path.Combine(Env.LocalAppData, "SmokeApp", "Cache");
            Wait(vm.Clean([CategoryKind.AppCaches]));
            Check(!Directory.Exists(cache), "cache moved to recycle bin");
            var undo = vm.HistoryRows.FirstOrDefault()?.Record;
            Check(undo != null && undo.CanUndo, "clean can be undone");
            if (undo != null) Wait(vm.Undo(undo.Id));
            Check(Directory.Exists(cache), "undo put the cache back");

            // 3. 每一页、每种语言、两种主题都能打开
            app.SetFloat(true, save: false, offscreen: true);   // 悬浮窗也跟着每种语言、主题重建
            foreach (var theme in new[] { "light", "dark" })
            {
                ThemeManager.Apply(theme);
                foreach (var (code, _) in Loc.Supported)
                {
                    Loc.SetLanguage(code);
                    app.RebuildWindow();
                    vm.Relocalize();
                    var win = (MainWindow)app.MainWindow;
                    win.Left = -20000; win.Top = -20000;
                    foreach (var s in Enum.GetValues<Section>())
                    {
                        vm.Page = s;
                        if (s == Section.Clean) foreach (var k in Categories.All) vm.Category = k;
                        Pump();
                        win.UpdateLayout();
                    }
                    Check(true, $"pages ok: {theme} {code}");
                }
            }
            Loc.SetLanguage("zh-Hans");
            Check(app.Float != null, "floating widget shown");
            if (app.Float != null)
            {
                var freed = WaitFor(app.Float.Free());
                Check(freed != null && freed.Processes > 0, "memory tidied from widget");
            }
            app.SetFloat(false, save: false);
            Check(app.Float == null, "floating widget hidden");

            // 4. 工具页面的功能
            Wait(vm.Dups.Scan());
            Check(vm.Dups.Groups.Count == 1, "duplicates found");
            Wait(vm.Dups.Clean());
            Check(vm.Dups.Groups.Count == 0, "duplicate moved to recycle bin");
            vm.Space.SetRoot(Env.UserProfile);
            for (int i = 0; i < 100 && vm.Space.Loading; i++) { Pump(); Thread.Sleep(50); }
            Check(vm.Space.Nodes.Count > 0, "space map loaded");
            Wait(vm.Startup.Load());
            Check(vm.Startup.UserItems.Count == 1, "startup entry listed");
            Wait(vm.Memory.RefreshGroups());
            Check(vm.Memory.Groups.Count > 0, "memory groups listed");
            Wait(vm.Uninstall.Load());
            Check(vm.Uninstall.Loaded, "installed programs listed");
            Wait(vm.Uninstall.ScanOrphans());
            Check(vm.Uninstall.OrphansScanned, "leftovers scanned");
            _ = vm.Uninstall.Twice;

            // 5. Spacious 1.5 的新功能
            var task = vm.Maint.Tasks[0];
            Wait(vm.Maint.Run(task));
            Check(vm.Maint.DoneAt(task.Id) != null, "maintenance task ran (fake)");
            vm.Utilities.SetKeepAwake(true, TimeSpan.FromMinutes(30));
            Check(vm.Utilities.KeepAwake && vm.Utilities.KeepAwakeUntil != null, "keep awake on");
            vm.Utilities.SetPresenting(true);
            Check(vm.Utilities.Presenting, "presentation mode on");
            vm.Utilities.Restore();
            Check(!vm.Utilities.KeepAwake && !vm.Utilities.Presenting, "utilities restored");
            vm.Memory.Tick(true);
            vm.Memory.Tick(true);
            Check(vm.Memory.CpuHistory.Count >= 2, "monitor sampled");
            Wait(vm.Scan(Categories.All));
            vm.SelectToFree(1);
            Check(vm.SelectedTotal > 0, "free-up selection picked items");
            vm.SelectSafeOnly();
            Check(vm.CatList.All(c => c.Items.All(i => i.Selected == (i.Safe && !c.Kind.IsYours()))), "safe-only selection");

            // 6. Spacious 1.7 的新功能: 找回、防误删保管区、后台运行、托盘面板透明度、登录时打开
            RecycleBin.UseFallback = true;
            var lost = Path.Combine(Env.UserProfile, "Documents", "lost.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(lost)!);
            File.WriteAllText(lost, "hello");
            RecycleBin.Recycle(lost);
            var entry = RecycleBin.List().FirstOrDefault(e => Fs.SamePath(e.Original, lost));
            Check(entry != null, "recycle bin lists deleted file");
            if (entry != null) Check(RecycleBin.RestoreEntry(entry) == null && File.Exists(lost), "restored from recycle bin");
            RecycleBin.Recycle(lost);
            vm.SetKeepEmptiedBin(true);
            RecycleBin.Empty();
            Check(Vault.Items().Any(i => Fs.SamePath(i.Original, lost)), "emptied bin kept in vault");
            vm.Page = Section.Recovery;
            Pump();
            Thread.Sleep(300);
            Pump();
            if (Vault.Items().FirstOrDefault() is { } kept) Check(Vault.Restore(kept) == null && File.Exists(lost), "restored from vault");
            RecycleBin.UseFallback = false;

            app.SetTray(true, save: false);
            Check(app.TrayShown, "tray icon on");
            app.ShowTrayPreview(true);
            app.PreviewTrayOpacity(0.5);
            Pump();
            app.ShowTrayPreview(false, 0);
            Check(true, "tray panel transparency preview");
            vm.Settings.RunInBackground = true;
            Check(app.CanRunInBackground, "can run in background");
            app.GoBackground();
            Pump();
            Check(app.MainWindow == null, "window released in background");
            app.OpenMain(Section.Home);
            Pump();
            Check(app.MainWindow is MainWindow { IsVisible: true }, "window reopened from background");
            if (app.MainWindow is MainWindow back) { back.Left = -20000; back.Top = -20000; }

            LoginItem.Set(true);
            Check(LoginItem.Enabled, "open at login on");
            LoginItem.Set(false);
            Check(!LoginItem.Enabled, "open at login off");

            vm.Page = Section.Home;
            Pump();
        }
        catch (Exception e)
        {
            Check(false, "exception: " + e);
        }
        finally
        {
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\ToolulaTidySmoke", false); } catch (Exception) { }
            try { Fs.DeleteTree(home); } catch (Exception) { }
        }
        log.AppendLine(failed == 0 ? "SMOKE OK" : $"SMOKE FAILED ({failed})");
        File.WriteAllText(output, log.ToString());
        app.Shutdown(failed == 0 ? 0 : 1);
    }

    static void Seed(string home)
    {
        void F(string rel, int bytes, byte seed = 1)
        {
            var p = Path.Combine(home, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            var data = new byte[bytes];
            for (int i = 0; i < bytes; i++) data[i] = (byte)(i * 31 ^ seed);
            File.WriteAllBytes(p, data);
        }
        F(@"AppData\Local\SmokeApp\Cache\data.bin", 200_000);
        F(@"AppData\Local\CrashDumps\smoke.dmp", 50_000);
        F(@"AppData\Local\npm-cache\_cacache\x", 30_000);
        F(@"Code\web\package.json", 10);
        F(@"Code\web\node_modules\lib\index.js", 300_000);
        F(@"Documents\photo.raw", 1_500_000, 7);
        Thread.Sleep(1100);
        F(@"Documents\Backup\photo copy.raw", 1_500_000, 7);
        F(@"Downloads\old.zip", 10_000);
        File.SetLastWriteTimeUtc(Path.Combine(home, @"Downloads\old.zip"), DateTime.UtcNow.AddDays(-200));
        File.SetCreationTimeUtc(Path.Combine(home, @"Downloads\old.zip"), DateTime.UtcNow.AddDays(-200));
        using var run = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Startup.UserBase + @"\Run");
        run.SetValue("Smoke Agent", @"C:\Windows\System32\cmd.exe /c exit");
    }

    /// <summary>等一个任务完成, 同时让界面继续处理消息 (不卡住)</summary>
    static void Wait(Task t)
    {
        var frame = new DispatcherFrame();
        t.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(120) };
        timeout.Tick += (_, _) => { frame.Continue = false; timeout.Stop(); };
        timeout.Start();
        Dispatcher.PushFrame(frame);
        timeout.Stop();
        if (t.IsFaulted) throw t.Exception!.GetBaseException();
        if (!t.IsCompleted) throw new TimeoutException("task did not finish");
    }

    static T WaitFor<T>(Task<T> t)
    {
        Wait(t);
        return t.Result;
    }

    static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }
}
