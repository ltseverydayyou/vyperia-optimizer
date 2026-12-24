using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Vyperia.Optimizer;

internal sealed class ForcePreview
{
    internal string? Folder;
    internal string? Blocked;
    internal long Bytes;
    internal int Files;
    internal StartupEntry[] Startup = Array.Empty<StartupEntry>();
    internal bool Allowed => Folder is not null && Blocked is null;
}

internal static partial class ProgramCleanup
{
    // Never force-remove Windows components, common runtime locations, shared application folders,
    // the optimizer itself, or folders outside the standard local application roots.
    private static readonly string[] SharedNames = { "Windows", "Microsoft", "Common Files", "WindowsApps", "ModifiableWindowsApps",
        "SystemApps", "Windows Defender", "Packages", "Package Cache", "Programs", "Program Files", "ProgramData", "AppData",
        "Application Data", "Local", "Roaming", "Temp", "Microsoft.NET", "dotnet", "Drivers", "Vyperia" };

    private static bool SafeProductRoot(string path)
    {
        if (!Roots().Any(root => Under(path, root))) return false;
        string? matched = Roots().Where(root => Under(path, root)).OrderByDescending(root => root.Length).FirstOrDefault();
        if (matched is null) return false;
        string[] parts = path.Substring(matched.TrimEnd('\\').Length).Split(new[]{'\\'}, StringSplitOptions.RemoveEmptyEntries);
        // LocalAppData\Programs\Product and vendor\Product are valid. Shared leaf names are not.
        if (parts.Length==0 || SharedNames.Contains(parts.Last(), Eq)) return false;
        if (parts.Any(p=>p.Equals("WindowsApps",StringComparison.OrdinalIgnoreCase) || p.Equals("Packages",StringComparison.OrdinalIgnoreCase)
            || p.Equals("Common Files",StringComparison.OrdinalIgnoreCase) || p.Equals("Package Cache",StringComparison.OrdinalIgnoreCase)
            || p.Equals("Microsoft",StringComparison.OrdinalIgnoreCase) || p.Equals("Temp",StringComparison.OrdinalIgnoreCase)
            || p.Equals("Vyperia",StringComparison.OrdinalIgnoreCase))) return false;
        return !Under(path, Recovery.DefaultFolder) && !Under(Recovery.DefaultFolder, path);
    }

    // Some applications register a generic leaf such as "Application"; accept this
    // only if the exact registered directory and an existing executable's product
    // and company metadata corroborate the registered product identity.
    private static bool RegisteredOwnership(DesktopProgram app,string path)
    {
        if(!Eq.Equals(Full(app.Location),path)||string.IsNullOrWhiteSpace(app.Publisher))return false;
        string? executable=Exe(app.Icon);
        if(executable is null||!Under(executable,path)||!File.Exists(executable)||!CleanPath(executable))return false;
        if(Eq.Equals(Product(Path.GetFileName(path)),Product(app.Name))&&Product(app.Name).Length>=3)return true;
        try
        {
            var info=FileVersionInfo.GetVersionInfo(executable);
            return Same(info.ProductName??"",app.Name)&&Same(info.CompanyName??"",app.Publisher);
        }
        catch{return false;}
    }

    private static void MeasureInstall(string path,ForcePreview result)
    {
        var queue=new Stack<string>();queue.Push(path);int scanned=0;
        while(queue.Count>0)
        {
            string item=queue.Pop();
            if(++scanned>100000)throw new IOException("Install directory is too large to safely inspect.");
            var attributes=File.GetAttributes(item);
            if((attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Install contains a link or junction.");
            if((attributes&FileAttributes.Directory)!=0)
                foreach(string child in Directory.EnumerateFileSystemEntries(item))queue.Push(child);
            else {result.Files++;result.Bytes+=new FileInfo(item).Length;}
        }
    }
    private static bool ExactRegistration(DesktopProgram a, DesktopProgram b) =>
        a.Id == b.Id && Eq.Equals(a.Name,b.Name) && Eq.Equals(a.Publisher,b.Publisher) &&
        Eq.Equals(a.Location,b.Location) && Eq.Equals(a.Command,b.Command) &&
        Eq.Equals(a.Quiet,b.Quiet) && Eq.Equals(a.Icon,b.Icon) && Eq.Equals(a.Version,b.Version) &&
        a.NoRemove == b.NoRemove && a.Msi == b.Msi;

    private static bool RefersTo(string? command,string directory)
    {
        if(string.IsNullOrWhiteSpace(command))return false;
        string value=Environment.ExpandEnvironmentVariables(command!).Trim();
        var exe=Exe(value)??Full(value);
        return (exe is not null && (Under(exe,directory)||Eq.Equals(exe,directory))) ||
            value.IndexOf(directory.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase)>=0;
    }

    private static bool OwnStartup(StartupEntry row,string directory)
    {
        // Only the executable or resolved shortcut target determines ownership, never arbitrary arguments.
        string? executable=Exe(row.Command??"")??(row.Path is not null?Full(row.Path):null);
        return executable is not null && Under(executable,directory);
    }
    // Do not guess ownership of services, drivers, COM-hosted service DLLs, or scheduled tasks.
    // These can have dependencies/ACLs; force removal is not a substitute for their vendor installer.
    private static string? BoundSystem(string directory)
    {
        using(var root=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
        {
            if(root is null)return "Windows service inventory could not be verified.";
            foreach(string name in root.GetSubKeyNames())
            {
                using var service=root.OpenSubKey(name);
                using var parameters=service?.OpenSubKey("Parameters");
                if(RefersTo(Convert.ToString(service?.GetValue("ImagePath")),directory) ||
                   RefersTo(Convert.ToString(parameters?.GetValue("ServiceDll")),directory))
                    return "Windows service or driver references this directory: "+name+". Use its registered uninstaller.";
            }
        }
        try
        {
            Type? type=Type.GetTypeFromProgID("Schedule.Service");
            if(type is null)return "Task Scheduler inventory is unavailable.";
            dynamic scheduler=Activator.CreateInstance(type)!;
            try
            {
                scheduler.Connect();
                dynamic root=scheduler.GetFolder("\\");
                var queue=new Stack<object>();queue.Push(root);
                int seen=0;
                while(queue.Count>0)
                {
                    dynamic folder=queue.Pop();
                    try
                    {
                        foreach(dynamic task in folder.GetTasks(1))
                        {
                            try
                            {
                                if(++seen>20000)return "Task Scheduler inventory was too large to verify.";
                                foreach(dynamic action in task.Definition.Actions)
                                {
                                    if((int)action.Type!=0)continue;
                                    if(RefersTo(Convert.ToString(action.Path),directory) ||
                                       RefersTo(Convert.ToString(action.Arguments),directory) ||
                                       RefersTo(Convert.ToString(action.WorkingDirectory),directory))
                                        return "Scheduled task references this install: "+Convert.ToString(task.Path)+". Use its registered uninstaller.";
                                }
                            }
                            finally { if(Marshal.IsComObject(task))Marshal.ReleaseComObject(task); }
                        }
                        foreach(dynamic sub in folder.GetFolders(0))queue.Push(sub);
                    }
                    finally { if(Marshal.IsComObject(folder))Marshal.ReleaseComObject(folder); }
                }
            }
            finally{ if(Marshal.IsComObject(scheduler))Marshal.ReleaseComObject(scheduler); }
        }
        catch(Exception ex) when(ex is COMException or UnauthorizedAccessException or System.Security.SecurityException)
        {return "Task Scheduler could not be fully verified. Use the vendor uninstaller.";}
        return null;
    }

    private static string? RunningOwner(string directory)
    {
        foreach(var p in Process.GetProcesses())
        using(p)
        {
            try
            {
                if(Under(p.MainModule.FileName,directory))return "Close running app process "+p.ProcessName+" (PID "+p.Id+") before continuing.";
            }
            catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        }
        return null;
    }

    internal static ForcePreview PreviewForce(DesktopProgram app)
    {
        var result=new ForcePreview();
        try
        {
            if(app.NoRemove || app.Protected || app.Msi ||
                app.Command.IndexOf("msiexec",StringComparison.OrdinalIgnoreCase)>=0 ||
                string.IsNullOrWhiteSpace(app.Publisher) ||
                Regex.IsMatch(app.Name,@"\b(driver|runtime|redistributable|framework|security update|windows update|antivirus)\b",RegexOptions.IgnoreCase) ||
                app.Publisher.StartsWith("Microsoft",StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Protected, shared runtime, MSI, Windows or unidentified products require their own uninstall engine.");
            var others=DesktopPrograms.Scan();
            var fresh=others.FirstOrDefault(x=>ExactRegistration(app,x));
            if(fresh is null)throw new InvalidOperationException("Registration changed or was removed. Refresh the installed apps list.");
            string? registered=Full(app.Location);
            if(registered is null || !OwnDirectory(app,registered,others) || !SafeTree(registered))
                throw new InvalidOperationException("A verified, exclusive registered install folder matching the product name is required.");
            string? icon=Exe(app.Icon), uninstall=Exe(app.Command);
            bool anchor=new[]{icon,uninstall}.Any(e=>e is not null && Under(e,registered) && File.Exists(e) && CleanPath(e));
            if(!anchor)throw new InvalidOperationException("The product has no verified executable inside its registered directory.");
            if(!Eq.Equals(Path.GetPathRoot(registered),Path.GetPathRoot(Recovery.DefaultFolder)))
                throw new InvalidOperationException("The folder is on a different drive from Recovery. Force removal is blocked.");
            if(app.Hive==RegistryHive.LocalMachine && !Native.IsAdmin())
                throw new InvalidOperationException("Administrator access is required for an all-users registration.");
            if(RunningOwner(registered) is string running)throw new InvalidOperationException(running);
            if(BoundSystem(registered) is string bound)throw new InvalidOperationException(bound);
            var journal=new Recovery().Load();
            var startup=StartupTools.Scan(journal).Where(row=>row.CurrentCommand.Kind!="absent" &&
                OwnStartup(row,registered)).ToArray();
            if(startup.Any(row=>row.Removal.NeedsAdmin&&!Native.IsAdmin() || journal.Get(row.Removal.Id) is not null))
                throw new InvalidOperationException("An associated startup item needs administrator access or already has a recovery entry. Review it in Startup first.");
            MeasureInstall(registered,result);
            result.Folder=registered;
            result.Startup=startup;
        }
        catch(Exception ex)
        {
            result.Blocked=ex.Message;
        }
        return result;
    }

    internal static string ForceRemove(DesktopProgram app, ForcePreview reviewed)
    {
        var current=PreviewForce(app);
        if(!current.Allowed||!reviewed.Allowed||!Eq.Equals(current.Folder,reviewed.Folder) ||
            !current.Startup.Select(x=>x.Removal.Id+"|"+x.CurrentCommand.Data).OrderBy(x=>x).SequenceEqual(
                reviewed.Startup.Select(x=>x.Removal.Id+"|"+x.CurrentCommand.Data).OrderBy(x=>x)))
            throw new InvalidOperationException(current.Blocked ?? "Force preview changed. Review it again.");
        string folder=current.Folder!;
        string backup=NewBackup(), destination=Path.Combine(backup,"Install");
        var registration=new ProgramLeftover {Kind="Registry",Path=Uninstall+"\\"+app.Key,Hive=app.Hive,View=app.View};
        string export=Path.Combine(backup,"registration.reg");
        BackupRegistry(registration,export);
        File.AppendAllText(Path.Combine(backup,"restore.txt"),"Registry: "+export+" -> "+registration.Label+Environment.NewLine);
        File.AppendAllText(Path.Combine(backup,"restore.txt"),"Folder: "+destination+" -> "+folder+Environment.NewLine);
        var recovery=new Recovery();
        var removedStartup=new List<StartupEntry>();
        bool moved=false, deleted=false;
        try
        {
            foreach(var row in current.Startup)
            {
                if(!row.Removal.Read().Equals(row.CurrentCommand))throw new InvalidOperationException("Startup item changed.");
                recovery.Apply(row.Removal,SavedValue.Missing,row.CurrentCommand);
                removedStartup.Add(row);
                File.AppendAllText(Path.Combine(backup,"restore.txt"),"Startup: restore "+row.Removal.Name+" in Vyperia Recovery."+Environment.NewLine);
            }
            if(RunningOwner(folder) is string running)throw new InvalidOperationException(running);
            if(!OwnDirectory(app,folder,DesktopPrograms.Scan())||!SafeTree(folder)||BoundSystem(folder) is not null)
                throw new InvalidOperationException("Installation folder changed during review.");
            Directory.Move(folder,destination);
            moved=true;
            if(Directory.Exists(folder)||!Directory.Exists(destination))throw new IOException("Folder quarantine could not be verified.");
            var latest=DesktopPrograms.Scan().FirstOrDefault(x=>ExactRegistration(app,x));
            if(latest is null)throw new InvalidOperationException("Registration changed before removal.");
            using(var root=RegistryKey.OpenBaseKey(app.Hive,app.View))root.DeleteSubKeyTree(registration.Path,false);
            deleted=true;
            if(StillInstalled(app))throw new InvalidOperationException("Another registration remains. Inspect the recovery backup and Windows Installed Apps.");
            return backup;
        }
        catch(Exception ex)
        {
            var issues=new List<string>();
            // If registration was removed, preserve backup and quarantined app together for deliberate recovery.
            if(!deleted)
            {
                if(moved)try { if(!Directory.Exists(folder))Directory.Move(destination,folder);else issues.Add("Original folder reappeared."); }catch(Exception e){issues.Add(e.Message);}
                foreach(var row in removedStartup.AsEnumerable().Reverse())
                    try{recovery.Restore(row.Removal);}catch(Exception e){issues.Add(e.Message);}
            }
            throw new InvalidOperationException(ex.Message+" Recovery location: "+backup+(issues.Count==0?"":" Rollback issues: "+string.Join("; ",issues)),ex);
        }
    }
}
