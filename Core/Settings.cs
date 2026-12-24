using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Runtime.Serialization.Json;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;

namespace Vyperia.Optimizer;

[DataContract]
internal sealed class SavedValue : IEquatable<SavedValue>
{
    [DataMember(Order = 1)] public string Kind { get; private set; } = "";
    [DataMember(Order = 2)] public string Data { get; private set; } = "";

    private SavedValue(string kind, string data) { Kind = kind; Data = data; }

    public static SavedValue Missing { get; } = new("absent", "");
    public static SavedValue Number(int value) => new("dword", value.ToString(CultureInfo.InvariantCulture));
    public static SavedValue Text(string value, bool expand) => new(expand ? "expand" : "string", value);
    internal static SavedValue Binary(byte[] value) => new("binary", Convert.ToBase64String(value));
    public static SavedValue Plan(Guid value) => new("plan", value.ToString("D"));

    internal static SavedValue Pack(SavedValue[] values)
    {
        using var stream = new MemoryStream();
        new DataContractJsonSerializer(typeof(SavedValue[])).WriteObject(stream, values);
        return new SavedValue("bundle", Convert.ToBase64String(stream.ToArray()));
    }

    internal SavedValue[] Unpack(int count)
    {
        if (Kind != "bundle") throw new InvalidOperationException("Expected a group of Windows settings.");
        using var stream = new MemoryStream(Convert.FromBase64String(Data));
        var values = (SavedValue[])new DataContractJsonSerializer(typeof(SavedValue[])).ReadObject(stream)!;
        if (values.Length != count || values.Any(v => v is null))
            throw new InvalidOperationException("The saved group does not match this tweak.");
        return values;
    }

    public int AsNumber() => Kind == "dword"
        ? int.Parse(Data, CultureInfo.InvariantCulture)
        : throw new InvalidOperationException("Expected a numeric Windows setting.");

    public Guid AsPlan() => Kind == "plan"
        ? Guid.ParseExact(Data, "D")
        : throw new InvalidOperationException("Expected a Windows power plan.");

    public bool Equals(SavedValue? other) => other is not null && Kind == other.Kind && Data == other.Data;
    public override bool Equals(object? obj) => Equals(obj as SavedValue);
    public override int GetHashCode() => (Kind, Data).GetHashCode();
}

internal abstract class Setting
{
    protected Setting(string id, string name) { Id = id; Name = name; }
    public string Id { get; }
    public string Name { get; }
    public virtual bool NeedsAdmin => false;
    public abstract SavedValue Read();
    public abstract void Write(SavedValue value);
    public virtual bool CanRestore(SavedValue current, Backup backup) =>
        current.Equals(backup.Before) || current.Equals(backup.Target) || current.Equals(backup.Pending);
}

internal class RegistrySetting : Setting
{
    private readonly string path;
    private readonly string key;
    private readonly RegistryHive hive;
    internal static RegistryView View => Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32;

    protected RegistrySetting(string id, string name, string path, string key, RegistryHive hive) : base(id, name)
    {
        this.path = path;
        this.key = key;
        this.hive = hive;
    }

    protected virtual RegistryView KeyView => View;
    public override bool NeedsAdmin => hive == RegistryHive.LocalMachine;

    public override SavedValue Read()
    {
        using var root = RegistryKey.OpenBaseKey(hive, KeyView);
        using var reg = root.OpenSubKey(path);
        var value = reg?.GetValue(key, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value is null) return SavedValue.Missing;
        var kind = reg!.GetValueKind(key);
        return kind switch
        {
            RegistryValueKind.Binary => SavedValue.Binary((byte[])value),
            RegistryValueKind.DWord => SavedValue.Number((int)value),
            RegistryValueKind.String => SavedValue.Text((string)value, false),
            RegistryValueKind.ExpandString => SavedValue.Text((string)value, true),
            _ => throw new InvalidOperationException("The existing value has an unsupported registry type.")
        };
    }

    public override void Write(SavedValue value)
    {
        using var root = RegistryKey.OpenBaseKey(hive, KeyView);
        if (value.Kind == "absent")
        {
            using var existing = root.OpenSubKey(path, writable: true);
            existing?.DeleteValue(key, throwOnMissingValue: false);
        }
        else
        {
            using var reg = root.CreateSubKey(path, writable: true)
                ?? throw new InvalidOperationException("Windows could not open the required registry key.");
            switch (value.Kind)
            {
                case "binary": reg.SetValue(key, Convert.FromBase64String(value.Data), RegistryValueKind.Binary); break;
                case "dword": reg.SetValue(key, value.AsNumber(), RegistryValueKind.DWord); break;
                case "string": reg.SetValue(key, value.Data, RegistryValueKind.String); break;
                case "expand": reg.SetValue(key, value.Data, RegistryValueKind.ExpandString); break;
                default: throw new InvalidOperationException("Unsupported registry value.");
            }
        }
    }
}

internal sealed class UserRegistry : RegistrySetting
{
    public UserRegistry(string id, string name, string path, string key)
        : base(id, name, path, key, RegistryHive.CurrentUser) { }
}

internal sealed class MachineRegistry : RegistrySetting
{
    public MachineRegistry(string id, string name, string path, string key)
        : base(id, name, path, key, RegistryHive.LocalMachine) { }
}

internal sealed class BundleSetting : Setting
{
    private readonly Setting[] parts;

    public BundleSetting(string id, string name, Setting[] parts) : base(id, name) => this.parts = parts;

    public override bool NeedsAdmin => parts.Any(part => part.NeedsAdmin);

    public override SavedValue Read() => SavedValue.Pack(parts.Select(part => part.Read()).ToArray());

    public override void Write(SavedValue value)
    {
        var next = value.Unpack(parts.Length);
        var before = parts.Select(part => part.Read()).ToArray();
        var changed = new List<int>();
        try
        {
            for (int i = 0; i < parts.Length; i++)
            {
                if (next[i].Equals(before[i])) continue;
                changed.Add(i);
                parts[i].Write(next[i]);
            }
        }
        catch
        {
            changed.Reverse();
            foreach (int i in changed)
            {
                try
                {
                    if (parts[i].Read().Equals(next[i])) parts[i].Write(before[i]);
                }
                catch (Exception error)
                {
                    System.Diagnostics.Trace.TraceWarning("Could not roll back {0}: {1}", parts[i].Name, error.Message);
                }
            }
            throw;
        }
    }

    public override bool CanRestore(SavedValue current, Backup backup)
    {
        if (base.CanRestore(current, backup)) return true;
        if (backup.Pending is null) return false;
        var live = current.Unpack(parts.Length);
        var target = backup.Target.Unpack(parts.Length);
        var pending = backup.Pending.Unpack(parts.Length);
        return live.Select((value, i) => value.Equals(target[i]) || value.Equals(pending[i])).All(match => match);
    }
}

internal sealed class VisualSetting : Setting
{
    private readonly uint get;
    private readonly uint set;
    private readonly bool useParam;
    private readonly bool useStruct;

    public VisualSetting(string id, string name, uint get, uint set, bool useParam = false, bool useStruct = false)
        : base(id, name)
    {
        this.get = get;
        this.set = set;
        this.useParam = useParam;
        this.useStruct = useStruct;
    }

    public override SavedValue Read()
    {
        if (useStruct)
        {
            var anim = new Native.AnimationInfo { Size = Marshal.SizeOf(typeof(Native.AnimationInfo)) };
            Native.Require(Native.SystemParametersAnimation(get, (uint)anim.Size, ref anim, 0));
            return SavedValue.Number(anim.Enabled);
        }
        Native.Require(Native.GetSystemParameter(get, 0, out int value, 0));
        return SavedValue.Number(value);
    }

    public override void Write(SavedValue value)
    {
        int number = value.AsNumber();
        if (useStruct)
        {
            var anim = new Native.AnimationInfo { Size = Marshal.SizeOf(typeof(Native.AnimationInfo)), Enabled = number };
            Native.Require(Native.SystemParametersAnimation(set, (uint)anim.Size, ref anim, 3));
            return;
        }
        Native.Require(Native.SetSystemParameter(set, useParam ? (uint)number : 0, useParam ? IntPtr.Zero : new IntPtr(number), 3));
    }
}

internal sealed class PowerSetting : Setting
{
    public PowerSetting() : base("power-plan", "Active power plan") { }
    public override SavedValue Read() => SavedValue.Plan(Native.ActivePlan());
    public override void Write(SavedValue value)
    {
        var plan = value.AsPlan();
        Native.Require(Native.PowerSetActiveScheme(IntPtr.Zero, ref plan));
    }
}

internal sealed class PowerPlan
{
    public Guid Id { get; }
    public string Name { get; }
    public PowerPlan(Guid id, string name) { Id = id; Name = name; }
    public override string ToString() => Name;
}

internal sealed class Tweak
{
    public Setting Setting { get; }
    public string Category { get; }
    public string Description { get; }
    public SavedValue Target { get; }
    public SavedValue Reverse { get; }
    public string? Note { get; }
    public int MinBuild { get; }
    public int MaxBuild { get; }
    public bool ManagedEdition { get; }
    public bool EnterpriseEdition { get; }
    public bool Deliberate { get; }

    public Tweak(Setting setting, string category, string desc, int target, int reverse, string? note = null, int min = 0)
        : this(setting, category, desc, SavedValue.Number(target), SavedValue.Number(reverse), note, min) { }

    public Tweak(Setting setting, string category, string desc, SavedValue target, SavedValue reverse,
        string? note = null, int min = 0, int max = int.MaxValue, bool managed = false,
        bool enterprise = false, bool deliberate = false)
    {
        Setting = setting; Category = category; Description = desc; Target = target; Reverse = reverse;
        Note = note; MinBuild = min; MaxBuild = max; ManagedEdition = managed;
        EnterpriseEdition = enterprise; Deliberate = deliberate;
    }

    public bool Supports(int build, string edition) =>
        build >= MinBuild && build <= MaxBuild &&
        (!ManagedEdition || !edition.StartsWith("Core", StringComparison.OrdinalIgnoreCase)) &&
        (!EnterpriseEdition || edition.IndexOf("Enterprise", StringComparison.OrdinalIgnoreCase) >= 0 ||
            edition.StartsWith("Education", StringComparison.OrdinalIgnoreCase) || edition.StartsWith("IoT", StringComparison.OrdinalIgnoreCase));
}

internal static partial class Catalog
{
    private const string Win = @"Software\Microsoft\Windows\CurrentVersion\";
    private const string Adv = Win + @"Explorer\Advanced";
    private const string SignOut = "May need sign-out";
    private const string Perf = "Performance";
    private const string Desk = "Desktop";
    private const string Priv = "Privacy";

    private const string GpuPath = @"Software\Microsoft\DirectX\UserGpuPreferences";
    public const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static readonly PowerSetting Power = new();
    public static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    public static readonly Guid VyperiaPerformance = new("0df0c5bd-1451-4d82-8c18-326761da2114");

    private static readonly Tweak[] BaseTweaks =
    {
        Reg("game-mode", "Enable Game Mode", Perf, "Prioritize the gaming experience using Windows Game Mode.",
            @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, 0),
        Reg("capture", "Disable background recording", Perf, "Turn off Game Bar’s “Record what happened” capture.",
            Win + "GameDVR", "HistoricalCaptureEnabled", 0, 1, "Reopen games or Game Bar"),
        Visual("animations", "Reduce interface animations", "Turn off the Windows animation effects preference.", 0x1042, 0x1043),
        Reg("transparency", "Disable transparency effects", Perf, "Use opaque Windows surfaces in place of blur and transparency.",
            Win + @"Themes\Personalize", "EnableTransparency", 0, 1),
        Visual("menu-animation", "Disable classic menu animation", "Show classic menus immediately when they open.", 0x1002, 0x1003),
        new(new VisualSetting("window-animation", "Disable minimize animations", 0x0048, 0x0049, useStruct: true),
            Perf, "Skip the animation when minimizing or restoring desktop windows.", 0, 1),
        new(new VisualSetting("menu-delay", "Shorten classic menu delay", 0x006A, 0x006B, useParam: true),
            Perf, "Open classic mouse-hover submenus after 100 ms.", 100, 400),
        new(new VisualSetting("window-outline", "Drag windows as outlines", 0x0026, 0x0025, useParam: true),
            Perf, "Move classic windows using an outline instead of redrawing their contents during the drag.", 0, 1),
        Reg("extensions", "Show file extensions", Desk, "Display extensions such as .exe, .zip, and .txt in File Explorer.",
            Adv, "HideFileExt", 0, 1, "Reopen File Explorer"),
        Reg("hidden", "Show hidden files", Desk, "Show files with the Hidden attribute in File Explorer.",
            Adv, "Hidden", 1, 2, "Reopen File Explorer"),
        Reg("this-pc", "Open File Explorer to This PC", Desk, "Use This PC as the default location for new File Explorer windows.",
            Adv, "LaunchTo", 1, 2),
        Reg("widgets", "Hide the Widgets button", Desk, "Remove the Widgets button from the Windows 11 taskbar.",
            Adv, "TaskbarDa", 0, 1, SignOut, 22000),
        Reg("task-view", "Hide the Task View button", Desk, "Remove the taskbar button. Win+Tab still opens Task View.",
            Adv, "ShowTaskViewButton", 0, 1, SignOut),
        Reg("taskbar-search", "Hide taskbar Search", Desk, "Hide Search on the taskbar. Search is still available from Start.",
            Win + "Search", "SearchboxTaskbarMode", 0, 1, SignOut),
        Reg("start-tips", "Hide Start recommendations", Desk, "Turn off Start recommendations for tips, shortcuts, and new apps.",
            Adv, "Start_IrisRecommendations", 0, 1, SignOut, 22621),
        Reg("search-highlights", "Hide search highlights", Desk, "Hide featured content and illustrations on the Windows Search home screen.",
            Win + "SearchSettings", "IsDynamicSearchBoxEnabled", 0, 1, SignOut, 19044),
        Reg("advertising-id", "Turn off advertising ID", Priv, "Stop apps using the Windows advertising ID for personalized ads.",
            Win + "AdvertisingInfo", "Enabled", 0, 1),
        Reg("tailored-experiences", "Turn off personalized offers", Priv, "Opt out of offers and recommendations based on Windows diagnostic data.",
            Win + "Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1),
        Reg("app-tracking", "Stop tracking app launches", Priv, "Stop Windows using app launches to personalize Start and Search.",
            Adv, "Start_TrackProgs", 0, 1),
        Reg("recent-files", "Hide recent files and items", Priv, "Hide recent items in Start, File Explorer, and Jump Lists.",
            Adv, "Start_TrackDocs", 0, 1, "Windows may clear recent history")
    };

    public static Tweak[] Tweaks { get; } = BaseTweaks.Concat(ExtraTweaks()).Concat(ExplorerTweaks()).Concat(OptimizerTweaks()).Concat(AdvancedTweaks()).ToArray();

    private static Tweak Reg(string id, string name, string cat, string desc, string path, string key, int target, int reverse,
        string? note = null, int min = 0) => new(new UserRegistry(id, name, path, key), cat, desc, target, reverse, note, min);

    private static Tweak Visual(string id, string name, string desc, uint get, uint set) =>
        new(new VisualSetting(id, name, get, set), Perf, desc, 0, 1);

    public static readonly Preset[] Presets =
    {
        new("Gaming", "Game Mode, background capture, and animation settings.", "game",
            "game-mode", "capture", "animations", "menu-animation", "window-animation", "gamebar-tips", "gamebar-controller"),
        new("Cleaner desktop", "A simpler taskbar, fewer suggestions, and visible file extensions.", "layout",
            "extensions", "widgets", "task-view", "taskbar-search", "start-tips", "search-highlights", "start-account", "phone-start"),
        new("Privacy", "Opt out of the advertising ID, personalized offers, and app launch tracking.", "shield",
            "advertising-id", "tailored-experiences", "app-tracking", "contact-ink", "inking-data", "typing-data", "web-language"),
        new("Quiet Windows", "Reduce tips, setup prompts, feedback requests, and File Explorer promotions.", "layout",
            "welcome", "windows-tips", "lock-tips", "settings-tips", "setup-prompt", "explorer-ads", "feedback"),
        new("File Explorer", "Compact spacing, visible extensions, and cleaner Quick access.", "box",
            "extensions", "explorer-compact", "explorer-ads", "quick-recent", "quick-frequent"),
        new("Quiet Edge", "Reduce Edge background activity, shopping prompts, and promotional panels.", "sliders",
            "edge-boost", "edge-background", "edge-shopping", "edge-rewards", "edge-tips", "edge-intro")
    };

    public static Setting RunEntry(string name) => new UserRegistry("startup:" + name, name, RunPath, name);

    public static Setting GpuEntry(string exe) =>
        new UserRegistry("gpu:" + exe, "Graphics preference · " + Path.GetFileName(exe), GpuPath, exe);

    public static bool IsGpuPath(string exe) =>
        exe.Length > 3 && exe.Length < 32000 && Path.IsPathRooted(exe) &&
        string.Equals(Path.GetExtension(exe), ".exe", StringComparison.OrdinalIgnoreCase);

    public static int GpuPreference(SavedValue value)
    {
        foreach (string part in GpuFields(value))
        {
            if (!part.StartsWith("GpuPreference=", StringComparison.OrdinalIgnoreCase)) continue;
            if (int.TryParse(part.Substring(14), out int num) && num >= 0 && num <= 2) return num;
            return -1;
        }
        return 0;
    }

    public static SavedValue WithGpuPreference(SavedValue old, int choice)
    {
        var fields = GpuFields(old).Where(p => !p.StartsWith("GpuPreference=", StringComparison.OrdinalIgnoreCase)).ToList();
        if (choice != 0) fields.Add("GpuPreference=" + choice.ToString(CultureInfo.InvariantCulture));
        return fields.Count == 0 ? SavedValue.Missing : SavedValue.Text(string.Join(";", fields) + ";", old.Kind == "expand");
    }

    private static string[] GpuFields(SavedValue value) => value.Kind switch
    {
        "absent" => Array.Empty<string>(),
        "string" or "expand" => value.Data.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries),
        _ => throw new InvalidOperationException("Windows stores the preference in an unsupported format.")
    };

    public static Setting? Resolve(string id)
    {
        if (id == Power.Id) return Power;
        if (id == PowerControls.PluggedMode.Id) return PowerControls.PluggedMode;
        if (id == PowerControls.BatteryMode.Id) return PowerControls.BatteryMode;
        if (id.StartsWith("perf:", StringComparison.Ordinal)) return PerformanceTuning.Resolve(id);
        if (id.StartsWith("power:", StringComparison.Ordinal)) return TimeoutSetting.Resolve(id);
        if (id.StartsWith("startup:", StringComparison.OrdinalIgnoreCase)) return RunEntry(id.Substring(8));
        if (id == HostsSetting.Instance.Id) return HostsSetting.Instance;
        if (IntegrationTools.Resolve(id) is Setting integrated) return integrated;
        if (RegistryRepair.Resolve(id) is Setting repair) return repair;
        if (DnsSetting.Resolve(id) is Setting dns) return dns;
        if (StartupTools.Resolve(id) is Setting startup) return startup;
        if (id.StartsWith("gpu:", StringComparison.OrdinalIgnoreCase) && IsGpuPath(id.Substring(4))) return GpuEntry(id.Substring(4));
        return Tweaks.FirstOrDefault(t => t.Setting.Id == id)?.Setting;
    }

    public static IEnumerable<Setting> Startup()
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, UserRegistry.View);
        using var reg = root.OpenSubKey(RunPath);
        if (reg is null) yield break;
        foreach (string name in reg.GetValueNames())
        {
            var kind = reg.GetValueKind(name);
            if (!name.Equals(SignIn.EntryName, StringComparison.OrdinalIgnoreCase) &&
                kind is RegistryValueKind.String or RegistryValueKind.ExpandString) yield return RunEntry(name);
        }
    }
}

internal sealed class Preset
{
    public Preset(string name, string description, string icon, params string[] ids)
    { Name = name; Description = description; Icon = icon; Ids = ids; }
    public string Name { get; }
    public string Description { get; }
    public string Icon { get; }
    public string[] Ids { get; }
}

internal static class Native
{
    internal static bool IsAdmin()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AnimationInfo { public int Size; public int Enabled; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MemoryStatus
    {
        public uint Length, Load;
        public ulong Total, Available, PageTotal, PageAvailable, VirtualTotal, VirtualAvailable, Extended;
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetSystemParameter(uint action, uint param, out int value, uint flags);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetSystemParameter(uint action, uint param, IntPtr value, uint flags);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SystemParametersAnimation(uint action, uint param, ref AnimationInfo value, uint flags);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr mem);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus info);

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr plan);

    [DllImport("powrprof.dll")]
    internal static extern uint PowerSetActiveScheme(IntPtr root, ref Guid plan);

    [DllImport("powrprof.dll")]
    private static extern uint PowerEnumerate(IntPtr root, IntPtr plan, IntPtr subgroup, uint access, uint index,
        out Guid buffer, ref uint size);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadFriendlyName(IntPtr root, ref Guid plan, IntPtr subgroup, IntPtr setting,
        [Out] byte[]? buffer, ref uint size);

    internal static void Require(bool success) { if (!success) throw new Win32Exception(); }
    internal static void Require(uint code) { if (code != 0) throw new Win32Exception((int)code); }

    internal static Guid ActivePlan()
    {
        Require(PowerGetActiveScheme(IntPtr.Zero, out IntPtr ptr));
        try { return Marshal.PtrToStructure<Guid>(ptr); }
        finally { LocalFree(ptr); }
    }

    internal static List<PowerPlan> Plans()
    {
        var result = new List<PowerPlan>();
        for (uint i = 0; ; i++)
        {
            uint size = 16;
            uint code = PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16, i, out Guid id, ref size);
            if (code == 259) break;
            Require(code);
            result.Add(new PowerPlan(id, PowerName(id)));
        }
        return result;
    }

    internal static string PowerName(Guid id)
    {
        uint size = 0;
        uint status = PowerReadFriendlyName(IntPtr.Zero, ref id, IntPtr.Zero, IntPtr.Zero, null, ref size);
        if (status != 0 && status != 234) return id.ToString("D");
        if (size == 0 || size > 32768) return id.ToString("D");
        var buf = new byte[size];
        status = PowerReadFriendlyName(IntPtr.Zero, ref id, IntPtr.Zero, IntPtr.Zero, buf, ref size);
        return status == 0 ? System.Text.Encoding.Unicode.GetString(buf).TrimEnd('\0') : id.ToString("D");
    }

    internal static MemoryStatus Memory()
    {
        var result = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
        Require(GlobalMemoryStatusEx(ref result));
        return result;
    }
}
