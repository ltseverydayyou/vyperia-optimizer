using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Vyperia.Optimizer;

public partial class MainWindow
{
    private SavedValue? hostsValue;
    private string? hostDraft;
    private bool hostsChanged;
    private bool repairExplorer;
    private readonly HashSet<string> repairPicks = new(StringComparer.Ordinal);

    private void ShowHosts()
    {
        Heading("Hosts editor", "Map hostnames to IP addresses on this PC. Vyperia backs up the original file before saving.");
        if (hostsValue is null)
        {
            Page.Children.Add(ButtonOf("Load hosts file", () => _ = LoadHosts(), "Primary"));
            return;
        }

        var editor = ReportBox("Windows hosts file", hostDraft ?? "");
        editor.IsReadOnly = false;
        editor.MaxLength = HostsSetting.Max;
        editor.Height = 340;
        editor.TextChanged += (_, _) => { hostDraft = editor.Text; hostsChanged = true; };
        Full(editor);
        Page.Children.Add(Buttons(ButtonOf("Save changes", SaveHosts, "Primary"), ButtonOf("Reload file", () =>
        {
            if (!hostsChanged || Confirm("Discard edits?", "Vyperia will reload the current Windows hosts file.", Array.Empty<string>(), "Reload", "refresh"))
                _ = LoadHosts();
        }), ButtonOf("Export original", ExportHosts), ButtonOf("Flush DNS cache", () => _ = Flush()),
            ButtonOf("Recovery", () => Go(RecoveryPage))));
        if (!admin)
            Notice("Open Vyperia as administrator to save the hosts file.");
        if (!admin) Page.Children.Add(ButtonOf("Reopen as administrator", () =>
        {
            if (!hostsChanged || Confirm("Discard edits and reopen?", "Reopen Vyperia as administrator before editing.",
                Array.Empty<string>(), "Reopen", "shield")) ReopenAdmin("--hosts");
        }));
    }

    private Task LoadHosts() => Run(async () =>
    {
        hostsValue = await Task.Run(HostsSetting.Instance.Read);
        hostDraft = HostsSetting.Decode(hostsValue).Text;
        hostsChanged = false;
        return "Windows hosts file loaded";
    }, "Reading the hosts file…");

    private void SaveHosts()
    {
        if (!admin || hostsValue is null || !hostsChanged)
        {
            Status(!admin ? "Saving hosts requires administrator access." : "The hosts file has no pending edits.");
            return;
        }
        if (state.RecoveryError is string error) { Status(error, "Danger"); return; }
        try
        {
            var next = HostsSetting.Encode(hostDraft ?? "", hostsValue);
            if (!Confirm("Save the hosts file?", "The entries will affect how Windows resolves these hostnames.",
                Array.Empty<string>(), "Save", "network")) return;
            _ = Run(async () =>
            {
                var expected = hostsValue;
                hostsValue = await Task.Run(() =>
                {
                    recovery.Apply(HostsSetting.Instance, next, expected);
                    return HostsSetting.Instance.Read();
                });
                hostDraft = HostsSetting.Decode(hostsValue).Text;
                hostsChanged = false;
                await ReadLocal();
                return "Hosts file saved. The original is in Recovery.";
            }, "Saving the hosts file…");
        }
        catch (Exception ex) { Confirm("Invalid hosts file", ex.Message, Array.Empty<string>(), "Close", "error", single: true); }
    }

    private void ExportHosts()
    {
        var value = state.Journal.Get(HostsSetting.Instance.Id)?.Before ?? hostsValue;
        if (value?.Kind != "binary") { Status("There is no original hosts file to export."); return; }
        var dialog = new SaveFileDialog { FileName = "hosts.backup", Filter = "Hosts backup|*.backup|All files|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        _ = Run(() => Task.Run(() =>
        {
            File.WriteAllBytes(dialog.FileName, Convert.FromBase64String(value.Data));
            return "Hosts file exported";
        }), "Exporting hosts file…", render: false);
    }

    private void ShowRegistry()
    {
        Heading("Registry repair", "Restore access to common Windows features when a local policy disabled them.");
        if (state.RecoveryError is string error) Notice(error, "Danger");
        var tiles = Cards(2);
        var active = RegistryRepair.Items.Where(item => item.Parts.Any(part =>
            state.Values.TryGetValue(part.Id, out var value) && value.Kind == "dword" && value.AsNumber() != 0)).ToArray();
        repairPicks.RemoveWhere(id => !active.Any(item => item.Name == id));
        var pickBoxes = new List<CheckBox>();
        foreach (var item in RegistryRepair.Items)
        {
            var blocked = active.Contains(item);
            var content = new StackPanel();
            var pick = DebloatCheck(item.Name, repairPicks.Contains(item.Name), chosen =>
            {
                if (chosen) repairPicks.Add(item.Name); else repairPicks.Remove(item.Name);
            }, item.Name);
            pick.IsEnabled = blocked && state.RecoveryError is null;
            var info = Body(blocked ? item.Description : "No blocking local policy detected");
            info.Margin = new Thickness(0, 5, 0, 0);
            content.Children.Add(pick);
            content.Children.Add(info);
            Card(tiles, content, 12);
            if (pick.IsEnabled) pickBoxes.Add(pick);
        }
        Page.Children.Add(Buttons(ButtonOf("Select detected", () =>
        {
            foreach (var item in active) repairPicks.Add(item.Name);
            foreach (var box in pickBoxes) box.IsChecked = true;
        }), ButtonOf("Restore access", RestoreAccess, "Primary"), ButtonOf("Enable Windows Firewall", EnableFirewall)));
        Page.Children.Add(PreferenceToggle("Restart File Explorer after repairing", repairExplorer, chosen => repairExplorer = chosen));
        if (!admin) Page.Children.Add(ButtonOf("Reopen as administrator", () => ReopenAdmin("--registry")));
    }

    private void RestoreAccess()
    {
        if (state.RecoveryError is not null) return;
        var picks = RegistryRepair.Items.Where(item => repairPicks.Contains(item.Name)).ToArray();
        if (picks.Length == 0) { Status("Select the restrictions you want to repair."); return; }
        var desired = picks.SelectMany(item => item.Parts).Where(part =>
            state.Values.TryGetValue(part.Id, out var value) && value.Kind == "dword" && value.AsNumber() != 0).ToArray();
        if (!admin && desired.Any(part => part.NeedsAdmin)) { Status("Some selected restrictions require administrator access.", "Amber"); return; }
        if (!Confirm("Restore access?", "This clears selected local restrictions. Managed policies can apply again later.",
            picks.Select(item => item.Name), "Restore access", "shield")) return;

        _ = Run(async () =>
        {
            var applied = await Task.Run(() =>
            {
                int count = 0;
                foreach (var part in desired)
                    if (recovery.Apply(part, SavedValue.Missing, state.Values[part.Id]) is not null) count++;
                return count;
            });
            await ReadLocal();
            if (repairExplorer && applied > 0) await RegistryRepair.RestartExplorer();
            return $"{applied} restrictions cleared · Backups saved in Recovery";
        }, "Repairing Windows restrictions…");
    }

    private void EnableFirewall()
    {
        if (!admin) { ReopenAdmin("--registry"); return; }
        if (!Confirm("Enable Windows Firewall?", "Turn on the firewall for the active network profile.",
            Array.Empty<string>(), "Enable firewall", "shield")) return;
        _ = Run(async () =>
        {
            await WindowsTools.RunScript(@"
$profiles = @(Get-NetConnectionProfile | ForEach-Object {
    if ($_.NetworkCategory -eq 'DomainAuthenticated') { 'Domain' } else { $_.NetworkCategory.ToString() }
} | Sort-Object -Unique)
if (!$profiles.Count) { throw 'Windows did not report an active network profile.' }
Set-NetFirewallProfile -Profile $profiles -Enabled True -ErrorAction Stop");
            return "Windows Firewall enabled for active profiles" + await LogAndRead("Enabled Windows Firewall", "Active network profiles");
        }, "Enabling Windows Firewall…");
    }

    private TextBox ReportBox(string label, string text)
    {
        var box = new TextBox
        {
            Text = text, IsReadOnly = true, AcceptsReturn = true, AcceptsTab = true,
            VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(10),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new System.Windows.Media.FontFamily("Consolas"), Height = 285
        };
        AutomationProperties.SetName(box, label);
        return box;
    }
}
