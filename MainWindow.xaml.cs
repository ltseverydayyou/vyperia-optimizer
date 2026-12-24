using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;

namespace Vyperia.Optimizer;

public partial class MainWindow : Window
{
    private const string Overview = "Overview";
    private const string Tweaks = "Tweaks";
    private const string Apps = "Debloat";
    private const string Power = "Power";
    private const string Startup = "Startup";
    private const string Network = "Network";
    private const string RecoveryPage = "Recovery";
    private const string DownloadsPage = "App downloader";
    private const string CleanerPage = "Cleaner";
    private const string FilePage = "File handles";
    private const string DiskPage = "Disk activity";
    private const string HostsPage = "Hosts";
    private const string RegistryPage = "Registry repair";
    private const string HardwarePage = "Hardware";
    private const string IntegratorPage = "Integrator";

    private readonly Recovery recovery;
    private readonly HashSet<string> staged = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> nav = new();
    private readonly List<(UniformGrid Grid, int Target)> grids = new();
    private readonly int build = Environment.OSVersion.Version.Build;
    private readonly string edition = WindowsEdition();
    private readonly bool admin = Native.IsAdmin();
    private Snapshot state = new();
    private string section = Overview;
    private string filter = "All tweaks";
    private string query = "";
    private string pingHost = "";
    private string? gpuExe;
    private string pingResult = "";
    private TempScan? scan;
    private bool busy;

    public MainWindow() : this(new Recovery()) { }

    internal MainWindow(Recovery recovery)
    {
        this.recovery = recovery;
        prefPath = Path.Combine(recovery.Folder, "preferences.json");
        prefs = Preferences.Load(prefPath);
        ApplyAppearance();
        InitializeComponent();
        VersionLabel.Text = "Vyperia Optimizer  ·  v" + DesktopIntegration.Version;
        foreach (var item in new[]
        {
            (Overview, "home"), (PerformancePage, "activity"), (Tweaks, "sliders"), (Apps, "box"), (Power, "bolt"), (ResolutionPage, "layout"),
            (Startup, "timer"), (DownloadsPage, "download"), (CleanerPage, "clean"),
            (FilePage, "lock"), (DiskPage, "disk"), (Network, "network"), (HostsPage, "network"),
            (RegistryPage, "shield"), (HardwarePage, "memory"), (IntegratorPage, "layout"),
            (RecoveryPage, "refresh"), (SettingsPage, "settings")
        })
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(DrawIcon(item.Item2, 17));
            var label = new TextBlock { Text = item.Item1, Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            label.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground")
            { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
            row.Children.Add(label);
            var button = ButtonOf(row, () => Go(item.Item1), "Nav");
            AutomationProperties.SetName(button, item.Item1);
            button.ToolTip = item.Item1;
            nav.Add(item.Item1, button);
            Nav.Children.Add(button);
        }

        SetNavMode();

        OsBadge.Text = (build >= 22000 ? "Windows 11" : "Windows 10") + WindowsVersion() + (admin ? "  ·  Admin" : "");
        RefreshButton.Content = DrawIcon("refresh", 15);
        RefreshButton.Click += (_, _) =>
        {
            if (section == PerformancePage) _ = ReadPerformance();
            else if (section == HardwarePage) _ = ReadHardware();
            else if (section == DiskPage) _ = ReadDisk();
            else if (section == HostsPage && !hostsChanged) _ = LoadHosts();
            else if (section == ResolutionPage) RefreshResolution();
            else _ = Refresh();
        };
        diskTimer.Tick += (_, _) =>
        {
            if (section == DiskPage && IsVisible && WindowState != WindowState.Minimized && !busy) _ = ReadDisk();
        };
        Scroll.SizeChanged += (_, _) => ResizeGrids();
        Scroll.ScrollChanged += (_, e) => { if (Math.Abs(e.ViewportWidthChange)>0.5) ResizeGrids(); };
        Loaded += async (_, _) =>
        {
            if (firstShown) return;
            firstShown = true;
            if (!shellEnabled) await Refresh();
        };
        SourceInitialized += (_, _) =>
        {
            int enabled = prefs.Light ? 0 : 1;
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (DwmSetWindowAttribute(hwnd, 20, ref enabled, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref enabled, sizeof(int));
        };
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int bytes);

    private static string WindowsVersion()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        string? version = key?.GetValue("DisplayVersion") as string;
        return string.IsNullOrEmpty(version) ? "" : "  ·  " + version;
    }

    private static string WindowsEdition()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        return key?.GetValue("EditionID") as string ?? "Unknown";
    }

    internal void SetInitialPage(string[] args)
    {
        launchAction = DesktopIntegration.ActionFor(args);
        signInLaunch = launchAction == "--startup";
        if (launchAction == "--power") section = Power;
        if (launchAction == "--resolution") section = ResolutionPage;
        if (launchAction == "--debloat") section = Apps;
        if (launchAction == "--cleaner") section = CleanerPage;
        if (launchAction == "--hardware") section = HardwarePage;
        if (launchAction == "--updates") section = SettingsPage;
        if (args.Contains("--performance")) section = PerformancePage;
        if (args.Contains("--tweaks")) section = Tweaks;
        if (args.Contains("--recovery")) section = RecoveryPage;
        if (args.Contains("--startup-page")) section = Startup;
        if (args.Contains("--network")) section = Network;
        if (args.Contains("--cleaner")) section = CleanerPage;
        if (args.Contains("--hosts")) section = HostsPage;
        if (args.Contains("--registry")) section = RegistryPage;
        if (args.Contains("--integrator")) { section = IntegratorPage; machineEnv = true; }
        if (args.Contains("--provisioned") || args.Contains("--features"))
        {
            section = Apps;
            debloatTab = args.Contains("--features") ? ComponentsPage : NewUsersPage;
        }
    }

    private void ReopenAdmin(string tab)
    {
        try
        {
            WindowsTools.RestartAdmin(tab + " --admin-handoff");
            exitRequested = true;
            Close();
        }
        catch (Win32Exception err) when (err.NativeErrorCode == 1223) { Status("Administrator request cancelled"); }
        catch (Exception err) { Confirm("Could not reopen Vyperia", err.Message, Array.Empty<string>(), "Close", "error", single: true); }
    }

    private IEnumerable<Tweak> Supported => Catalog.Tweaks.Where(t => t.Supports(build, edition));
    private bool Active(Tweak tweak) => state.Values.TryGetValue(tweak.Setting.Id, out var val) && val.Equals(tweak.Target);

    private async Task ReadLocal()
    {
        state = await Task.Run(() => Snapshot.Read(Supported.ToArray(), recovery, gpuExe));
    }

    private async Task Refresh()
    {
        await Run(async () =>
        {
            await ReadLocal();
            if (section == Apps) await ReadPackages();
            if (section == Network) dnsAdapters = await Task.Run(DnsTools.Scan);
            if (section == DownloadsPage) downloadIcons = await Task.Run(AppDownloads.InstalledIcons);
            if (section == HardwarePage) hardwareReport = await DiagnosticsTools.Hardware(detailedHardware);
            return "Windows settings refreshed";
        }, "Reading Windows settings…");
    }

    private void Go(string dest)
    {
        if (busy) return;
        if (dest != DiskPage) diskTimer.Stop();
        section = dest;
        Scroll.ScrollToTop();
        Render();
        AnimatePage();
        if (section == PerformancePage) _ = ReadPerformance();
        if ((section == Apps && DebloatNeedsScan) || (section == Network && dnsAdapters is null) ||
            (section == DownloadsPage && downloadIcons is null)) _ = Refresh();
        if (section == HardwarePage && hardwareReport is null) _ = ReadHardware();
        if (section == HostsPage && hostsValue is null) _ = LoadHosts();
    }

    private void Render()
    {
        PageTitle.Text = section;
        foreach (var pair in nav) pair.Value.Tag = pair.Key == section ? "Active" : "";
        Page.Children.Clear();
        grids.Clear();
        switch (section)
        {
            case Overview: ShowOverview(); break;
            case PerformancePage: ShowPerformance(); break;
            case Tweaks: ShowTweaks(); break;
            case Apps: ShowApps(); break;
            case Power: ShowPower(); break;
            case ResolutionPage: ShowResolution(); break;
            case Startup: ShowStartup(); break;
            case Network: ShowNetwork(); break;
            case RecoveryPage: ShowRecovery(); break;
            case DownloadsPage: ShowDownloads(); break;
            case CleanerPage: ShowCleaner(); break;
            case FilePage: ShowFileHandles(); break;
            case DiskPage: ShowDiskActivity(); break;
            case HostsPage: ShowHosts(); break;
            case RegistryPage: ShowRegistry(); break;
            case HardwarePage: ShowHardware(); break;
            case IntegratorPage: ShowIntegrator(); break;
            case SettingsPage: ShowPreferences(); break;
        }
        ResizeGrids();
    }

    private async Task Run(Func<Task<string>> work, string progress, bool render = true)
    {
        if (busy) return;
        busy = true;
        Page.IsEnabled = Nav.IsEnabled = RefreshButton.IsEnabled = false;
        Progress.Visibility = Visibility.Visible;
        Status(progress);
        try
        {
            string result = await work();
            if (render) Render();
            Status(result);
        }
        catch (Exception err)
        {
            AppLog.Write(progress, err);
            if (render)
            {
                try { await ReadLocal(); Render(); }
                catch (Exception refreshError) { AppLog.Write("Refresh after error", refreshError); }
            }
            Status(err.Message, "Danger");
            Confirm("Windows operation failed", err.Message, Array.Empty<string>(), "Close", "error", single: true);
        }
        finally
        {
            busy = false;
            Page.IsEnabled = Nav.IsEnabled = RefreshButton.IsEnabled = true;
            Progress.Visibility = Visibility.Collapsed;
            if (pendingShellAction is string action)
            {
                pendingShellAction = null;
                HandleShellAction(action);
            }
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (busy) { e.Cancel = true; return; }
        if (!exitRequested && tray is not null && prefs.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        RestoreTemporaryPriorities();
        diskTimer.Stop();
        if (trayMenu is not null) trayMenu.IsOpen = false;
        tray?.Dispose();
        tray = null;
        base.OnClosed(e);
    }

    private void Status(string message, string color = "Muted")
    {
        Footer.Text = message;
        Footer.Foreground = ColorOf(color);
        Footer.ToolTip = message;
    }

    private void Open(string file, string? args = null)
    {
        try { WindowsTools.Open(file, args); }
        catch (Exception ex) { Confirm("Could not open Windows tools", ex.Message, Array.Empty<string>(), "Close", "error", single: true); }
    }

    private Task ChangeSettings(IReadOnlyList<(Setting Setting, SavedValue Value)> list, string label) =>
        ChangeChecked(list.Select(item => (item.Setting, item.Value,
            Expected: state.Values.TryGetValue(item.Setting.Id, out var value) ? value : null)).ToArray(), label);

    private async Task ChangeChecked(IReadOnlyList<(Setting Setting, SavedValue Value, SavedValue? Expected)> list, string label)
    {
        await Run(async () =>
        {
            var result = await Task.Run(() =>
            {
                var failures = new List<string>();
                var done = new List<string>();
                int applied = 0;
                foreach (var item in list)
                {
                    try
                    {
                        if (item.Setting.NeedsAdmin && !admin) throw new InvalidOperationException("Open Vyperia as administrator to change this setting.");
                        if (recovery.Apply(item.Setting, item.Value, item.Expected) is not null) applied++;
                        done.Add(item.Setting.Id);
                    }
                    catch (Exception err)
                    {
                        AppLog.Write(item.Setting.Name, err);
                        failures.Add(item.Setting.Name + " · " + err.Message);
                    }
                }
                return (applied, done, failures);
            });
            foreach (string id in result.done) staged.Remove(id);
            await ReadLocal();
            if (section == Network && list.Any(item => item.Setting is DnsSetting))
                dnsAdapters = await Task.Run(DnsTools.Scan);
            if (result.failures.Count != 0)
                Confirm("Some settings could not be applied", $"{result.applied} changed · {result.failures.Count} need attention.",
                    result.failures, "Close", "error", single: true);
            return result.applied > 0 ? $"{result.applied} settings changed. Recovery backups saved."
                : result.failures.Count > 0 ? "Some settings need attention." : "The selected settings already match.";
        }, label);
    }

    private async Task RestoreSettings(IReadOnlyList<Backup> backups)
    {
        await Run(async () =>
        {
            var result = await Task.Run(() =>
            {
                var failures = new List<string>();
                int count = 0;
                foreach (var b in backups)
                {
                    var setting = Catalog.Resolve(b.Id);
                    try
                    {
                        if (setting is null) throw new InvalidOperationException("This setting is unavailable in this version.");
                        if (setting.NeedsAdmin && !admin) throw new InvalidOperationException("Open Vyperia as administrator to restore this setting.");
                        if (recovery.Restore(setting)) count++;
                    }
                    catch (Exception err) { failures.Add((setting?.Name ?? b.Id) + " · " + err.Message); }
                }
                return (count, failures);
            });
            if (backups.Any(item => item.Id.StartsWith("env:", StringComparison.Ordinal)))
                await Task.Run(IntegrationTools.NotifyEnv);
            await ReadLocal();
            if (result.failures.Count > 0)
                Confirm("Some backups need attention", $"{result.count} restored · {result.failures.Count} need attention.",
                    result.failures, "Close", "error", single: true);
            return $"{result.count} backups restored" +
                (result.failures.Count > 0 ? $" · {result.failures.Count} pending" : "");
        }, "Restoring original settings…");
    }

    private sealed class Snapshot
    {
        public Dictionary<string, SavedValue> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Errors { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<PowerPlan> Plans { get; private set; } = new();
        public StartupEntry[] StartupItems { get; private set; } = Array.Empty<StartupEntry>();
        public Journal Journal { get; private set; } = new();
        public string? RecoveryError { get; private set; }
        public string? PlanError { get; private set; }
        public string? StartupError { get; private set; }
        public Native.MemoryStatus Memory { get; private set; }
        public string PlanName { get; private set; } = "Unavailable";
        public bool Ready { get; private set; }

        public static Snapshot Read(Tweak[] supported, Recovery recovery, string? gpuExe)
        {
            var value = new Snapshot { Ready = true };
            try { value.Journal = recovery.Load(); }
            catch (Exception ex) { value.RecoveryError = ex.Message; }
            try { value.Plans = Native.Plans(); }
            catch (Exception ex) { value.PlanError = ex.Message; }
            try { value.Memory = Native.Memory(); }
            catch (Win32Exception) { }
            value.ReadValue(Catalog.Power);
            if (Environment.OSVersion.Version.Build >= 22000)
            {
                value.ReadValue(PowerControls.PluggedMode);
                if (PowerControls.HasBattery) value.ReadValue(PowerControls.BatteryMode);
            }
            if (value.Values.TryGetValue(Catalog.Power.Id, out var plan))
                value.PlanName = value.Plans.FirstOrDefault(x => x.Id == plan.AsPlan())?.Name ?? Native.PowerName(plan.AsPlan());
            foreach (var t in supported) value.ReadValue(t.Setting);
            foreach (var item in RegistryRepair.Items)
                foreach (var part in item.Parts) value.ReadValue(part);
            foreach (var b in value.Journal.Backups)
                if (!value.Values.ContainsKey(b.Id) && Catalog.Resolve(b.Id) is Setting saved) value.ReadValue(saved);
            try
            {
                value.StartupItems = StartupTools.Scan(value.Journal);
                foreach (var item in value.StartupItems)
                {
                    if (item.Approval is not null && item.CurrentApproval is not null)
                        value.Values[item.Approval.Id] = item.CurrentApproval;
                    if (item.Approval is not null) value.Values[item.Removal.Id] = item.CurrentCommand;
                }
            }
            catch (Exception ex) { value.StartupError = ex.Message; }
            if (gpuExe is not null) value.ReadValue(Catalog.GpuEntry(gpuExe));
            return value;
        }

        private void ReadValue(Setting setting)
        {
            try { Values[setting.Id] = setting.Read(); }
            catch (Exception ex) { Errors[setting.Id] = ex.Message; }
        }
    }
}
