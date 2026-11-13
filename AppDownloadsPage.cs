using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Vyperia.Optimizer;

public partial class MainWindow
{
    private readonly HashSet<DownloadApp> downloads = new();
    private Dictionary<string, System.Windows.Media.ImageSource?>? downloadIcons;
    private string downloadQuery = "";
    private string downloadGroup = "All categories";
    private string architecture = "Automatic";
    private string downloadFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Vyperia");
    private string downloadResults = "";

    private void ShowDownloads()
    {
        Heading("App downloader", "Use Windows Package Manager to download installers or install apps from its community catalog.");
        var list = new StackPanel();
        var group = Choice(new[] { "All categories" }.Concat(AppDownloads.Apps.Select(app => app.Group).Distinct()),
            downloadGroup, "Download category", 205);
        group.HorizontalAlignment = HorizontalAlignment.Left;
        var filterRow = new StackPanel();
        Page.Children.Add(filterRow);

        var panel = new StackPanel { Margin = new Thickness(0, 3, 0, 0) };
        var folder = ToolField(panel, "Download folder", downloadFolder, value => downloadFolder = value);
        panel.Children.Add(Buttons(ButtonOf("Choose folder", () =>
        {
            using var picker = new System.Windows.Forms.FolderBrowserDialog { Description = "Choose the installer download folder" };
            if (picker.ShowDialog() == System.Windows.Forms.DialogResult.OK) folder.Text = picker.SelectedPath;
        }), ButtonOf("Open folder", () =>
        {
            if (Directory.Exists(downloadFolder)) Open(downloadFolder);
            else Status("Downloads will create this folder.");
        })));
        var arch = Choice(AppDownloads.Choices, architecture, "Installer architecture");
        arch.SelectionChanged += (_, _) => architecture = (string)arch.SelectedItem;
        var settings = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 5) };
        var title = Text("Architecture", 12, "Muted");
        title.VerticalAlignment = VerticalAlignment.Center;
        title.Margin = new Thickness(0, 0, 8, 0);
        settings.Children.Add(title);
        settings.Children.Add(arch);
        panel.Children.Add(settings);
        var download = ButtonOf("Download selected", () => _ = Download(false), "Primary");
        var install = ButtonOf("Install selected", () => _ = Download(true));
        var count = Text("", 12, "Accent");
        panel.Children.Add(Buttons(download, install, ButtonOf("Refresh app source", () => _ = Run(async () =>
        {
            await AppDownloads.UpdateSource();
            return "WinGet source refreshed";
        }, "Refreshing WinGet…")), ButtonOf("Get WinGet", () => Open("ms-windows-store://pdp/?productid=9NBLGGH4NNS1"))));
        panel.Children.Add(count);
        Full(panel);
        if (downloadResults.Length != 0)
            Full(ReportBox("Last app batch results", downloadResults));
        var select = ButtonOf("Select matches", null);
        select.Click += (_, _) => { downloads.UnionWith(Matches()); Draw(); };
        group.SelectionChanged += (_, _) => { downloadGroup = (string)group.SelectedItem; Draw(); };
        var search = SearchField(SearchBox("Search apps to download", downloadQuery, value => { downloadQuery = value; Draw(); }), "Search apps");
        filterRow.Children.Add(Split(group, search));
        Page.Children.Add(Buttons(select, ButtonOf("Clear selection", () => { downloads.Clear(); Draw(); })));
        Page.Children.Add(list);
        Draw();

        IEnumerable<DownloadApp> Matches() => AppDownloads.Apps.Where(app =>
            (downloadGroup == "All categories" || downloadGroup == app.Group) && Contains(app.Name + " " + app.Id, downloadQuery));

        void Draw()
        {
            list.Children.Clear();
            foreach (var matches in Matches().GroupBy(app => app.Group))
            {
                var header = Text(matches.Key, 16, bold: true);
                header.Margin = new Thickness(0, 10, 0, 7);
                list.Children.Add(header);
                var cards = new System.Windows.Controls.Primitives.UniformGrid
                { Columns = 2, Margin = new Thickness(-6, 0, -6, 0) };
                list.Children.Add(cards);
                foreach (var app in matches)
                {
                    var row = new DockPanel();
                    System.Windows.Media.ImageSource? icon = null;
                    downloadIcons?.TryGetValue(app.Id, out icon);
                    var mark = AppMark(icon, app.Group == "Gaming" ? "game" : "download");
                    DockPanel.SetDock(mark, Dock.Left);
                    row.Children.Add(mark);
                    var box = DebloatCheck(app.Name, downloads.Contains(app), value =>
                    {
                        if (value) downloads.Add(app); else downloads.Remove(app);
                        Update();
                    }, app.Name);
                    box.ToolTip = app.Id;
                    row.Children.Add(box);
                    Card(cards, row, 10);
                }
            }
            if (list.Children.Count == 0) Notice("No apps match this search.", parent: list);
            select.IsEnabled = list.Children.Count > 0 && Matches().Any();
            Update();
        }

        void Update()
        {
            count.Text = $"{downloads.Count} selected · {AppDownloads.Apps.Length} catalog apps";
            download.IsEnabled = install.IsEnabled = downloads.Count > 0;
        }
    }

    private async Task Download(bool install)
    {
        var items = AppDownloads.Apps.Where(downloads.Contains).ToArray();
        string? destination = install ? null : downloadFolder;
        if (items.Length == 0 || !Confirm(install ? "Install selected apps?" : "Download selected installers?",
            install ? "WinGet will install the selected apps. Some installers may ask for permission or restart Windows." :
            "WinGet will save the selected installers to " + destination + ".",
            items.Select(item => item.Name), install ? "Install" : "Download", "download")) return;

        await Run(async () =>
        {
            var result = new List<string>();
            int successes = 0;
            for (int i = 0; i < items.Length; i++)
            {
                var app = items[i];
                Status($"{(install ? "Installing" : "Downloading")} {app.Name} ({i + 1}/{items.Length})…");
                try
                {
                    await AppDownloads.Execute(app, architecture, destination);
                    successes++;
                    result.Add(app.Name + " · " + (install ? "Install completed" : "Downloaded"));
                }
                catch (Win32Exception error) when (error.NativeErrorCode == 2)
                {
                    result.Add("WinGet is unavailable. Install or update Microsoft App Installer, then try again.");
                    break;
                }
                catch (Exception error) { result.Add(app.Name + " · " + error.Message); }
            }
            downloadResults = string.Join(Environment.NewLine + Environment.NewLine, result);
            if (install && successes > 0) downloadIcons = await Task.Run(AppDownloads.InstalledIcons);
            return $"{successes} of {items.Length} apps processed";
        }, install ? "Installing apps…" : "Downloading installers…");
    }
}
