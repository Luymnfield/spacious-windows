using System.Text;
using System.Text.Json;
using static Toolula.Tidy.Strings;

namespace Toolula.Tidy;

public enum AgentKind { Claude, Codex, Gemini }

/// <summary>一段时间里的用量</summary>
public sealed class AgentWindow
{
    public long Input, Output, CacheCreation, CacheRead;
    public int Requests;
    public HashSet<string> SessionIds { get; } = [];
    public long Direct => Input + Output;
    public long All => Input + Output + CacheCreation + CacheRead;
    public int Sessions => SessionIds.Count;

    public void Add(AgentRecord r)
    {
        Input += r.Input; Output += r.Output; CacheCreation += r.CacheCreation; CacheRead += r.CacheRead;
        Requests++;
        SessionIds.Add(r.Session);
    }
}

public sealed record AgentRecord(string Key, AgentKind Agent, string Model, string Session, DateTime Time,
                                 long Input, long Output, long CacheCreation, long CacheRead);

public sealed record AgentSummary(AgentKind Agent, string Label, AgentWindow Last5h, AgentWindow Today, DateTime? LastActivity, bool RateLimited, DateTime? ResetsAt);

public sealed record AgentSnapshot(DateTime ScannedAt, List<AgentSummary> Agents, AgentWindow Last5h, AgentWindow Today)
{
    public bool Detected => Agents.Count > 0;
    public static readonly AgentSnapshot Empty = new(DateTime.MinValue, [], new AgentWindow(), new AgentWindow());
}

/// <summary>
/// AI 编程助手用量: 只读本机 Claude Code、Codex、Gemini CLI 自己写的会话记录 (~\.claude\projects、~\.codex\sessions、~\.gemini\tmp),
/// 算出最近 5 小时和今天用了多少 token. 不联网、不读对话内容以外的东西, 也不把任何东西传出去.
/// 大文件按「上次读到哪里」增量读取.
/// </summary>
public sealed class AgentUsage
{
    public const double FiveHours = 5 * 3600;
    /// <summary>超过这么久没改过的记录文件不读 (不影响 5 小时和今天的统计)</summary>
    const double StaleSeconds = 36 * 3600;

    sealed class FileState
    {
        public DateTime Mtime;
        public long Size, Offset;
        public int Lines;
        public Dictionary<string, AgentRecord> Records { get; } = [];
        public string CodexSession = "", CodexModel = "codex";
        public long PrevIn, PrevCached, PrevOut;
        public DateTime? RateLimitAt, ResetsAt;
    }

    readonly Dictionary<string, FileState> cache = new(Fs.PathComparer);

    public static string Label(AgentKind a) => a switch { AgentKind.Claude => "Claude Code", AgentKind.Codex => "Codex", _ => "Gemini CLI" };

    public AgentSnapshot Scan(DateTime? nowArg = null, string? home = null)
    {
        var now = nowArg ?? DateTime.Now;
        home ??= Env.UserProfile;
        var since5h = now.AddSeconds(-FiveHours);
        var today = now.Date;
        var agents = new List<AgentSummary>();
        var all5h = new AgentWindow();
        var allToday = new AgentWindow();

        var codexHome = Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } ch && !Env.IsFake ? ch : Path.Combine(home, ".codex");
        var sources = new (AgentKind Kind, string Dir, Func<string, bool> Match, Action<string, FileState, DateTime> Parse)[]
        {
            (AgentKind.Claude, Path.Combine(home, ".claude", "projects"), p => p.EndsWith(".jsonl", Fs.Cmp), ParseClaude),
            (AgentKind.Codex, Path.Combine(codexHome, "sessions"), p => p.EndsWith(".jsonl", Fs.Cmp), ParseCodex),
            (AgentKind.Gemini, Path.Combine(home, ".gemini", "tmp"), p => p.EndsWith(".json", Fs.Cmp) && p.Contains("chats", Fs.Cmp), ParseGemini),
        };
        foreach (var (kind, dir, match, parse) in sources)
        {
            if (!Directory.Exists(dir)) continue;
            var w5 = new AgentWindow();
            var wd = new AgentWindow();
            DateTime? last = null, limitAt = null, resets = null;
            foreach (var f in Files(dir, 5, match))
            {
                DateTime mtime; long size;
                try { var fi = new FileInfo(f); mtime = fi.LastWriteTime; size = fi.Length; }
                catch (Exception) { continue; }
                if ((now - mtime).TotalSeconds > StaleSeconds) continue;
                if (!cache.TryGetValue(f, out var st) || size < st.Size) { st = new FileState(); cache[f] = st; }
                if (st.Mtime != mtime || st.Size != size)
                {
                    try { parse(f, st, now); } catch (Exception) { }
                    st.Mtime = mtime; st.Size = size;
                }
                foreach (var r in st.Records.Values)
                {
                    if (r.Time >= since5h) { w5.Add(r); all5h.Add(r); }
                    if (r.Time >= today) { wd.Add(r); allToday.Add(r); }
                    if (last == null || r.Time > last) last = r.Time;
                }
                if (st.RateLimitAt is { } at && (limitAt == null || at > limitAt)) { limitAt = at; resets = st.ResetsAt; }
            }
            // 限流: 有明确的解除时间就看时间; 没有的话 5 小时内、之后也没有成功的请求才算还在限流
            bool limited = limitAt != null && (resets is { } rs ? rs > now : (now - limitAt.Value).TotalSeconds < FiveHours && (last == null || last <= limitAt));
            agents.Add(new AgentSummary(kind, Label(kind), w5, wd, last, limited, limited ? resets : null));
        }
        return new AgentSnapshot(now, agents, all5h, allToday);
    }

    static IEnumerable<string> Files(string dir, int depth, Func<string, bool> match)
    {
        foreach (var e in Fs.Children(dir))
        {
            if (Directory.Exists(e)) { if (depth > 1 && !Fs.IsReparsePoint(e)) foreach (var x in Files(e, depth - 1, match)) yield return x; }
            else if (match(e)) yield return e;
        }
    }

    /// <summary>从上次读到的位置往后读完整的行</summary>
    static void ReadLines(string path, FileState st, Action<string> onLine)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (st.Offset > fs.Length) st.Offset = 0;
        fs.Seek(st.Offset, SeekOrigin.Begin);
        var buf = new byte[1 << 16];
        var pending = new MemoryStream();
        long consumed = st.Offset;
        int n;
        while ((n = fs.Read(buf, 0, buf.Length)) > 0)
        {
            int start = 0;
            for (int i = 0; i < n; i++)
            {
                if (buf[i] != (byte)'\n') continue;
                pending.Write(buf, start, i - start);
                var line = Encoding.UTF8.GetString(pending.GetBuffer(), 0, (int)pending.Length);
                consumed += pending.Length + 1;
                pending.SetLength(0);
                start = i + 1;
                st.Lines++;
                if (line.Length > 0) onLine(line);
            }
            pending.Write(buf, start, n - start);
        }
        st.Offset = consumed;   // 最后半行 (还在写) 下次再读
    }

    static DateTime? Time(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.String && DateTime.TryParse(v.GetString(), null, System.Globalization.DateTimeStyles.RoundtripKind, out var d)) return d.ToLocalTime();
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var sec))
            return DateTimeOffset.FromUnixTimeMilliseconds((long)(sec > 1e12 ? sec : sec * 1000)).LocalDateTime;
        return null;
    }

    static long Num(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;

    static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    static JsonElement Obj(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : default;

    void ParseClaude(string path, FileState st, DateTime now)
    {
        var fallbackSession = Path.GetFileNameWithoutExtension(path);
        ReadLines(path, st, line =>
        {
            if (!line.Contains("\"assistant\"", StringComparison.Ordinal) && !line.Contains("rate_limit", StringComparison.Ordinal)
                && !line.Contains("usage_limit", StringComparison.Ordinal)) return;
            using var doc = JsonDocument.Parse(line);
            var o = doc.RootElement;
            var t = Time(o, "timestamp") ?? st.Mtime;
            if (Str(o, "error") == "rate_limit" || Str(o, "apiError") == "usage_limit_reached" || Str(o, "apiErrorType") == "rate_limit_error")
            {
                st.RateLimitAt = t;
                st.ResetsAt = Time(Obj(Obj(o, "apiErrorParams"), "rate_limit_info"), "resetsAt") ?? Time(Obj(o, "quotaLimits"), "resetsAt");
                return;
            }
            if (Str(o, "type") != "assistant") return;
            var msg = Obj(o, "message");
            var model = Str(msg, "model");
            if (model == null || model == "<synthetic>") return;
            var u = Obj(msg, "usage");
            long i = Num(u, "input_tokens"), op = Num(u, "output_tokens"), cc = Num(u, "cache_creation_input_tokens"), cr = Num(u, "cache_read_input_tokens");
            if (i + op + cc + cr <= 0) return;
            var key = Str(msg, "id") ?? Str(o, "requestId") ?? $"{path}:{st.Lines}";
            st.Records[key] = new AgentRecord(key, AgentKind.Claude, model, Str(o, "sessionId") ?? fallbackSession, t, i, op, cc, cr);
        });
    }

    void ParseCodex(string path, FileState st, DateTime now)
    {
        if (st.CodexSession.Length == 0) st.CodexSession = Path.GetFileNameWithoutExtension(path);
        ReadLines(path, st, line =>
        {
            if (!line.Contains("token_count", StringComparison.Ordinal) && !line.Contains("session_meta", StringComparison.Ordinal)
                && !line.Contains("turn_context", StringComparison.Ordinal) && !line.Contains("rate_limit", StringComparison.Ordinal)) return;
            using var doc = JsonDocument.Parse(line);
            var o = doc.RootElement;
            var t = Time(o, "timestamp") ?? st.Mtime;
            var payload = Obj(o, "payload");
            var type = Str(o, "type");
            if (type == "session_meta" && Str(payload, "id") is { } sid) { st.CodexSession = sid; return; }
            if (type == "turn_context" && Str(payload, "model") is { } m) { st.CodexModel = m; return; }
            if (type == "event_msg" && Str(payload, "type") == "token_count")
            {
                var info = Obj(payload, "info");
                var lastU = Obj(info, "last_token_usage");
                var total = Obj(info, "total_token_usage");
                long input, cached, output;
                if (lastU.ValueKind == JsonValueKind.Object)
                {
                    input = Num(lastU, "input_tokens"); cached = Num(lastU, "cached_input_tokens");
                    output = Num(lastU, "output_tokens") + Num(lastU, "reasoning_output_tokens");
                }
                else if (total.ValueKind == JsonValueKind.Object)
                {
                    long ti = Num(total, "input_tokens"), tc = Num(total, "cached_input_tokens"), to = Num(total, "output_tokens") + Num(total, "reasoning_output_tokens");
                    input = Math.Max(0, ti - st.PrevIn); cached = Math.Max(0, tc - st.PrevCached); output = Math.Max(0, to - st.PrevOut);
                    st.PrevIn = ti; st.PrevCached = tc; st.PrevOut = to;
                }
                else return;
                // Codex 的 input_tokens 里已经包含了 cached_input_tokens
                input = Math.Max(0, input - cached);
                if (input + cached + output <= 0) return;
                var key = $"{path}:{st.Lines}";
                st.Records[key] = new AgentRecord(key, AgentKind.Codex, Str(info, "model") ?? st.CodexModel, st.CodexSession, t, input, output, 0, cached);
                return;
            }
            var pt = Str(payload, "type");
            if (pt is "error" or "rate_limit" && (Str(payload, "message") ?? "").Contains("limit", StringComparison.OrdinalIgnoreCase))
            {
                st.RateLimitAt = t;
                st.ResetsAt = Time(payload, "resets_at") ?? Time(payload, "resetsAt");
            }
        });
    }

    void ParseGemini(string path, FileState st, DateTime now)
    {
        st.Records.Clear();
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = doc.RootElement;
        var session = Str(root, "sessionId") ?? Path.GetFileNameWithoutExtension(path);
        var fallback = Time(root, "lastUpdated") ?? Time(root, "startTime") ?? st.Mtime;
        if (!root.TryGetProperty("messages", out var msgs) || msgs.ValueKind != JsonValueKind.Array) return;
        int idx = 0;
        foreach (var m in msgs.EnumerateArray())
        {
            idx++;
            var tk = Obj(m, "tokens");
            if (tk.ValueKind != JsonValueKind.Object) continue;
            long input = Num(tk, "input"), output = Num(tk, "output") + Num(tk, "thoughts"), cached = Num(tk, "cached");
            if (input + output + cached <= 0) continue;
            var key = $"{path}:{Str(m, "id") ?? idx.ToString()}";
            st.Records[key] = new AgentRecord(key, AgentKind.Gemini, Str(m, "model") ?? "gemini", session, Time(m, "timestamp") ?? fallback,
                                              Math.Max(0, input - cached), output, 0, cached);
        }
    }

    /// <summary>12345678 → 12.3M</summary>
    public static string Compact(long n) => n switch
    {
        >= 1_000_000_000 => (n / 1e9).ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture) + "B",
        >= 1_000_000 => (n / 1e6).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "M",
        >= 1_000 => (n / 1e3).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "K",
        _ => n.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    public static string LastText(DateTime? t, DateTime now)
    {
        if (t == null) return L("今天没用过");
        var m = (int)(now - t.Value).TotalMinutes;
        return m < 1 ? L("刚刚") : m < 60 ? L("%@ 分钟前", m) : L("%@ 小时前", m / 60);
    }
}
