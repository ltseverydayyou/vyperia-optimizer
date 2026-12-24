using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Vyperia.Optimizer;

internal sealed class ProgramLeftover
{
    public string Kind = "", Path = "", Reason = "";
    internal StartupEntry? StartupItem;
    public RegistryHive Hive;
    public RegistryView View;
    public string Label => StartupItem is not null ? StartupItem.Name + " · " + StartupItem.Source : Kind == "Registry" ? (Hive == RegistryHive.CurrentUser ? "HKCU\\" : "HKLM\\") + Path + " (" + View + ")" : Path;
    public string Id => StartupItem is not null ? "Startup|" + StartupItem.Removal.Id : Kind + "|" + Hive + "|" + View + "|" + Path;
}

internal static partial class ProgramCleanup
{
    private const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private static readonly StringComparer Eq = StringComparer.OrdinalIgnoreCase;

    internal static string Product(string name) => Regex.Replace(name.Trim(), @"\s+(?:version\s+|v)?\d+(?:[.\-]\d+)+(?:\s+\([^)]+\))?$", "", RegexOptions.IgnoreCase).Trim();
    private static string KeyName(string name) => Regex.Replace(name ?? "", @"[^\p{L}\p{N}]", "").ToLowerInvariant();

    private static bool Same(string a, string b)
    {
        string x = KeyName(Product(a)), y = KeyName(Product(b));
        return x.Length >= 5 && x == y;
    }

    private static bool Under(string child, string root) =>
        child.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    private static string? Full(string value)
    {
        try
        {
            value = Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'));
            if (!Path.IsPathRooted(value) || value.StartsWith(@"\\") || value.IndexOfAny(new[] { '*', '?' }) >= 0) return null;
            return Path.GetFullPath(value).TrimEnd('\\');
        }
        catch { return null; }
    }

    private static string? Exe(string value)
    {
        var m = Regex.Match(value.Trim(), "^\\s*(?:\"(?<file>[^\"]+)\"|(?<file>.+?\\.exe))(?:\\s|,|$)", RegexOptions.IgnoreCase);
        return m.Success ? Full(m.Groups["file"].Value) : null;
    }

    private static string[] Roots() => new[] {
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)
    }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(Eq).ToArray();

    private static bool CleanPath(string path)
    {
        try
        {
            for (string? part = path; part is not null; part = Path.GetDirectoryName(part))
            {
                if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0) return false;
                if (part == Path.GetPathRoot(part)) break;
            }
            return true;
        }
        catch { return false; }
    }

    private static bool SafeTree(string path)
    {
        if (!CleanPath(path)) return false;
        try
        {
            var queue = new Stack<string>();
            queue.Push(path);
            int count = 0;
            while (queue.Count > 0)
            {
                string item = queue.Pop();
                if (++count > 100000) return false;
                var attr = File.GetAttributes(item);
                if ((attr & FileAttributes.ReparsePoint) != 0) return false;
                if ((attr & FileAttributes.Directory) != 0)
                    foreach (string child in Directory.EnumerateFileSystemEntries(item)) queue.Push(child);
            }
            return true;
        }
        catch { return false; }
    }

    private static bool OwnDirectory(DesktopProgram app, string path, DesktopProgram[] others)
    {
        if (!Directory.Exists(path) || !Roots().Any(root => Under(path, root))) return false;
        if (!Same(Path.GetFileName(path), app.Name) && !RegisteredOwnership(app,path)) return false;
        if (!SafeProductRoot(path)) return false;
        if (Under(path, Recovery.DefaultFolder) || Under(Recovery.DefaultFolder, path) ||
            Eq.Equals(path, Recovery.DefaultFolder)) return false;
        foreach (var other in others)
        {
            if (other.Id == app.Id) continue;
            string? loc = Full(other.Location), exe = Exe(other.Icon) ?? Exe(other.Command);
            if (loc != null && (Eq.Equals(loc, path) || Under(loc, path) || Under(path, loc))) return false;
            if (exe != null && Under(exe, path)) return false;
            if (Same(other.Name, app.Name)) return false;
        }
        return CleanPath(path);
    }

    internal static bool Registered(DesktopProgram app)
    {
        using var root = RegistryKey.OpenBaseKey(app.Hive, app.View);
        using var key = root.OpenSubKey(Uninstall + "\\" + app.Key);
        return key != null;
    }

    internal static bool StillInstalled(DesktopProgram app)
    {
        return Registered(app) || DesktopPrograms.Scan().Any(x => x.Id != app.Id && Same(x.Name, app.Name));
    }

    internal static ProgramLeftover[] Scan(DesktopProgram app)
    {
        var results = new List<ProgramLeftover>();
        var seen = new HashSet<string>(Eq);
        var others = DesktopPrograms.Scan();
        if (others.Any(x => x.Id != app.Id && Same(x.Name, app.Name))) return Array.Empty<ProgramLeftover>();
        if (KeyName(Product(app.Name)).Length < 3) return Array.Empty<ProgramLeftover>();
        void AddDir(string? candidate, string why)
        {
            string? path = candidate == null ? null : Full(candidate);
            if (path == null || !OwnDirectory(app, path, others) || !seen.Add(path)) return;
            results.Add(new ProgramLeftover { Kind = "Folder", Path = path, Reason = why });
        }

        AddDir(app.Location, "Registered installation directory");
        foreach (string? exe in new[] { Exe(app.Icon), Exe(app.Command) })
            if (exe != null) AddDir(Path.GetDirectoryName(exe), "Directory referenced by the program registration");

        var roots = Roots().Concat(new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs") });
        foreach (string root in roots.Distinct(Eq))
        {
            try
            {
                if (!Directory.Exists(root) || !CleanPath(root)) continue;
                foreach (string folder in Directory.EnumerateDirectories(root))
                {
                    AddDir(folder, "Exact product-name directory");
                    if (!Same(Path.GetFileName(folder), app.Publisher) || !CleanPath(folder)) continue;
                    foreach (string sub in Directory.EnumerateDirectories(folder)) AddDir(sub, "Exact product folder under publisher");
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            if (hive == RegistryHive.CurrentUser && view == RegistryView.Registry32) continue;
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var software = root.OpenSubKey("SOFTWARE");
                if (software == null) continue;
                foreach (string name in software.GetSubKeyNames())
                {
                    if (Same(name, app.Name)) AddReg("SOFTWARE\\" + name);
                    if (!Same(name, app.Publisher)) continue;
                    using var vendor = software.OpenSubKey(name);
                    if (vendor == null) continue;
                    foreach (string child in vendor.GetSubKeyNames())
                        if (Same(child, app.Name)) AddReg("SOFTWARE\\" + name + "\\" + child);
                }
                void AddReg(string path)
                {
                    if (Eq.Equals(path, @"SOFTWARE\Vyperia") || Under(path, @"SOFTWARE\Vyperia")) return;
                    var row = new ProgramLeftover { Kind = "Registry", Path = path, Hive = hive, View = view, Reason = "Exact product-specific registry key" };
                    if (seen.Add(row.Id)) results.Add(row);
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }
        }
        // Orphaned autostart entries are only proposed when their command identifies an exact,
        // product-specific registered folder. Startup removal uses the existing recovery journal.
        try
        {
            var install=Full(app.Location);
            if(install is not null && SafeProductRoot(install) && Same(Path.GetFileName(install),app.Name)
                && !others.Any(other=>other.Id!=app.Id && Full(other.Location) is string loc &&
                    (Eq.Equals(loc,install)||Under(loc,install)||Under(install,loc))))
            {
                var journal=new Recovery().Load();
                foreach(var startup in StartupTools.Scan(journal))
                {
                    if(startup.CurrentCommand.Kind=="absent"||journal.Get(startup.Removal.Id) is not null ||
                        !OwnStartup(startup,install))continue;
                    var row=new ProgramLeftover {Kind="Startup",Path=startup.Command??startup.Name,StartupItem=startup,Reason="Autostart target inside the registered product folder; restorable in Recovery"};
                    if(seen.Add(row.Id))results.Add(row);
                }
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException) { }
        return results.OrderBy(x => x.Kind).ThenBy(x => x.Path).ToArray();
    }

    private static bool Missing(string path)
    {
        try { File.GetAttributes(path); return false; }
        catch (FileNotFoundException) { return true; }
        catch (DirectoryNotFoundException) { return true; }
        catch { return false; }
    }

    internal static bool CanRemoveStale(DesktopProgram app)
    {
        if (app.NoRemove || app.Msi || !Registered(app)) return false;
        string? location = Full(app.Location), exe = Exe(app.Command), icon = Exe(app.Icon);
        if (location == null || !Roots().Any(root => Under(location, root)) ||
            !Same(Path.GetFileName(location), app.Name) || !Missing(location)) return false;
        if (exe == null && icon == null) return false;
        if (exe != null && !Missing(exe) || icon != null && !Missing(icon)) return false;
        return !DesktopPrograms.Scan().Any(x => x.Id != app.Id && Same(x.Name, app.Name));
    }

    private static string NewBackup()
    {
        string backup = Path.Combine(Recovery.DefaultFolder, "UninstallBackups", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(backup);
        if (!CleanPath(backup)) throw new InvalidOperationException("The recovery directory is not a regular local directory.");
        return backup;
    }

    private static void BackupRegistry(ProgramLeftover row, string file)
    {
        string reg = (row.Hive == RegistryHive.CurrentUser ? "HKCU\\" : "HKLM\\") + row.Path;
        string args = "export \"" + reg + "\" \"" + file + "\" /y /reg:" + (row.View == RegistryView.Registry64 ? "64" : "32");
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "reg.exe"), args) { UseShellExecute = false, CreateNoWindow = true });
        if (process == null || !process.WaitForExit(15000) || process.ExitCode != 0 || !File.Exists(file))
            throw new InvalidOperationException("Registry backup failed; key was not removed.");
    }

    internal static string RemoveStale(DesktopProgram app)
    {
        if (!CanRemoveStale(app)) throw new InvalidOperationException("The program is not a verified stale registration.");
        var fresh = DesktopPrograms.Scan().FirstOrDefault(x => x.Id == app.Id && x.Name == app.Name && x.Command == app.Command && x.Location == app.Location);
        if (fresh == null || !CanRemoveStale(fresh)) throw new InvalidOperationException("Registration changed; refresh first.");
        string backup = NewBackup(), path = Uninstall + "\\" + app.Key;
        var row = new ProgramLeftover { Kind = "Registry", Path = path, Hive = app.Hive, View = app.View };
        string file = Path.Combine(backup, "registration.reg");
        BackupRegistry(row, file);
        File.AppendAllText(Path.Combine(backup, "restore.txt"), "Registry: " + file + " -> " + row.Label + Environment.NewLine);
        if (!CanRemoveStale(fresh)) throw new InvalidOperationException("The application changed during backup.");
        using var root = RegistryKey.OpenBaseKey(app.Hive, app.View);
        root.DeleteSubKeyTree(path, false);
        return backup;
    }

    internal static void PurgeBackup(string path)
    {
        string root = Path.Combine(Recovery.DefaultFolder, "UninstallBackups");
        if (!Eq.Equals(Path.GetDirectoryName(path), root) ||
            !Regex.IsMatch(Path.GetFileName(path), @"^\d{8}-\d{6}-[0-9a-f]{32}$") || !SafeTree(path))
            throw new InvalidOperationException("The backup location is not safe to delete.");
        Directory.Delete(path, true);
    }

    internal static (string Folder, string[] Moved, string[] Errors) Clean(DesktopProgram app, ProgramLeftover[] selected)
    {
        if (StillInstalled(app)) throw new InvalidOperationException("The program is still registered. Uninstall it and refresh before cleaning.");
        var current = Scan(app).ToDictionary(x => x.Id, Eq);
        string backup = NewBackup();
        var moved = new List<string>();
        var errors = new List<string>();
        int index = 0;
        foreach (var pick in selected)
        {
            try
            {
                if (StillInstalled(app)) throw new InvalidOperationException("The product was registered again.");
                if (!current.TryGetValue(pick.Id, out var row)) throw new InvalidOperationException("The candidate changed. Scan again.");
                string target = Path.Combine(backup, (++index).ToString("D3"));
                if(row.StartupItem is StartupEntry startup)
                {
                    if(!startup.Removal.Read().Equals(startup.CurrentCommand))throw new InvalidOperationException("Startup entry changed; scan again.");
                    new Recovery().Apply(startup.Removal,SavedValue.Missing,startup.CurrentCommand);
                    File.AppendAllText(Path.Combine(backup,"restore.txt"),"Startup: restore "+startup.Removal.Name+" in Vyperia Recovery."+Environment.NewLine);
                }
                else if (row.Kind == "Folder")
                {
                    if (!OwnDirectory(app, row.Path, DesktopPrograms.Scan()) || !SafeTree(row.Path))
                        throw new InvalidOperationException("Folder is shared, changed, inaccessible, too large to inspect, or contains a junction/symlink.");
                    if (!Eq.Equals(Path.GetPathRoot(row.Path), Path.GetPathRoot(backup)))
                        throw new InvalidOperationException("Folder is on another drive; move it manually if desired.");
                    File.AppendAllText(Path.Combine(backup, "restore.txt"), "Folder: " + target + " -> " + row.Path + Environment.NewLine);
                    Directory.Move(row.Path, target);
                }
                else
                {
                    string file = target + ".reg";
                    BackupRegistry(row, file);
                    File.AppendAllText(Path.Combine(backup, "restore.txt"), "Registry: " + file + " -> " + row.Label + Environment.NewLine);
                    using var root = RegistryKey.OpenBaseKey(row.Hive, row.View);
                    root.DeleteSubKeyTree(row.Path, false);
                }
                moved.Add(row.Label);
            }
            catch (Exception e) { errors.Add(pick.Label + " — " + e.Message); }
        }
        return (backup, moved.ToArray(), errors.ToArray());
    }
}
