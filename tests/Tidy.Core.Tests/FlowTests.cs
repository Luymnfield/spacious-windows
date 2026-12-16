using Microsoft.Win32;

namespace Toolula.Tidy.Tests;

/// <summary>回收站: 移进去、找到位置、放回原处 (撤销)</summary>
public class RecycleBinTests : FakeHome
{
    [Fact]
    public void InfoFileRoundTrip()
    {
        var path = @"C:\Users\me\AppData\Local\Discord\Cache";
        var bytes = RecycleBin.MakeInfo(path, 1234, DateTime.UtcNow);
        Assert.Equal(path, RecycleBin.ParseInfo(bytes));
        // 版本 1: 固定 520 字节的路径
        var v1 = new byte[24 + 520];
        BitConverter.GetBytes(1L).CopyTo(v1, 0);
        System.Text.Encoding.Unicode.GetBytes(path).CopyTo(v1, 24);
        Assert.Equal(path, RecycleBin.ParseInfo(v1));
        Assert.Null(RecycleBin.ParseInfo(new byte[10]));
    }

    [Fact]
    public void RecycleFolderAndRestore()
    {
        var f = File("AppData/Local/Notes/Cache/data.bin", 5_000);
        var dir = Path.GetDirectoryName(f)!;
        var to = RecycleBin.Recycle(dir);
        Assert.NotNull(to);
        Recycled.Add(to!);
        Assert.False(Directory.Exists(dir));
        Assert.True(System.IO.File.Exists(Path.Combine(to!, "data.bin")));
        var (restored, failures) = RecycleBin.Restore([new Move(dir, to!)]);
        Assert.Equal(1, restored);
        Assert.Empty(failures);
        Assert.True(System.IO.File.Exists(f));
        Assert.False(Fs.Exists(to!));
    }

    [Fact]
    public void RestoreSkipsWhenOriginalWasRecreated()
    {
        var f = File("AppData/Local/Notes/Cache/data.bin", 5_000);
        var dir = Path.GetDirectoryName(f)!;
        var to = RecycleBin.Recycle(dir)!;
        Recycled.Add(to);
        File("AppData/Local/Notes/Cache/new.bin", 10);   // 应用已经重新生成了缓存
        var (restored, failures) = RecycleBin.Restore([new Move(dir, to)]);
        Assert.Equal(0, restored);
        Assert.Contains("同名", Assert.Single(failures).Reason);
        var (r2, f2) = RecycleBin.Restore([new Move(P("gone"), P("not-in-bin"))]);
        Assert.Equal(0, r2);
        Assert.Contains("回收站", Assert.Single(f2).Reason);
    }

    [WindowsFact]
    public void RealRecycleBinIsLocated()
    {
        var f = File("Documents/locate-me.txt", 1_000);
        var to = RecycleBin.Recycle(f);
        Assert.NotNull(to);
        Recycled.Add(to!);
        Assert.Contains("$Recycle.Bin", to!, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("$R", Path.GetFileName(to!), StringComparison.Ordinal);
        var (restored, _) = RecycleBin.Restore([new Move(f, to!)]);
        Assert.Equal(1, restored);
        Assert.True(System.IO.File.Exists(f));
    }
}

/// <summary>清理: 按类别删除, 记下移动, 失败说明原因</summary>
public class CleanerTests : FakeHome
{
    [Fact]
    public void CleanMovesToRecycleBinAndUndoPutsBack()
    {
        File("AppData/Local/Notes/Cache/a.bin", 30_000);
        File("AppData/Roaming/Slack/Code Cache/b.bin", 20_000);
        var items = Scanner.Scan(CategoryKind.AppCaches, Ctx()).Items;
        Assert.Equal(2, items.Count);
        var r = Cleaner.Clean(items.Select(i => new Cleaner.Job(CategoryKind.AppCaches, i, false)));
        Recycled.AddRange(r.Moves.Select(m => m.To));
        Assert.Equal(2, r.Done);
        Assert.Equal(50_000, r.Freed);
        Assert.Empty(r.Failures);
        Assert.Equal(2, r.Moves.Count);
        Assert.False(Directory.Exists(P("AppData/Local/Notes/Cache")));
        var rec = new CleanRecord { Moves = r.Moves };
        Assert.True(rec.CanUndo);
        var (restored, failures) = RecycleBin.Restore(rec.Moves);
        Assert.Equal(2, restored);
        Assert.Empty(failures);
        Assert.True(System.IO.File.Exists(P("AppData/Local/Notes/Cache/a.bin")));
    }

    [Fact]
    public void PermanentAndRefusedPaths()
    {
        File("AppData/Local/CrashDumps/x.dmp", 9_000);
        var item = Scanner.Scan(CategoryKind.Logs, Ctx()).Items.Single();
        var bad = new CleanItem { Id = "bad", Paths = [P("Documents")], PathSizes = [1], Name = "bad", Size = 1 };
        Dir("Documents");
        var r = Cleaner.Clean([new Cleaner.Job(CategoryKind.Logs, item, true), new Cleaner.Job(CategoryKind.Logs, bad, true)]);
        Assert.Equal(1, r.Done);
        Assert.Empty(r.Moves);
        Assert.False(System.IO.File.Exists(P("AppData/Local/CrashDumps/x.dmp")));
        Assert.True(Directory.Exists(P("Documents")));
        Assert.Contains("不在允许清理的位置", Assert.Single(r.Failures).Reason);
    }

    [Fact]
    public void TempIsPermanentAndBestEffort()
    {
        File("AppData/Local/Temp/old/a.tmp", 4_000, DaysAgo(5));
        Directory.SetLastWriteTimeUtc(P("AppData/Local/Temp/old"), DaysAgo(5));
        var temp = Scanner.Scan(CategoryKind.AppCaches, Ctx()).Items.Single(i => i.Id == "temp");
        var r = Cleaner.Clean([new Cleaner.Job(CategoryKind.AppCaches, temp, false)]);
        Assert.Empty(r.Moves);
        Assert.False(Directory.Exists(P("AppData/Local/Temp/old")));
    }

    [Fact]
    public void ReadOnlyFilesAreDeletedPermanently()
    {
        var f = File("AppData/Local/CrashDumps/ro.dmp", 1_000);
        System.IO.File.SetAttributes(f, FileAttributes.ReadOnly);
        Fs.DeleteTree(f);
        Assert.False(System.IO.File.Exists(f));
    }

    [Fact]
    public void HistoryAndSettingsPersistInFakeHome()
    {
        var s = new Settings { Language = "de", LargeThresholdMB = 100 };
        s.Save();
        Assert.Equal("de", Settings.Load().Language);
        History.Save([new CleanRecord { Bytes = 5, Kinds = ["x"], Moves = [new Move("a", "b")] }]);
        var h = Assert.Single(History.Load());
        Assert.Equal(5, h.Bytes);
        Assert.Single(h.Moves);
        Assert.StartsWith(Home, Env.AppDataDir);
    }
}

/// <summary>启动项</summary>
public class StartupTests : FakeHome
{
    readonly string testBase = @"Software\ToolulaTidyTests\" + Guid.NewGuid().ToString("N")[..8] + @"\CurrentVersion";

    [Fact]
    public void ApprovedValueFormat()
    {
        Assert.True(Startup.IsEnabled(null));
        Assert.True(Startup.IsEnabled([2, 0, 0, 0]));
        Assert.True(Startup.IsEnabled([6, 0, 0, 0]));
        Assert.False(Startup.IsEnabled([3, 0, 0, 0]));
        Assert.False(Startup.IsEnabled([1, 0, 0, 0]));
        var off = Startup.ApprovedValue(false, DateTime.UtcNow);
        Assert.Equal(12, off.Length);
        Assert.False(Startup.IsEnabled(off));
        Assert.True(Startup.IsEnabled(Startup.ApprovedValue(true, DateTime.UtcNow)));
    }

    [Fact]
    public void ParseProgramFromCommand()
    {
        Assert.Equal(@"C:\Program Files\App\app.exe", Startup.ParseProgram("\"C:\\Program Files\\App\\app.exe\" --minimized"));
        Assert.Equal(@"C:\Tools\t.exe", Startup.ParseProgram(@"C:\Tools\t.exe /background"));
        Assert.Null(Startup.ParseProgram("  "));
    }

    [WindowsFact]
    public void ListToggleRemoveAndRestoreInTestRegistry()
    {
        if (!OperatingSystem.IsWindows()) return;
        var oldBase = Startup.UserBase;
        Startup.UserBase = testBase;
        Startup.IncludeMachine = false;
        try
        {
            using (var run = Registry.CurrentUser.CreateSubKey(testBase + @"\Run"))
            {
                run.SetValue("Tidy Test Gone", "\"C:\\Nowhere\\gone.exe\" --x");
                run.SetValue("Tidy Test Cmd", @"C:\Windows\System32\cmd.exe /c exit");
            }
            var list = Startup.List();
            Assert.Equal(2, list.Count);
            var gone = list.Single(e => e.ValueName == "Tidy Test Gone");
            Assert.True(gone.ProgramMissing);
            Assert.True(gone.CanRemove);
            Assert.True(gone.Enabled);
            var cmd = list.Single(e => e.ValueName == "Tidy Test Cmd");
            Assert.False(cmd.ProgramMissing);

            Assert.Null(Startup.SetEnabled(cmd, false));
            Assert.False(Startup.List().Single(e => e.ValueName == "Tidy Test Cmd").Enabled);
            Assert.Null(Startup.SetEnabled(cmd, true));
            Assert.True(Startup.List().Single(e => e.ValueName == "Tidy Test Cmd").Enabled);

            var (moves, backups, error) = Startup.Remove(gone);
            Assert.Null(error);
            Assert.Empty(moves);
            Assert.Single(backups);
            Assert.DoesNotContain(Startup.List(), e => e.ValueName == "Tidy Test Gone");
            Assert.Empty(Startup.RestoreRegistry(backups));
            Assert.Contains(Startup.List(), e => e.ValueName == "Tidy Test Gone");
        }
        finally
        {
            Startup.UserBase = oldBase;
            Startup.IncludeMachine = true;
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\ToolulaTidyTests", throwOnMissingSubKey: false);
        }
    }
}

/// <summary>内存和电脑信息: 能读出来, 不出错</summary>
public class SystemTests
{
    [Fact]
    public void MemoryAndMachine()
    {
        var m = MemoryInfo.Read();
        Assert.True(m.Total > 0);
        Assert.InRange(m.UsedFraction, 0, 1);
        var top = MemoryInfo.TopGroups(5);
        Assert.NotEmpty(top);
        Assert.True(top[0].Bytes >= top[^1].Bytes);
        Assert.NotEmpty(SystemInfo.Read().Cpu);
        Assert.NotNull(SystemInfo.SystemDisk());
        Assert.NotEmpty(MemoryInfo.RunningProcessNames());
    }

    [WindowsFact]
    public void TrimOwnProcesses()
    {
        // 普通权限下至少能整理自己 (测试进程) 的内存; 不结束任何进程
        int before = System.Diagnostics.Process.GetProcesses().Length;
        var r = MemoryInfo.Trim();
        Assert.True(r.Processes > 0);
        Assert.True(r.Freed >= 0);
        Assert.InRange(System.Diagnostics.Process.GetProcesses().Length, before - 20, before + 20);
    }

    [Fact]
    public void NetSpeedText()
    {
        var n = new NetSpeed();
        n.Sample();
        n.Sample();
        Assert.True(n.UpPerSecond >= 0 && n.DownPerSecond >= 0);
        Assert.Equal("0 K/s", NetSpeed.Short(0));
        Assert.EndsWith("M/s", NetSpeed.Short(50 * 1024 * 1024));
        Assert.Equal(("0", "K/s"), NetSpeed.Split(0));
        Assert.Equal(("44", "K/s"), NetSpeed.Split(44 * 1024));
        Assert.Equal("M/s", NetSpeed.Split(50 * 1024 * 1024).Unit);
        Assert.True(NetSpeed.Split(999 * 1024).Value.Length <= 4, "要放得进细细的悬浮窗");
    }
}

/// <summary>找回: 列出回收站里的东西、放回 (不覆盖), 防误删保管区</summary>
public class RecoveryTests : FakeHome
{
    public RecoveryTests() { RecycleBin.UseFallback = true; Vault.Enabled = true; }

    [Fact]
    public void ListsRecycledItemsWithOriginalPath()
    {
        var f = File("Documents/report.pdf", 4_000);
        RecycleBin.Recycle(f);
        var e = Assert.Single(RecycleBin.List());
        Assert.True(Fs.SamePath(f, e.Original));
        Assert.Equal(4_000, e.Size);
        Assert.True((DateTime.UtcNow - e.DeletedUtc).TotalMinutes < 5);
    }

    [Fact]
    public void RestoreNeverOverwrites()
    {
        var f = File("Documents/a.txt", 100);
        RecycleBin.Recycle(f);
        var e = RecycleBin.List().Single();
        File("Documents/a.txt", 50);   // 原来的位置又有了同名文件
        Assert.NotNull(RecycleBin.RestoreEntry(e));
        Assert.Equal(50, new FileInfo(f).Length);
        // 放到别的文件夹可以
        var other = Dir("Restored");
        Assert.Null(RecycleBin.RestoreEntry(e, other));
        Assert.Equal(100, new FileInfo(Path.Combine(other, "a.txt")).Length);
        Assert.Empty(RecycleBin.List());
    }

    [Fact]
    public void EmptyKeepsItemsInVaultForSevenDays()
    {
        var f = File("Documents/keep.bin", 2_000);
        RecycleBin.Recycle(f);
        RecycleBin.Empty();
        Assert.Empty(RecycleBin.List());
        var kept = Assert.Single(Vault.Items());
        Assert.True(Fs.SamePath(f, kept.Original));
        Assert.Equal(0, Vault.PurgeExpired(DateTime.UtcNow.AddDays(6)));
        Assert.Null(Vault.Restore(kept));
        Assert.True(System.IO.File.Exists(f));
        Assert.Empty(Vault.Items());
    }

    [Fact]
    public void ExpiredVaultItemsArePurged()
    {
        var f = File("Documents/old.bin", 2_000);
        RecycleBin.Recycle(f);
        Vault.Keep(RecycleBin.List(), DateTime.UtcNow.AddDays(-8));
        Assert.Single(Vault.Items());
        Assert.Equal(1, Vault.PurgeExpired());
        Assert.Empty(Vault.Items());
    }

    [Fact]
    public void VaultOffEmptiesForReal()
    {
        Vault.Enabled = false;
        RecycleBin.Recycle(File("Documents/x.bin", 500));
        RecycleBin.Empty();
        Assert.Empty(RecycleBin.List());
        Assert.Empty(Vault.Items());
        Vault.Enabled = true;
    }
}

/// <summary>自动更新: 签名、版本比较、核对下载、替换 exe</summary>
public class UpdaterTests : FakeHome
{
    static (string Priv, string Pub) Keys()
    {
        using var k = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        return (Convert.ToBase64String(k.ExportPkcs8PrivateKey()), Convert.ToBase64String(k.ExportSubjectPublicKeyInfo()));
    }

    static byte[] Sign(byte[] data, string priv)
    {
        using var k = System.Security.Cryptography.ECDsa.Create();
        k.ImportPkcs8PrivateKey(Convert.FromBase64String(priv), out _);
        return k.SignData(data, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.DSASignatureFormat.Rfc3279DerSequence);
    }

    static byte[] ManifestJson(string url = "https://github.com/Luymnfield/spacious-windows/releases/download/v9.0.0/Spacious.exe") =>
        System.Text.Encoding.UTF8.GetBytes($$"""{"version":"9.0.0","url":"{{url}}","size":10,"sha256":"{{new string('a', 64)}}","notes":"x"}""");

    [Fact]
    public void AcceptsOnlyCorrectSignature()
    {
        var (priv, pub) = Keys();
        var data = ManifestJson();
        var m = Updater.Parse(data, Sign(data, priv), pub);
        Assert.NotNull(m);
        Assert.Equal("9.0.0", m!.Version);
        // 改动过的内容 / 别的密钥签的: 拒绝
        var tampered = (byte[])data.Clone();
        tampered[5] ^= 1;
        Assert.Null(Updater.Parse(tampered, Sign(data, priv), pub));
        var (other, _) = Keys();
        Assert.Null(Updater.Parse(data, Sign(data, other), pub));
        // 签名对, 但下载地址不是本项目的 Release: 拒绝
        var evil = ManifestJson("https://example.com/Spacious.exe");
        Assert.Null(Updater.Parse(evil, Sign(evil, priv), pub));
    }

    [Fact]
    public void ComparesVersions()
    {
        Assert.True(Updater.IsNewer("1.7.0", new Version(1, 5, 1, 0)));
        Assert.False(Updater.IsNewer("1.5.1", new Version(1, 5, 1, 0)));
        Assert.False(Updater.IsNewer("1.4.9", new Version(1, 5, 1)));
        Assert.False(Updater.IsNewer("garbage", new Version(1, 0, 0)));
    }

    [Fact]
    public void ChecksDownloadAndSwapsExe()
    {
        var exe = File("app/Spacious.exe", 100);
        var dl = File("app/new.exe", 200);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.IO.File.ReadAllBytes(dl)));
        Assert.True(Updater.Matches(dl, new Updater.Manifest("2.0.0", "u", 200, hash, null)));
        Assert.False(Updater.Matches(dl, new Updater.Manifest("2.0.0", "u", 201, hash, null)));
        Updater.Install(exe, dl);
        Assert.Equal(200, new FileInfo(exe).Length);
        Assert.Equal(100, new FileInfo(Updater.OldPath(exe)).Length);
        Updater.CleanupOld(exe);
        Assert.False(System.IO.File.Exists(Updater.OldPath(exe)));
    }

    [Fact]
    public void ShippedPublicKeyIsP256()
    {
        using var k = System.Security.Cryptography.ECDsa.Create();
        k.ImportSubjectPublicKeyInfo(Convert.FromBase64String(Updater.PublicKey), out _);
        Assert.Equal(256, k.KeySize);
    }
}
