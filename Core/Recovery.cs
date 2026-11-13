using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace Vyperia.Optimizer;

[DataContract]
internal sealed class Backup
{
    public Backup(string id, SavedValue before) { Id = id; Before = before; Target = before; }
    [DataMember(Order = 1)] public string Id { get; private set; }
    [DataMember(Order = 2)] public SavedValue Before { get; private set; }
    [DataMember(Order = 3)] public SavedValue Target { get; set; }
    [DataMember(Order = 4, EmitDefaultValue = false)] public SavedValue? Pending { get; set; }
}

[DataContract]
internal sealed class Activity
{
    public Activity(string summary, string detail)
    {
        Time = DateTime.UtcNow;
        Summary = summary;
        Detail = detail;
    }
    [DataMember(Order = 1)] public DateTime Time { get; private set; }
    [DataMember(Order = 2)] public string Summary { get; private set; }
    [DataMember(Order = 3)] public string Detail { get; private set; }
}

[DataContract]
internal sealed class Journal
{
    [DataMember(Order = 1)] public int Version { get; set; } = 1;
    [DataMember(Order = 2)] public List<Backup> Backups { get; set; } = new();
    [DataMember(Order = 3)] public List<Activity> History { get; set; } = new();
    [DataMember(Order = 4, EmitDefaultValue = false)] public List<RemovedApp> RemovedApps { get; private set; } = new();

    [OnDeserializing]
    private void InitOptionalData(StreamingContext _) { RemovedApps = new List<RemovedApp>(); }

    public Backup? Get(string id) => Backups.FirstOrDefault(b => b.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
}

internal sealed class Recovery
{
    private readonly string path;
    private readonly DataContractJsonSerializer serializer = new(typeof(Journal));
    internal static string DefaultFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vyperia", "Optimizer");

    public Recovery(string? folder = null)
    {
        path = Path.Combine(folder ?? DefaultFolder, "recovery.json");
    }

    internal string Folder => Path.GetDirectoryName(path)!;

    public Journal Load()
    {
        if (!File.Exists(path)) return new Journal();
        using var stream = File.OpenRead(path);
        try
        {
            var journal = (Journal)serializer.ReadObject(stream)!;
            if (journal.Version != 1 || journal.Backups is null || journal.History is null ||
                journal.Backups.Any(b => b is null || string.IsNullOrEmpty(b.Id) || b.Before is null || b.Target is null) ||
                journal.History.Any(a => a is null) || journal.RemovedApps is null ||
                journal.RemovedApps.Any(a => a is null || string.IsNullOrEmpty(a.Id) || a.Families is null ||
                    a.Families.Any(family => string.IsNullOrEmpty(family))))
                throw new SerializationException("The recovery file format is invalid or unsupported.");
            return journal;
        }
        catch (Exception ex) when (ex is SerializationException or NullReferenceException)
        {
            throw new InvalidOperationException("Vyperia could not read its saved recovery data. File: " + path, ex);
        }
    }

    private void Save(Journal journal)
    {
        var folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                serializer.WriteObject(stream, journal);
                stream.Flush(true);
            }
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public string? Apply(Setting setting, SavedValue target, SavedValue? expected = null)
    {
        var journal = Load();
        var previous = setting.Read();
        if (expected is not null && !previous.Equals(expected))
            throw new InvalidOperationException("Windows changed this value after the last scan. Review the updated value and try again.");
        var backup = journal.Get(setting.Id);
        if (backup is not null)
        {
            if (previous.Equals(backup.Before))
            {
                journal.Backups.Remove(backup);
                backup = null;
            }
            else if (previous.Equals(backup.Pending))
            {
                backup.Target = previous;
            }
            else if (!previous.Equals(backup.Target))
            {
                throw new InvalidOperationException("The setting changed outside Vyperia. Review its backup in Recovery.");
            }
            if (backup is not null) backup.Pending = null;
        }
        if (previous.Equals(target)) return null;

        if (backup is null)
        {
            backup = new Backup(setting.Id, previous);
            journal.Backups.Add(backup);
        }
        backup.Pending = target;
        Save(journal);

        try
        {
            setting.Write(target);
            if (!setting.Read().Equals(target))
                throw new InvalidOperationException("Windows did not report the requested value after applying it.");
        }
        catch (Exception error)
        {
            ReconcileFailure(journal, backup, setting, error);
            throw;
        }

        if (target.Equals(backup.Before)) journal.Backups.Remove(backup);
        else
        {
            backup.Target = target;
            backup.Pending = null;
        }
        AddActivity(journal, "Applied", setting.Name);
        Save(journal);
        return setting.Name;
    }

    private void ReconcileFailure(Journal journal, Backup backup, Setting setting, Exception error)
    {
        try
        {
            var current = setting.Read();
            if (current.Equals(backup.Before)) journal.Backups.Remove(backup);
            else if (current.Equals(backup.Pending) || current.Equals(backup.Target))
            {
                backup.Target = current;
                backup.Pending = null;
            }
            AddActivity(journal, "Could not apply", setting.Name + " · " + error.Message);
            Save(journal);
        }
        catch (Exception err)
        {
            System.Diagnostics.Trace.TraceWarning("Vyperia kept a pending backup for {0}: {1}", setting.Id, err.Message);
        }
    }

    public bool Restore(Setting setting)
    {
        var journal = Load();
        var backup = journal.Get(setting.Id);
        if (backup is null) return false;
        var current = setting.Read();
        if (!current.Equals(backup.Before))
        {
            if (!setting.CanRestore(current, backup))
                throw new InvalidOperationException("Windows or another program changed this setting. Keep the current value or return it to Vyperia’s last value to restore the backup.");
            backup.Target = current;
            backup.Pending = backup.Before;
            Save(journal);
            setting.Write(backup.Before);
            if (!setting.Read().Equals(backup.Before))
                throw new InvalidOperationException("Windows did not report the original value after restoring it.");
        }
        journal.Backups.Remove(backup);
        AddActivity(journal, "Restored", setting.Name);
        Save(journal);
        return true;
    }

    public void Forget(Backup backup)
    {
        var journal = Load();
        var entry = journal.Get(backup.Id);
        if (entry is null) return;
        journal.Backups.Remove(entry);
        AddActivity(journal, "Kept current value", Catalog.Resolve(entry.Id)?.Name ?? entry.Id);
        Save(journal);
    }

    public void SaveAppRecovery(IReadOnlyList<(StoreApp App, PackageInfo[] Items)> picks)
    {
        var journal = Load();
        foreach (var row in picks)
        {
            var prior = journal.RemovedApps.FirstOrDefault(item => item.Id == row.App.Id);
            var families = row.Items.Select(item => item.Family).Concat(prior?.Families ?? Array.Empty<string>())
                .Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (prior is not null) journal.RemovedApps.Remove(prior);
            journal.RemovedApps.Add(new RemovedApp(row.App.Id, families));
        }
        Save(journal);
    }

    public void Record(string summary, string detail)
    {
        var journal = Load();
        AddActivity(journal, summary, detail);
        Save(journal);
    }

    private static void AddActivity(Journal journal, string summary, string detail)
    {
        journal.History.Insert(0, new Activity(summary, detail));
        if (journal.History.Count > 200) journal.History.RemoveRange(200, journal.History.Count - 200);
    }

}
