using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;

namespace Toolula.Tidy.App;

/// <summary>
/// README 截图: Spacious.exe --screenshots &lt;文件夹&gt; [语言]
/// 在临时的假个人文件夹里放一些示例数据 (大文件是稀疏文件, 不真的占硬盘), 打开主要页面, 每页存一张 PNG.
/// 和 Mac 版的 --demo --fake-home 一样: 画面是真的程序, 数据是示例.
/// </summary>
public static class Screenshots
{
    public static void Run(App app, string outDir, string language)
    {
        var home = Path.Combine(Path.GetTempPath(), "spacious-shots-" + Guid.NewGuid().ToString("N")[..8]);
        int code = 0;
        try
        {
            Directory.CreateDirectory(outDir);
            Directory.CreateDirectory(home);
            Env.UseFakeHome(home);
            Startup.UserBase = @"Software\SpaciousShots\CurrentVersion";
            Startup.IncludeMachine = false;
            Dialogs.AutoAnswer = true;
            Seed(home);

            Loc.SetLanguage(language);
            var vm = new MainVm();
            app.AttachForSmokeTest(vm);
            ThemeManager.Apply("light");
            var w = new MainWindow(vm) { Width = 1240, Height = 800, Left = 0, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
            app.MainWindow = w;
            w.Show();
            Settle(w, 1000);

            Wait(vm.Scan(Categories.All));
            for (int i = 0; i < 4; i++) { vm.Memory.Tick(true); Settle(w, 500); }
            Wait(vm.Memory.RefreshAgents());

            void Shot(Section s, string name, Action? before = null, int ms = 800)
            {
                vm.Page = s;
                before?.Invoke();
                Settle(w, ms);
                Save(w, Path.Combine(outDir, name + ".png"));
            }

            Shot(Section.Home, "home");
            Shot(Section.Clean, "clean", () => vm.Category = CategoryKind.SystemData);
            Shot(Section.Uninstall, "uninstall", () =>
            {
                Wait(vm.Uninstall.Load());
                vm.Uninstall.Selected = vm.Uninstall.Visible.FirstOrDefault(a => a.Name.StartsWith("Git", StringComparison.OrdinalIgnoreCase))
                                        ?? vm.Uninstall.Visible.FirstOrDefault();
            }, 2000);
            Shot(Section.Space, "space", () =>
            {
                vm.Space.SetRoot(Env.UserProfile);
                for (int i = 0; i < 200 && vm.Space.Loading; i++) { Pump(); Thread.Sleep(50); }
            });
            Shot(Section.Maintenance, "maintenance");
            Shot(Section.Memory, "monitor", () => { for (int i = 0; i < 3; i++) { vm.Memory.Tick(true); Settle(w, 700); } }, 1500);
            Shot(Section.Utilities, "utilities");
            SeedRecycleBin(home);
            Shot(Section.Recovery, "recovery", ms: 1500);
            // 托盘面板 (截图拍不到系统画的亚克力背景, 用经典画法)
            Frame.ForceClassic = true;
            var tray = new TrayPanel(vm);
            tray.ShowNearTray();
            Settle(tray, 1200);
            Save(tray, Path.Combine(outDir, "tray.png"));
            tray.Close();
            ThemeManager.Apply("dark");
            Shot(Section.Home, "home-dark");
            Shot(Section.Recovery, "recovery-dark", ms: 1200);
        }
        catch (Exception e)
        {
            File.WriteAllText(Path.Combine(outDir, "error.txt"), e.ToString());
            code = 1;
        }
        finally
        {
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\SpaciousShots", false); } catch (Exception) { }
            try { Fs.DeleteTree(home); } catch (Exception) { }
        }
        app.Shutdown(code);
    }

    /// <summary>窗口内容存成 PNG (1.5 倍, 文字清楚)</summary>
    static void Save(Window w, string path)
    {
        var root = (FrameworkElement)w.Content;
        const double scale = 1.5;
        int pw = (int)(root.ActualWidth * scale), ph = (int)(root.ActualHeight * scale);
        var bmp = new RenderTargetBitmap(pw, ph, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen())
        {
            dc.DrawRectangle(w.Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        }
        bmp.Render(bg);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(path);
        enc.Save(f);
    }

    // MARK: 示例数据

    /// <summary>「找回」页面的示例: 几个删掉的文件在 (代替) 回收站里, 一个在防误删保管区里</summary>
    static void SeedRecycleBin(string home)
    {
        RecycleBin.UseFallback = true;
        var docs = Path.Combine(home, "Documents");
        Directory.CreateDirectory(docs);
        var names = new[] { ("Quarterly report.xlsx", 2_400_000), ("Trip photos", 0), ("Invoice 2026-11.pdf", 380_000), ("Draft notes.docx", 96_000) };
        foreach (var (name, size) in names)
        {
            var path = Path.Combine(docs, name);
            if (size == 0)
            {
                Directory.CreateDirectory(path);
                for (int i = 1; i <= 3; i++) File.WriteAllBytes(Path.Combine(path, $"IMG_{2040 + i}.jpg"), new byte[900_000]);
            }
            else File.WriteAllBytes(path, new byte[size]);
            RecycleBin.Recycle(path);
        }
        var oldest = RecycleBin.List().FirstOrDefault(e => e.Original.EndsWith("Draft notes.docx", StringComparison.Ordinal));
        if (oldest != null) Vault.Keep([oldest], DateTime.UtcNow.AddDays(-2));
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr inBuf, uint inSize, IntPtr outBuf, uint outSize, out uint returned, IntPtr overlapped);

    /// <summary>看起来很大、其实不占硬盘的文件 (稀疏文件)</summary>
    static void Big(string home, string rel, long bytes, int daysAgo = 0)
    {
        var p = Path.Combine(home, rel.Replace('/', '\\'));
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        using (var fs = new FileStream(p, FileMode.Create, FileAccess.ReadWrite))
        {
            DeviceIoControl(fs.SafeFileHandle, 0x000900C4 /* FSCTL_SET_SPARSE */, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero);
            fs.SetLength(bytes);
        }
        if (daysAgo > 0) Age(p, daysAgo);
    }

    static void Age(string path, int daysAgo)
    {
        var t = DateTime.UtcNow.AddDays(-daysAgo);
        if (File.Exists(path)) { File.SetLastWriteTimeUtc(path, t); File.SetCreationTimeUtc(path, t); }
        for (var d = Path.GetDirectoryName(path); d != null && d.Length > 3; d = Path.GetDirectoryName(d))
        {
            try { Directory.SetLastWriteTimeUtc(d, t); } catch (Exception) { }
        }
    }

    static void Text(string home, string rel, string content)
    {
        var p = Path.Combine(home, rel.Replace('/', '\\'));
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, content);
    }

    const long MB = 1_000_000, GB = 1_000_000_000;

    static void Seed(string h)
    {
        // 应用缓存
        Big(h, @"AppData\Local\PhotoStudio\Cache\cache_data_0", 1_840 * MB);
        Big(h, @"AppData\Local\MusicBox\Cache\Data\blob.bin", 1_210 * MB);
        Big(h, @"AppData\Local\ChatApp\Cache\Cache_Data\data_1", 642 * MB);
        Big(h, @"AppData\Local\Temp\setup-log-1234.tmp", 380 * MB);
        // 日志和崩溃报告
        Big(h, @"AppData\Local\CrashDumps\PhotoStudio.exe.4412.dmp", 412 * MB);
        // 开发者缓存
        Big(h, @"AppData\Local\npm-cache\_cacache\content-v2\sha512\blob", 2_310 * MB);
        Big(h, @"AppData\Local\pip\Cache\http\blob", 860 * MB);
        Big(h, @".nuget\packages\big.package\1.0.0\lib.nupkg", 1_520 * MB);
        // 开发项目 (很久没改过)
        Text(h, @"Code\web-shop\package.json", "{}");
        Big(h, @"Code\web-shop\node_modules\react\index.js", 940 * MB, 64);
        Text(h, @"Code\landing\package.json", "{}");
        Big(h, @"Code\landing\node_modules\vite\dist.js", 610 * MB, 120);
        // 系统数据: AI 模型、虚拟机、模拟器、旧版本开发工具
        Big(h, @".cache\huggingface\hub\models--meta-llama--Llama-3.2-3B-Instruct\blobs\model.safetensors", 6_430 * MB, 41);
        Big(h, @".cache\huggingface\hub\models--Qwen--Qwen2.5-7B-Instruct\blobs\model.safetensors", 15_230 * MB, 96);
        Big(h, @"VirtualBox VMs\Ubuntu 24.04\Ubuntu 24.04.vdi", 18_700 * MB, 152);
        Big(h, @".android\avd\Pixel_8_API_35.avd\userdata-qemu.img", 7_900 * MB, 210);
        Big(h, @".rustup\toolchains\stable-x86_64-pc-windows-msvc\lib\rustlib.rlib", 1_310 * MB, 30);
        Big(h, @"AppData\Roaming\nvm\v18.20.4\node.exe", 92 * MB, 300);
        // 浏览器缓存
        Big(h, @"AppData\Local\Google\Chrome\User Data\Default\Cache\Cache_Data\data_3", 1_120 * MB);
        // 下载里的旧文件和安装包
        Big(h, @"Downloads\holiday-photos.zip", 3_200 * MB, 240);
        Big(h, @"Downloads\ubuntu-24.04-desktop-amd64.iso", 6_100 * MB, 180);
        Big(h, @"Downloads\AppSetup-x64-2.4.1.exe", 140 * MB, 95);
        Big(h, @"Downloads\tools-installer.msi", 86 * MB, 60);
        // 大文件
        Big(h, @"Videos\screen-recording-2026-03.mp4", 4_800 * MB, 270);
        Big(h, @"Documents\Projects\archive-2025.7z", 2_600 * MB, 330);
        // AI 编程助手用量 (Claude Code 的会话记录格式)
        var now = DateTime.UtcNow;
        var lines = Enumerable.Range(0, 40).Select(i =>
            "{\"type\":\"assistant\",\"timestamp\":\"" + now.AddMinutes(-i * 6).ToString("O") + "\",\"sessionId\":\"demo\",\"message\":{\"id\":\"msg_" + i
            + "\",\"model\":\"claude-sonnet-4-5\",\"usage\":{\"input_tokens\":" + (1200 + i * 37) + ",\"output_tokens\":" + (800 + i * 11)
            + ",\"cache_creation_input_tokens\":4000,\"cache_read_input_tokens\":" + (52000 + i * 900) + "}}}");
        Text(h, @".claude\projects\demo\session.jsonl", string.Join("\n", lines) + "\n");
    }

    // MARK: 等待

    static void Settle(Window w, int ms)
    {
        var until = DateTime.Now.AddMilliseconds(ms);
        while (DateTime.Now < until) { Pump(); Thread.Sleep(30); }
        w.UpdateLayout();
        Pump();
    }

    static void Wait(Task t)
    {
        var frame = new DispatcherFrame();
        t.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(180) };
        timeout.Tick += (_, _) => { frame.Continue = false; timeout.Stop(); };
        timeout.Start();
        Dispatcher.PushFrame(frame);
        timeout.Stop();
        if (t.IsFaulted) throw t.Exception!.GetBaseException();
    }

    static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }
}
