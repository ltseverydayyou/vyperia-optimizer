using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Vyperia.Optimizer;

internal sealed class CleanCategory
{
    internal string Group { get; }
    internal string Name { get; }
    internal string Key => Group + ": " + Name;
    internal string Root { get; }
    internal string? Process { get; }
    internal bool Personal { get; }
    internal bool Admin { get; }
    internal bool Aged { get; }
    internal string[] Paths { get; }
    internal CleanCategory(string group, string name, string root, string? process, bool personal, bool admin, bool aged, params string[] paths)
    {
        Group = group;
        Name = name;
        Root = root;
        Process = process;
        Personal = personal;
        Admin = admin;
        Aged = aged;
        Paths = paths;
    }
}

internal sealed class CleanFile
{
    internal CleanCategory Category { get; }
    internal string Path { get; }
    internal long Bytes { get; }
    internal long Modified { get; }
    internal CleanFile(CleanCategory category, string path, long bytes, long modified)
    {
        Category = category;
        Path = path;
        Bytes = bytes;
        Modified = modified;
    }
}

internal sealed class CleanScan
{
    internal List<CleanFile> Files { get; } = new();
    internal List<string> Notes { get; } = new();
    internal RecycleBin.Info? Recycle { get; set; }
    internal bool Limited { get; set; }
}

internal static class Cleaner
{
    internal static readonly CleanCategory[] Categories = Catalog().ToArray();
    internal const string Recycled = "Windows: Recycle Bin";
    private const int Limit = 15000;

    private static IEnumerable<CleanCategory> Catalog()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        yield return new("Windows", "User temporary files (7+ days)", Path.Combine(local, "Temp"), null, false, false, true, "");
        yield return new("Windows", "System temporary files (7+ days)", Path.Combine(windows, "Temp"), null, false, true, true, "");
        yield return new("Windows", "Crash dumps", Path.Combine(local, "CrashDumps"), null, false, false, false, "");
        yield return new("Windows", "BSOD minidumps", Path.Combine(windows, "Minidump"), null, false, true, false, "");
        yield return new("Windows", "User error reports", Path.Combine(local, @"Microsoft\Windows\WER"), null, false, false, false, "ReportArchive", "ReportQueue");
        yield return new("Windows", "System error reports", Path.Combine(common, @"Microsoft\Windows\WER"), null, false, true, false, "ReportArchive", "ReportQueue");
        yield return new("Windows", "DirectX shader cache", Path.Combine(local, "D3DSCache"), null, false, false, false, "");
        yield return new("Windows", "Thumbnail cache (7+ days)", Path.Combine(local, @"Microsoft\Windows\Explorer"), null, false, false, true, "thumbcache_*.db");
        yield return new("GPU caches", "NVIDIA DirectX shader cache", Path.Combine(local, @"NVIDIA\DXCache"), null, false, false, true, "");
        yield return new("GPU caches", "NVIDIA OpenGL shader cache", Path.Combine(local, @"NVIDIA\GLCache"), null, false, false, true, "");
        yield return new("GPU caches", "AMD DirectX shader cache", Path.Combine(local, @"AMD\DxCache"), null, false, false, true, "");
        yield return new("GPU caches", "AMD Vulkan shader cache", Path.Combine(local, @"AMD\VkCache"), null, false, false, true, "");
        yield return new("GPU caches", "Intel shader cache", Path.Combine(local, @"Intel\ShaderCache"), null, false, false, true, "");
        yield return new("Windows", "Recycle Bin", "", null, false, false, false);
        yield return new("Internet Explorer", "Legacy Windows web cache", Path.Combine(local, @"Microsoft\Windows\INetCache"), null, false, false, false, "");

        foreach (var app in new[]
        {
            ("Google Chrome", @"Google\Chrome\User Data", "chrome"),
            ("Microsoft Edge", @"Microsoft\Edge\User Data", "msedge"),
            ("Brave", @"BraveSoftware\Brave-Browser\User Data", "brave"),
            ("Vivaldi", @"Vivaldi\User Data", "vivaldi")
        })
        {
            var root = Path.Combine(local, app.Item2);
            yield return new(app.Item1, "Cache", root, null, false, false, false, @"*\Cache", @"*\Code Cache", @"*\GPUCache");
            yield return new(app.Item1, "Cookies", root, app.Item3, true, false, false, @"*\Network\Cookies", @"*\Network\Cookies-journal", @"*\Cookies", @"*\Cookies-journal");
            yield return new(app.Item1, "History", root, app.Item3, true, false, false, @"*\History", @"*\History-journal", @"*\Visited Links");
            yield return new(app.Item1, "Sessions", root, app.Item3, true, false, false, @"*\Sessions", @"*\Current Session", @"*\Last Session", @"*\Current Tabs", @"*\Last Tabs");
            yield return new(app.Item1, "Saved passwords", root, app.Item3, true, false, false, @"*\Login Data", @"*\Login Data-journal", @"*\Login Data For Account", @"*\Login Data For Account-journal");
        }

        yield return new("Mozilla Firefox", "Cache", Path.Combine(local, @"Mozilla\Firefox\Profiles"), null, false, false, false, @"*\cache2", @"*\startupCache");
        yield return new("Mozilla Firefox", "Cookies", Path.Combine(roaming, @"Mozilla\Firefox\Profiles"), "firefox", true, false, false, @"*\cookies.sqlite", @"*\cookies.sqlite-shm", @"*\cookies.sqlite-wal");
    }

    internal static CleanScan Scan(IEnumerable<CleanCategory> selected)
    {
        var scan = new CleanScan();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long cutoff = DateTime.UtcNow.AddDays(-7).ToFileTimeUtc();
        foreach (var category in selected)
        {
            if (category.Key == Recycled) { scan.Recycle = RecycleBin.Read(); continue; }
            if (category.Admin && !Native.IsAdmin()) continue;
            if (category.Process is string process && Running(process))
            {
                scan.Notes.Add($"Close {category.Group} to analyze {category.Name.ToLowerInvariant()}.");
                continue;
            }
            try
            {
                if (!Directory.Exists(category.Root) || Reparse(category.Root)) continue;
                foreach (string path in Targets(category))
                {
                    if (HasLinkedParent(category.Root, path)) continue;
                    foreach (string file in RegularFiles(path, 0))
                    {
                        if (!paths.Add(file)) continue;
                        if (scan.Files.Count == Limit) { scan.Limited = true; return scan; }
                        try
                        {
                            var info = new FileInfo(file);
                            long modified = info.LastWriteTimeUtc.ToFileTimeUtc();
                            if (category.Aged && Math.Max(info.LastAccessTimeUtc.ToFileTimeUtc(), modified) > cutoff) continue;
                            scan.Files.Add(new CleanFile(category, file, info.Length, modified));
                        }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                scan.Notes.Add(category.Key + " · " + error.Message);
            }
        }
        return scan;
    }

    private static IEnumerable<string> Targets(CleanCategory category)
    {
        foreach (string name in category.Paths)
        {
            if (name == "thumbcache_*.db")
            {
                foreach (var file in Directory.EnumerateFiles(category.Root, name, SearchOption.TopDirectoryOnly))
                    yield return file;
                continue;
            }
            if (!name.StartsWith("*\\", StringComparison.Ordinal))
            {
                yield return Path.Combine(category.Root, name);
                continue;
            }
            foreach (var profile in Directory.EnumerateDirectories(category.Root))
            {
                if (Reparse(profile)) continue;
                yield return Path.Combine(profile, name.Substring(2));
            }
        }
    }

    private static IEnumerable<string> RegularFiles(string path, int depth)
    {
        if (depth > 20) yield break;
        FileAttributes attrs;
        string[] entries = Array.Empty<string>();
        try
        {
            attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReparsePoint) != 0) yield break;
            if ((attrs & FileAttributes.Directory) != 0) entries = Directory.GetFileSystemEntries(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { yield break; }
        if ((attrs & FileAttributes.Directory) == 0) { yield return path; yield break; }
        foreach (var entry in entries)
            foreach (var file in RegularFiles(entry, depth + 1)) yield return file;
    }

    private static bool HasLinkedParent(string root, string path)
    {
        for (string? folder = Path.GetDirectoryName(path); folder is not null && folder.Length > root.Length; folder = Path.GetDirectoryName(folder))
            if (Directory.Exists(folder) && Reparse(folder)) return true;
        return false;
    }

    private static bool Reparse(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static bool Running(string name)
    {
        var processes = Process.GetProcessesByName(name);
        try { return processes.Length > 0; }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    internal static (int Deleted, long Bytes, int Skipped) Delete(IReadOnlyList<CleanFile> files)
    {
        int deleted = 0, skipped = 0;
        long bytes = 0;
        foreach (var group in files.GroupBy(file => file.Category))
        {
            if (group.Key.Process is string process && Running(process)) { skipped += group.Count(); continue; }
            foreach (var file in group)
            {
                try
                {
                    if (!DeleteFile(file)) { skipped++; continue; }
                    deleted++;
                    bytes += file.Bytes;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception) { skipped++; }
            }
        }
        return (deleted, bytes, skipped);
    }

    private static bool DeleteFile(CleanFile file)
    {
        using var handle = CreateFile(file.Path, 0x10080, 1, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero);
        if (handle.IsInvalid) return false;
        var final = new StringBuilder(1024);
        uint size = GetFinalPathNameByHandle(handle, final, (uint)final.Capacity, 0);
        if (size == 0 || size >= final.Capacity ||
            !string.Equals(final.ToString(), @"\\?\" + Path.GetFullPath(file.Path), StringComparison.OrdinalIgnoreCase)) return false;
        if (!GetFileInformationByHandle(handle, out var info) || (info.Attributes & 0x410) != 0 || info.Links > 1 ||
            info.Size != file.Bytes || info.Write != file.Modified) return false;
        if (file.Category.Aged && Math.Max(info.Access, info.Write) > DateTime.UtcNow.AddDays(-7).ToFileTimeUtc()) return false;
        int remove = 1;
        return SetFileInformationByHandle(handle, 4, ref remove, sizeof(int));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileData
    {
        internal uint Attributes, CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
        internal uint Serial, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        internal long Access => ((long)AccessHigh << 32) | AccessLow;
        internal long Write => ((long)WriteHigh << 32) | WriteLow;
        internal long Size => ((long)SizeHigh << 32) | SizeLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint create, uint flags, IntPtr template);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder buffer, uint length, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileData info);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int info, ref int delete, int size);
}
