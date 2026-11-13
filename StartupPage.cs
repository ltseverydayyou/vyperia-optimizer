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
    private string startupQuery = "";
    private string startupSource = "All sources";
    private string startupStatus = "Any status";
    private bool startupDescending;
    private readonly HashSet<string> startupPicks = new(StringComparer.OrdinalIgnoreCase);

    private void ShowStartup()
    {
        Heading("Startup apps", "See what Windows launches at sign-in. Disable an item or back up and remove its registration.");
        if (state.StartupError is string error) Notice(error, "Danger");
        if (state.RecoveryError is string problem) Notice(problem, "Danger");
        var list = new StackPanel();
        var summary = Text("", 12, "Muted");
        summary.VerticalAlignment = VerticalAlignment.Center;
        var all = ButtonOf("Select matches", null);
        var remove = ButtonOf("Remove selected", () => _ = RemoveStartup(state.StartupItems
            .Where(item => startupPicks.Contains(item.Removal.Id) && CanRemoveStartup(item)).ToArray()), "Primary");
        all.Click += (_, _) =>
        {
            foreach (var item in Matches().Where(CanRemoveStartup)) startupPicks.Add(item.Removal.Id);
            Draw();
        };
        var sources = Choice(new[] { "All sources" }.Concat(state.StartupItems.Select(x => x.Source).Distinct()), startupSource, "Startup source");
        var status = Choice(new[] { "Any status", "Enabled", "Disabled", "Unknown", "Removed" }, startupStatus, "Startup status");
        var filters = Buttons(ButtonOf(startupDescending ? "Name ↓" : "Name ↑", () => { startupDescending = !startupDescending; Render(); }),
            ButtonOf("Refresh", () => _ = Refresh()));
        foreach (var control in new[] { sources, status })
        {
            control.Margin = new Thickness(0, 0, 8, 6);
            filters.Children.Insert(0, control);
        }
        var queryBox = SearchField(SearchBox("Search startup apps", startupQuery, query => { startupQuery = query; Draw(); }), "Search startup apps");
        Page.Children.Add(Split(filters, queryBox));
        sources.SelectionChanged += (_, _) => { startupSource = (string)sources.SelectedItem; Draw(); };
        status.SelectionChanged += (_, _) => { startupStatus = (string)status.SelectedItem; Draw(); };
        Page.Children.Add(Buttons(ButtonOf("Back up startup states", ExportStartup),
            ButtonOf("Import startup states", ImportStartup),
            ButtonOf("Recovery", () => Go(RecoveryPage)),
            ButtonOf("Windows Startup Apps", () => Open("ms-settings:startupapps"))));
        Full(Split(summary, Buttons(all, ButtonOf("Clear selection", () => { startupPicks.Clear(); Draw(); }), remove)));
        Page.Children.Add(list);
        startupPicks.RemoveWhere(id => !state.StartupItems.Any(item => item.Removal.Id == id && CanRemoveStartup(item)));
        Draw();

        IEnumerable<StartupEntry> Matches()
        {
            var matches = state.StartupItems.Where(item =>
                (startupSource == "All sources" || item.Source == startupSource) &&
                (startupStatus == "Any status" || StartupStatus(item) == startupStatus) &&
                Contains(item.Name + " " + item.Command, startupQuery));
            return startupDescending ? matches.Reverse() : matches;
        }

        void Draw()
        {
            list.Children.Clear();
            all.IsEnabled = false;
            foreach (var item in Matches())
            {
                bool present = item.Approval is not null;
                var actions = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                if (present && item.Editable && state.RecoveryError is null && item.CurrentApproval is SavedValue current)
                {
                    var toggle = ButtonOf(item.Enabled ? "Disable" : "Enable", () =>
                        _ = ChangeChecked(new[] { (item.Approval!, StartupTools.State(!item.Enabled, current), (SavedValue?)current) },
                            "Updating startup state…"));
                    toggle.IsEnabled = !item.Approval!.NeedsAdmin || admin;
                    toggle.Margin = new Thickness(0, 0, 7, 0);
                    actions.Children.Add(toggle);
                }
                else if (state.Journal.Get(item.Removal.Id) is Backup backup)
                {
                    var restore = ButtonOf("Restore entry", () =>
                    {
                        if (Confirm("Restore startup entry?", "The app will be registered to start when you sign in.",
                            new[] { item.Name }, "Restore", "timer")) _ = RestoreSettings(new[] { backup });
                    });
                    restore.IsEnabled = !item.Removal.NeedsAdmin || admin;
                    actions.Children.Add(restore);
                }
                if (item.Path is string path && File.Exists(path))
                    actions.Children.Add(ButtonOf("Open location", () => Open("explorer.exe", "/select,\"" + path + "\""), "Quiet"));
                if (CanRemoveStartup(item))
                {
                    all.IsEnabled = true;
                    var pick = DebloatCheck(item.Name, startupPicks.Contains(item.Removal.Id), chosen =>
                    {
                        if (chosen) startupPicks.Add(item.Removal.Id);
                        else startupPicks.Remove(item.Removal.Id);
                        UpdateSummary();
                    }, "Select");
                    pick.Margin = new Thickness(6, 0, 1, 0);
                    actions.Children.Add(pick);
                }
                var row = new DockPanel();
                var icon = AppMark(item.Icon, "box");
                DockPanel.SetDock(icon, Dock.Left);
                row.Children.Add(icon);
                var info = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
                info.Children.Add(Text(item.Name.Length == 0 ? "(Default)" : item.Name, 14, bold: true));
                var value = Text(item.Command ?? "", 11.5, "Muted");
                value.ToolTip = item.Command;
                value.TextTrimming = TextTrimming.CharacterEllipsis;
                value.TextWrapping = TextWrapping.NoWrap;
                info.Children.Add(value);
                info.Children.Add(Text(item.Source + "  ·  " + StartupStatus(item), 11, "Accent"));
                row.Children.Add(info);
                var card = Shell(Split(row, actions), inset: 12);
                card.Margin = new Thickness(0, 0, 0, 8);
                list.Children.Add(card);
            }
            if (list.Children.Count == 0) Notice(state.Ready ? "No startup entries match these filters." : "Reading startup entries…", parent: list);
            if (!admin && state.StartupItems.Any(i => i.Removal.NeedsAdmin))
                list.Children.Add(ButtonOf("Reopen as administrator", () => ReopenAdmin("--startup-page")));
            UpdateSummary();
        }

        void UpdateSummary()
        {
            summary.Text = $"{state.StartupItems.Length} entries  ·  {startupPicks.Count} selected";
            remove.IsEnabled = startupPicks.Count > 0;
        }
    }

    private static string StartupStatus(StartupEntry item) => item.Approval is null ? "Removed" : !item.Editable ? "Unknown" : item.Enabled ? "Enabled" : "Disabled";

    private bool CanRemoveStartup(StartupEntry item) => item.Approval is not null && state.RecoveryError is null &&
        (!item.Removal.NeedsAdmin || admin) && (item.Source.EndsWith("folder", StringComparison.Ordinal) ?
            item.CurrentCommand.Kind == "binary" : item.CurrentCommand.Kind is "string" or "expand");

    private async Task RemoveStartup(StartupEntry[] picks)
    {
        if (picks.Length == 0 || !Confirm("Remove startup entries?", "Vyperia will save the original entries in Recovery. The apps remain installed.",
            picks.Select(item => item.Name), "Remove entries", "timer")) return;
        await ChangeChecked(picks.Select(item => (item.Removal, SavedValue.Missing, (SavedValue?)item.CurrentCommand)).ToArray(), "Backing up and removing startup entries…");
    }

    private void ExportStartup()
    {
        var dialog = new SaveFileDialog { FileName = "Vyperia-Startup.json", Filter = "Startup backup|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        _ = Run(() => Task.Run(() =>
        {
            StartupBackup.Export(dialog.FileName, state.StartupItems);
            return "Startup states backed up";
        }), "Backing up startup states…", render: false);
    }

    private void ImportStartup()
    {
        var dialog = new OpenFileDialog { Filter = "Startup backup|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            using var input = File.OpenRead(dialog.FileName);
            if (input.Length > 2 * 1024 * 1024) throw new IOException("The startup backup file is too large.");
            var backup = WindowsTools.ReadJson<StartupBackup[]>(input);
            var changes = state.StartupItems.Select(item => (Item: item, Saved: backup.FirstOrDefault(row =>
                row.Id == item.Removal.Id && row.Command == item.Command)))
                .Where(row => row.Item.Approval is not null && row.Item.CurrentApproval is not null && row.Item.Editable &&
                    (!row.Item.Approval.NeedsAdmin || admin) && row.Saved is not null && row.Saved.Enabled != row.Item.Enabled).ToArray();
            if (changes.Length == 0) { Status("No matching startup states need to change."); return; }
            if (!Confirm("Restore startup states?", "Vyperia will update the enabled status of matching startup entries.",
                changes.Select(row => row.Item.Name + (row.Saved!.Enabled ? " · Enable" : " · Disable")), "Restore states", "timer")) return;
            _ = ChangeChecked(changes.Select(row => (row.Item.Approval!,
                StartupTools.State(row.Saved!.Enabled, row.Item.CurrentApproval!), row.Item.CurrentApproval)).ToArray(), "Restoring startup states…");
        }
        catch (Exception error)
        {
            Confirm("Could not read startup backup", error.Message, Array.Empty<string>(), "Close", "error", single: true);
        }
    }

    private static ComboBox Choice<T>(IEnumerable<T> items, T selected, string label, double width = 150)
    {
        var choice = new ComboBox { ItemsSource = items.ToArray(), SelectedItem = selected, Width = width };
        AutomationProperties.SetName(choice, label);
        if (choice.SelectedIndex < 0 && choice.Items.Count > 0) choice.SelectedIndex = 0;
        return choice;
    }
}
