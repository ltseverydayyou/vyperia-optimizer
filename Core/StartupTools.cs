using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace Vyperia.Optimizer;

internal sealed class StartupEntry
{
    internal string Name { get; }
    internal string Source { get; }
    internal string? Command { get; }
    internal string? Path { get; }
    internal System.Windows.Media.ImageSource? Icon { get; }
    internal Setting? Approval { get; }
    internal Setting Removal { get; }
    internal bool Enabled { get; }
    internal bool Editable { get; }
    internal SavedValue? CurrentApproval { get; }
    internal SavedValue CurrentCommand { get; }

    internal StartupEntry(Setting removal, Setting? approval, string source, SavedValue command, string? startupFile = null)
    {
        Name = removal.Name;
        Removal = removal;
        CurrentCommand = command;
        Approval = approval;
        Source = source;
        CurrentApproval = approval?.Read();
        bool? enabled = CurrentApproval is null ? null : StartupTools.Enabled(CurrentApproval);
        Editable = enabled.HasValue;
        Enabled = enabled == true;
        Command = startupFile ?? (command.Kind == "absent" ? null : command.Data);
        var shortcut = startupFile is null ? (null, null) : StartupTools.Shortcut(startupFile);
        Path = startupFile is null ? AppIcons.CommandPath(Command) : shortcut.Item1 ?? startupFile;
        Icon = AppIcons.IconSpec(shortcut.Item2) ?? AppIcons.FileIcon(Path);
        if (shortcut.Item1 is not null) Command = shortcut.Item1;
    }
}

internal static class StartupTools
{
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
    private static readonly string[] Sources = { "Current user Run", "All users Run", "All users Run (32-bit)", "Current user folder", "All users folder" };
    private const string Prefix = "startup-remove:";
    private const string ApprovalPrefix = "startup-state:";

    internal static StartupEntry[] Scan(Journal journal)
    {
        var items = new List<StartupEntry>();
        for (int source = 0; source < Sources.Length; source++)
        {
            if (source == 2 && !Environment.Is64BitOperatingSystem) continue;
            if (source < 3)
            {
                using var root = RegistryKey.OpenBaseKey(Hive(source), View(source));
                using var key = root.OpenSubKey(Catalog.RunPath);
                if (key is null) continue;
                foreach (string name in key.GetValueNames())
                {
                    if (name.Equals(SignIn.EntryName, StringComparison.OrdinalIgnoreCase) ||
                        key.GetValueKind(name) is not (RegistryValueKind.String or RegistryValueKind.ExpandString)) continue;
                    Add(source, name);
                }
            }
            else
            {
                var folder = Folder(source);
                if (!Directory.Exists(folder)) continue;
                foreach (string path in Directory.EnumerateFiles(folder))
                {
                    if (Path.GetFileName(path).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0) Add(source, Path.GetFileName(path));
                }
            }
        }

        foreach (var backup in journal.Backups)
        {
            if (!backup.Id.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) &&
                !backup.Id.StartsWith("startup:", StringComparison.OrdinalIgnoreCase)) continue;
            if (items.Any(item => item.Removal.Id.Equals(backup.Id, StringComparison.OrdinalIgnoreCase))) continue;
            if (Catalog.Resolve(backup.Id) is Setting removal && removal.Read().Kind == "absent")
            {
                var source = backup.Id.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) ? backup.Id[Prefix.Length] - '0' : 0;
                items.Add(new StartupEntry(removal, null, Sources[source], backup.Before, source >= 3 ? removal is StartupFile file ? file.Path : null : null));
            }
        }

        return items.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

        void Add(int source, string name)
        {
            var removal = RemoveSetting(source, name);
            var command = removal.Read();
            var approval = new StartupApproval(source, name);
            items.Add(new StartupEntry(removal, approval, Sources[source], command, source >= 3 ? ((StartupFile)removal).Path : null));
        }
    }

    private static RegistryHive Hive(int source) => source == 0 ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
    private static RegistryView View(int source) => source == 2 ? RegistryView.Registry32 : RegistrySetting.View;
    internal static string Folder(int source) => Environment.GetFolderPath(source == 3
        ? Environment.SpecialFolder.Startup : Environment.SpecialFolder.CommonStartup);

    private static Setting RemoveSetting(int source, string name) => source switch
    {
        0 => Catalog.RunEntry(name),
        1 or 2 => new RunSetting(source, name),
        _ => new StartupFile(source, name)
    };

    internal static Setting? Resolve(string id)
    {
        bool state = id.StartsWith(ApprovalPrefix, StringComparison.OrdinalIgnoreCase);
        string prefix = state ? ApprovalPrefix : Prefix;
        if (!id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || id.Length < prefix.Length + 2 ||
            id[prefix.Length + 1] != ':') return null;
        int source = id[prefix.Length] - '0';
        string name = id.Substring(prefix.Length + 2);
        if (source < 0 || source >= Sources.Length || name.Contains("\0")) return null;
        if (source >= 3 && (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name == "." || name == ".." || name.EndsWith(".", StringComparison.Ordinal) || name.EndsWith(" ", StringComparison.Ordinal))) return null;
        return state ? new StartupApproval(source, name) : RemoveSetting(source, name);
    }

    internal static bool? Enabled(SavedValue value)
    {
        if (value.Kind == "absent") return true;
        if (value.Kind != "binary") return null;
        byte[] bytes = Convert.FromBase64String(value.Data);
        if (bytes.Length != 12 || (bytes[0] != 2 && bytes[0] != 3 && bytes[0] != 6 && bytes[0] != 7))
            return null;
        return (bytes[0] & 1) == 0;
    }

    internal static SavedValue State(bool enabled, SavedValue current)
    {
        if (Enabled(current) is null) throw new InvalidOperationException("Windows has an unsupported startup approval state.");
        byte code = current.Kind == "binary" ? Convert.FromBase64String(current.Data)[0] : (byte)2;
        var bytes = new byte[12];
        bytes[0] = (byte)((code & ~1) | (enabled ? 0 : 1));
        if (!enabled) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(bytes, 4);
        return SavedValue.Binary(bytes);
    }

    private sealed class RunSetting : RegistrySetting
    {
        private readonly int source;
        internal RunSetting(int source, string name)
            : base(Prefix + source + ":" + name, name, Catalog.RunPath, name, Hive(source)) => this.source = source;
        protected override RegistryView KeyView => View(source);
    }

    private sealed class StartupApproval : RegistrySetting
    {
        internal StartupApproval(int source, string name) : base(ApprovalPrefix + source + ":" + name, name + " startup status",
            Approved + (source == 2 ? "Run32" : source >= 3 ? "StartupFolder" : "Run"), name, source == 0 || source == 3 ? RegistryHive.CurrentUser : RegistryHive.LocalMachine) { }
    }

    private sealed class StartupFile : Setting
    {
        public string Path { get; }
        public override bool NeedsAdmin { get; }
        internal StartupFile(int source, string name) : base(Prefix + source + ":" + name, name)
        {
            string folder = Folder(source);
            if (string.IsNullOrEmpty(folder)) throw new InvalidOperationException("Windows could not resolve the startup folder.");
            Path = System.IO.Path.Combine(folder, name);
            NeedsAdmin = source == 4;
        }

        public override SavedValue Read()
        {
            if (!File.Exists(Path)) return SavedValue.Missing;
            var info = new FileInfo(Path);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.Length > 512 * 1024)
                return SavedValue.Text("This startup file can only be managed in File Explorer.", false);
            return SavedValue.Binary(File.ReadAllBytes(Path));
        }

        public override void Write(SavedValue value)
        {
            if (value.Kind == "absent")
            {
                if (Read().Kind != "binary") throw new IOException("The startup file has changed or is too large to back up.");
                File.Delete(Path);
                return;
            }
            var bytes = Convert.FromBase64String(value.Data);
            using var stream = new FileStream(Path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try { stream.Write(bytes, 0, bytes.Length); }
            catch { stream.Dispose(); File.Delete(Path); throw; }
        }
    }

    internal static (string?, string?) Shortcut(string path)
    {
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return (null, null);
        object? shell = null;
        object? link = null;
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return (null, null);
            shell = Activator.CreateInstance(type);
            link = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
            if (link is null) return (null, null);
            var linkType = link.GetType();
            var target = linkType.InvokeMember("TargetPath", BindingFlags.GetProperty, null, link, null) as string;
            var icon = linkType.InvokeMember("IconLocation", BindingFlags.GetProperty, null, link, null) as string;
            return (AppIcons.CommandPath(target), icon);
        }
        catch (Exception error) when (error is COMException or TargetInvocationException or ArgumentException) { return (null, null); }
        finally
        {
            if (link is not null && Marshal.IsComObject(link)) Marshal.ReleaseComObject(link);
            if (shell is not null && Marshal.IsComObject(shell)) Marshal.ReleaseComObject(shell);
        }
    }
}

[DataContract]
internal sealed class StartupBackup
{
    [DataMember] public string Id { get; set; } = "";
    [DataMember] public string Source { get; set; } = "";
    [DataMember] public string Name { get; set; } = "";
    [DataMember] public string Command { get; set; } = "";
    [DataMember] public bool Enabled { get; set; }

    internal static void Export(string path, IEnumerable<StartupEntry> items)
    {
        var rows = items.Where(item => item.Approval is not null && item.Editable).Select(item => new StartupBackup
        {
            Id = item.Removal.Id, Name = item.Name, Source = item.Source, Command = item.Command ?? "", Enabled = item.Enabled
        }).ToArray();
        using var output = File.Create(path);
        new DataContractJsonSerializer(typeof(StartupBackup[])).WriteObject(output, rows);
    }
}
