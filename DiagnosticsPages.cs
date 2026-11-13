using Microsoft.Win32;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Vyperia.Optimizer;

public partial class MainWindow
{
    private string? lockFile;
    private FileLocks.Match[]? fileOwners;
    private DiagnosticsTools.DiskRow[]? processDisk;
    private DiagnosticsTools.DiskVolume[]? deviceDisk;
    private string? hardwareReport;
    private bool detailedHardware;
    private readonly DispatcherTimer diskTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private DateTime? lastDisk;

    private void ShowFileHandles()
    {
        Heading("File handles", "Find apps and services Windows reports as using a file. Ask an app to close its main window to release it.");
        var path = ToolField(Page, "File path", lockFile ?? "", value => { lockFile = value; fileOwners = null; });
        Page.Children.Add(Buttons(ButtonOf("Choose file", () =>
        {
            var picker = new OpenFileDialog { CheckFileExists = true };
            if (picker.ShowDialog(this) != true) return;
            path.Text = picker.FileName;
            _ = FindLocks();
        }), ButtonOf("Find handles", () => _ = FindLocks(), "Primary"), ButtonOf("Resource Monitor", () => Open("resmon.exe"))));
        if (fileOwners is null) return;
        if (fileOwners.Length == 0) Notice("Windows did not report any locking apps for the scanned file.");
        foreach (var item in fileOwners)
        {
            var status = new StackPanel();
            status.Children.Add(Text(item.Name.Length == 0 ? "Process " + item.Pid : item.Name, 14, bold: true));
            status.Children.Add(Body("PID " + item.Pid + (item.Service.Length == 0 ? "" : "  ·  Service " + item.Service)));
            var close = ButtonOf("Ask to close", () =>
            {
                string? target = lockFile;
                if (fileOwners is null || target is null || !Confirm("Ask this application to close?",
                    "The application can prompt you to save your work before closing.", new[] { item.Name, "PID " + item.Pid },
                    "Ask to close", "shield")) return;
                _ = Run(async () =>
                {
                    bool sent = await Task.Run(() => FileLocks.CloseWindow(target, item));
                    return sent ? "Close request sent. Scan again after the app exits." : "Windows could not close this app’s main window.";
                }, "Requesting a close…");
            });
            close.IsEnabled = item.CanClose;
            Full(Split(status, close));
        }
    }

    private Task FindLocks()
    {
        string path = lockFile ?? "";
        return Run(async () =>
        {
            fileOwners = null;
            if (path.Length < 4 || path[1] != ':' || !Path.IsPathRooted(path))
                throw new IOException("Enter a full local path or choose a file.");
            fileOwners = await Task.Run(() => FileLocks.Find(path));
            return $"{fileOwners.Length} process entries found";
        }, "Looking up file handles…");
    }

    private void ShowDiskActivity()
    {
        Heading("Disk activity", "See physical disk throughput and the processes doing the most I/O.");
        var live = PreferenceToggle("Refresh every five seconds", diskTimer.IsEnabled, enabled =>
        {
            if (enabled) { diskTimer.Start(); _ = ReadDisk(); }
            else diskTimer.Stop();
        });
        live.Margin = new Thickness(0, 0, 0, 11);
        Page.Children.Add(live);
        Page.Children.Add(Buttons(ButtonOf("Sample activity", () => _ = ReadDisk(), "Primary"),
            ButtonOf("Resource Monitor", () => Open("resmon.exe")), ButtonOf("Storage settings", () => Open("ms-settings:storagesense"))));
        if (lastDisk is null) return;
        SectionTitle("Physical disks · " + lastDisk.Value.ToString("HH:mm:ss"));
        foreach (var item in deviceDisk ?? Array.Empty<DiagnosticsTools.DiskVolume>())
            ActivityLine(item.Name, Rate(item.Read), Rate(item.Write), "Queue " + item.Queue);
        SectionTitle("Process I/O");
        Notice("Process counters include file, network, and device I/O. Resource Monitor shows file paths.");
        foreach (var item in processDisk ?? Array.Empty<DiagnosticsTools.DiskRow>())
            ActivityLine(item.Name + "  ·  " + item.Id, Rate(item.Read), Rate(item.Write));

        void ActivityLine(string title, string read, string write, string? queue = null)
        {
            var info = Text("Read " + read + "   ·   Write " + write + (queue is null ? "" : "   ·   " + queue), 12, "Muted");
            Full(Split(Text(title, 13, bold: true), info));
        }
    }

    private Task ReadDisk() => Run(async () =>
    {
        var proc = DiagnosticsTools.DiskActivity();
        var vols = DiagnosticsTools.Disks();
        await Task.WhenAll(proc, vols);
        processDisk = proc.Result;
        deviceDisk = vols.Result;
        lastDisk = DateTime.Now;
        return "Disk activity sampled";
    }, "Reading disk counters…");

    private static string Rate(ulong value) => ByteSize((long)Math.Min(value, long.MaxValue)) + "/s";

    private void ShowHardware()
    {
        Heading("Hardware", "Inspect Windows, CPU, graphics, memory, storage, firmware, and network hardware.");
        var detailed = PreferenceToggle("Detailed view", detailedHardware, value =>
        {
            detailedHardware = value;
            _ = ReadHardware();
        });
        detailed.Margin = new Thickness(0, 0, 0, 11);
        Page.Children.Add(detailed);
        var report = hardwareReport;
        var copy = ButtonOf("Copy report", () => CopyText(hardwareReport ?? "", "Hardware report copied"));
        var save = ButtonOf("Save report", () => SaveText(hardwareReport ?? "", "Vyperia-Hardware.txt", "Hardware report saved"));
        save.IsEnabled = copy.IsEnabled = !string.IsNullOrEmpty(report);
        Page.Children.Add(Buttons(ButtonOf("Refresh hardware", () => _ = ReadHardware(), "Primary"), copy, save,
            ButtonOf("Windows System Information", () => Open("msinfo32.exe"))));
        if (report is null) { Notice("Reading hardware information…"); return; }
        var output = ReportBox("Hardware report", report);
        output.Height = 485;
        output.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Full(output);
    }

    private Task ReadHardware() => Run(async () =>
    {
        hardwareReport = await DiagnosticsTools.Hardware(detailedHardware);
        return "Hardware information loaded";
    }, "Reading hardware information…");

    private void SaveText(string body, string file, string status)
    {
        var picker = new SaveFileDialog { FileName = file, Filter = "Text files|*.txt|All files|*.*" };
        if (picker.ShowDialog(this) != true) return;
        _ = Run(() => Task.Run(() =>
        {
            File.WriteAllText(picker.FileName, body);
            return status;
        }), "Saving report…", render: false);
    }
}
