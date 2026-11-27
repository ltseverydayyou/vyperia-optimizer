using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Vyperia.Optimizer;

internal sealed class DesktopProgram
{
    public string Id = "", Name = "", Publisher = "", Version = "", Command = "", Scope = "";
    public string Location = "", Icon = "", Quiet = "", Key = "";
    public RegistryHive Hive;
    public RegistryView View;
    public bool Protected, NoRemove, Msi;
}

internal static class DesktopPrograms
{
    public static DesktopProgram[] Scan()
    {
        var rows = new List<DesktopProgram>();
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            if (key is null) continue;
            foreach (var id in key.GetSubKeyNames())
            {
                using var app = key.OpenSubKey(id);
                if (app is null || Convert.ToString(app.GetValue("DisplayName")) is not string name || string.IsNullOrWhiteSpace(name)) continue;
                if (Convert.ToString(app.GetValue("SystemComponent")) == "1" || app.GetValue("ParentKeyName") != null) continue;
                string command = Convert.ToString(app.GetValue("UninstallString")) ?? "";
                rows.Add(new DesktopProgram {
                    Id = "desktop:" + hive + ":" + view + ":" + id, Name = name,
                    Publisher = Convert.ToString(app.GetValue("Publisher")) ?? "",
                    Version = Convert.ToString(app.GetValue("DisplayVersion")) ?? "",
                    Location = Convert.ToString(app.GetValue("InstallLocation")) ?? "",
                    Icon = Convert.ToString(app.GetValue("DisplayIcon")) ?? "",
                    Quiet = Convert.ToString(app.GetValue("QuietUninstallString")) ?? "", Key = id, Hive = hive, View = view,
                    NoRemove = Convert.ToString(app.GetValue("NoRemove")) == "1", Msi = Convert.ToString(app.GetValue("WindowsInstaller")) == "1",
                    Command = command, Scope = hive == RegistryHive.CurrentUser ? "Current user" : "All users",
                    Protected = Convert.ToString(app.GetValue("NoRemove")) == "1" || string.IsNullOrWhiteSpace(command)
                });
            }
        }
        return rows.GroupBy(r => r.Scope + "|" + r.Name + "|" + r.Version + "|" + r.Command, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First()).OrderBy(r => r.Name).ToArray();
    }

    public static async Task<int> Launch(DesktopProgram selected, bool quiet)
    {
        var app = Scan().FirstOrDefault(r => r.Id == selected.Id && r.Command == selected.Command);
        if (app is null || app.Protected) throw new InvalidOperationException("The registered uninstaller changed or is unavailable. Refresh first.");
        string cmd = Environment.ExpandEnvironmentVariables((quiet && !string.IsNullOrWhiteSpace(app.Quiet) ? app.Quiet : app.Command).Trim());
        var match = Regex.Match(cmd, "^\\s*(?:\"(?<exe>[^\"]+)\"|(?<exe>.+?\\.exe))(?<args>\\s.*)?$", RegexOptions.IgnoreCase);
        if (!match.Success) throw new InvalidOperationException("Use Windows Installed Apps for this uninstaller.");
        string exe = match.Groups["exe"].Value;
        string args = match.Groups["args"].Value.Trim();
        if (string.Equals(System.IO.Path.GetFileName(exe), "msiexec.exe", StringComparison.OrdinalIgnoreCase))
        {
            exe = System.IO.Path.Combine(Environment.SystemDirectory, "msiexec.exe");
            args = Regex.Replace(args, @"^/[iI](?=\s*\{)", "/X");
            if (quiet && string.IsNullOrWhiteSpace(app.Quiet)) args += " /qn /norestart";
        }
        if (!System.IO.Path.IsPathRooted(exe) || !System.IO.File.Exists(exe))
            throw new InvalidOperationException("The registered executable could not be verified. Use Windows Installed Apps.");
        using var process = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(exe) })
            ?? throw new InvalidOperationException("Windows did not start the uninstaller.");
        return await Task.Run(() => { process.WaitForExit(); return process.ExitCode; });
    }
}

public partial class MainWindow
{
    private DesktopProgram[] desktopApps = Array.Empty<DesktopProgram>();
    private bool scannedDesktop;
    private string? desktopError;
    private string desktopQuery = "";
    private DesktopProgram? uninstallApp;
    private bool IsKept(string id) => prefs.KeptApps.Contains(id, StringComparer.OrdinalIgnoreCase);

    private Button KeepButton(string id) => ButtonOf(IsKept(id) ? "Kept · Undo" : "Keep", () =>
    {
        SavePreferences(p => p.KeptApps = IsKept(id)
            ? p.KeptApps.Where(x => !x.Equals(id, StringComparison.OrdinalIgnoreCase)).ToList()
            : p.KeptApps.Concat(new[] { id }).ToList());
    }, "Quiet");

    private FrameworkElement KeepControls(string id, CheckBox pick)
    {
        pick.IsEnabled = pick.IsEnabled && !IsKept(id);
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(KeepButton(id));
        pick.Margin = new Thickness(8, 0, 0, 0);
        panel.Children.Add(pick);
        return panel;
    }

    private void ShowDesktopPrograms()
    {
        if (!scannedDesktop || desktopError is not null)
        {
            Notice(desktopError ?? "Reading registered desktop programs…", desktopError is null ? "Muted" : "Danger");
            return;
        }
        if (uninstallApp is not null) { ShowUninstaller(); return; }
        var backupRoot = System.IO.Path.Combine(Recovery.DefaultFolder, "UninstallBackups");
        if (System.IO.Directory.Exists(backupRoot)) Page.Children.Add(ButtonOf("Open uninstaller backups", () => Open(backupRoot), "Quiet"));
        Notice("Uninstall desktop apps and review leftover files and registry entries with the built-in Vyperia Uninstaller.");
        var list = new StackPanel();
        var search = SearchField(SearchBox("Search desktop programs", desktopQuery, value => { desktopQuery = value; Draw(); }), "Search desktop programs");
        Page.Children.Add(Split(ButtonOf("Open Windows Installed Apps", () => Open("ms-settings:appsfeatures")), search));
        Page.Children.Add(list);
        Draw();

        void Draw()
        {
            list.Children.Clear();
            foreach (var app in desktopApps.Where(x => Contains(x.Name + " " + x.Publisher + " " + x.Version, desktopQuery)))
            {
                var remove = ButtonOf("Uninstall…", () =>
                {
                    if (!IsKept(app.Id)) BeginUninstaller(app);
                });
                remove.IsEnabled = !app.NoRemove && !IsKept(app.Id);
                DebloatRow(list, app.Name, app.Publisher + "  " + app.Version, app.Scope + (app.Protected ? " · Managed by Windows" : ""), Buttons(KeepButton(app.Id), remove), fallback: "box");
            }
            if (list.Children.Count == 0) Notice("No programs match.", parent: list);
        }
    }
}
