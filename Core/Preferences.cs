using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace Vyperia.Optimizer;

[DataContract]
internal sealed class Preferences
{
    [DataMember] public bool Light { get; set; }
    [DataMember] public string? CustomAccent { get; set; }
    [DataMember] public bool CompactNavigation { get; set; }
    [DataMember] public string Theme { get; set; } = "Purple";
    [DataMember] public bool Tray { get; set; } = true;
    [DataMember] public bool CloseToTray { get; set; }
    [DataMember] public bool AutoUpdate { get; set; } = true;
    [DataMember] public bool StartInTray { get; set; } = true;
    [DataMember] public string StartupAnimation { get; set; } = "Follow Windows";
    [DataMember] public Guid SignInPlan { get; set; }
    [DataMember] public string SignInPreset { get; set; } = "";
    [DataMember] public List<string> KeptApps { get; set; } = new();
    [DataMember] public List<AppResolution> ResolutionProfiles { get; set; } = new();

    [OnDeserializing]
    private void Defaults(StreamingContext _)
    {
        Theme = "Purple";
        Tray = true;
        AutoUpdate = true;
        StartInTray = true;
        StartupAnimation = "Follow Windows";
        SignInPreset = "";
        ResolutionProfiles = new List<AppResolution>();
        KeptApps = new List<string>();
    }

    public Preferences Copy() => (Preferences)MemberwiseClone();

    public static Preferences Load(string path)
    {
        if (!File.Exists(path)) return new Preferences();
        try
        {
            using var stream = File.OpenRead(path);
            var saved = WindowsTools.ReadJson<Preferences>(stream);
            saved.Theme ??= "Purple";
            if(saved.StartupAnimation is not ("Follow Windows" or "Always animate" or "Off"))saved.StartupAnimation="Follow Windows";
            saved.KeptApps ??= new List<string>();
            saved.SignInPreset ??= "";
            saved.ResolutionProfiles = saved.ResolutionProfiles?.Where(row => row?.Path is string path && Catalog.IsGpuPath(path))
                .ToList() ?? new List<AppResolution>();
            return saved;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SerializationException)
        {
            System.Diagnostics.Trace.TraceWarning("Could not read Vyperia preferences: {0}", error.Message);
            return new Preferences();
        }
    }

    public void Save(string path)
    {
        var folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                new DataContractJsonSerializer(typeof(Preferences)).WriteObject(stream, this);
                stream.Flush(true);
            }
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

internal static class SignIn
{
    internal const string EntryName = "Vyperia Optimizer";

    private static string Command => $"\"{DesktopIntegration.Executable}\" --startup";

    internal static bool IsRegistered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Catalog.RunPath);
        return string.Equals(key?.GetValue(EntryName) as string, Command, StringComparison.OrdinalIgnoreCase);
    }

    internal static void SetRegistered(bool enabled)
    {
        if (enabled)
        {
            if (Command.Length > 260) throw new InvalidOperationException("Move the app to a shorter path before enabling sign-in startup.");
            using var key = Registry.CurrentUser.CreateSubKey(Catalog.RunPath, true)
                ?? throw new InvalidOperationException("Windows did not open its sign-in startup entries.");
            key.SetValue(EntryName, Command, RegistryValueKind.String);
        }
        else
        {
            using var key = Registry.CurrentUser.OpenSubKey(Catalog.RunPath, true);
            key?.DeleteValue(EntryName, false);
        }
    }
}
