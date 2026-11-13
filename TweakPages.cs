using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Vyperia.Optimizer;

public partial class MainWindow
{
    private void ShowOverview()
    {
        var banner = new Grid { MinHeight = 139 };
        banner.ColumnDefinitions.Add(new ColumnDefinition());
        banner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var art = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 0,0 L 43,0 L 94,105 L 143,0 L 188,0 L 94,183 Z M 119,151 L 183,28 L 208,28 L 136,166 Z"),
            Width = 174, Height = 141, Stretch = Stretch.Uniform, Fill = ColorOf("Accent"),
            Opacity = .11, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 127, 0), IsHitTestVisible = false
        };
        Grid.SetColumnSpan(art, 2);
        banner.Children.Add(art);
        var bannerText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(22, 11, 14, 11) };
        var title = Text("Windows optimization", 35, bold: true);
        title.Margin = new Thickness(0, 0, 0, 10);
        bannerText.Children.Add(title);
        var info = Body("Tune Windows for gaming, remove bundled apps, and manage what runs at startup.");
        info.MaxWidth = 450;
        info.HorizontalAlignment = HorizontalAlignment.Left;
        bannerText.Children.Add(info);
        banner.Children.Add(bannerText);

        var action = ButtonOf("Browse tweaks  →", () => Go(Tweaks), "Primary");
        action.Padding = new Thickness(15, 0, 15, 0);
        action.MinHeight = 39;
        action.Margin = new Thickness(0, 0, 15, 0);
        action.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(action, 1);
        banner.Children.Add(action);

        var hero = Shell(banner, inset: 14);
        hero.Background = new LinearGradientBrush(((SolidColorBrush)ColorOf("AccentSoft")).Color,
            ((SolidColorBrush)ColorOf("Panel")).Color, 17);
        hero.BorderBrush = ColorOf("AccentBorder");
        hero.Margin = new Thickness(0, 0, 0, 14);
        Page.Children.Add(hero);

        var stats = Cards();
        int active = Supported.Count(Active);
        Metric(stats, "bolt", "Power plan", state.Ready ? state.PlanName : "Reading…",
            state.Ready ? "Active Windows power plan" : "Checking the current plan");
        var memory = state.Memory;
        Metric(stats, "memory", "Memory", memory.Total == 0 ? "Unavailable" : $"{memory.Load}% in use",
            memory.Total == 0 ? "Physical memory" :
            $"{(memory.Total - memory.Available) / 1073741824d:0.0} of {memory.Total / 1073741824d:0.#} GB");
        Metric(stats, "sliders", "Active tweaks", state.Ready ? active.ToString() : "Reading…",
            $"{state.Journal.Backups.Count} recovery backups");

        SectionTitle("Presets", "All tweaks", () => Go(Tweaks));
        var presets = Cards();
        foreach (var preset in Catalog.Presets)
        {
            var content = new StackPanel();
            content.Children.Add(Glyph(preset.Icon));
            var name = Text(preset.Name, 16, bold: true);
            name.Margin = new Thickness(0, 11, 0, 5);
            content.Children.Add(name);
            var desc = Body(preset.Description);
            desc.MinHeight = 43;
            content.Children.Add(desc);
            var preview = ButtonOf("Review preset  →", () =>
            {
                foreach (var tweak in Supported.Where(t => preset.Ids.Contains(t.Setting.Id) && !t.Deliberate && CanStage(t)))
                    staged.Add(tweak.Setting.Id);
                filter = "All tweaks";
                tweakStatus = "Any status";
                tweakPage = 0;
                query = "";
                Go(Tweaks);
                if (staged.Count > 0) ReviewTweaks();
                else Status("This preset already matches your Windows settings.");
            }, "Quiet");
            AutomationProperties.SetName(preview, "Review " + preset.Name + " preset");
            preview.Margin = new Thickness(-9, 7, 0, -5);
            preview.HorizontalAlignment = HorizontalAlignment.Left;
            content.Children.Add(preview);
            Card(presets, content);
        }

        SectionTitle("Storage cleanup");
        var storage = new StackPanel();
        storage.Children.Add(Body(scan is null
            ? "Scan your Temp folder for loose files that have been idle for at least seven days."
            : $"{scan.Files.Count} eligible files · {scan.Bytes / 1_048_576d:0.##} MB in your Temp folder."));
        var buttons = Buttons(ButtonOf(scan is null ? "Scan temporary files" : "Rescan", () => _ = ScanTemp()),
            ButtonOf("Storage Sense", () => Open("ms-settings:storagepolicies")));
        if (scan?.Files.Count > 0) buttons.Children.Insert(1, ButtonOf("Delete scanned files", () => _ = DeleteTemp(), "Primary"));
        buttons.Margin = new Thickness(0, 11, 0, -5);
        storage.Children.Add(buttons);
        Full(storage);
        var bin = new StackPanel();
        bin.Children.Add(Text("Recycle Bin", 16, bold: true));
        var binInfo = Body(recycle is RecycleBin.Info details
            ? $"{details.Items} deleted items · {details.Bytes / 1048576d:0.#} MB"
            : "Check the Recycle Bin before deleting its contents permanently.");
        binInfo.Margin = new Thickness(0, 5, 0, 9);
        bin.Children.Add(binInfo);
        var scanBin = ButtonOf("Scan Recycle Bin", () => _ = ScanRecycleBin());
        var buttonsBin = Buttons(scanBin, ButtonOf("Open Recycle Bin", () => Open("shell:RecycleBinFolder")));
        if (recycle is RecycleBin.Info found && found.Items > 0)
            buttonsBin.Children.Add(ButtonOf("Empty Recycle Bin", () => _ = EmptyRecycleBin()));
        bin.Children.Add(buttonsBin);
        Full(bin);
        if (state.RecoveryError is string err) Notice(err, "Danger");
    }

    private RecycleBin.Info? recycle;

    private Task ScanRecycleBin() => Run(async () =>
    {
        recycle = await Task.Run(RecycleBin.Read);
        return $"{recycle.Value.Items} items in the Recycle Bin";
    }, "Reading Recycle Bin…");

    private Task EmptyRecycleBin()
    {
        if (!Confirm("Empty the Recycle Bin?", "Windows will permanently delete the items in this account’s Recycle Bin.",
            Array.Empty<string>(), "Empty Recycle Bin", "disk")) return Task.CompletedTask;
        return Run(async () =>
        {
            await Task.Run(RecycleBin.Empty);
            recycle = await Task.Run(RecycleBin.Read);
            return "Recycle Bin emptied" + await LogAndRead("Emptied Recycle Bin", "Deleted the recycled items");
        }, "Emptying Recycle Bin…");
    }

    private void Metric(Panel grid, string icon, string title, string value, string detail)
    {
        var body = new StackPanel();
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Glyph(icon, 28));
        var label = Text(title, 12, "Muted");
        label.Margin = new Thickness(8, 0, 0, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(label);
        body.Children.Add(row);
        var val = Text(value, value.Length > 21 ? 17 : 23, bold: true);
        val.Margin = new Thickness(0, 9, 0, 3);
        body.Children.Add(val);
        body.Children.Add(Text(detail, 11.5, "Muted"));
        Card(grid, body, 14);
    }

    private Task ScanTemp() => Run(async () =>
    {
        scan = await Task.Run(() => new TempScan());
        return $"{scan.Files.Count} eligible temporary files found";
    }, "Scanning your Temp folder…");

    private Task DeleteTemp()
    {
        var target = scan;
        if (target is null || !Confirm("Delete temporary files?",
            "Vyperia will permanently delete the scanned files that are still eligible. This cannot be undone.",
            new[] { target.Folder, $"{target.Files.Count} files · {target.Bytes / 1_048_576d:0.##} MB" },
            "Delete files", "disk")) return Task.CompletedTask;
        return Run(async () =>
        {
            string result = await Task.Run(target.Delete);
            scan = await Task.Run(() => new TempScan());
            return result + await LogAndRead("Cleaned temporary files", result);
        }, "Deleting scanned files…");
    }

    private bool CanStage(Tweak tweak) => (!tweak.Setting.NeedsAdmin || admin) &&
        !IsStricterDiagnosticSetting(tweak) && state.Values.TryGetValue(tweak.Setting.Id, out var value) &&
        !value.Equals(tweak.Target) && state.Journal.Get(tweak.Setting.Id) is null;

    private bool IsStricterDiagnosticSetting(Tweak tweak) => tweak.Setting.Id == "diagnostic-optional" &&
        state.Values.TryGetValue(tweak.Setting.Id, out var value) && value.Equals(SavedValue.Number(0));

    private string tweakStatus = "Any status";
    private int tweakPage;

    private void ShowTweaks()
    {
        staged.RemoveWhere(id => !Supported.Any(t => t.Setting.Id == id && CanStage(t)));
        Heading("Tune Windows", "Choose the settings you want to change. Review the list before applying it.");
        if (state.RecoveryError is string err) Notice(err, "Danger");
        var wall = Cards();
        var clear = ButtonOf("Clear selection", null, "Quiet");
        var apply = ButtonOf("Review changes", ReviewTweaks, "Primary");
        var summary = Text("", 12, "Muted");
        summary.VerticalAlignment = VerticalAlignment.Center;
        var pending = Shell(Split(summary, Buttons(clear, apply)), "PanelDeep", 9);
        pending.Margin = new Thickness(0, 0, 0, 14);

        var scope = new ComboBox
        {
            Width = 158, ItemsSource = new[] { "All tweaks" }.Concat(Catalog.Tweaks.Select(x => x.Category).Distinct().OrderBy(x => x)),
            SelectedItem = filter, Margin = new Thickness(0, 0, 8, 6)
        };
        AutomationProperties.SetName(scope, "Tweak category");
        var statusFilter = new ComboBox
        {
            Width = 136, ItemsSource = new[] { "Any status", "Available", "Active", "With backups", "Needs admin" },
            SelectedItem = tweakStatus, Margin = new Thickness(0, 0, 8, 6)
        };
        AutomationProperties.SetName(statusFilter, "Tweak status");
        var controls = new WrapPanel { Children = { scope, statusFilter } };
        if (!admin)
        {
            var elevate = ButtonOf("Open as admin", () => ReopenAdmin("--tweaks"));
            elevate.Margin = new Thickness(0, 0, 8, 6);
            controls.Children.Add(elevate);
        }
        var prev = ButtonOf("Previous", null);
        var next = ButtonOf("Next", null);
        var range = Text("", 12, "Muted");
        range.VerticalAlignment = VerticalAlignment.Center;
        var pager = Split(range, Buttons(prev, next));
        pager.Margin = new Thickness(0, 0, 0, 0);
        const int pageSize = 18;
        var search = SearchField(SearchBox("Search tweaks", query, value => { query = value; tweakPage = 0; DrawTweaks(); }), "Search tweaks");
        var bar = Split(controls, search);
        bar.Margin = new Thickness(0, 0, 0, 9);
        Page.Children.Insert(Page.Children.IndexOf(wall), bar);
        Page.Children.Insert(Page.Children.IndexOf(wall), pending);
        Page.Children.Add(pager);
        scope.SelectionChanged += (_, _) => { filter = (string?)scope.SelectedItem ?? "All tweaks"; tweakPage = 0; DrawTweaks(); };
        statusFilter.SelectionChanged += (_, _) => { tweakStatus = (string?)statusFilter.SelectedItem ?? "Any status"; tweakPage = 0; DrawTweaks(); };
        clear.Click += (_, _) => { staged.Clear(); DrawTweaks(); };
        prev.Click += (_, _) => { tweakPage--; DrawTweaks(); Scroll.ScrollToTop(); };
        next.Click += (_, _) => { tweakPage++; DrawTweaks(); Scroll.ScrollToTop(); };

        void UpdateSummary()
        {
            summary.Text = $"{staged.Count} selected  ·  {Supported.Count(Active)} active";
            apply.Content = staged.Count switch { 0 => "Review changes", 1 => "Review 1 change", _ => $"Review {staged.Count} changes" };
            apply.IsEnabled = staged.Count > 0 && state.RecoveryError is null;
            clear.IsEnabled = staged.Count > 0;
        }

        bool MatchesStatus(Tweak t) => tweakStatus switch
        {
            "Available" => CanStage(t),
            "Active" => Active(t),
            "With backups" => state.Journal.Get(t.Setting.Id) is not null,
            "Needs admin" => t.Setting.NeedsAdmin && !admin,
            _ => true
        };

        void DrawTweaks()
        {
            wall.Children.Clear();
            UpdateSummary();
            var matches = Supported.Where(t => (filter == "All tweaks" || filter == t.Category) && MatchesStatus(t) &&
                Contains(t.Setting.Name + " " + t.Description + " " + t.Category + " " + t.Setting.Id, query)).ToArray();
            tweakPage = Math.Max(0, Math.Min(tweakPage, (matches.Length - 1) / pageSize));
            int offset = tweakPage * pageSize;
            foreach (var tweak in matches.Skip(offset).Take(pageSize)) DrawTweakCard(wall, tweak, UpdateSummary);
            if (wall.Children.Count == 0) Card(wall, Body("No tweaks match these filters."));
            range.Text = matches.Length == 0 ? "" : $"{offset + 1}–{Math.Min(offset + pageSize, matches.Length)} of {matches.Length} tweaks";
            pager.Visibility = matches.Length > pageSize ? Visibility.Visible : Visibility.Collapsed;
            prev.IsEnabled = tweakPage > 0;
            next.IsEnabled = offset + pageSize < matches.Length;
        }

        DrawTweaks();
    }

    private void DrawTweakCard(Panel wall, Tweak tweak, Action changed)
    {
        bool active = Active(tweak);
        var id = tweak.Setting.Id;
        bool readable = state.Values.TryGetValue(id, out var value);
        var backup = state.Journal.Get(id);
        bool backed = backup is not null;
        bool needsAdmin = tweak.Setting.NeedsAdmin && !admin;
        bool canRestore = backed && readable && !needsAdmin && tweak.Setting.CanRestore(value!, backup!);
        bool stricter = IsStricterDiagnosticSetting(tweak);
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var text = new StackPanel();
        var top = Text(tweak.Category, 11.5, "Accent");
        top.Margin = new Thickness(0, 0, 0, 9);
        text.Children.Add(top);
        var name = Text(tweak.Setting.Name, 15, bold: true);
        name.Margin = new Thickness(0, 0, 0, 6);
        text.Children.Add(name);
        text.Children.Add(Body(tweak.Description));
        string? note = state.Errors.TryGetValue(id, out var error) ? error : tweak.Note;
        if (tweak.Setting.NeedsAdmin) note = string.IsNullOrEmpty(note) ? "Administrator · All users" :
            "Administrator · All users · " + note;
        if (note is not null)
        {
            var label = Text(note, 10.8, "Amber");
            label.Margin = new Thickness(0, 7, 0, 1);
            text.Children.Add(label);
        }
        grid.Children.Add(text);

        var pill = Text(stricter ? "Stricter policy set" : active ? "Active" : readable ? (value!.Kind == "absent" ? "Windows default" : "Ready") : "Unavailable",
            11.5, active ? "Accent" : "Muted");
        pill.VerticalAlignment = VerticalAlignment.Center;
        pill.Margin = new Thickness(0, 0, 6, 0);
        FrameworkElement control;
        if (backed)
        {
            var restore = ButtonOf(canRestore ? "Restore" : "View backup", () =>
            {
                if (!canRestore) { Go(RecoveryPage); return; }
                if (Confirm("Restore original setting?", "Vyperia will restore the value from before its first change.",
                    new[] { tweak.Setting.Name }, "Restore", "shield")) _ = RestoreSettings(new[] { backup! });
            }, canRestore ? "ButtonBase" : "Quiet");
            restore.MinHeight = 28;
            restore.Padding = new Thickness(8, 0, 8, 0);
            control = restore;
        }
        else if (needsAdmin)
        {
            var elevate = ButtonOf("Open as admin", () => ReopenAdmin("--tweaks"), "Quiet");
            elevate.MinHeight = 28;
            elevate.Padding = new Thickness(7, 0, 7, 0);
            control = elevate;
        }
        else if (!active && readable && !stricter)
        {
            var pick = new CheckBox
            {
                Content = "Select", IsChecked = staged.Contains(id), Padding = new Thickness(7, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, IsEnabled = state.RecoveryError is null
            };
            AutomationProperties.SetName(pick, "Select " + tweak.Setting.Name);
            pick.Click += (_, _) =>
            {
                if (pick.IsChecked == true) staged.Add(id);
                else staged.Remove(id);
                changed();
            };
            control = pick;
        }
        else if (active)
        {
            var disable = ButtonOf("Deactivate", () =>
            {
                if (Confirm("Deactivate this tweak?", "Vyperia will remove this override or set the opposite option. Recovery saves the current value.",
                    new[] { tweak.Setting.Name }, "Deactivate", "sliders"))
                    _ = ChangeSettings(new[] { (tweak.Setting, tweak.Reverse) }, "Changing Windows setting…");
            });
            disable.MinHeight = 28;
            disable.Padding = new Thickness(8, 0, 8, 0);
            disable.IsEnabled = state.RecoveryError is null;
            AutomationProperties.SetName(disable, "Deactivate " + tweak.Setting.Name);
            control = disable;
        }
        else control = Text("", 11, "Muted");

        var bottom = new Border
        {
            BorderBrush = ColorOf("Stroke"), BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, 12, 0, 0), Padding = new Thickness(0, 9, 0, 0), Child = Split(pill, control)
        };
        Grid.SetRow(bottom, 1);
        grid.Children.Add(bottom);
        Card(wall, grid, 14);
    }

    private static bool Contains(string value, string part) => value.IndexOf(part, StringComparison.CurrentCultureIgnoreCase) >= 0;

    private void ReviewTweaks()
    {
        var chosen = Supported.Where(t => staged.Contains(t.Setting.Id) && CanStage(t)).ToList();
        if (chosen.Count == 0 || state.RecoveryError is not null) { Status("No applicable tweaks selected"); return; }
        string Desc(Tweak t) => t.Setting.Name + (t.Setting.NeedsAdmin ? " · All users" : "") + (t.Note is string note ? " · " + note : "");
        string message = "Vyperia saves each original setting in Recovery.";
        if (chosen.Any(t => t.Deliberate)) message += " Check the listed side effects before applying these settings.";
        if (Confirm($"Apply {chosen.Count} Windows settings?", message,
            chosen.Select(Desc), "Apply selected", "sliders"))
            _ = ChangeSettings(chosen.Select(t => (t.Setting, t.Target)).ToArray(), "Applying selected settings…");
    }

    private async Task<string> LogAndRead(string title, string detail)
    {
        try
        {
            await Task.Run(() => recovery.Record(title, detail));
            await ReadLocal();
            return "";
        }
        catch (Exception ex)
        {
            await ReadLocal();
            return " · Could not update activity: " + ex.Message;
        }
    }
}
