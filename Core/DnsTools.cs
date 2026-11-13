using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Vyperia.Optimizer;

internal sealed class DnsAdapter
{
    internal Guid Id { get; }
    internal string Name { get; }
    internal bool IsUp { get; }
    internal int V4 { get; }
    internal int V6 { get; }
    internal IPAddress[] Servers { get; }

    internal DnsAdapter(Guid id, string name, bool up, int v4, int v6, IPAddress[] servers)
    {
        Id = id;
        Name = name;
        IsUp = up;
        V4 = v4;
        V6 = v6;
        Servers = servers;
    }

    public override string ToString() => Name + (IsUp ? "" : " (disconnected)");
}

internal static class DnsTools
{
    internal static DnsAdapter[] Scan()
    {
        var found = new List<DnsAdapter>();
        foreach (var device in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (device.NetworkInterfaceType == NetworkInterfaceType.Loopback || !Guid.TryParse(device.Id, out var id)) continue;
            try
            {
                var props = device.GetIPProperties();
                int v4 = Index(() => props.GetIPv4Properties()?.Index);
                int v6 = Index(() => props.GetIPv6Properties()?.Index);
                if (v4 > 0 || v6 > 0)
                    found.Add(new DnsAdapter(id, device.Name, device.OperationalStatus == OperationalStatus.Up,
                        v4, v6, props.DnsAddresses.ToArray()));
            }
            catch (NetworkInformationException) { }
        }
        return found.OrderByDescending(item => item.IsUp).ThenBy(item => item.Name).ToArray();

        int Index(Func<int?> read)
        {
            try { return read() ?? 0; }
            catch (NetworkInformationException) { return 0; }
        }
    }

    internal static SavedValue Parse(string input, bool v6)
    {
        var addresses = input.Split(new[] { ' ', ',', ';', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var servers = new List<string>();
        if (addresses.Length == 0 || addresses.Length > 8) throw new FormatException("Enter one to eight DNS server IP addresses.");
        foreach (string raw in addresses)
        {
            if (!IPAddress.TryParse(raw, out var ip) || ip.AddressFamily != (v6 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork) ||
                ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.Broadcast) ||
                (v6 ? ip.IsIPv6Multicast : (ip.GetAddressBytes()[0] & 0xf0) == 0xe0))
                throw new FormatException(raw + (v6 ? " is not a usable IPv6 address." : " is not a usable IPv4 address."));
            string normalized = ip.ToString();
            if (!v6 && normalized != raw) throw new FormatException("Use dotted decimal IPv4 addresses.");
            if (!servers.Contains(normalized)) servers.Add(normalized);
        }
        return SavedValue.Text(string.Join(",", servers), false);
    }
}

internal sealed class DnsSetting : Setting
{
    private readonly Guid adapter;
    private readonly bool ipv6;

    internal DnsSetting(Guid adapter, bool ipv6, string name = "Network adapter")
        : base("dns:" + adapter.ToString("D") + (ipv6 ? ":6" : ":4"), name + (ipv6 ? " IPv6 DNS" : " IPv4 DNS"))
    {
        this.adapter = adapter;
        this.ipv6 = ipv6;
    }

    internal static Setting? Resolve(string id)
    {
        if (!id.StartsWith("dns:", StringComparison.Ordinal)) return null;
        var parts = id.Split(':');
        return parts.Length == 3 && Guid.TryParseExact(parts[1], "D", out var guid) && (parts[2] == "4" || parts[2] == "6")
            ? new DnsSetting(guid, parts[2] == "6") : null;
    }

    public override bool NeedsAdmin => true;

    public override SavedValue Read()
    {
        string path = @"SYSTEM\CurrentControlSet\Services\" + (ipv6 ? "Tcpip6" : "Tcpip") +
            @"\Parameters\Interfaces\" + adapter.ToString("B");
        using var key = Registry.LocalMachine.OpenSubKey(path);
        var text = key?.GetValue("NameServer") as string;
        return string.IsNullOrWhiteSpace(text) ? SavedValue.Missing : DnsTools.Parse(text!, ipv6);
    }

    public override void Write(SavedValue value)
    {
        var device = DnsTools.Scan().FirstOrDefault(item => item.Id == adapter);
        int index = (ipv6 ? device?.V6 : device?.V4) ?? 0;
        if (index <= 0) throw new InvalidOperationException("The required network interface is unavailable.");
        var before = Read();
        var target = value.Kind == "absent" ? value : DnsTools.Parse(value.Data, ipv6);
        try { WriteValues(index, target); }
        catch
        {
            if (!Read().Equals(before)) WriteValues(index, before);
            throw;
        }
    }

    private void WriteValues(int index, SavedValue value)
    {
        string name = " name=" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string family = ipv6 ? "ipv6" : "ipv4";
        if (value.Kind == "absent")
        {
            Netsh("interface " + family + " set dnsservers" + name + " source=dhcp");
            return;
        }
        var ips = value.Data.Split(',');
        Netsh("interface " + family + " set dnsservers" + name + " source=static address=" + ips[0] + " validate=no");
        for (int i = 1; i < ips.Length; i++)
            Netsh("interface " + family + " add dnsservers" + name + " address=" + ips[i] + " index=" + (i + 1) + " validate=no");
    }

    private static void Netsh(string args)
    {
        using var process = Process.Start(new ProcessStartInfo(WindowsTools.SystemExe("netsh.exe"), args)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true
        }) ?? throw new InvalidOperationException("Windows could not start netsh.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(10000))
        {
            process.Kill();
            throw new TimeoutException("Windows timed out while setting DNS.");
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException((output.GetAwaiter().GetResult() + " " + error.GetAwaiter().GetResult()).Trim());
    }
}
