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
        return rows.GroupBy(r => (r.Hive == RegistryHive.CurrentUser ? r.Scope + "|" + r.Key : r.Id) + "|" + r.Name + "|" + r.Version + "|" + r.Command + "|" + r.Location + "|" + r.Publisher, StringComparer.OrdinalIgnoreCase)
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
            args = Regex.Replace(args, @"^\s*[-/][iI](?=\s*\{)", "/X");
            if (!Regex.IsMatch(args, @"^\s*[-/]x\s*\{[0-9a-f-]{36}\}(?:\s|$)", RegexOptions.IgnoreCase))
                throw new InvalidOperationException("MSI registration does not identify a product uninstall. Use Windows Installed Apps.");
            if (quiet && string.IsNullOrWhiteSpace(app.Quiet)) args += " /qn /norestart";
        }
        if (string.Equals(exe, "rundll32.exe", StringComparison.OrdinalIgnoreCase)) exe = System.IO.Path.Combine(Environment.SystemDirectory, exe);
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
    private int desktopPage;
    private readonly Dictionary<string,System.Windows.Media.ImageSource?> desktopIconCache=new(StringComparer.OrdinalIgnoreCase);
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

    private System.Windows.Media.ImageSource? DesktopIcon(DesktopProgram app)
    {
        string key=app.Id+"|"+app.Icon+"|"+app.Command;
        if(!desktopIconCache.TryGetValue(key,out var icon))
        {
            icon=AppIcons.IconSpec(app.Icon)??AppIcons.FileIcon(AppIcons.CommandPath(app.Command));
            if(desktopIconCache.Count>=256)desktopIconCache.Clear();
            desktopIconCache[key]=icon;
        }
        return icon;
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
        var previous=ButtonOf("Previous",null);var next=ButtonOf("Next",null);
        var range=Text("",12,"Muted");range.VerticalAlignment=VerticalAlignment.Center;
        var pager=Split(range,Buttons(previous,next));
        var search = SearchField(SearchBox("Search desktop programs", desktopQuery, value => { desktopQuery = value; desktopPage=0; Draw(); }), "Search desktop programs");
        Page.Children.Add(Split(ButtonOf("Open Windows Installed Apps", () => Open("ms-settings:appsfeatures")), search));
        Page.Children.Add(list);
        Page.Children.Add(pager);
        previous.Click+=(_,_)=>{desktopPage--;Draw();Scroll.ScrollToTop();};
        next.Click+=(_,_)=>{desktopPage++;Draw();Scroll.ScrollToTop();};
        Draw();

        void Draw()
        {
            list.Children.Clear();
            const int pageSize=20;
            var matches=desktopApps.Where(x => Contains(x.Name + " " + x.Publisher + " " + x.Version, desktopQuery)).ToArray();
            desktopPage=Math.Max(0,Math.Min(desktopPage,(matches.Length-1)/pageSize));
            int start=desktopPage*pageSize;
            range.Text=matches.Length==0?"":$"{start+1}–{Math.Min(start+pageSize,matches.Length)} of {matches.Length} programs";
            previous.IsEnabled=desktopPage>0;next.IsEnabled=start+pageSize<matches.Length;
            pager.Visibility=matches.Length>pageSize?Visibility.Visible:Visibility.Collapsed;
            foreach (var app in matches.Skip(start).Take(pageSize))
            {
                var remove = ButtonOf("Uninstall…", () =>
                {
                    if (!IsKept(app.Id)) BeginUninstaller(app);
                });
                remove.IsEnabled = !app.NoRemove && !IsKept(app.Id);
                DebloatRow(list, app.Name, app.Publisher + "  " + app.Version, app.Scope + (app.Protected ? " · Managed by Windows" : ""), Buttons(KeepButton(app.Id), remove), icon: DesktopIcon(app), fallback: "box");
            }
            if (list.Children.Count == 0) Notice("No programs match.", parent: list);
        }
    }
}
