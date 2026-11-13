using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace Vyperia.Optimizer;

internal sealed class HostsSetting : Setting
{
    internal static readonly HostsSetting Instance = new();
    internal static string Path => System.IO.Path.Combine(WindowsTools.SystemExe(@"drivers\etc"), "hosts");
    internal const int Max = 1024 * 1024;
    private HostsSetting() : base("hosts-file", "Windows hosts file") { }
    public override bool NeedsAdmin => true;

    public override SavedValue Read()
    {
        var file = new FileInfo(Path);
        if (!file.Exists) return SavedValue.Missing;
        if ((file.Attributes & FileAttributes.ReparsePoint) != 0 || file.Length > Max)
            throw new IOException("The hosts file is a link or exceeds 1 MB.");
        return SavedValue.Binary(File.ReadAllBytes(Path));
    }

    public override void Write(SavedValue value)
    {
        var existing = Read();
        if (value.Kind == "absent")
        {
            if (existing.Kind != "absent") File.Delete(Path);
            return;
        }
        var bytes = Convert.FromBase64String(value.Data);
        if (bytes.Length > Max) throw new IOException("The hosts file exceeds 1 MB.");
        var temp = Path + ".vyperia-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temp, bytes);
            if (existing.Kind == "absent") File.Move(temp, Path);
            else File.Replace(temp, Path, null);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static (string Text, Encoding Encoding, byte[] Prefix) Decode(SavedValue value)
    {
        byte[] bytes = value.Kind == "absent" ? Array.Empty<byte>() : Convert.FromBase64String(value.Data);
        foreach (var encoding in new Encoding[] { new UTF8Encoding(true, true), Encoding.Unicode, Encoding.BigEndianUnicode })
        {
            var prefix = encoding.GetPreamble();
            if (bytes.Take(prefix.Length).SequenceEqual(prefix))
                return (encoding.GetString(bytes, prefix.Length, bytes.Length - prefix.Length), encoding, prefix);
        }
        var utf8 = new UTF8Encoding(false, true);
        try { return (utf8.GetString(bytes), utf8, Array.Empty<byte>()); }
        catch (DecoderFallbackException) { return (Encoding.Default.GetString(bytes), Encoding.Default, Array.Empty<byte>()); }
    }

    internal static SavedValue Encode(string text, SavedValue original)
    {
        int line = 0;
        foreach (var row in text.Split('\n'))
        {
            line++;
            var entry = row.Split('#')[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (entry.Length == 0) continue;
            if (entry.Length < 2 || !IPAddress.TryParse(entry[0], out _) || entry.Skip(1).Any(host =>
                Uri.CheckHostName(host.TrimEnd('.')) == UriHostNameType.Unknown && !ValidLocalName(host)))
                throw new FormatException($"Line {line} needs a valid IP address followed by one or more hostnames.");
        }
        var existing = Decode(original);
        var body = existing.Encoding.GetBytes(text);
        if (body.Length + existing.Prefix.Length > Max) throw new IOException("The hosts file exceeds 1 MB.");
        return SavedValue.Binary(existing.Prefix.Concat(body).ToArray());
    }

    private static bool ValidLocalName(string host) => host.Length < 254 &&
        host.TrimEnd('.').Split('.').All(label => label.Length is > 0 and <= 63 &&
            label.All(ch => ch is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_'));
}
