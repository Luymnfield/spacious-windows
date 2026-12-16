using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using static Toolula.Tidy.Strings;

namespace Toolula.Tidy;

/// <summary>电池 (台式机没有电池时为 null)</summary>
public sealed record BatteryInfo(int Percent, bool PluggedIn, bool Charging, int? MinutesLeft, int? HealthPercent, int? Cycles)
{
    public string Title => PluggedIn ? (Charging ? L("%@% · 正在充电", Percent) : L("%@% · 接着电源", Percent)) : L("%@% · 用电池", Percent);
    public string Sub
    {
        get
        {
            var parts = new List<string>();
            if (!PluggedIn && MinutesLeft is int m && m > 0) parts.Add(L("还能用 %@", Minutes(m)));
            if (HealthPercent is int h) parts.Add(L("电池健康 %@%", h));
            if (Cycles is int c && c > 0) parts.Add(L("充电 %@ 次", c));
            return string.Join(" · ", parts);
        }
    }

    public static string Minutes(int m) => m >= 60 ? L("%@ 小时 %@ 分", m / 60, m % 60) : L("%@ 分钟", m);
}

/// <summary>
/// 处理器的速度上限 (Windows 上没有不要管理员权限的温度读数, 用这个代替 Mac 版的「温控状态」):
/// 太热或电源设置限制时, Windows 会把处理器的速度上限降下来
/// </summary>
public sealed record CpuSpeed(int MaxMhz, int LimitMhz)
{
    public double LimitFraction => MaxMhz <= 0 ? 1 : Math.Clamp((double)LimitMhz / MaxMhz, 0, 1);
    public bool Throttled => LimitFraction < 0.9;
    public string Title => Throttled ? L("处理器降速了") : L("处理器全速");
    public string Detail => Throttled ? L("速度上限只有 %@%，可能是太热或电源模式在省电", (int)Math.Round(LimitFraction * 100)) : L("散热充裕，性能不受影响");
}

/// <summary>麦克风 / 摄像头正在被谁用 (Windows 隐私设置里记录的「正在使用」, 只读注册表, 不打开设备)</summary>
public sealed record PrivacyStatus(List<string> Microphone, List<string> Camera)
{
    public bool MicInUse => Microphone.Count > 0;
    public bool CamInUse => Camera.Count > 0;
    public string Summary => (MicInUse, CamInUse) switch
    {
        (true, true) => L("麦克风和摄像头正在使用"),
        (true, false) => L("麦克风正在使用"),
        (false, true) => L("摄像头正在使用"),
        _ => L("麦克风和摄像头都没在用"),
    };
    public static readonly PrivacyStatus None = new([], []);
}

/// <summary>CPU 占用最高的一组进程 (同一个程序的多个进程合在一起). Fraction: 占整台电脑的比例 (和任务管理器一样)</summary>
public sealed record CpuGroup(string Key, string Name, string? ExePath, double Fraction, long Bytes, List<int> Pids)
{
    public string CpuText => (Fraction * 100).ToString(Fraction < 0.1 ? "0.0" : "0", System.Globalization.CultureInfo.CurrentCulture) + "%";
}

/// <summary>系统监控: 每次 Sample() 读一次 (两次之间的差值算速度)</summary>
public sealed class SystemMonitor : IDisposable
{
    public double Cpu { get; private set; }
    public double DiskReadPerSecond { get; private set; }
    public double DiskWritePerSecond { get; private set; }
    /// <summary>GPU 占用 0…1 (读不到时 null)</summary>
    public double? Gpu { get; private set; }
    public long? GpuMemory { get; private set; }
    public List<CpuGroup> TopCpu { get; private set; } = [];

    ulong lastIdle, lastKernel, lastUser;
    readonly Pdh? pdh;
    readonly Dictionary<int, (TimeSpan Cpu, long Ticks)> lastProc = [];

    public SystemMonitor()
    {
        if (OperatingSystem.IsWindows())
        {
            try { pdh = new Pdh(); } catch (Exception) { pdh = null; }
        }
    }

    public void Dispose() => pdh?.Dispose();

    public void Sample(bool processes)
    {
        if (!OperatingSystem.IsWindows()) return;
        SampleCpu();
        if (pdh != null)
        {
            pdh.Collect();
            DiskReadPerSecond = pdh.Sum(0) ?? 0;
            DiskWritePerSecond = pdh.Sum(1) ?? 0;
            Gpu = pdh.Max3D() is double g ? Math.Clamp(g / 100, 0, 1) : null;
            GpuMemory = pdh.Sum(3) is double m ? (long)m : null;
        }
        if (processes) TopCpu = SampleProcesses();
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

    void SampleCpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return;
        if (lastKernel != 0)
        {
            ulong i = idle - lastIdle, k = kernel - lastKernel, u = user - lastUser;
            ulong total = k + u;   // kernel 里包含 idle
            Cpu = total == 0 ? 0 : Math.Clamp(1 - (double)i / total, 0, 1);
        }
        lastIdle = idle; lastKernel = kernel; lastUser = user;
    }

    [SupportedOSPlatform("windows")]
    List<CpuGroup> SampleProcesses()
    {
        long now = Stopwatch.GetTimestamp();
        int cores = Environment.ProcessorCount;
        var groups = new Dictionary<string, (string Name, string? Exe, double Frac, long Bytes, List<int> Pids)>(Fs.PathComparer);
        var seen = new HashSet<int>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.Id is 0 or 4) continue;
                    var cpu = p.TotalProcessorTime;
                    seen.Add(p.Id);
                    double frac = 0;
                    if (lastProc.TryGetValue(p.Id, out var prev))
                    {
                        double secs = (double)(now - prev.Ticks) / Stopwatch.Frequency;
                        if (secs > 0.1) frac = Math.Max(0, (cpu - prev.Cpu).TotalSeconds) / secs / cores;
                    }
                    lastProc[p.Id] = (cpu, now);
                    var exe = Native.ProcessPath(p.Id);
                    var key = exe ?? p.ProcessName;
                    if (!groups.TryGetValue(key, out var g)) g = (MemoryInfo.DisplayName(exe, p.ProcessName), exe, 0, 0, []);
                    g.Frac += frac;
                    g.Bytes += p.WorkingSet64;
                    g.Pids.Add(p.Id);
                    groups[key] = g;
                }
                catch (Exception) { }   // 系统进程读不到 CPU 时间: 跳过
            }
        }
        foreach (var gone in lastProc.Keys.Where(id => !seen.Contains(id)).ToList()) lastProc.Remove(gone);
        return groups.Select(kv => new CpuGroup(kv.Key, kv.Value.Name, kv.Value.Exe, Math.Min(1, kv.Value.Frac), kv.Value.Bytes, kv.Value.Pids))
            .Where(g => g.Fraction > 0.001).OrderByDescending(g => g.Fraction).Take(10).ToList();
    }

    // MARK: 电池

    public static BatteryInfo? Battery()
    {
        if (!OperatingSystem.IsWindows() || !Native.GetSystemPowerStatus(out var s)) return null;
        // BatteryFlag 128 = 没有电池; 255 = 未知
        if (s.BatteryFlag == 128 || s.BatteryFlag == 255 || s.BatteryLifePercent > 100) return null;
        var (health, cycles) = BatteryHealthCache.Get();
        return new BatteryInfo(s.BatteryLifePercent, s.ACLineStatus == 1, (s.BatteryFlag & 8) != 0,
                               s.BatteryLifeTime > 0 ? s.BatteryLifeTime / 60 : null, health, cycles);
    }

    // MARK: 处理器速度上限

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESSOR_POWER_INFORMATION
    {
        public uint Number, MaxMhz, CurrentMhz, MhzLimit, MaxIdleState, CurrentIdleState;
    }

    [DllImport("powrprof.dll")]
    static extern uint CallNtPowerInformation(int level, IntPtr input, uint inputLength, [Out] PROCESSOR_POWER_INFORMATION[] output, uint outputLength);

    public static CpuSpeed? Speed()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            int n = Environment.ProcessorCount;
            var arr = new PROCESSOR_POWER_INFORMATION[n];
            uint size = (uint)(Marshal.SizeOf<PROCESSOR_POWER_INFORMATION>() * n);
            if (CallNtPowerInformation(11, IntPtr.Zero, 0, arr, size) != 0) return null;
            int max = (int)arr.Max(a => a.MaxMhz);
            int limit = (int)arr.Average(a => (double)a.MhzLimit);
            return max > 0 ? new CpuSpeed(max, limit) : null;
        }
        catch (Exception) { return null; }
    }

    // MARK: 麦克风 / 摄像头

    public static PrivacyStatus Privacy()
    {
        if (!OperatingSystem.IsWindows()) return PrivacyStatus.None;
        return new PrivacyStatus(InUse("microphone"), InUse("webcam"));
    }

    [SupportedOSPlatform("windows")]
    static List<string> InUse(string capability)
    {
        var list = new List<string>();
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\{capability}");
            if (root == null) return list;
            void Check(RegistryKey parent, bool packaged)
            {
                foreach (var name in parent.GetSubKeyNames())
                {
                    if (name == "NonPackaged") continue;
                    using var k = parent.OpenSubKey(name);
                    if (k == null) continue;
                    var start = k.GetValue("LastUsedTimeStart") as long? ?? 0;
                    var stop = k.GetValue("LastUsedTimeStop") as long? ?? -1;
                    if (start > 0 && stop == 0) list.Add(packaged ? PackageName(name) : Path.GetFileNameWithoutExtension(name.Replace('#', '\\')));
                }
            }
            Check(root, true);
            using var np = root.OpenSubKey("NonPackaged");
            if (np != null) Check(np, false);
        }
        catch (Exception) { }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>"Microsoft.WindowsCamera_8wekyb3d8bbwe" → "WindowsCamera"</summary>
    static string PackageName(string family)
    {
        var n = family.Split('_')[0];
        var dot = n.LastIndexOf('.');
        return dot >= 0 && dot < n.Length - 1 ? n[(dot + 1)..] : n;
    }

    // MARK: PDH (性能计数器, 用英文名字添加, 中文等系统上也能用)

    sealed class Pdh : IDisposable
    {
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string? source, IntPtr user, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, out uint count, IntPtr buffer);

        const uint PDH_FMT_DOUBLE = 0x200, PDH_FMT_NOCAP100 = 0x8000, PDH_MORE_DATA = 0x800007D2;

        readonly IntPtr query;
        readonly IntPtr[] counters = new IntPtr[4];

        public Pdh()
        {
            if (PdhOpenQueryW(null, IntPtr.Zero, out query) != 0) throw new InvalidOperationException();
            string[] paths =
            [
                @"\PhysicalDisk(_Total)\Disk Read Bytes/sec",
                @"\PhysicalDisk(_Total)\Disk Write Bytes/sec",
                @"\GPU Engine(*engtype_3D)\Utilization Percentage",
                @"\GPU Adapter Memory(*)\Dedicated Usage",
            ];
            for (int i = 0; i < paths.Length; i++)
                if (PdhAddEnglishCounterW(query, paths[i], IntPtr.Zero, out counters[i]) != 0) counters[i] = IntPtr.Zero;
            PdhCollectQueryData(query);
        }

        public void Collect() => PdhCollectQueryData(query);

        List<(string Name, double Value)>? Values(int i)
        {
            if (counters[i] == IntPtr.Zero) return null;
            uint size = 0;
            var r = PdhGetFormattedCounterArrayW(counters[i], PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref size, out _, IntPtr.Zero);
            if (r != PDH_MORE_DATA || size == 0) return null;
            var buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArrayW(counters[i], PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref size, out var count, buf) != 0) return null;
                var list = new List<(string, double)>();
                int itemSize = IntPtr.Size + 16;   // PDH_FMT_COUNTERVALUE_ITEM_W: szName 指针 + { CStatus(4) + 对齐(4) + double(8) }
                for (int k = 0; k < count; k++)
                {
                    var p = buf + k * itemSize;
                    var name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(p)) ?? "";
                    var status = Marshal.ReadInt32(p + IntPtr.Size);
                    if (status != 0) continue;
                    list.Add((name, BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p + IntPtr.Size + 8))));
                }
                return list;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        public double? Sum(int i) => Values(i)?.Sum(v => v.Value);

        /// <summary>GPU: 每个进程每个 3D 引擎一项; 按显卡 (luid) 加起来, 取最忙的那块</summary>
        public double? Max3D()
        {
            var v = Values(2);
            if (v == null || v.Count == 0) return v == null ? null : 0;
            return v.GroupBy(x => { var s = x.Name; var a = s.IndexOf("luid_", StringComparison.Ordinal); return a >= 0 ? s[a..Math.Min(s.Length, a + 27)] : ""; })
                    .Max(g => g.Sum(x => x.Value));
        }

        public void Dispose() => PdhCloseQuery(query);
    }
}

/// <summary>电池健康和充电次数 (WMI, 读一次要一点时间: 每 10 分钟读一次)</summary>
static class BatteryHealthCache
{
    static (int?, int?) value;
    static DateTime at = DateTime.MinValue;

    public static (int? Health, int? Cycles) Get()
    {
        if ((DateTime.Now - at).TotalMinutes < 10) return value;
        at = DateTime.Now;
        if (!OperatingSystem.IsWindows()) return value = (null, null);
        try
        {
            long full = WmiLong(@"root\wmi", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", "FullChargedCapacity");
            long design = WmiLong(@"root\wmi", "SELECT DesignedCapacity FROM BatteryStaticData", "DesignedCapacity");
            long cycles = WmiLong(@"root\wmi", "SELECT CycleCount FROM BatteryCycleCount", "CycleCount");
            int? health = full > 0 && design > 0 ? (int)Math.Min(100, Math.Round(full * 100.0 / design)) : null;
            value = (health, cycles > 0 ? (int)cycles : null);
        }
        catch (Exception) { value = (null, null); }
        return value;
    }

    [SupportedOSPlatform("windows")]
    static long WmiLong(string scope, string query, string prop)
    {
        try
        {
            using var s = new System.Management.ManagementObjectSearcher(scope, query);
            foreach (var o in s.Get())
                using (o)
                    if (o[prop] is { } v) return Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception) { }
        return 0;
    }
}

/// <summary>硬盘健康 (Windows 存储管理的 MSFT_PhysicalDisk, 不需要管理员权限)</summary>
public sealed record DiskHealth(string Name, string Media, int Status)
{
    public bool Healthy => Status == 0;
    public string StatusText => Status switch { 0 => L("健康"), 1 => L("有警告"), 2 => L("不健康"), _ => L("未知") };

    public static List<DiskHealth> Read()
    {
        var list = new List<DiskHealth>();
        if (!OperatingSystem.IsWindows()) return list;
        try
        {
            using var s = new System.Management.ManagementObjectSearcher(@"root\Microsoft\Windows\Storage",
                "SELECT FriendlyName, MediaType, HealthStatus FROM MSFT_PhysicalDisk");
            foreach (var o in s.Get())
            {
                using (o)
                {
                    var media = Convert.ToInt32(o["MediaType"] ?? 0, System.Globalization.CultureInfo.InvariantCulture) switch { 3 => "HDD", 4 => "SSD", 5 => "SCM", _ => "" };
                    list.Add(new DiskHealth((o["FriendlyName"] as string ?? "").Trim(), media,
                                            Convert.ToInt32(o["HealthStatus"] ?? 5, System.Globalization.CultureInfo.InvariantCulture)));
                }
            }
        }
        catch (Exception) { }
        return list;
    }
}
