using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;
using System.Threading.Tasks;

namespace Vyperia.Optimizer;

internal static class FileLocks
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Identity
    {
        internal int Pid;
        internal uint TimeLow, TimeHigh;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Owner
    {
        internal Identity Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] internal string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] internal string Service;
        internal uint Type, Status, Session;
        [MarshalAs(UnmanagedType.Bool)] internal bool Restartable;
    }

    internal sealed class Match
    {
        internal int Pid { get; }
        internal string Name { get; }
        internal string Service { get; }
        internal long Started { get; }
        private uint Type { get; }
        internal bool CanClose => Type is 1 or 2 && Service.Length == 0 && Pid > 4 && Pid != OwnPid && Started != 0;
        internal Match(int pid, string name, string? service, uint type, long started)
        { Pid = pid; Name = name; Service = service ?? ""; Type = type; Started = started; }
    }

    private static readonly int OwnPid = GetOwnPid();
    private static int GetOwnPid() { using var process = Process.GetCurrentProcess(); return process.Id; }

    internal static Match[] Find(string path)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path)) throw new FileNotFoundException("Select an existing local file.");
        Native.Require(RmStartSession(out uint session, 0, new StringBuilder(33)));
        try
        {
            Native.Require(RmRegisterResources(session, 1, new[] { path }, 0, IntPtr.Zero, 0, IntPtr.Zero));
            uint count = 0, needed, reason = 0;
            uint result = RmGetList(session, out needed, ref count, null, ref reason);
            for (int i = 0; i < 5 && result == 234 && needed <= 4096; ++i)
            {
                count = needed;
                var owners = new Owner[count];
                result = RmGetList(session, out needed, ref count, owners, ref reason);
                if (result == 0)
                    return owners.Take((int)count).Select(o => new Match(o.Process.Pid, o.Name, o.Service, o.Type,
                        ((long)o.Process.TimeHigh << 32) | o.Process.TimeLow)).ToArray();
            }
            Native.Require(result);
            return Array.Empty<Match>();
        }
        finally { RmEndSession(session); }
    }

    internal static bool CloseWindow(string path, Match expected)
    {
        if (!expected.CanClose || !Find(path).Any(item => item.Pid == expected.Pid && item.Started == expected.Started && item.CanClose))
            return false;
        using var process = Process.GetProcessById(expected.Pid);
        if (process.SessionId != Session() || process.StartTime.ToFileTimeUtc() != expected.Started) return false;
        return process.CloseMainWindow();

        int Session() { using var app = Process.GetCurrentProcess(); return app.SessionId; }
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern uint RmStartSession(out uint handle, int flags, StringBuilder sessionKey);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern uint RmRegisterResources(uint handle, uint fileCount, string[] files,
        uint appCount, IntPtr apps, uint serviceCount, IntPtr services);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern uint RmGetList(uint handle, out uint needed, ref uint count, [In, Out] Owner[]? owners, ref uint reason);
    [DllImport("rstrtmgr.dll")]
    private static extern uint RmEndSession(uint session);
}

internal static class DiagnosticsTools
{
    [DataContract]
    internal sealed class DiskRow
    {
        [DataMember] public int Id { get; set; }
        [DataMember] public string Name { get; set; } = "";
        [DataMember] public ulong Read { get; set; }
        [DataMember] public ulong Write { get; set; }
    }

    internal static async Task<DiskRow[]> DiskActivity()
    {
        var rows = await WindowsTools.Query<DiskRow[]>(@"
$rows=@(Get-CimInstance Win32_PerfFormattedData_PerfProc_Process | Where-Object {
    $_.IDProcess -gt 0 -and ($_.IOReadBytesPersec -gt 0 -or $_.IOWriteBytesPersec -gt 0)
} | Sort-Object { [double]$_.IOReadBytesPersec + [double]$_.IOWriteBytesPersec } -Descending |
    Select-Object -First 25 @{n='Id';e={$_.IDProcess}},Name,@{n='Read';e={$_.IOReadBytesPersec}},@{n='Write';e={$_.IOWriteBytesPersec}})
ConvertTo-Json -InputObject $rows -Compress", 22).ConfigureAwait(false);
        return rows;
    }

    [DataContract]
    internal sealed class DiskVolume
    {
        [DataMember] public string Name { get; set; } = "";
        [DataMember] public ulong Read { get; set; }
        [DataMember] public ulong Write { get; set; }
        [DataMember] public ulong Queue { get; set; }
    }

    internal static Task<DiskVolume[]> Disks() => WindowsTools.Query<DiskVolume[]>(@"
$rows=@(Get-CimInstance Win32_PerfFormattedData_PerfDisk_PhysicalDisk | Where-Object Name -ne '_Total' |
    Select-Object Name,@{n='Read';e={$_.DiskReadBytesPersec}},@{n='Write';e={$_.DiskWriteBytesPersec}},@{n='Queue';e={$_.CurrentDiskQueueLength}})
ConvertTo-Json -InputObject $rows -Compress", 22);

    internal static Task<string> Hardware(bool detailed) => WindowsTools.RunScript(@"
function section($title,$class,$properties,$detail) {
    Write-Output $title
    try {
        $rows = @(Get-CimInstance $class -OperationTimeoutSec 6)
        if (!$rows.Count) { Write-Output '  Unavailable' }
        foreach ($row in $rows) {
            foreach($prop in $properties) {
                $value = $row.$prop
                if ($null -eq $value -or $value -eq '') { continue }
                if ($prop -in @('TotalPhysicalMemory','Capacity','Size')) { $value = '{0:N2} GiB' -f ($value / 1GB) }
                if ($prop -in @('TotalVisibleMemorySize','FreePhysicalMemory','TotalVirtualMemorySize','FreeVirtualMemory')) { $value = '{0:N2} GiB' -f ($value / 1MB) }
                if ($prop -in @('MaxClockSpeed','ConfiguredClockSpeed','Speed') -and $class -in @('Win32_Processor','Win32_PhysicalMemory')) {
                    $value = if ($class -eq 'Win32_PhysicalMemory') { ""$value MT/s"" } else { ""$value MHz"" }
                }
                if ($prop -eq 'CurrentRefreshRate') { $value = ""$value Hz"" }
                if ($prop -eq 'Speed' -and $class -eq 'Win32_NetworkAdapter') { $value = '{0:N0} Mb/s' -f ($value / 1000000) }
                if ($prop -in @('L2CacheSize','L3CacheSize')) { $value = '{0:N1} MiB' -f ($value / 1KB) }
                Write-Output ('  {0}: {1}' -f $prop, $value)
            }
            if ($detail) { Write-Output '' }
        }
    } catch { Write-Output '  Unavailable' }
    Write-Output ''
}
$detail = " + (detailed ? "$true" : "$false") + @"
section 'Windows' Win32_OperatingSystem (@('Caption','Version','OSArchitecture') + $(if($detail){@('BuildNumber','TotalVisibleMemorySize','FreePhysicalMemory','TotalVirtualMemorySize','FreeVirtualMemory')})) $detail
section 'Computer' Win32_ComputerSystem (@('Manufacturer','Model','TotalPhysicalMemory') + $(if($detail){@('SystemType','NumberOfProcessors')})) $detail
section 'Processors' Win32_Processor (@('Name','NumberOfCores','NumberOfLogicalProcessors') + $(if($detail){@('MaxClockSpeed','L2CacheSize','L3CacheSize','VirtualizationFirmwareEnabled','SecondLevelAddressTranslationExtensions','Description')})) $detail
section 'Graphics' Win32_VideoController (@('Name','DriverVersion') + $(if($detail){@('CurrentHorizontalResolution','CurrentVerticalResolution','CurrentRefreshRate','VideoProcessor')})) $detail
section 'Memory modules' Win32_PhysicalMemory (@('Manufacturer','Capacity','Speed') + $(if($detail){@('BankLabel','DeviceLocator','PartNumber','ConfiguredClockSpeed','SMBIOSMemoryType','FormFactor')})) $detail
section 'Storage' Win32_DiskDrive (@('Model','Size') + $(if($detail){@('InterfaceType','FirmwareRevision','MediaType')})) $detail
if($detail) {
    section 'Motherboard' Win32_BaseBoard @('Manufacturer','Product','Version') $detail
    section 'BIOS' Win32_BIOS @('Manufacturer','SMBIOSBIOSVersion','ReleaseDate') $detail
    section 'Battery' Win32_Battery @('Name','EstimatedChargeRemaining','BatteryStatus') $detail
    section 'Displays' Win32_DesktopMonitor @('Name','MonitorManufacturer','MonitorType') $detail
    section 'Network hardware' Win32_NetworkAdapter @('Name','Manufacturer','Speed') $detail
}", 55);
}
