using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using static Toolula.Tidy.Strings;

namespace Toolula.Tidy;

/// <summary>
/// 自动更新: 每个 GitHub Release 带一个 update.json (版本、下载地址、大小、SHA-256) 和它的签名 update.json.sig.
/// 先用程序里的公钥验证签名, 再下载 Spacious.exe 并核对大小和 SHA-256, 都对上了才替换.
/// 替换: 正在运行的 exe 可以改名 (不能删除), 所以把它改成 Spacious.old.exe, 新的放到原来的位置, 重新打开.
/// </summary>
public static class Updater
{
    /// <summary>验证 update.json 签名的公钥 (ECDSA P-256). 私钥只在发布者的钥匙串里</summary>
    public const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEa18m2A6jWUjpCV/mnsK85KKgP9FCZyI7+fWSN1U+gyKC9BuL5XSIMFHbVVewbU2B+p9/FLs2n+3TQ7zUxfpPtA==";

    public const string Repo = "Luymnfield/spacious-windows";
    public static string FeedUrl => $"https://github.com/{Repo}/releases/latest/download/update.json";
    public static string ReleasesPage => $"https://github.com/{Repo}/releases/latest";

    public sealed record Manifest(string Version, string Url, long Size, string Sha256, string? Notes);

    static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static bool Verify(byte[] data, byte[] signature, string publicKey = PublicKey)
    {
        try
        {
            using var k = ECDsa.Create();
            k.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            return k.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        }
        catch (Exception) { return false; }
    }

    /// <summary>签名对上了才解析; 只接受从本项目 GitHub Release 下载的地址</summary>
    public static Manifest? Parse(byte[] data, byte[] signature, string publicKey = PublicKey)
    {
        if (!Verify(data, signature, publicKey)) return null;
        try
        {
            var m = JsonSerializer.Deserialize<Manifest>(data, Options);
            if (m == null || !System.Version.TryParse(m.Version, out _) || m.Size <= 0 || m.Sha256.Length != 64) return null;
            if (!m.Url.StartsWith($"https://github.com/{Repo}/releases/download/", StringComparison.Ordinal)) return null;
            return m;
        }
        catch (Exception) { return null; }
    }

    public static bool IsNewer(string version, Version current) =>
        System.Version.TryParse(version, out var v) && v > new Version(current.Major, current.Minor, Math.Max(0, current.Build));

    static HttpClient Client()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Spacious-Windows-Updater");
        return c;
    }

    /// <summary>看看有没有新版本. 没有 (或者网络不通、签名不对) 时返回 null</summary>
    public static async Task<Manifest?> Check(Version current, CancellationToken ct = default)
    {
        using var c = Client();
        var data = await c.GetByteArrayAsync(FeedUrl, ct);
        var sig = await c.GetByteArrayAsync(FeedUrl + ".sig", ct);
        var m = Parse(data, sig) ?? throw new TidyException(L("更新信息的签名不对"));
        return IsNewer(m.Version, current) ? m : null;
    }

    /// <summary>下载新版本到 dest, 核对大小和 SHA-256 (对不上就删掉并报错)</summary>
    public static async Task Download(Manifest m, string dest, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        using var c = Client();
        using var resp = await c.GetAsync(m.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
        await using (var file = File.Create(dest))
        {
            var buf = new byte[81920];
            long total = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await file.WriteAsync(buf.AsMemory(0, n), ct);
                total += n;
                if (total > m.Size) break;
                progress?.Report((double)total / m.Size);
            }
        }
        if (!Matches(dest, m))
        {
            try { File.Delete(dest); } catch (Exception) { }
            throw new TidyException(L("下载的文件不完整或被改动过"));
        }
    }

    public static bool Matches(string file, Manifest m)
    {
        try
        {
            if (new FileInfo(file).Length != m.Size) return false;
            using var s = File.OpenRead(file);
            return Convert.ToHexString(SHA256.HashData(s)).Equals(m.Sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception) { return false; }
    }

    /// <summary>旧版本改名留着 (程序还在运行), 下次启动时删掉</summary>
    public static string OldPath(string exe) => Path.Combine(Path.GetDirectoryName(exe)!, Path.GetFileNameWithoutExtension(exe) + ".old" + Path.GetExtension(exe));

    /// <summary>
    /// 用下载好的新版本替换 exe: 当前的改名成 .old, 新的放到原来的位置. 出错时把旧的改回来.
    /// 文件夹没有写入权限时报错 (需要用户自己下载)
    /// </summary>
    public static void Install(string exe, string downloaded)
    {
        var old = OldPath(exe);
        try { if (File.Exists(old)) File.Delete(old); } catch (Exception) { }
        File.Move(exe, old);
        try { File.Move(downloaded, exe); }
        catch (Exception)
        {
            try { File.Move(old, exe); } catch (Exception) { }
            throw;
        }
    }

    /// <summary>启动时删掉上次更新留下的旧版本</summary>
    public static void CleanupOld(string exe)
    {
        try { var old = OldPath(exe); if (File.Exists(old)) File.Delete(old); } catch (Exception) { }
    }
}
