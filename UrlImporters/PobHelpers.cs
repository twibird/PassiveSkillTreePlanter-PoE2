using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace PassiveSkillTreePlanter.UrlImporters;

public static class PobHelpers
{
    public static byte[] DecodeBase64Url(string code)
    {
        var s = code.Trim().Replace('-', '+').Replace('_', '/');
        s = (s.Length % 4) switch { 2 => s + "==", 3 => s + "=", _ => s };
        return Convert.FromBase64String(s);
    }

    public static string CodeToXml(string code)
    {
        using var input = new MemoryStream(DecodeBase64Url(code));
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        zlib.CopyTo(output);
        return Encoding.UTF8.GetString(output.ToArray());
    }
}
