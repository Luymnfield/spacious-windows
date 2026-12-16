using System.Text;

namespace Toolula.Tidy.Tests;

/// <summary>Spacious 1.5 移植过来的功能: 系统数据、安装包、腾出空间、变化记录、硬盘提醒、残留、维护命令白名单</summary>
public class SpaciousTests : FakeHome
{
    static CleanItem Item(string id, long size, bool safe = true, string? note = null) =>
        new() { Id = id, Paths = [id], PathSizes = [size], Name = id, Size = size, Safe = safe, Note = note };

    // MARK: 系统数据

    [Fact]
    public void SystemDataFindsModelsAndVmsOnlyInKnownPlaces()
    {
        File(".cache/huggingface/hub/models--org--llama/blobs/a.bin", 2_000_000);
        File(".cache/huggingface/hub/version.txt", 2_000_000);
        File("VirtualBox VMs/Ubuntu/disk.vdi", 1_500_000);
        File(".rustup/toolchains/stable-x86_64/lib/a.rlib", 1_200_000);
        var items = SystemData.Scan().Items.Where(i => i.Command == null).ToList();
        Assert.Contains(items, i => i.Name == "Hugging Face · org/llama");
        Assert.Contains(items, i => i.Paths[0] == P("VirtualBox VMs/Ubuntu"));
        Assert.Contains(items, i => i.Paths[0] == P(".rustup/toolchains/stable-x86_64"));
        Assert.DoesNotContain(items, i => i.Paths[0].EndsWith("version.txt", StringComparison.Ordinal));
        Assert.All(items, i => Assert.True(SystemData.Allowed(i.Paths[0])));
    }

    [Fact]
    public void SystemDataAllowedRejectsOtherPaths()
    {
        Dir(".cache/huggingface/hub/models--a--b");
        Assert.True(SystemData.Allowed(P(".cache/huggingface/hub/models--a--b")));
        Assert.False(SystemData.Allowed(P(".cache/huggingface/hub")));
        Assert.False(SystemData.Allowed(P(".cache/huggingface/hub/notamodel")));
        Assert.False(SystemData.Allowed(P("Documents")));
        Assert.False(SystemData.Allowed(Home));
    }

    // MARK: 安装包

    [Theory]
    [InlineData("tool.msi", true)]
    [InlineData("Ubuntu-24.04.iso", true)]
    [InlineData("App.msixbundle", true)]
    [InlineData("VSCodeUserSetup-x64-1.95.exe", true)]
    [InlineData("python-3.13.0-amd64.exe", true)]
    [InlineData("vc_redist.x64.exe", true)]
    [InlineData("putty.exe", false)]
    [InlineData("notes.txt", false)]
    public void InstallerNames(string name, bool expected) => Assert.Equal(expected, Scanner.IsInstaller(name));

    [Fact]
    public void InstallersAreFoundAndNeverPreselected()
    {
        File("Downloads/setup.msi", 3000);
        File("Downloads/Tools/AppSetup.exe", 3000);
        File("Downloads/putty.exe", 3000);
        File("Documents/report.docx", 3000);
        var r = Scanner.Scan(CategoryKind.Installers, Ctx());
        Assert.Equal(2, r.Items.Count);
        Assert.All(r.Items, i => Assert.False(i.Selected));
        Assert.True(Safety.Allowed(P("Downloads/setup.msi"), CategoryKind.Installers));
        Assert.False(Safety.Allowed(P("Downloads/putty.exe"), CategoryKind.Installers));
        Assert.False(Safety.Allowed(P("Documents/report.docx"), CategoryKind.Installers));
    }

    // MARK: 腾出空间

    [Fact]
    public void PlannerPrefersSafeThenReviewAndNeverYourFiles()
    {
        var states = new (CategoryKind, IEnumerable<CleanItem>)[]
        {
            (CategoryKind.AppCaches, [Item("a", 3_000), Item("b", 1_000), Item("run", 9_000, note: "正在运行")]),
            (CategoryKind.SystemData, [Item("model", 10_000, safe: false)]),
            (CategoryKind.Downloads, [Item("big.zip", 100_000)]),
            (CategoryKind.RecycleBin, [Item("bin", 50_000)]),
        };
        var small = SelectionPlanner.Plan(states, 3_500, out var s1);
        Assert.Equal(["AppCaches|a", "AppCaches|b"], small.Order().ToArray());
        Assert.Equal(4_000, s1);
        var big = SelectionPlanner.Plan(states, 1_000_000, out var s2);
        Assert.Contains("SystemData|model", big);
        Assert.Contains("RecycleBin|bin", big);
        Assert.DoesNotContain("Downloads|big.zip", big);
        Assert.DoesNotContain("AppCaches|run", big);
        Assert.Equal(64_000, s2);
    }

    // MARK: 变化记录

    [Fact]
    public void HistoryMarksGrowthNewAndCameBack()
    {
        var h = new ScanHistory();
        var day0 = new DateTime(2026, 1, 1, 10, 0, 0);
        h.Record(CategoryKind.Developer, [Item("npm", 100_000_000), Item("pip", 60_000_000)], day0);
        h.MarkCleaned(CategoryKind.Developer, ["pip"], day0.AddHours(1));
        var now = day0.AddDays(8);
        var items = new[] { Item("npm", 400_000_000), Item("pip", 70_000_000), Item("cargo", 90_000_000) };
        h.Annotate(CategoryKind.Developer, items, now);
        Assert.Equal(300_000_000, items[0].Growth);
        Assert.True(items[1].CameBack);
        Assert.True(items[2].IsNew);
        h.Record(CategoryKind.Developer, items, now);
        Assert.Equal(400_000_000, h.WeeklyGrowth(now));
        Assert.True(ScanHistory.Due(null));
        Assert.False(ScanHistory.Due(now.AddDays(-2), now));
        Assert.True(ScanHistory.Due(now.AddDays(-7), now));
    }

    [Fact]
    public void LowSpaceFiresOnceUntilRecovered()
    {
        const long total = 500_000_000_000;   // 线: 25 GB
        Assert.Equal(25_000_000_000, LowSpace.Threshold(total));
        Assert.Equal(20_000_000_000, LowSpace.Threshold(100_000_000_000));
        var (fire, fired) = LowSpace.ShouldFire(10_000_000_000, total, false);
        Assert.True(fire); Assert.True(fired);
        (fire, fired) = LowSpace.ShouldFire(12_000_000_000, total, fired);
        Assert.False(fire); Assert.True(fired);
        (fire, fired) = LowSpace.ShouldFire(27_000_000_000, total, fired);   // 还没超过线 + 5 GB
        Assert.True(fired);
        (fire, fired) = LowSpace.ShouldFire(40_000_000_000, total, fired);
        Assert.False(fire); Assert.False(fired);
    }

    // MARK: 命令白名单和维护

    [Fact]
    public void CommandAllowlist()
    {
        Assert.True(Commands.Allowed(new([Commands.Sys("ipconfig.exe"), "/flushdns"])));
        Assert.False(Commands.Allowed(new([Commands.Sys("ipconfig.exe"), "/release"])));
        Assert.False(Commands.Allowed(new([Commands.Sys("ipconfig.exe"), "/flushdns"], Admin: true)));
        Assert.True(Commands.Allowed(new([Commands.Sys("netsh.exe"), "interface", "ip", "delete", "arpcache"], Admin: true)));
        Assert.False(Commands.Allowed(new([Commands.Sys("netsh.exe"), "interface", "ip", "delete", "arpcache"])));
        Assert.False(Commands.Allowed(new(["cmd.exe", "/c", "del", "*"])));
        Assert.False(Commands.Allowed(new([])));
    }

    [Fact]
    public void EveryMaintenanceTaskIsAllowlistedAndDoesNotRunInTests()
    {
        foreach (var t in Maintenance.Tasks())
        {
            var ran = new List<MaintenanceStep>();
            Maintenance.Run(t, ran.Add);
            Assert.Equal(t.Steps.Count, ran.Count);
            Assert.False(string.IsNullOrWhiteSpace(t.Preview));
        }
        Assert.Contains(Maintenance.Tasks(), t => t.RequiresAdmin);
        // 不传执行者时, 假个人文件夹 (测试) 里不会真的运行系统命令
        Assert.ThrowsAny<Exception>(() => Maintenance.Run(Maintenance.Tasks()[0]));
    }

    [Fact]
    public void OllamaListAndSizes()
    {
        var list = Commands.ParseOllamaList("NAME            ID              SIZE      MODIFIED\nllama3.2:3b     a80c4f17acd5    2.0 GB    3 weeks ago\nqwen2.5:0.5b    a8b0c5157701    397 MB    2 days ago\n");
        Assert.Equal([("llama3.2:3b", 2_000_000_000L), ("qwen2.5:0.5b", 397_000_000L)], list);
        Assert.Equal(1_500_000_000, Commands.ParseSize("1.5GB"));
        Assert.Equal(0, Commands.ParseSize("abc"));
    }

    // MARK: 残留

    [Fact]
    public void ShortcutTargetIsReadFromLinkInfo()
    {
        const string target = @"C:\Program Files\Gone\gone.exe";
        Assert.Equal(target, ShellLink.Parse(Lnk(target)));
        Assert.Null(ShellLink.Parse([1, 2, 3]));
    }

    /// <summary>最小的 .lnk: 只有 HasLinkInfo 和 Unicode 的本地路径</summary>
    static byte[] Lnk(string path)
    {
        var b = new List<byte>();
        var header = new byte[0x4C];
        BitConverter.GetBytes(0x4C).CopyTo(header, 0);
        BitConverter.GetBytes(0x2 | 0x80).CopyTo(header, 0x14);   // HasLinkInfo | IsUnicode
        b.AddRange(header);
        var unicode = Encoding.Unicode.GetBytes(path + "\0");
        var ansi = Encoding.ASCII.GetBytes(path + "\0");
        int headerSize = 0x24, volumeOff = headerSize, localOff = volumeOff + 0x10, uOff = localOff + ansi.Length + 1;
        int size = uOff + unicode.Length;
        var info = new byte[size];
        BitConverter.GetBytes(size).CopyTo(info, 0);
        BitConverter.GetBytes(headerSize).CopyTo(info, 4);
        BitConverter.GetBytes(1).CopyTo(info, 8);            // VolumeIDAndLocalBasePath
        BitConverter.GetBytes(volumeOff).CopyTo(info, 0x0C);
        BitConverter.GetBytes(localOff).CopyTo(info, 0x10);
        BitConverter.GetBytes(uOff).CopyTo(info, 0x1C);
        BitConverter.GetBytes(0x10).CopyTo(info, volumeOff);
        ansi.CopyTo(info, localOff);
        unicode.CopyTo(info, uOff);
        b.AddRange(info);
        return [.. b];
    }

    [Fact]
    public void InstalledTwiceKeepsNewestFirst()
    {
        var apps = new[]
        {
            new InstalledApp { Key = "HKCU\\a", Name = "Foo Editor 1.2 (x64)", Version = "1.2.0" },
            new InstalledApp { Key = "HKLM\\b", Name = "Foo Editor 2.0", Version = "2.0.1" },
            new InstalledApp { Key = "HKLM\\c", Name = "Bar", Version = "1.0" },
        };
        var g = Assert.Single(Orphans.InstalledTwice(apps));
        Assert.Equal("2.0.1", g.Apps[0].Version);
        Assert.True(Orphans.ParseVersion("v10.2") > Orphans.ParseVersion("9.9.9"));
    }

    [Fact]
    public void OrphanFoldersAreUnclaimedIdleAndRemovable()
    {
        File("AppData/Roaming/OldTool/data.bin", 6_000_000, DaysAgo(200));
        Directory.SetLastWriteTimeUtc(P("AppData/Roaming/OldTool"), DaysAgo(200));
        File("AppData/Roaming/FooEditor/data.bin", 6_000_000, DaysAgo(200));
        Directory.SetLastWriteTimeUtc(P("AppData/Roaming/FooEditor"), DaysAgo(200));
        File("AppData/Roaming/Fresh/data.bin", 6_000_000);
        var installed = new[] { new InstalledApp { Key = "k", Name = "Foo Editor" } };
        var found = Orphans.Scan(installed, new HashSet<string>());
        var item = Assert.Single(found);
        Assert.Equal(P("AppData/Roaming/OldTool"), item.Paths[0]);
        Assert.False(item.Selected);
        Assert.True(Orphans.Allowed(item.Paths[0]));
        Assert.False(Orphans.Allowed(P("AppData/Roaming")));
        Assert.False(Orphans.Allowed(P("AppData/Roaming/OldTool/data.bin")));
        Assert.False(Orphans.Allowed(P("AppData/Roaming/Microsoft")));
    }
}
