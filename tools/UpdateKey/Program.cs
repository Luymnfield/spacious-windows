using System.Security.Cryptography;

// 自动更新的签名 (ECDSA P-256, SHA-256, DER 格式的签名):
//   generate          生成新的一对密钥: 第一行私钥 (PKCS#8, base64), 第二行公钥 (base64)
//   public            从私钥算出公钥
//   sign <文件>        签名, 写出 <文件>.sig
// 私钥从环境变量 SPACIOUS_WIN_UPDATE_KEY 读 (发布脚本从钥匙串里取出来), 永远不要提交到仓库
var cmd = args.FirstOrDefault();
switch (cmd)
{
    case "generate":
    {
        using var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Console.WriteLine(Convert.ToBase64String(k.ExportPkcs8PrivateKey()));
        Console.WriteLine(Convert.ToBase64String(k.ExportSubjectPublicKeyInfo()));
        return 0;
    }
    case "public":
    {
        using var k = Load();
        Console.WriteLine(Convert.ToBase64String(k.ExportSubjectPublicKeyInfo()));
        return 0;
    }
    case "sign" when args.Length == 2:
    {
        using var k = Load();
        var data = File.ReadAllBytes(args[1]);
        var sig = k.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        File.WriteAllBytes(args[1] + ".sig", sig);
        Console.WriteLine($"signed {args[1]}");
        return 0;
    }
    default:
        Console.Error.WriteLine("usage: UpdateKey generate | public | sign <file>");
        return 1;
}

static ECDsa Load()
{
    var b64 = Environment.GetEnvironmentVariable("SPACIOUS_WIN_UPDATE_KEY");
    if (string.IsNullOrWhiteSpace(b64)) throw new InvalidOperationException("SPACIOUS_WIN_UPDATE_KEY is not set");
    var k = ECDsa.Create();
    k.ImportPkcs8PrivateKey(Convert.FromBase64String(b64.Trim()), out _);
    return k;
}
