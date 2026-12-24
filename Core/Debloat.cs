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

    private static readonly HashSet<string> ShortNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "ACGMediaPlayer", "Asphalt8Airborne", "AutodeskSketchBook", "CaesarsSlotsFreeCasino",
        "COOKINGFEVER", "DisneyMagicKingdoms", "DrawboardPDF", "Duolingo-LearnLanguagesforFree",
        "FarmVille2CountryEscape", "Flipboard", "HiddenCity", "iHeartRadio", "LinkedInforWindows",
        "MarchofEmpires", "NYTCrossword", "OneCalendar", "PandoraMediaInc", "PhototasticCollage",
        "PicsArt-PhotoStudio", "PolarrPhotoEditorAcademicEdition", "SlingTV", "TuneInRadio", "WinZipUniversal"
    };

    public static bool Matches(StoreApp app, string name) => app.Packages.Any(id =>
        id.Equals(name, StringComparison.OrdinalIgnoreCase) ||
        ShortNames.Contains(id) && name.EndsWith("." + id, StringComparison.OrdinalIgnoreCase));

    private static string PsNames(StoreApp app) => PsArray(app.Packages);
    private static string PsSuffixes(StoreApp app) => PsArray(app.Packages.Where(ShortNames.Contains).Select(x => "." + x));

    public static PackageInfo[] Installed(StoreApp app, IEnumerable<PackageInfo> inventory) =>
        inventory.Where(p => Matches(app, p.Name)).ToArray();

    // Keep platform dependencies, sign-in, shell and the package servicing stack
    // out of bulk removal even if an old catalog or Windows reports them removable.
    private static readonly HashSet<string> CriticalNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.WindowsStore", "Microsoft.StorePurchaseApp", "Microsoft.DesktopAppInstaller",
        "Microsoft.Win32WebViewHost", "Microsoft.MicrosoftEdge.Stable", "Microsoft.GamingServices",
        "Microsoft.BingSearch", "Microsoft.StartExperiencesApp", "Microsoft.WidgetsPlatformRuntime",
        "Microsoft.AAD.BrokerPlugin", "Microsoft.AccountsControl", "Microsoft.SecHealthUI",
        "Microsoft.Windows.CloudExperienceHost", "Microsoft.Windows.ShellExperienceHost",
        "Microsoft.Windows.StartMenuExperienceHost", "Microsoft.Windows.ContentDeliveryManager",
        "windows.immersivecontrolpanel", "Microsoft.UI.Xaml.CBS", "Microsoft.Services.Store.Engagement"
    };
    public static bool IsProtectedName(string name) =>
        CriticalNames.Contains(name) ||
        new[] { "Microsoft.VCLibs.", "Microsoft.NET.Native.", "Microsoft.UI.Xaml.",
            "Microsoft.WindowsAppRuntime.", "MicrosoftWindows.Client.", "Microsoft.Winget." }
            .Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    public static bool CanDeprovision(StoreApp app, ProvisionedPackage[] chosen) =>
        Apps.Contains(app) && chosen.Length != 0 &&
        chosen.All(p => !IsProtectedName(p.DisplayName) && Matches(app,p.DisplayName));

    public static bool CanRemove(StoreApp app, PackageInfo[] chosen) => Apps.Contains(app) && chosen.Length != 0 &&
        chosen.All(p => !p.NonRemovable && !IsProtectedName(p.Name) && Matches(app, p.Name));

    public static Task<OpResult[]> RemoveApps(IReadOnlyList<(StoreApp App, PackageInfo[] Items)> picks)
    {
        var input = new StringBuilder("$rows = @(");
        foreach (var row in picks)
        {
            if (!CanRemove(row.App, row.Items)) throw new InvalidOperationException("Review this app against the current scan.");
            input.Append("[pscustomobject]@{Id=").Append(Quote(row.App.Id)).Append(";Names=").Append(PsNames(row.App)).Append(";Suffixes=").Append(PsSuffixes(row.App))
                .Append(";Full=").Append(PsArray(row.Items.Select(p => p.FullName))).Append("};");
        }
        input.Append("); ");
        return WindowsTools.Query<OpResult[]>(input.ToString() + @"

function Test-AppName($name, $row) {
    if ($row.Names -contains $name) { return $true }
    foreach ($suffix in $row.Suffixes) { if ($name.EndsWith($suffix, [StringComparison]::OrdinalIgnoreCase)) { return $true } }
    return $false
}
$out = @(foreach($row in $rows) {
    $changed=$false
    try {
        $entries=@(" + CurrentApps + @" | Where-Object { (Test-AppName $_.Name $row) })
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
        if (" + CurrentApps + @" | Where-Object { (Test-AppName $_.Name $row) }) { throw 'Windows still reports an installed package.' }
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
        var names = families.Where(f =>
        {
            int split = f.LastIndexOf('_');
            return split > 0 && f.Length == split + 14 && Matches(app, f.Substring(0, split)) &&
                f.Substring(split + 1).All(ch => ch >= 'a' && ch <= 'z' || ch >= 'A' && ch <= 'Z' || ch >= '0' && ch <= '9');
        }).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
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
            if (!CanDeprovision(row.App, row.Items))
                throw new InvalidOperationException("Review the list of provisioned apps.");
            input.Append("[pscustomobject]@{Id=").Append(Quote(row.App.Id)).Append(";Names=").Append(PsNames(row.App)).Append(";Suffixes=").Append(PsSuffixes(row.App))
                .Append(";Full=").Append(PsArray(row.Items.Select(p => p.PackageName))).Append("};");
        }
        input.Append("); ");
        return WindowsTools.Query<OpResult[]>(input.ToString() + @"

function Test-AppName($name, $row) {
    if ($row.Names -contains $name) { return $true }
    foreach ($suffix in $row.Suffixes) { if ($name.EndsWith($suffix, [StringComparison]::OrdinalIgnoreCase)) { return $true } }
    return $false
}
$out = @(foreach ($row in $rows) {
    $changed=$false
    try {
        $entries=@(Get-AppxProvisionedPackage -Online | Where-Object { (Test-AppName $_.DisplayName $row) })
        if ($entries.Count -ne $row.Full.Count -or @($entries | Where-Object { $row.Full -notcontains $_.PackageName }).Count -gt 0) {
            throw 'The provisioned package changed. Scan again before removing it.'
        }
        foreach ($item in $entries) {
            Remove-AppxProvisionedPackage -Online -PackageName $item.PackageName -ErrorAction Stop | Out-Null
            $changed=$true
        }
        if (Get-AppxProvisionedPackage -Online | Where-Object { (Test-AppName $_.DisplayName $row) }) {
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
        new("Recall", "Recall", "Windows Recall optional feature. Disabling it may remove existing snapshots."),
        new("Microsoft-Hyper-V-All", "Hyper-V", "Virtual machines and Hyper-V platform. WSL2, virtualization tools and security features may depend on it."),
        new("VirtualMachinePlatform", "Virtual Machine Platform", "Required by WSL2 and some virtualized environments."),
        new("HypervisorPlatform", "Windows Hypervisor Platform", "Used by some virtualization applications and emulators."),
        new("Containers", "Windows Containers", "Windows container support; container tools may depend on it."),
        new("NetFx3", ".NET Framework 3.5", "Legacy .NET applications may require this runtime."),
        new("IIS-WebServerRole", "Internet Information Services", "Windows web-server features. Local development and hosting may depend on it."),
        new("IIS-FTPServer", "IIS FTP Server", "FTP server components; websites and services may depend on it."),
        new("WCF-HTTP-Activation45", "WCF HTTP Activation", "HTTP activation for .NET Framework services."),
        new("WCF-TCP-Activation45", "WCF TCP Activation", "TCP activation for .NET Framework services."),
        new("MSMQ-Server", "Microsoft Message Queuing", "Legacy application messaging; enterprise applications may depend on it."),
        new("MediaPlayback", "Media playback", "Legacy Windows media components; playback may be affected."),
        new("SMBDirect", "SMB Direct", "RDMA network file sharing support for compatible network adapters."),
        new("Client-ProjFS", "Projected File System", "Support for applications using projected file systems."),
        new("DataCenterBridging", "Data Center Bridging", "Advanced Ethernet traffic and storage network management."),
        new("DirectoryServices-ADAM-Client", "Active Directory Lightweight Directory Services", "Directory service used by some business and developer applications."),
        new("ServicesForNFS-ClientOnly", "Services for NFS", "Network File System support."),
        new("Windows-Identity-Foundation", "Windows Identity Foundation", "Legacy authentication framework for compatible applications."),
        new("Microsoft.Windows.MSPaint~~~~", "Classic Paint capability", "Legacy Paint component.", true),
        new("Microsoft.Windows.PowerShell.ISE~~~~", "PowerShell ISE", "Integrated scripting environment for Windows PowerShell.", true),
        new("Microsoft.Windows.WMI.Tools~~~~", "WMI management tools", "Legacy WMI management tools.", true),
        new("Rsat.ActiveDirectory.DS-LDS.Tools~~~~", "RSAT Active Directory tools", "Remote administration tools for Active Directory.", true),
        new("Rsat.Dns.Tools~~~~", "RSAT DNS tools", "Remote DNS server administration.", true),
        new("Rsat.DHCP.Tools~~~~", "RSAT DHCP tools", "Remote DHCP server administration.", true),
        new("Rsat.GroupPolicy.Management.Tools~~~~", "RSAT Group Policy tools", "Group Policy management tools.", true),
        new("Rsat.ServerManager.Tools~~~~", "RSAT Server Manager", "Remote Windows Server administration.", true),
        new("Rsat.FileServices.Tools~~~~", "RSAT File Services", "Remote file services administration.", true),
        new("Rsat.FailoverCluster.Management.Tools~~~~", "RSAT Failover Clustering", "Remote cluster administration.", true),
        new("Rsat.RemoteDesktop.Services.Tools~~~~", "RSAT Remote Desktop tools", "Remote Desktop Services administration.", true),
        new("Browser.InternetExplorer~~~~", "Internet Explorer legacy capability", "Legacy browser component when available.", true),
        new("Hello.Face~~~~", "Windows Hello Face", "Facial sign-in support. Ensure another sign-in method is available.", true),
        new("App.WirelessDisplay.Connect~~~~", "Wireless Display", "Miracast receiver and wireless display support.", true),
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
