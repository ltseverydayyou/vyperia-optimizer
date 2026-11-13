using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Threading.Tasks;

namespace Vyperia.Optimizer;

[DataContract]
internal sealed class PackageInfo
{
    [DataMember] public string Name { get; set; } = "";
    [DataMember] public string Family { get; set; } = "";
    [DataMember] public string FullName { get; set; } = "";
    [DataMember] public bool NonRemovable { get; set; }
    [DataMember] public string? DisplayName { get; set; }
    [DataMember] public string Location { get; set; } = "";
    public System.Windows.Media.ImageSource? Icon { get; set; }
}

[DataContract]
internal sealed class StoreApp
{
    [DataMember] public string Id { get; private set; } = "";
    [DataMember] public string Name { get; private set; } = "";
    [DataMember] public string Description { get; private set; } = "";
    [DataMember] public string Search { get; private set; } = "";
    [DataMember] public string Category { get; private set; } = "";
    [DataMember] public bool Recommended { get; private set; }
    [DataMember(Name = "AppIds")] public string[] Packages { get; private set; } = Array.Empty<string>();
}

[DataContract]
internal sealed class RemovedApp
{
    public RemovedApp(string id, string[] families) { Id = id; Families = families; }
    [DataMember(Order = 1)] public string Id { get; private set; }
    [DataMember(Order = 2)] public string[] Families { get; private set; }
}

[DataContract]
internal sealed class OpResult
{
    [DataMember] public string Id { get; set; } = "";
    [DataMember] public string Status { get; set; } = "";
    [DataMember] public string Error { get; set; } = "";
    [DataMember] public bool Changed { get; set; }
}

[DataContract]
internal sealed class ProvisionedPackage
{
    [DataMember] public string DisplayName { get; set; } = "";
    [DataMember] public string PackageName { get; set; } = "";
}

internal static class Debloat
{
    private const string CurrentApps = "Get-AppxPackage -PackageTypeFilter Main,Bundle | Where-Object { !$_.IsFramework -and !$_.IsResourcePackage }";
    private const string Projection = "Select-Object Name,NonRemovable,@{n='DisplayName';e={$display[$_.PackageFamilyName]}},@{n='Location';e={$_.InstallLocation}},@{n='Family';e={$_.PackageFamilyName}},@{n='FullName';e={$_.PackageFullName}}";

    public static StoreApp[] Apps => StoreCatalog.Value;

    private static readonly Lazy<StoreApp[]> StoreCatalog = new(() =>
    {
        using var stream = typeof(Debloat).Assembly.GetManifestResourceStream("Vyperia.DebloatApps.json")
            ?? throw new InvalidOperationException("The built-in app catalog is missing.");
        return WindowsTools.ReadJson<StoreApp[]>(stream);
    });

    public static string Quote(string value) => "'" + value.Replace("'", "''") + "'";
    private static string PsArray(IEnumerable<string> values) => "@(" + string.Join(",", values.Select(Quote)) + ")";

    public static async Task<PackageInfo[]> ScanApps()
    {
        var items = await WindowsTools.Query<PackageInfo[]>(
            "$display=@{}; try { Get-StartApps -ErrorAction Stop | ForEach-Object { if ($_.AppID -like '*!*') { $display[$_.AppID.Split('!')[0]]=$_.Name } } } catch {}; $items = @(" + CurrentApps + " | " + Projection + "); ConvertTo-Json -InputObject $items -Compress").ConfigureAwait(false);
        return await Task.Run(() =>
        {
            foreach (var item in items) item.Icon = AppIcons.Package(item);
            return items;
        }).ConfigureAwait(false);
    }

    public static Task<ProvisionedPackage[]> ScanProvisioned() => WindowsTools.Query<ProvisionedPackage[]>(
        "$items = @(Get-AppxProvisionedPackage -Online | Select-Object DisplayName,PackageName); ConvertTo-Json -InputObject $items -Compress");

    public static PackageInfo[] Installed(StoreApp app, IEnumerable<PackageInfo> inventory) =>
        inventory.Where(p => app.Packages.Contains(p.Name, StringComparer.OrdinalIgnoreCase)).ToArray();

    public static bool CanRemove(StoreApp app, PackageInfo[] chosen) => Apps.Contains(app) && chosen.Length != 0 &&
        chosen.All(p => !p.NonRemovable && app.Packages.Contains(p.Name, StringComparer.OrdinalIgnoreCase));

    public static Task<OpResult[]> RemoveApps(IReadOnlyList<(StoreApp App, PackageInfo[] Items)> picks)
    {
        var input = new StringBuilder("$rows = @(");
        foreach (var row in picks)
        {
            if (!CanRemove(row.App, row.Items)) throw new InvalidOperationException("Review this app against the current scan.");
            input.Append("[pscustomobject]@{Id=").Append(Quote(row.App.Id)).Append(";Names=").Append(PsArray(row.App.Packages))
                .Append(";Full=").Append(PsArray(row.Items.Select(p => p.FullName))).Append("};");
        }
        input.Append("); ");
        return WindowsTools.Query<OpResult[]>(input.ToString() + @"
$local = @(" + CurrentApps + @")
$out = @(foreach($row in $rows) {
    $changed=$false
    try {
        $entries=@($local | Where-Object { $row.Names -contains $_.Name })
        if ($entries.Count -ne $row.Full.Count -or @($entries | Where-Object { $row.Full -notcontains $_.PackageFullName }).Count -gt 0) {
            throw 'The installed package changed. Refresh the list and try again.'
        }
        if ($entries | Where-Object NonRemovable) { throw 'Windows marks this app as protected.' }
        $bundled=@($entries | Where-Object IsBundle | Select-Object -ExpandProperty PackageFamilyName)
        foreach($item in $entries) {
            if ($item.IsBundle -or $bundled -notcontains $item.PackageFamilyName) {
                Remove-AppxPackage -Package $item.PackageFullName -ErrorAction Stop
                $changed=$true
            }
        }
        if (" + CurrentApps + @" | Where-Object { $row.Names -contains $_.Name }) { throw 'Windows still reports an installed package.' }
        [pscustomobject]@{Id=$row.Id;Status='Removed';Error='';Changed=$changed}
    } catch {
        [pscustomobject]@{Id=$row.Id;Status='Failed';Error=$_.Exception.Message;Changed=$changed}
    }
})
ConvertTo-Json -InputObject $out -Compress", Math.Max(90, picks.Count * 12));
    }

    public static async Task RegisterApp(StoreApp app, IEnumerable<string> families)
    {
        if (!Apps.Contains(app)) throw new InvalidOperationException("This app is outside the catalog.");
        var names = families.Where(f => app.Packages.Any(id =>
        {
            string prefix = id + "_";
            return f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && f.Length == prefix.Length + 13 &&
                f.Substring(prefix.Length).All(ch => ch >= 'a' && ch <= 'z' || ch >= 'A' && ch <= 'Z' || ch >= '0' && ch <= '9');
        })).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names.Length == 0) throw new InvalidOperationException("Use the Microsoft Store link to reinstall this app.");
        string script = "$families = " + PsArray(names) + @"
$before = @(" + CurrentApps + @" | Select-Object -ExpandProperty PackageFamilyName)
foreach ($family in $families) {
    if ($before -notcontains $family) {
        Add-AppxPackage -RegisterByFamilyName -MainPackage $family -ErrorAction Stop | Out-Null
    }
}
$after = @(" + CurrentApps + @" | Select-Object -ExpandProperty PackageFamilyName)
if ($families | Where-Object { $after -notcontains $_ }) {
    throw 'Windows could not register all local packages for this app.'
}
";
        await WindowsTools.RunScript(script, 75).ConfigureAwait(false);
    }

    public static Task<OpResult[]> RemoveProvisioned(IReadOnlyList<(StoreApp App, ProvisionedPackage[] Items)> picks)
    {
        if (!Native.IsAdmin()) throw new InvalidOperationException("Administrator access is required.");
        var input = new StringBuilder("$rows=@(");
        foreach (var row in picks)
        {
            if (!Apps.Contains(row.App) || row.Items.Length == 0 ||
                row.Items.Any(p => !row.App.Packages.Contains(p.DisplayName, StringComparer.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Review the list of provisioned apps.");
            input.Append("[pscustomobject]@{Id=").Append(Quote(row.App.Id)).Append(";Names=").Append(PsArray(row.App.Packages))
                .Append(";Full=").Append(PsArray(row.Items.Select(p => p.PackageName))).Append("};");
        }
        input.Append("); ");
        return WindowsTools.Query<OpResult[]>(input.ToString() + @"
$local = @(Get-AppxProvisionedPackage -Online)
$out = @(foreach ($row in $rows) {
    $changed=$false
    try {
        $entries=@($local | Where-Object { $row.Names -contains $_.DisplayName })
        if ($entries.Count -ne $row.Full.Count -or @($entries | Where-Object { $row.Full -notcontains $_.PackageName }).Count -gt 0) {
            throw 'The provisioned package changed. Scan again before removing it.'
        }
        foreach ($item in $entries) {
            Remove-AppxProvisionedPackage -Online -PackageName $item.PackageName -ErrorAction Stop | Out-Null
            $changed=$true
        }
        if (Get-AppxProvisionedPackage -Online | Where-Object { $row.Names -contains $_.DisplayName }) {
            throw 'Windows still reports the package as provisioned.'
        }
        [pscustomobject]@{Id=$row.Id;Status='Removed';Error='';Changed=$changed}
    } catch {
        [pscustomobject]@{Id=$row.Id;Status='Failed';Error=$_.Exception.Message;Changed=$changed}
    }
})
ConvertTo-Json -InputObject $out -Compress", Math.Max(120, picks.Count * 25));
    }
}

[DataContract]
internal sealed class FeatureState
{
    [DataMember] public string Id { get; set; } = "";
    [DataMember] public string State { get; set; } = "";
}

internal sealed class OptionalFeature
{
    public OptionalFeature(string id, string title, string desc, bool capability = false)
    { Id = id; Name = title; Description = desc; Capability = capability; }
    public string Id { get; }
    public string Name { get; }
    public string Description { get; }
    public bool Capability { get; }
}

internal static class WindowsFeatures
{
    public static readonly OptionalFeature[] Items =
    {
        new("App.StepsRecorder~~~", "Steps Recorder", "The legacy troubleshooting tool records screenshots and actions.", true),
        new("Print.Fax.Scan~~~", "Windows Fax and Scan", "The legacy interface for fax and scan devices.", true),
        new("MathRecognizer~~~", "Math Recognizer", "Handwritten mathematics recognition.", true),
        new("WMIC~~~", "WMIC command-line tool", "Legacy WMI commands. Older scripts may depend on it.", true),
        new("XPS.Viewer~~~", "XPS Viewer", "Open XPS and OXPS documents.", true),
        new("OpenSSH.Client~~~", "OpenSSH Client", "Provides ssh, scp, sftp, and SSH support for tools such as Git.", true),
        new("OpenSSH.Server~~~", "OpenSSH Server", "Allow other computers to connect to this PC by SSH.", true),
        new("Microsoft.Windows.WordPad~~~", "WordPad", "The legacy rich text editor when present as an optional capability.", true),
        new("Print.Management.Console~~~", "Print Management Console", "Advanced administration for local and network printers.", true),
        new("Microsoft.Windows.Notepad.System~~~", "Legacy Notepad", "The inbox Notepad capability found on some older Windows builds.", true),
        new("TelnetClient", "Telnet Client", "Legacy remote terminal client without encrypted transport."),
        new("TFTP", "TFTP Client", "An older file transfer tool used by some network appliances."),
        new("SimpleTCP", "Simple TCP/IP Services", "Legacy network services such as Echo and Daytime."),
        new("DirectPlay", "DirectPlay", "Legacy multiplayer and networking support for some older games."),
        new("WindowsMediaPlayer", "Windows Media Player Legacy", "The classic desktop media player."),
        new("Printing-XPSServices-Features", "Microsoft XPS Document Writer", "The virtual printer that creates XPS files."),
        new("Printing-PrintToPDFServices-Features", "Microsoft Print to PDF", "The built-in PDF virtual printer."),
        new("WorkFolders-Client", "Work Folders Client", "Sync work files from a corporate Work Folders server."),
        new("MSRDC-Infrastructure", "Remote Differential Compression API", "APIs some applications use for differential file synchronization."),
        new("Printing-Foundation-InternetPrinting-Client", "Internet Printing Client", "Connect to printers using the Internet Printing Protocol."),
        new("Printing-Foundation-LPDPrintService", "LPD Print Service", "Serve print jobs to LPR-compatible network clients."),
        new("Printing-Foundation-LPRPortMonitor", "LPR Port Monitor", "Connect to older network printers that use LPR."),
        new("MicrosoftWindowsPowerShellV2Root", "Windows PowerShell 2.0", "The obsolete scripting engine used by some old programs."),
        new("SMB1Protocol", "SMB 1.0 file sharing", "Legacy SMB file sharing. Only enable it for a device that requires SMB 1.0."),
        new("Containers-DisposableClientVM", "Windows Sandbox", "Run an isolated Windows desktop for short-lived tasks."),
        new("Microsoft-Windows-Subsystem-Linux", "Windows Subsystem for Linux", "Support for Windows’ optional Linux subsystem on compatible builds.")
    };

    public static Task<FeatureState[]> Scan() => WindowsTools.Query<FeatureState[]>(@"
$out=@(
    Get-WindowsOptionalFeature -Online | Select-Object @{n='Id';e={$_.FeatureName}},@{n='State';e={$_.State.ToString()}}
    Get-WindowsCapability -Online | Select-Object @{n='Id';e={$_.Name}},@{n='State';e={$_.State.ToString()}}
)
ConvertTo-Json -InputObject $out -Compress", 120);

    public static bool Matches(OptionalFeature feature, FeatureState state) => feature.Capability
        ? state.Id.StartsWith(feature.Id, StringComparison.OrdinalIgnoreCase)
        : string.Equals(state.Id, feature.Id, StringComparison.OrdinalIgnoreCase);

    public static bool Enabled(FeatureState state) => state.State == "Enabled" || state.State == "Installed";
    public static bool Disabled(FeatureState state) => state.State == "Disabled" || state.State == "DisabledWithPayloadRemoved" || state.State == "NotPresent";

    public static Task<OpResult[]> Change(IReadOnlyList<(OptionalFeature Feature, FeatureState State)> chosen, bool enable)
    {
        if (!Native.IsAdmin()) throw new InvalidOperationException("Administrator access is required.");
        var input = new StringBuilder("$rows=@(");
        foreach (var row in chosen)
        {
            if (!Items.Contains(row.Feature) || !Matches(row.Feature, row.State) ||
                (enable ? !Disabled(row.State) : !Enabled(row.State)))
                throw new InvalidOperationException("Review the current feature status.");
            if (enable && (row.Feature.Id == "SMB1Protocol" || row.Feature.Id == "MicrosoftWindowsPowerShellV2Root"))
                throw new InvalidOperationException("Use Windows Features to enable this legacy component.");
            input.Append("[pscustomobject]@{ Id=").Append(Debloat.Quote(row.State.Id)).Append(";Before=").Append(Debloat.Quote(row.State.State))
                .Append(";Cap=").Append(row.Feature.Capability ? "$true" : "$false").Append("};");
        }
        input.Append("); $enable=").Append(enable ? "$true; " : "$false; ");
        return WindowsTools.Query<OpResult[]>(input.ToString() + @"
$out=@(foreach($row in $rows) {
    try {
        $prior=if ($row.Cap) { Get-WindowsCapability -Online -Name $row.Id } else { Get-WindowsOptionalFeature -Online -FeatureName $row.Id }
        if ($prior.State.ToString() -ne $row.Before) { throw 'Windows changed the feature state. Scan again first.' }
        $result=if ($row.Cap) {
            if ($enable) { Add-WindowsCapability -Online -Name $row.Id } else { Remove-WindowsCapability -Online -Name $row.Id }
        } else {
            if ($enable) { Enable-WindowsOptionalFeature -Online -FeatureName $row.Id -All -NoRestart }
            else { Disable-WindowsOptionalFeature -Online -FeatureName $row.Id -NoRestart }
        }
        $after=if ($row.Cap) { Get-WindowsCapability -Online -Name $row.Id } else { Get-WindowsOptionalFeature -Online -FeatureName $row.Id }
        $end=$after.State.ToString()
        $status=if ($result.RestartNeeded -or $end -like '*Pending') {'Restart required'}
            elseif ($enable -and $end -in @('Installed','Enabled')) {'Enabled'}
            elseif (!$enable -and $end -in @('Disabled','DisabledWithPayloadRemoved','NotPresent')) {'Disabled'}
            else { throw ('Windows reported an unexpected feature state: '+$end) }
        [pscustomobject]@{Id=$row.Id;Status=$status;Error='';Changed=$true}
    } catch {
        [pscustomobject]@{Id=$row.Id;Status='Failed';Error=$_.Exception.Message;Changed=$false}
    }
})
ConvertTo-Json -InputObject $out -Compress", Math.Max(180, chosen.Count * 90));
    }
}
