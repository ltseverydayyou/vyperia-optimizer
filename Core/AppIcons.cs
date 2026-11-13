using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;

namespace Vyperia.Optimizer;

internal static class AppIcons
{
    private const int Size = 32;

    internal static ImageSource? Package(PackageInfo package)
    {
        try
        {
            if (string.IsNullOrEmpty(package.Location)) return null;
            using var xml = XmlReader.Create(Path.Combine(package.Location, "AppxManifest.xml"), new XmlReaderSettings
            { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var manifest = XDocument.Load(xml);
            var logos = manifest.Descendants().Where(x => x.Name.LocalName == "VisualElements").Take(5)
                .SelectMany(x => new[] { (string?)x.Attribute("Square44x44Logo"), (string?)x.Attribute("Square30x30Logo"),
                    (string?)x.Attribute("Square150x150Logo") })
                .Concat(manifest.Descendants().Where(x => x.Name.LocalName == "Properties").Elements()
                    .Where(x => x.Name.LocalName == "Logo").Select(x => x.Value));
            foreach (var logo in logos.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct())
            {
                var relative = logo!.Replace('/', Path.DirectorySeparatorChar);
                if (Path.IsPathRooted(relative)) continue;
                string root = Path.GetFullPath(package.Location).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string file = Path.GetFullPath(Path.Combine(root, relative));
                if (!file.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                string dir = Path.GetDirectoryName(file)!;
                if (!Directory.Exists(dir)) continue;
                string stem = Path.GetFileNameWithoutExtension(file);
                string ext = Path.GetExtension(file);
                var candidates = Directory.EnumerateFiles(dir, stem + "*" + ext, SearchOption.TopDirectoryOnly)
                    .Where(path => Path.GetFileNameWithoutExtension(path) == stem ||
                        Path.GetFileNameWithoutExtension(path).StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(path => AssetScore(Path.GetFileName(path), file == path));
                foreach (var candidate in candidates.Take(5))
                {
                    try
                    {
                        using var input = File.OpenRead(candidate);
                        var bitmap = new BitmapImage();
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.DecodePixelWidth = Size * 2;
                        bitmap.StreamSource = input;
                        bitmap.EndInit();
                        bitmap.Freeze();
                        return bitmap;
                    }
                    catch (Exception error) when (error is IOException or NotSupportedException or ArgumentException) { }
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Xml.XmlException or ArgumentException) { }
        return null;
    }

    private static int AssetScore(string name, bool exact)
    {
        if (name.IndexOf("contrast-", StringComparison.OrdinalIgnoreCase) >= 0) return 300;
        var size = Regex.Match(name, @"targetsize-(\d+)", RegexOptions.IgnoreCase);
        if (size.Success && int.TryParse(size.Groups[1].Value, out int px))
            return Math.Abs(48 - px) + (name.IndexOf("unplated", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : 15);
        if (exact) return 45;
        return name.IndexOf("scale-", StringComparison.OrdinalIgnoreCase) >= 0 ? 55 : 100;
    }

    internal static ImageSource? FileIcon(string? path, int? index = null)
    {
        try
        {
            if (string.IsNullOrEmpty(path) || LocalFile(path!) is null) return null;
            string ext = Path.GetExtension(path)!;
            if (!new[] { ".exe", ".dll", ".ico", ".cpl", ".com" }.Contains(ext, StringComparer.OrdinalIgnoreCase))
                return null;
            IntPtr icon = IntPtr.Zero;
            if (index.HasValue)
            {
                if (ExtractIconEx(path!, index.Value, out icon, IntPtr.Zero, 1) != 1) icon = IntPtr.Zero;
            }
            if (icon == IntPtr.Zero)
            {
                SHGetFileInfo(path!, 0, out var info, (uint)Marshal.SizeOf(typeof(FileInfoData)), 0x100);
                icon = info.Icon;
            }
            if (icon == IntPtr.Zero) return null;
            try
            {
                var output = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(Size, Size));
                output.Freeze();
                return output;
            }
            finally { DestroyIcon(icon); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or COMException) { return null; }
    }

    internal static ImageSource? IconSpec(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var value = Environment.ExpandEnvironmentVariables(input!.Trim());
        var match = Regex.Match(value, @"^(.*),\s*(-?\d+)$");
        return match.Success && int.TryParse(match.Groups[2].Value, out int index)
            ? FileIcon(match.Groups[1].Value.Trim().Trim('"'), index)
            : FileIcon(value.Trim('"'));
    }

    internal static string? CommandPath(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        string value = Environment.ExpandEnvironmentVariables(input!.Trim());
        if (value[0] == '"')
        {
            int end = value.IndexOf('"', 1);
            return end > 1 ? LocalFile(value.Substring(1, end - 1)) : null;
        }
        var path = LocalFile(value);
        if (path is not null) return path;
        foreach (Match end in Regex.Matches(value, @"\.(exe|com|cmd|bat|ps1|vbs|lnk)(?=\s|$)", RegexOptions.IgnoreCase))
        {
            path = LocalFile(value.Substring(0, end.Index + end.Length));
            if (path is not null) return path;
        }
        return null;
    }

    private static string? LocalFile(string path) => path.Length > 3 && char.IsLetter(path[0]) &&
        path[1] == ':' && (path[2] == '\\' || path[2] == '/') && File.Exists(path) ? path : null;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfoData
    {
        internal IntPtr Icon;
        internal int Index;
        internal uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] internal string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] internal string Type;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attrs, out FileInfoData info, uint size, uint flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string path, int index, out IntPtr large, IntPtr small, uint count);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
