using System.Security.Cryptography;
using System.Text;

namespace MudiTray;

/// <summary>Unix crypt(3) variants used by GL.iNet's login challenge (1 = md5-crypt, 5 = sha256-crypt, 6 = sha512-crypt).</summary>
public static class UnixCrypt
{
    const string Itoa64 = "./0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    static readonly int[] Order256 =
    [
        0, 10, 20, 21, 1, 11, 12, 22, 2, 3, 13, 23, 24, 4, 14, 15, 25, 5, 6, 16, 26, 27, 7, 17, 18, 28, 8, 9, 19, 29,
    ];

    static readonly int[] Order512 =
    [
        0, 21, 42, 22, 43, 1, 44, 2, 23, 3, 24, 45, 25, 46, 4, 47, 5, 26, 6, 27, 48, 28, 49, 7, 50, 8, 29, 9, 30, 51,
        31, 52, 10, 53, 11, 32, 12, 33, 54, 34, 55, 13, 56, 14, 35, 15, 36, 57, 37, 58, 16, 59, 17, 38, 18, 39, 60,
        40, 61, 19, 62, 20, 41,
    ];

    public static string? Crypt(string password, string salt, int alg) => alg switch
    {
        1 => Md5(password, salt),
        5 => Sha(password, salt, HashAlgorithmName.SHA256),
        6 => Sha(password, salt, HashAlgorithmName.SHA512),
        _ => null,
    };

    public static string HexHash(string text, string method)
    {
        var data = Encoding.UTF8.GetBytes(text);
        var hash = method.ToLowerInvariant() switch
        {
            "sha256" => SHA256.HashData(data),
            "sha512" => SHA512.HashData(data),
            _ => MD5.HashData(data),
        };
        return Convert.ToHexStringLower(hash);
    }

    static void B64(StringBuilder sb, byte b2, byte b1, byte b0, int n)
    {
        var w = (uint)(b2 << 16 | b1 << 8 | b0);
        for (; n > 0; n--, w >>= 6) sb.Append(Itoa64[(int)(w & 0x3f)]);
    }

    static byte[] Truncated(string salt, int max)
    {
        var s = Encoding.UTF8.GetBytes(salt);
        return s.Length > max ? s[..max] : s;
    }

    static string Md5(string password, string rawSalt)
    {
        var pw = Encoding.UTF8.GetBytes(password);
        var salt = Truncated(rawSalt, 8);
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.MD5);

        h.AppendData(pw); h.AppendData(salt); h.AppendData(pw);
        var alt = h.GetHashAndReset();

        h.AppendData(pw); h.AppendData("$1$"u8); h.AppendData(salt);
        for (var left = pw.Length; left > 0; left -= 16) h.AppendData(alt, 0, Math.Min(left, 16));
        for (var i = pw.Length; i > 0; i >>= 1) h.AppendData((i & 1) != 0 ? [0] : [pw[0]]);
        var f = h.GetHashAndReset();

        for (var r = 0; r < 1000; r++)
        {
            h.AppendData((r & 1) != 0 ? pw : f);
            if (r % 3 != 0) h.AppendData(salt);
            if (r % 7 != 0) h.AppendData(pw);
            h.AppendData((r & 1) != 0 ? f : pw);
            f = h.GetHashAndReset();
        }

        var sb = new StringBuilder("$1$").Append(Encoding.UTF8.GetString(salt)).Append('$');
        B64(sb, f[0], f[6], f[12], 4);
        B64(sb, f[1], f[7], f[13], 4);
        B64(sb, f[2], f[8], f[14], 4);
        B64(sb, f[3], f[9], f[15], 4);
        B64(sb, f[4], f[10], f[5], 4);
        B64(sb, 0, 0, f[11], 2);
        return sb.ToString();
    }

    static byte[] Repeat(byte[] d, int length)
    {
        var o = new byte[length];
        for (var i = 0; i < length; i++) o[i] = d[i % d.Length];
        return o;
    }

    static string Sha(string password, string rawSalt, HashAlgorithmName alg)
    {
        var p = Encoding.UTF8.GetBytes(password);
        var s = Truncated(rawSalt, 16);
        using var h = IncrementalHash.CreateHash(alg);

        h.AppendData(p); h.AppendData(s); h.AppendData(p);
        var b = h.GetHashAndReset();

        h.AppendData(p); h.AppendData(s); h.AppendData(Repeat(b, p.Length));
        for (var n = p.Length; n > 0; n >>= 1) h.AppendData((n & 1) != 0 ? b : p);
        var a = h.GetHashAndReset();

        for (var i = 0; i < p.Length; i++) h.AppendData(p);
        var pBytes = Repeat(h.GetHashAndReset(), p.Length);
        for (var i = 0; i < 16 + a[0]; i++) h.AppendData(s);
        var sBytes = Repeat(h.GetHashAndReset(), s.Length);

        var c = a;
        for (var i = 0; i < 5000; i++)
        {
            h.AppendData((i & 1) != 0 ? pBytes : c);
            if (i % 3 != 0) h.AppendData(sBytes);
            if (i % 7 != 0) h.AppendData(pBytes);
            h.AppendData((i & 1) != 0 ? c : pBytes);
            c = h.GetHashAndReset();
        }

        var is256 = alg == HashAlgorithmName.SHA256;
        var sb = new StringBuilder(is256 ? "$5$" : "$6$").Append(Encoding.UTF8.GetString(s)).Append('$');
        var order = is256 ? Order256 : Order512;
        for (var i = 0; i < order.Length; i += 3) B64(sb, c[order[i]], c[order[i + 1]], c[order[i + 2]], 4);
        if (is256) B64(sb, 0, c[31], c[30], 3); else B64(sb, 0, 0, c[63], 2);
        return sb.ToString();
    }
}
