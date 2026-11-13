using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading.Tasks;

namespace Vyperia.Optimizer;

internal static class WindowsTools
{
    private const string Preamble =
        "$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'; [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false); ";

    public static string SystemExe(string relative) => Path.Combine(Environment.SystemDirectory, relative);

    public static void Open(string target, string? args = null)
    {
        using var process = Process.Start(new ProcessStartInfo(target, args ?? "") { UseShellExecute = true });
    }

    private static string Encode(string script) => Convert.ToBase64String(Encoding.Unicode.GetBytes(script));

    private static ProcessStartInfo PowerShell(string script) =>
        new(SystemExe(@"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoLogo -NoProfile -NonInteractive -EncodedCommand " + Encode(Preamble + script));

    public static void RestartAdmin(string tab)
    {
        var exe = DesktopIntegration.Executable;
        using var process = Process.Start(new ProcessStartInfo(exe, tab)
        {
            Verb = "runas", UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)
        });
        if (process is null) throw new InvalidOperationException("Windows could not restart Vyperia as administrator.");
    }

    private static async Task<string> Capture(ProcessStartInfo info, int limitSeconds = 60, string? input = null)
    {
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.RedirectStandardInput = input is not null;
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Windows could not start the tool.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        var sent = input is null ? Task.CompletedTask : WriteInput(process.StandardInput, input);

        await Task.Run(() =>
        {
            if (process.WaitForExit(limitSeconds * 1000)) return;
            process.Kill();
            process.WaitForExit();
            throw new TimeoutException("The Windows operation timed out. Refresh to check the current state.");
        }).ConfigureAwait(false);

        await sent.ConfigureAwait(false);
        string output = (await stdout.ConfigureAwait(false)).Trim();
        string error = (await stderr.ConfigureAwait(false)).Trim();
        if (error.StartsWith("#< CLIXML", StringComparison.Ordinal))
        {
            try
            {
                var xml = System.Xml.Linq.XElement.Parse(error.Substring(error.IndexOf('<', 1)));
                var items = xml.Descendants().Where(node => (string?)node.Attribute("S") == "Error").Select(node =>
                    System.Xml.XmlConvert.DecodeName(node.Value).Trim()).Where(line => line.Length > 0).ToArray();
                if (items.Length > 0) error = string.Join(" ", items.TakeWhile(line => !line.StartsWith("At ", StringComparison.Ordinal)).Take(3));
            }
            catch (System.Xml.XmlException) { }
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrEmpty(error)
                ? (string.IsNullOrEmpty(output) ? "Windows returned error " + process.ExitCode + "." : output)
                : error);
        return output;
    }

    private static async Task WriteInput(StreamWriter writer, string input)
    {
        using (writer)
        {
            try { await writer.WriteAsync(input).ConfigureAwait(false); }
            catch (IOException error) { Trace.TraceWarning("Windows closed script input: {0}", error.Message); }
        }
    }

    public static async Task<T> Query<T>(string script, int timeout = 60)
    {
        string text = await RunScript(script, timeout).ConfigureAwait(false);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        return ReadJson<T>(stream);
    }

    internal static T ReadJson<T>(Stream stream) =>
        (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream)!;

    internal static Task<string> RunScript(string script, int timeout = 60)
    {
        var info = PowerShell("$source=[Text.Encoding]::Unicode.GetString([Convert]::FromBase64String(([Console]::In.ReadToEnd() -replace '[^A-Za-z0-9+/=]',''))); " +
            "& ([ScriptBlock]::Create($source))");
        info.StandardErrorEncoding = Encoding.UTF8;
        info.StandardOutputEncoding = Encoding.UTF8;
        return Capture(info, timeout, Encode(script));
    }

    public static async Task<PowerPlan> CreatePowerPlan(PlanTemplate template)
    {
        var found = Native.Plans().FirstOrDefault(p => p.Id == template.Source || p.Id == template.Copy);
        if (found is not null) return found;
        string source = template.Source.ToString("D");
        string dest = template.Copy.ToString("D");
        string tool = SystemExe("powercfg.exe");
        await Capture(new ProcessStartInfo(tool, $"/duplicatescheme {source} {dest}")).ConfigureAwait(false);
        try
        {
            await Capture(new ProcessStartInfo(tool, $"/changename {dest} \"Vyperia {template.Name}\"")).ConfigureAwait(false);
            return Native.Plans().FirstOrDefault(p => p.Id == template.Copy)
                ?? throw new InvalidOperationException("This PC did not expose the new plan. Check Windows power mode.");
        }
        catch
        {
            if (Native.ActivePlan() != template.Copy)
                await Capture(new ProcessStartInfo(tool, $"/delete {dest}")).ConfigureAwait(false);
            throw;
        }
    }

    public static Task FlushDns() => Capture(new ProcessStartInfo(SystemExe("ipconfig.exe"), "/flushdns"), 20);

    public static async Task CreateRestorePoint()
    {
        string title = "Vyperia Optimizer " + Guid.NewGuid().ToString("N").Substring(0, 8);
        var info = PowerShell("try { Checkpoint-Computer -Description '" + title + "' -RestorePointType MODIFY_SETTINGS; " +
            "if (-not (Get-ComputerRestorePoint | Where-Object Description -eq '" + title + "')) { exit 3 }; exit 0 } " +
            "catch { exit 2 }");
        info.UseShellExecute = true;
        info.Verb = "runas";
        info.WindowStyle = ProcessWindowStyle.Hidden;
        using var process = Process.Start(info) ?? throw new InvalidOperationException("System Restore could not start.");
        await Task.Run(() => process.WaitForExit()).ConfigureAwait(false);
        if (process.ExitCode != 0)
            throw new InvalidOperationException("Windows could not create a restore point. Check that System Protection is enabled for the system drive and that Windows has not already created a recent point.");
    }

    public static string[] NetworkSummary()
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(n => (Name: n.Name, Props: n.GetIPProperties(), Speed: n.Speed))
            .Where(n => n.Props.GatewayAddresses.Count > 0 || n.Props.DnsAddresses.Count > 0)
            .Select(n => n.Name + (n.Speed > 0 ? " · " + (n.Speed / 1_000_000) + " Mbps link" : "") +
                "\nDNS  " + (n.Props.DnsAddresses.Count == 0 ? "Unavailable" : string.Join(", ", n.Props.DnsAddresses)))
            .ToArray();
    }

    public static async Task<string> PingHost(string input)
    {
        if (input.Length > 253 || Uri.CheckHostName(input) == UriHostNameType.Unknown)
            throw new ArgumentException("Enter an IP address or a hostname such as example.com.");
        IPAddress address;
        if (IPAddress.TryParse(input, out var ip))
            address = ip;
        else
        {
            var lookup = Dns.GetHostAddressesAsync(input);
            if (await Task.WhenAny(lookup, Task.Delay(5000)).ConfigureAwait(false) != lookup)
            {
                _ = lookup.ContinueWith(task => { _ = task.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                throw new TimeoutException("DNS lookup timed out.");
            }
            var addresses = await lookup.ConfigureAwait(false);
            address = addresses.FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                ?? addresses.FirstOrDefault()
                ?? throw new InvalidOperationException("DNS did not return an IP address.");
        }

        var times = new List<long>();
        using var ping = new Ping();
        for (int i = 0; i < 4; i++)
        {
            var reply = await ping.SendPingAsync(address, 1200).ConfigureAwait(false);
            if (reply.Status == IPStatus.Success) times.Add(reply.RoundtripTime);
        }
        if (times.Count == 0) return address + " · no replies in 4 attempts. The host may block ICMP.";
        return $"{address} · {times.Count}/4 replies · {times.Average():0.#} ms average · {times.Min()}–{times.Max()} ms";
    }
}

internal sealed class TempScan
{
    public readonly List<TempEntry> Files = new();
    public long Bytes { get; private set; }
    public string Folder { get; }
    private readonly DateTime cutoff;
    internal sealed class TempEntry
    {
        public TempEntry(FileInfo file, DateTime written, long size) { File = file; Written = written; Size = size; }
        public FileInfo File { get; }
        public DateTime Written { get; }
        public long Size { get; }
    }

    public TempScan()
    {
        Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp");
        cutoff = DateTime.UtcNow.AddDays(-7);
        if (!Directory.Exists(Folder)) return;
        CheckFolder();
        foreach (var file in new DirectoryInfo(Folder).EnumerateFiles())
        {
            try
            {
                if (!Eligible(file)) continue;
                long size = file.Length;
                Files.Add(new TempEntry(file, file.LastWriteTimeUtc, size));
                Bytes += size;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private void CheckFolder()
    {
        if ((File.GetAttributes(Folder) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("The user Temp folder is redirected through a junction or symbolic link.");
    }

    private bool Eligible(FileInfo f) =>
        (f.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) == 0 && f.LastWriteTimeUtc < cutoff;

    public string Delete()
    {
        if (!Directory.Exists(Folder)) return "The scanned Temp folder is no longer available";
        CheckFolder();
        int removed = 0, skipped = 0;
        long size = 0;
        foreach (var item in Files)
        {
            try
            {
                var file = item.File;
                file.Refresh();
                if (!file.Exists || !Eligible(file) || file.LastWriteTimeUtc != item.Written || file.Length != item.Size)
                {
                    skipped++;
                    continue;
                }
                file.Delete();
                size += item.Size;
                removed++;
            }
            catch (IOException) { skipped++; }
            catch (UnauthorizedAccessException) { skipped++; }
        }
        return $"{removed} files removed ({size / 1_048_576d:0.#} MB) · {skipped} skipped";
    }
}
