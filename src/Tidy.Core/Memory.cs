using System.Diagnostics;
using System.Runtime.Versioning;
using static Toolula.Tidy.Strings;

namespace Toolula.Tidy;

public enum Pressure { Normal, Elevated, High }

public sealed record MemorySnapshot(ulong Total, ulong Available, uint LoadPercent, ulong CommitUsed, ulong CommitLimit)
{
    public ulong Used => Total > Available ? Total - Available : 0;
    public double UsedFraction => Total == 0 ? 0 : (double)Used / Total;
    /// <summary>和 Windows 任务管理器一样按「内存使用率」分三档</summary>
    public Pressure Pressure => LoadPercent < 75 ? Pressure.Normal : LoadPercent < 90 ? Pressure.Elevated : Pressure.High;
}

/// <summary>整理内存的结果: Freed = 多出来的可用内存 (实际量出来的, 不是估计)</summary>
public sealed record TrimResult(MemorySnapshot Before, MemorySnapshot After, long Freed, int Processes);

/// <summary>网速: 所有正在用的网卡 (不含回环和隧道) 每秒收发的字节数</summary>
public sealed class NetSpeed
{
    long lastSent = -1, lastRecv = -1;
    long lastTicks;

    public double UpPerSecond { get; private set; }
    public double DownPerSecond { get; private set; }

    public void Sample()
    {
        long sent = 0, recv = 0;
        try
        {
            foreach (var n in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                if (n.NetworkInterfaceType is System.Net.NetworkInformation.NetworkInterfaceType.Loopback
                    or System.Net.NetworkInformation.NetworkInterfaceType.Tunnel) continue;
                var s = n.GetIPStatistics();
                sent += s.BytesSent;
                recv += s.BytesReceived;
            }
        }
        catch (Exception) { return; }
        long now = Stopwatch.GetTimestamp();
        if (lastSent >= 0)
        {
            double secs = Math.Max(0.2, (double)(now - lastTicks) / Stopwatch.Frequency);
            UpPerSecond = Math.Max(0, sent - lastSent) / secs;
            DownPerSecond = Math.Max(0, recv - lastRecv) / secs;
        }
        lastSent = sent; lastRecv = recv; lastTicks = now;
    }

    /// <summary>拆成数字和单位, 悬浮窗里分两行显示: ("3.8", "K/s")</summary>
    public static (string Value, string Unit) Split(double bytesPerSecond)
    {
        var s = Short(bytesPerSecond);
        int sp = s.IndexOf(' ');
        return sp > 0 ? (s[..sp], s[(sp + 1)..]) : (s, "");
    }

    /// <summary>短格式 (提示里): 0 K/s, 5.2 K/s, 12 M/s</summary>
    public static string Short(double bytesPerSecond)
    {
        double k = bytesPerSecond / 1024;
        if (k < 0.05) return "0 K/s";
        if (k < 10) return $"{k:0.0} K/s";
        if (k < 1000) return $"{k:0} K/s";
        double m = k / 1024;
        return m < 10 ? $"{m:0.0} M/s" : $"{m:0} M/s";
    }
}

public static class PressureText
{
    public static string Title(this Pressure p) => p switch
    {
        Pressure.Normal => L("正常"),
        Pressure.Elevated => L("偏高"),
        _ => L("紧张"),
    };
}

/// <summary>占用内存的一组进程 (同一个程序的多个进程合在一起)</summary>
public sealed class ProcessGroup
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public string? ExePath { get; init; }
    public long Bytes { get; set; }
    public List<int> Pids { get; } = [];
    /// <summary>有窗口 (可以正常退出)</summary>
    public bool HasWindow { get; set; }
    public int Count => Pids.Count;
    public string CountText => Count == 1 ? L("1 个进程") : L("%@ 个进程", Count);
    public string SizeText => Toolula.Tidy.Bytes.Format(Bytes);
}

public static class MemoryInfo
{
    public static MemorySnapshot Read()
    {
        if (OperatingSystem.IsWindows()) return ReadWindows();
        var gc = GC.GetGCMemoryInfo();
        ulong total = (ulong)gc.TotalAvailableMemoryBytes;
        ulong used = (ulong)Math.Min(gc.MemoryLoadBytes, gc.TotalAvailableMemoryBytes);
        return new MemorySnapshot(total, total - used, total == 0 ? 0 : (uint)(used * 100 / total), used, total);
    }

    [SupportedOSPlatform("windows")]
    static MemorySnapshot ReadWindows()
    {
        var m = new Native.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        if (!Native.GlobalMemoryStatusEx(ref m)) return new MemorySnapshot(0, 0, 0, 0, 0);
        return new MemorySnapshot(m.ullTotalPhys, m.ullAvailPhys, m.dwMemoryLoad,
                                  m.ullTotalPageFile - m.ullAvailPageFile, m.ullTotalPageFile);
    }

    static readonly Dictionary<string, string> NameCache = new(Fs.PathComparer);

    /// <summary>占用内存最多的程序 (同一个程序的多个进程合在一起)</summary>
    public static List<ProcessGroup> TopGroups(int count = 12)
    {
        var groups = new Dictionary<string, ProcessGroup>(Fs.PathComparer);
        int self = Environment.ProcessId;
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.Id is 0 or 4 || p.Id == self) continue;
                    long bytes = p.WorkingSet64;
                    string? exe = OperatingSystem.IsWindows() ? Native.ProcessPath(p.Id) : null;
                    var key = exe ?? p.ProcessName;
                    if (!groups.TryGetValue(key, out var g))
                    {
                        g = new ProcessGroup { Key = key, Name = DisplayName(exe, p.ProcessName), ExePath = exe };
                        groups[key] = g;
                    }
                    g.Bytes += bytes;
                    g.Pids.Add(p.Id);
                    if (OperatingSystem.IsWindows() && p.MainWindowHandle != IntPtr.Zero) g.HasWindow = true;
                }
                catch (Exception) { }
            }
        }
        return groups.Values.OrderByDescending(g => g.Bytes).Take(count).ToList();
    }

    /// <summary>程序的显示名 (文件说明), 没有就用进程名</summary>
    public static string DisplayName(string? exe, string fallback)
    {
        if (exe == null) return fallback;
        lock (NameCache)
        {
            if (NameCache.TryGetValue(exe, out var n)) return n;
        }
        string name = fallback;
        try
        {
            var v = FileVersionInfo.GetVersionInfo(exe);
            if (!string.IsNullOrWhiteSpace(v.FileDescription)) name = v.FileDescription.Trim();
            else if (!string.IsNullOrWhiteSpace(v.ProductName)) name = v.ProductName.Trim();
        }
        catch (Exception) { }
        lock (NameCache) NameCache[exe] = name;
        return name;
    }

    /// <summary>正在运行的程序名 (小写, 不带 .exe): 扫描时用来跳过正在用的缓存</summary>
    public static HashSet<string> RunningProcessNames()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try { set.Add(p.ProcessName.ToLowerInvariant()); } catch (Exception) { }
            }
        }
        return set;
    }

    /// <summary>
    /// 整理内存: 让后台程序把暂时不用的内存交还给系统 (EmptyWorkingSet), 不结束任何程序, 不丢数据.
    /// 只处理自己有权限的进程 (普通权限下就是自己账户的程序), 跳过正在最前面使用的程序.
    /// 代价: 切回这些程序时, 要用的内存会重新读回来, 第一下可能稍慢.
    /// </summary>
    public static TrimResult Trim()
    {
        var before = Read();
        int trimmed = 0;
        if (OperatingSystem.IsWindows())
        {
            int fg = Native.ForegroundProcessId();
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    try
                    {
                        if (p.Id is 0 or 4 || p.Id == fg) continue;
                        if (Native.TrimWorkingSet(p.Id)) trimmed++;
                    }
                    catch (Exception) { }
                }
            }
            Thread.Sleep(700);   // 交还的内存要过一会儿才算进「可用」
        }
        var after = Read();
        long freed = (long)after.Available - (long)before.Available;
        return new TrimResult(before, after, Math.Max(0, freed), trimmed);
    }

    /// <summary>退出一组进程. force: 强制结束 (不保存). 返回没能结束的原因</summary>
    public static string? Quit(ProcessGroup g, bool force)
    {
        var errors = new List<string>();
        foreach (var pid in g.Pids)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                if (force) p.Kill(entireProcessTree: true);
                else if (!p.CloseMainWindow()) continue;   // 没有窗口的后台进程: 正常退出时跳过
            }
            catch (ArgumentException) { }   // 已经退出了
            catch (Exception e) { errors.Add(Safety.Reason(e)); }
        }
        return errors.Count == 0 ? null : errors[0];
    }
}
