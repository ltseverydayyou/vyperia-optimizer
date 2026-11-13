using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Vyperia.Optimizer;

public partial class MainWindow
{
    private DnsAdapter[]? dnsAdapters;
    private Guid selectedAdapter;
    private string networkTab = "DNS";
    private string dnsPreset = "Custom";
    private bool allDns;
    private string dns4 = "";
    private string dns6 = "";

    private static readonly (string Name, string V4, string V6)[] DnsPresets =
    {
        ("Custom", "", ""),
        ("Cloudflare", "1.1.1.1, 1.0.0.1", "2606:4700:4700::1111, 2606:4700:4700::1001"),
        ("Quad9", "9.9.9.9, 149.112.112.112", "2620:fe::fe, 2620:fe::9"),
        ("Google", "8.8.8.8, 8.8.4.4", "2001:4860:4860::8888, 2001:4860:4860::8844"),
        ("Automatic (DHCP)", "", "")
    };

    private void ShowNetwork()
    {
        Heading("Network", "Set DNS per adapter, test latency, or open Windows connection settings.");
        Page.Children.Add(Buttons(new[] { "DNS", "Pinger" }.Select(tab => ButtonOf(tab, () =>
            { networkTab = tab; Render(); }, networkTab == tab ? "Primary" : "ButtonBase")).ToArray()));
        if (networkTab == "Pinger") { ShowPinger(); return; }

        var devices = dnsAdapters ?? Array.Empty<DnsAdapter>();
        if (devices.Length == 0)
        {
            Notice(dnsAdapters is null ? "Reading network adapters…" : "No configurable network adapters found.");
            return;
        }

        var grid = Cards(2);
        var left = new StackPanel();
        Card(grid, left);
        var right = new StackPanel();
        Card(grid, right);
        left.Children.Add(Text("DNS provider", 17, bold: true));
        var device = Choice(devices, devices.FirstOrDefault(item => item.Id == selectedAdapter) ?? devices[0], "Network adapter", 240);
        device.HorizontalAlignment = HorizontalAlignment.Left;
        device.Margin = new Thickness(0, 9, 0, 3);
        left.Children.Add(device);
        left.Children.Add(PreferenceToggle("Apply to all active adapters", allDns, value => allDns = value));
        var preset = Choice(DnsPresets.Select(x => x.Name), dnsPreset, "DNS provider", 190);
        preset.Margin = new Thickness(0, 10, 0, 2);
        preset.HorizontalAlignment = HorizontalAlignment.Left;
        left.Children.Add(preset);
        var v4 = ToolField(left, "IPv4 servers", dns4, value => dns4 = value);
        var v6 = ToolField(left, "IPv6 servers", dns6, value => dns6 = value);
        left.Children.Add(Body("Separate server addresses with commas. Leave a family blank to keep its settings."));
        var apply = ButtonOf("Apply DNS", () => ApplyDns(false), "Primary");
        var reset = ButtonOf("Set automatic DNS", () => ApplyDns(true));
        var actions = Buttons(apply, reset);
        actions.Margin = new Thickness(0, 12, 0, 0);
        left.Children.Add(actions);
        apply.IsEnabled = reset.IsEnabled = admin && state.RecoveryError is null;
        if (!admin) left.Children.Add(ButtonOf("Reopen as administrator", () => ReopenAdmin("--network")));
        device.SelectionChanged += (_, _) => { selectedAdapter = ((DnsAdapter)device.SelectedItem).Id; DrawServers(); };
        preset.SelectionChanged += (_, _) =>
        {
            dnsPreset = (string)preset.SelectedItem;
            var value = DnsPresets.First(x => x.Name == dnsPreset);
            if (dnsPreset != "Custom") { v4.Text = value.V4; v6.Text = value.V6; }
            v4.IsEnabled = v6.IsEnabled = dnsPreset == "Custom";
        };
        v4.IsEnabled = v6.IsEnabled = dnsPreset == "Custom";
        selectedAdapter = ((DnsAdapter)device.SelectedItem).Id;
        DrawServers();

        void DrawServers()
        {
            var item = (DnsAdapter)device.SelectedItem;
            right.Children.Clear();
            right.Children.Add(Text("Current DNS servers", 17, bold: true));
            foreach (var family in new[] { AddressFamily.InterNetwork, AddressFamily.InterNetworkV6 })
            {
                string title = family == AddressFamily.InterNetwork ? "IPv4" : "IPv6";
                right.Children.Add(Text(title, 12, "Accent"));
                var servers = item.Servers.Where(ip => ip.AddressFamily == family).Select(ip => ip.ToString()).ToArray();
                if (servers.Length == 0) right.Children.Add(Body("No servers reported"));
                else
                {
                    var row = Buttons(servers.Select(ip => ButtonOf(ip, () => CopyText(ip, "DNS address copied"), "Quiet")).ToArray());
                    right.Children.Add(row);
                }
            }
            right.Children.Add(Buttons(ButtonOf("Flush DNS cache", () => _ = Flush()),
                ButtonOf("Network Connections", () => Open("ncpa.cpl")),
                ButtonOf("Open Hosts editor", () => Go(HostsPage))));
        }
    }

    private void ApplyDns(bool automatic)
    {
        if (!admin || dnsAdapters is null) return;
        automatic |= dnsPreset == "Automatic (DHCP)";
        try
        {
            var devices = dnsAdapters.Where(item => allDns ? item.IsUp : item.Id == selectedAdapter).ToArray();
            var changes = new List<(Setting Setting, SavedValue Value, SavedValue? Expected)>();
            foreach (var item in devices)
            {
                foreach (bool v6 in new[] { false, true })
                {
                    var text = v6 ? dns6 : dns4;
                    if ((v6 ? item.V6 : item.V4) <= 0 || (!automatic && text.Length == 0)) continue;
                    var setting = new DnsSetting(item.Id, v6, item.Name);
                    changes.Add((setting, automatic ? SavedValue.Missing : DnsTools.Parse(text, v6), setting.Read()));
                }
            }
            if (changes.Count == 0) { Status("Select an adapter and enter at least one server address."); return; }
            if (!Confirm(automatic ? "Set automatic DNS?" : "Change DNS servers?",
                "Recovery saves the existing DNS addresses for the selected network adapters.", changes.Select(change =>
                    change.Setting.Name + " · " + (automatic ? "Automatic" : change.Value.Data)), "Apply DNS", "network")) return;
            _ = ChangeChecked(changes, "Updating DNS settings…");
        }
        catch (Exception error)
        {
            Confirm("Could not prepare DNS changes", error.Message, Array.Empty<string>(), "Close", "error", single: true);
        }
    }

    private TextBox ToolField(Panel parent, string label, string text, Action<string>? changed = null)
    {
        var title = Text(label, 12, "Muted");
        title.Margin = new Thickness(0, 8, 0, 4);
        parent.Children.Add(title);
        var field = new TextBox { Text = text, ToolTip = label };
        AutomationProperties.SetName(field, label);
        if (changed is not null) field.TextChanged += (_, _) => changed(field.Text.Trim());
        parent.Children.Add(field);
        return field;
    }

    private void CopyText(string text, string done)
    {
        try { Clipboard.SetText(text); Status(done); }
        catch (System.Runtime.InteropServices.ExternalException error) { Status(error.Message, "Danger"); }
    }
}
