using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Vyperia.Optimizer;

public partial class MainWindow
{
    private void ShowGraphics()
    {
        SectionTitle("Per-app graphics");
        var panel = new StackPanel();
        var desc = Body("Choose which GPU Windows should prefer for a desktop game or app. Restart the app after changing this setting.");
        desc.Margin = new Thickness(0, 0, 0, 11);
        panel.Children.Add(desc);
        var browse = ButtonOf(gpuExe is null ? "Choose an executable" : "Choose another executable", BrowseGraphics);
        browse.HorizontalAlignment = HorizontalAlignment.Left;
        panel.Children.Add(browse);
        if (gpuExe is string path)
        {
            var setting = Catalog.GpuEntry(path);
            var name = Text(Path.GetFileName(path), 14, bold: true);
            name.Margin = new Thickness(0, 12, 0, 2);
            name.ToolTip = path;
            panel.Children.Add(name);
            if (state.Values.TryGetValue(setting.Id, out var value))
            {
                try
                {
                    string[] options = { "Let Windows decide", "Power saving", "High performance" };
                    int current = Catalog.GpuPreference(value);
                    var choices = new ComboBox
                    {
                        ItemsSource = options, SelectedIndex = current, Width = 190, HorizontalAlignment = HorizontalAlignment.Left
                    };
                    AutomationProperties.SetName(choices, "Graphics preference");
                    var save = ButtonOf("Save preference", () =>
                    {
                        int choice = choices.SelectedIndex;
                        if (choice >= 0 && Confirm("Change graphics preference?", "Windows will use this preference the next time the app starts.",
                            new[] { Path.GetFileName(path) + " · " + options[choice] }, "Save", "bolt"))
                            _ = ChangeSettings(new[] { (setting, Catalog.WithGpuPreference(value, choice)) }, "Saving graphics preference…");
                    }, "Primary");
                    save.IsEnabled = false;
                    save.Margin = new Thickness(8, 0, 0, 0);
                    choices.SelectionChanged += (_, _) => save.IsEnabled =
                        state.RecoveryError is null && choices.SelectedIndex >= 0 && choices.SelectedIndex != current;
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 7, 0, 0) };
                    row.Children.Add(choices);
                    row.Children.Add(save);
                    panel.Children.Add(row);
                    if (state.Journal.Get(setting.Id) is not null)
                    {
                        var recover = ButtonOf("View backup in Recovery", () => Go(RecoveryPage), "Quiet");
                        recover.HorizontalAlignment = HorizontalAlignment.Left;
                        recover.Margin = new Thickness(-10, 6, 0, -5);
                        panel.Children.Add(recover);
                    }
                }
                catch (Exception ex) { panel.Children.Add(Text(ex.Message, color: "Amber")); }
            }
            else if (state.Errors.TryGetValue(setting.Id, out var error)) panel.Children.Add(Text(error, color: "Amber"));
        }
        Full(panel);
    }

    private void BrowseGraphics()
    {
        var dialog = new OpenFileDialog { Title = "Choose a desktop game or app", Filter = "Windows executables (*.exe)|*.exe", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true || !Catalog.IsGpuPath(dialog.FileName)) return;
        gpuExe = dialog.FileName;
        _ = Refresh();
    }

    private void ActivatePlan(PowerPlan plan)
    {
        if (!Confirm("Switch Windows power plan?", "Recovery saves the previous active plan. Power use may change across the PC.",
            new[] { plan.Name }, "Activate", "bolt")) return;
        _ = ChangeSettings(new[] { ((Setting)Catalog.Power, SavedValue.Plan(plan.Id)) }, "Switching power plans…");
    }

    private void ShowStartup()
    {
        Heading("Startup entries", "Manage apps registered in this account’s Windows Run key. Removing an entry stops that launch at the next sign-in.");
        var windows = ButtonOf("Open Windows Startup Apps  →", () => Open("ms-settings:startupapps"));
        windows.HorizontalAlignment = HorizontalAlignment.Left;
        windows.Margin = new Thickness(0, 0, 0, 15);
        Page.Children.Add(windows);
        if (state.StartupError is string err) Notice(err, "Danger");
        if (state.RecoveryError is string dataError) Notice(dataError, "Danger");
        if (state.StartupItems.Count == 0)
        {
            Notice(state.Ready ? "No startup entries found in this account’s Run key." : "Reading startup entries…");
            return;
        }

        foreach (var entry in state.StartupItems)
        {
            var hasValue = state.Values.TryGetValue(entry.Id, out var value) && value.Kind != "absent";
            var backup = state.Journal.Get(entry.Id);
            var details = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            details.Children.Add(Text(string.IsNullOrEmpty(entry.Name) ? "(Default)" : entry.Name, 14, bold: true));
            string desc = hasValue ? value!.Data : backup?.Before.Data ?? "Unavailable";
            var command = Text(desc, 11.5, "Muted");
            command.Margin = new Thickness(0, 5, 0, 0);
            command.TextWrapping = TextWrapping.NoWrap;
            command.TextTrimming = TextTrimming.CharacterEllipsis;
            command.ToolTip = desc;
            details.Children.Add(command);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (backup is not null)
                actions.Children.Add(ButtonOf("Restore entry", () =>
                {
                    if (Confirm("Restore startup entry?", "This entry can launch again at the next sign-in.", new[] { entry.Name }, "Restore", "timer"))
                        _ = RestoreSettings(new[] { backup });
                }));
            else if (hasValue)
            {
                var disable = ButtonOf("Remove entry", () =>
                {
                    if (Confirm("Remove startup entry?", "Vyperia saves the command in Recovery. The app stays installed.",
                        new[] { entry.Name }, "Remove entry", "timer"))
                        _ = ChangeSettings(new[] { (entry, SavedValue.Missing) }, "Removing startup entry…");
                });
                disable.IsEnabled = state.RecoveryError is null;
                actions.Children.Add(disable);
            }
            Full(Split(details, actions));
        }
    }

    private void ShowNetwork()
    {
        Heading("Network tools", "Inspect active adapters, check latency to a host, and clear cached DNS lookups.");
        var grid = Cards(2);
        var ping = new StackPanel();
        ping.Children.Add(Glyph("network"));
        var title = Text("Ping a host", 16, bold: true);
        title.Margin = new Thickness(0, 10, 0, 5);
        ping.Children.Add(title);
        var desc = Body("Compare four ICMP replies from a server or your router.");
        desc.Margin = new Thickness(0, 0, 0, 10);
        ping.Children.Add(desc);
        var host = new TextBox { Text = pingHost, ToolTip = "Enter a hostname or IP address" };
        AutomationProperties.SetName(host, "Hostname or IP address");
        host.TextChanged += (_, _) => pingHost = host.Text.Trim();
        host.KeyDown += (_, e) => { if (e.Key == Key.Enter) _ = Ping(); };
        ping.Children.Add(host);
        var start = ButtonOf("Run ping test", () => _ = Ping(), "Primary");
        start.HorizontalAlignment = HorizontalAlignment.Left;
        start.Margin = new Thickness(0, 9, 0, 0);
        ping.Children.Add(start);
        if (pingResult.Length > 0)
        {
            var result = Text(pingResult, 12, "Accent");
            result.Margin = new Thickness(0, 10, 0, 0);
            ping.Children.Add(result);
        }
        Card(grid, ping);

        var dns = new StackPanel();
        dns.Children.Add(Glyph("refresh"));
        var dnsTitle = Text("DNS cache", 16, bold: true);
        dnsTitle.Margin = new Thickness(0, 10, 0, 5);
        dns.Children.Add(dnsTitle);
        var dnsDesc = Body("Clear cached DNS lookups when a site has moved or Windows is resolving it incorrectly.");
        dnsDesc.Margin = new Thickness(0, 0, 0, 11);
        dns.Children.Add(dnsDesc);
        dns.Children.Add(Buttons(ButtonOf("Flush DNS", () => _ = Flush()),
            ButtonOf("Network settings", () => Open("ms-settings:network-status"))));
        Card(grid, dns);

        SectionTitle("Active adapters");
        if (adapters is null || adapters.Length == 0)
        {
            Notice(adapters is null ? "Reading network adapters…" : "Windows reports no active adapters with a gateway or DNS.");
            return;
        }
        foreach (string adapter in adapters)
        {
            var body = adapter.Split(new[] { '\n' }, 2);
            var panel = new StackPanel();
            panel.Children.Add(Text(body[0], 14, bold: true));
            var servers = Body(body.Length == 2 ? body[1] : "");
            servers.Margin = new Thickness(0, 4, 0, 0);
            panel.Children.Add(servers);
            Full(panel);
        }
    }

    private Task Ping() => Run(async () =>
    {
        pingResult = "";
        pingResult = await WindowsTools.PingHost(pingHost);
        return "Ping test finished";
    }, "Testing latency…");

    private Task Flush() => Run(async () =>
    {
        await WindowsTools.FlushDns();
        return "Windows DNS cache cleared" + await LogAndRead("Cleared DNS cache", "Windows DNS resolver cache");
    }, "Clearing the Windows DNS cache…");

    private void ShowRecovery()
    {
        Heading("Recovery", "Restore original settings, review recent changes, or create a Windows restore point.");
        if (state.RecoveryError is string err) Notice(err, "Danger");
        if (!admin && state.Journal.Backups.Any(backup => Catalog.Resolve(backup.Id)?.NeedsAdmin == true))
            AdminRequired("Open Vyperia as administrator to restore settings that affect all users.", "--recovery");
        Page.Children.Add(Buttons(ButtonOf("Create restore point", () => _ = CreateRestorePoint(), "Primary"),
            ButtonOf("System Protection", () => Open(WindowsTools.SystemExe("SystemPropertiesProtection.exe")))));

        var backups = state.Journal.Backups.ToArray();
        var safe = new List<Backup>();
        var rows = new List<FrameworkElement>();
        foreach (var backup in backups)
        {
            var setting = Catalog.Resolve(backup.Id);
            string name = setting?.Name ?? backup.Id;
            state.Values.TryGetValue(backup.Id, out var current);
            bool verified = setting is not null && current is not null;
            bool requiresAdmin = setting?.NeedsAdmin == true && !admin;
            bool canRestore = verified && !requiresAdmin && setting!.CanRestore(current!, backup);
            if (canRestore) safe.Add(backup);
            string note = requiresAdmin ? "Administrator required" : !verified ? "Windows could not read the setting" : canRestore
                ? (current!.Equals(backup.Before) ? "Original value already present" : "Original value saved") : "Changed outside Vyperia";

            var info = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
            info.Children.Add(Text(name, 14, bold: true));
            var status = Text(note, 11.5, canRestore ? "Muted" : "Amber");
            status.Margin = new Thickness(0, 5, 0, 0);
            info.Children.Add(status);
            if (backup.Id.StartsWith("gpu:", StringComparison.OrdinalIgnoreCase))
            {
                var location = Text(backup.Id.Substring(4), 10.5, "Muted");
                location.TextWrapping = TextWrapping.NoWrap;
                location.TextTrimming = TextTrimming.CharacterEllipsis;
                location.ToolTip = location.Text;
                info.Children.Add(location);
            }
            var actions = Buttons(
                ButtonOf("Keep current value", () => _ = Forget(backup, name), "Quiet"),
                ButtonOf("Restore", () =>
                {
                    if (Confirm("Restore original setting?", "Windows will use the value from before Vyperia changed it.",
                        new[] { name }, "Restore", "shield")) _ = RestoreSettings(new[] { backup });
                }));
            ((Button)actions.Children[1]).IsEnabled = canRestore;
            rows.Add(Split(info, actions));
        }

        SectionTitle($"Settings backups ({backups.Length})", safe.Count == 0 ? null : "Restore available", () =>
        {
            if (Confirm($"Restore {safe.Count} backups?", "Windows will restore the original values for the settings below.",
                safe.Select(b => Catalog.Resolve(b.Id)?.Name ?? b.Id), "Restore settings", "shield")) _ = RestoreSettings(safe);
        });
        if (rows.Count == 0) Notice("Backups appear here after Vyperia changes a setting.");
        foreach (var row in rows) Full(row);

        SectionTitle("Recent activity");
        if (state.Journal.History.Count == 0) Notice("No changes recorded.");
        foreach (var item in state.Journal.History.Take(20))
        {
            var panel = new StackPanel();
            var label = Text(item.Summary, 13, bold: true);
            var time = Text(item.Time.ToLocalTime().ToString("g"), 11.5, "Muted");
            panel.Children.Add(Split(label, time));
            var detail = Body(item.Detail);
            detail.Margin = new Thickness(0, 4, 0, 0);
            panel.Children.Add(detail);
            Full(panel);
        }
    }

    private Task Forget(Backup backup, string name)
    {
        if (!Confirm("Keep current Windows value?", "This discards Vyperia’s saved original value for this setting.",
            new[] { name }, "Discard backup", "shield")) return Task.CompletedTask;
        return Run(async () =>
        {
            await Task.Run(() => recovery.Forget(backup));
            await ReadLocal();
            return "Backup discarded. Current Windows value kept.";
        }, "Updating Recovery…");
    }

    private Task CreateRestorePoint()
    {
        if (!Confirm("Create a Windows restore point?", "Windows may request administrator approval. System Protection must be enabled.",
            Array.Empty<string>(), "Create restore point", "shield")) return Task.CompletedTask;
        return Run(async () =>
        {
            await WindowsTools.CreateRestorePoint();
            return "Windows restore point created" + await LogAndRead("Created restore point", "Windows System Restore");
        }, "Creating a Windows restore point…");
    }
}
