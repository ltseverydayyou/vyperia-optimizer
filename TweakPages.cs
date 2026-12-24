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
        var banner=new Grid{MinHeight=139,ClipToBounds=true};
        banner.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        var artColumn=new ColumnDefinition{Width=new GridLength(.42,GridUnitType.Star)};banner.ColumnDefinitions.Add(artColumn);
        var illustration=new Canvas{Width=200,Height=146,IsHitTestVisible=false,ClipToBounds=true};
        var ring=new System.Windows.Shapes.Ellipse{Width=132,Height=132,Stroke=ColorOf("AccentBorder"),StrokeThickness=1.5,Opacity=.65};
        Canvas.SetLeft(ring,34);Canvas.SetTop(ring,7);illustration.Children.Add(ring);
        var art=new System.Windows.Shapes.Path{Data=Geometry.Parse("M43,35 H76 L100,94 L124,35 H157 L100,122 Z M117,103 L158,42 H170 L128,113 Z"),Fill=ColorOf("Accent"),Opacity=.75};
        illustration.Children.Add(art);
        var gauge=new System.Windows.Shapes.Path{Data=Geometry.Parse("M43,94 A61,61 0 0 1 152,37 M48,108 L42,114 M34,87 H26 M166,62 H174 M160,100 L169,107"),Stroke=ColorOf("AccentHover"),StrokeThickness=1.5,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,Opacity=.48};
        illustration.Children.Add(gauge);
        var artBox=new Viewbox{Child=illustration,MaxWidth=200,MaxHeight=135,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,12,0)};
        Grid.SetColumn(artBox,1);banner.Children.Add(artBox);
        banner.SizeChanged+=(_,_)=>{bool show=banner.ActualWidth>=550;artColumn.Width=show?new GridLength(.42,GridUnitType.Star):new GridLength(0);artBox.Visibility=show?Visibility.Visible:Visibility.Collapsed;};
        var bannerText=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(14,6,6,6)};
        bannerText.Children.Add(Text("VYPERIA  /  WINDOWS",10.5,"Accent",true));
        var title=Text("Performance, in your hands.",32,bold:true);title.Margin=new Thickness(0,3,0,6);bannerText.Children.Add(title);
        var info=Body("Measure real workloads, tune native power policies and manage your Windows setup.");
        info.MaxWidth=520;info.HorizontalAlignment=HorizontalAlignment.Left;bannerText.Children.Add(info);
        var action=ButtonOf("Performance lab  →",()=>Go(PerformancePage),"Primary");
        action.HorizontalAlignment=HorizontalAlignment.Left;action.Padding=new Thickness(14,0,14,0);action.Margin=new Thickness(0,10,0,0);action.MinHeight=35;
        bannerText.Children.Add(action);banner.Children.Add(bannerText);
        var hero = Shell(banner, inset: 14);
        hero.Background = new LinearGradientBrush(((SolidColorBrush)ColorOf("AccentSoft")).Color,
            ((SolidColorBrush)ColorOf("Panel")).Color, 17);
        hero.BorderBrush = ColorOf("AccentBorder");
        hero.CornerRadius = new CornerRadius(3,22,3,22);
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

        if(PowerControls.BatterySnapshot() is var battery && battery.HasValue)
        {
            var reading=battery.Value;var batteryGrid=new Grid();
            batteryGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(170)});
            batteryGrid.ColumnDefinitions.Add(new ColumnDefinition());
            var glyphCanvas=new Canvas{Width=140,Height=62,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            var batteryOutline=new System.Windows.Shapes.Path{Data=Geometry.Parse("M5,7 H121 V55 H5 Z M126,21 H135 V41 H126"),Stroke=ColorOf("Accent"),StrokeThickness=2,StrokeLineJoin=PenLineJoin.Round};
            glyphCanvas.Children.Add(batteryOutline);
            var charge=new System.Windows.Shapes.Rectangle{Width=106*reading.Percent/100d,Height=36,Fill=ColorOf("Accent"),RadiusX=2,RadiusY=2,Opacity=.58};
            Canvas.SetLeft(charge,10);Canvas.SetTop(charge,13);glyphCanvas.Children.Add(charge);
            if(reading.Charging&&SystemParameters.ClientAreaAnimation&&!SystemParameters.HighContrast)
                charge.BeginAnimation(OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(.35,.8,TimeSpan.FromMilliseconds(850)){AutoReverse=true,RepeatBehavior=new System.Windows.Media.Animation.RepeatBehavior(2)});
            batteryGrid.Children.Add(glyphCanvas);
            var description=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            description.Children.Add(Text(reading.Percent+"%   /   "+(reading.Charging?"Charging":reading.Plugged?"Plugged in":"On battery"),21,bold:true));
            description.Children.Add(Body("Actual battery status · tune plugged-in and battery profiles separately."));
            Grid.SetColumn(description,1);batteryGrid.Children.Add(description);
            var batteryCard=Shell(batteryGrid,"PanelDeep",12);batteryCard.CornerRadius=new CornerRadius(2,18,2,18);batteryCard.Margin=new Thickness(0,0,0,12);Page.Children.Add(batteryCard);
        }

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
                tweakGuidance = "All guidance";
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
    private string tweakGuidance = "All guidance";
    private int tweakPage;

    private void ShowTweaks()
    {
        staged.RemoveWhere(id => !Supported.Any(t => t.Setting.Id == id && CanStage(t)));
        Heading("Tune Windows", "Filter by purpose or recommendation. Each change shows its impact, current value and recovery status.");
        if (state.RecoveryError is string err) Notice(err, "Danger");
        var wall = Cards();
        var clear = ButtonOf("Clear selection", null, "Quiet");
        var apply = ButtonOf("Review changes", ReviewTweaks, "Primary");
        var recommendedOnly = ButtonOf("Select recommended",null,"Quiet");
        var summary = Text("", 12, "Muted");
        summary.VerticalAlignment = VerticalAlignment.Center;
        var pending = Shell(Split(summary, Buttons(recommendedOnly, clear, apply)), "PanelDeep", 8);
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
        var guidanceFilter=new ComboBox
        {
            Width=157,ItemsSource=new[]{"All guidance","Recommended","Optional","Situational","Not recommended"},
            SelectedItem=tweakGuidance,Margin=new Thickness(0,0,8,6)
        };
        AutomationProperties.SetName(guidanceFilter,"Recommendation filter");
        var controls = new WrapPanel { Children = { scope, statusFilter, guidanceFilter } };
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
        const int pageSize = 24;
        var search = SearchField(SearchBox("Search tweaks", query, value => { query = value; tweakPage = 0; DrawTweaks(); }), "Search tweaks");
        search.Margin=new Thickness(0,0,0,6);
        controls.Children.Add(search);
        var bar = controls;
        bar.Margin = new Thickness(0, 0, 0, 9);
        Page.Children.Insert(Page.Children.IndexOf(wall), bar);
        Page.Children.Insert(Page.Children.IndexOf(wall), pending);
        Page.Children.Add(pager);
        scope.SelectionChanged += (_, _) => { filter = (string?)scope.SelectedItem ?? "All tweaks"; tweakPage = 0; DrawTweaks(); };
        statusFilter.SelectionChanged += (_, _) => { tweakStatus = (string?)statusFilter.SelectedItem ?? "Any status"; tweakPage = 0; DrawTweaks(); };
        guidanceFilter.SelectionChanged += (_,_)=>{tweakGuidance=(string?)guidanceFilter.SelectedItem??"All guidance";tweakPage=0;DrawTweaks();};
        recommendedOnly.Click += (_,_) =>
        {
            foreach(var t in Supported.Where(t=>Matches(t)&&TweakGuidance.Classify(t)==TweakRecommendation.Recommended&&!t.Deliberate&&CanStage(t)))
                staged.Add(t.Setting.Id);
            DrawTweaks();
        };
        clear.Click += (_, _) => { staged.Clear(); DrawTweaks(); };
        prev.Click += (_, _) => { tweakPage--; DrawTweaks(); Scroll.ScrollToTop(); };
        next.Click += (_, _) => { tweakPage++; DrawTweaks(); Scroll.ScrollToTop(); };

        void UpdateSummary()
        {
            summary.Text = $"{staged.Count} selected  ·  {Supported.Count(Active)} active";
            apply.Content = staged.Count switch { 0 => "Review changes", 1 => "Review 1 change", _ => $"Review {staged.Count} changes" };
            apply.IsEnabled = staged.Count > 0 && state.RecoveryError is null;
            clear.IsEnabled = staged.Count > 0;
            recommendedOnly.IsEnabled=state.RecoveryError is null && Supported.Any(t=>Matches(t)&&TweakGuidance.Classify(t)==TweakRecommendation.Recommended&&!t.Deliberate&&CanStage(t)&&!staged.Contains(t.Setting.Id));
        }

        bool MatchesStatus(Tweak t) => tweakStatus switch
        {
            "Available" => CanStage(t),
            "Active" => Active(t),
            "With backups" => state.Journal.Get(t.Setting.Id) is not null,
            "Needs admin" => t.Setting.NeedsAdmin && !admin,
            _ => true
        };

        bool Matches(Tweak t)=>(filter=="All tweaks"||filter==t.Category)&&MatchesStatus(t)&&
            (tweakGuidance=="All guidance"||tweakGuidance==TweakGuidance.Label(TweakGuidance.Classify(t)))&&
            Contains(t.Setting.Name+" "+t.Description+" "+t.Category+" "+t.Setting.Id+" "+TweakGuidance.Label(TweakGuidance.Classify(t)),query);

        void DrawTweaks()
        {
            wall.Children.Clear();
            UpdateSummary();
            var matches = Supported.Where(Matches).OrderBy(t=>TweakGuidance.Classify(t)).ThenBy(t=>t.Category).ToArray();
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
        var recommendation=TweakGuidance.Classify(tweak);
        string tone=recommendation==TweakRecommendation.Recommended?"Accent":recommendation==TweakRecommendation.Situational?"Amber":recommendation==TweakRecommendation.Avoid?"Danger":"Muted";
        var badges=new WrapPanel();
        badges.Children.Add(GuidanceBadge(tweak.Category,"Muted","Purpose: "+tweak.Category));
        badges.Children.Add(GuidanceBadge(TweakGuidance.Label(recommendation),tone,TweakGuidance.Explain(tweak)));
        text.Children.Add(badges);
        var name = Text(tweak.Setting.Name, 14, bold: true);
        name.Margin = new Thickness(0, 3, 0, 4);
        text.Children.Add(name);
        var description=Text(tweak.Description,12,"Muted");description.LineHeight=17;description.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
        text.Children.Add(description);
        var current=Text("Current: "+TweakGuidance.Value(value)+"   →   Target: "+TweakGuidance.Value(tweak.Target),10.5,"Muted");
        current.Margin=new Thickness(0,5,0,0);current.ToolTip="Raw setting values. The name describes the intended change.";
        text.Children.Add(current);
        string? note = state.Errors.TryGetValue(id, out var error) ? error : tweak.Note;
        if (tweak.Setting.NeedsAdmin) note = string.IsNullOrEmpty(note) ? "Admin · All users" :
            "Admin · " + note;
        if (note is not null)
        {
            var label = Text(note, 10.5, state.Errors.ContainsKey(id)?"Danger":"Amber");
            label.Margin = new Thickness(0, 4, 0, 1);
            text.Children.Add(label);
        }
        grid.Children.Add(text);

        var pill = Text(stricter ? "Stricter policy" : active ? "Active" : readable ? (backed ? "Backed up" : "Ready") : "Unavailable",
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
            Margin = new Thickness(0, 7, 0, 0), Padding = new Thickness(0, 6, 0, 0), Child = Split(pill, control)
        };
        Grid.SetRow(bottom, 1);
        grid.Children.Add(bottom);
        var compact=Shell(grid,"Panel",11);compact.CornerRadius=new CornerRadius(3,11,3,11);compact.Margin=new Thickness(6,0,6,8);wall.Children.Add(compact);
    }

    private static bool Contains(string value, string part) => value.IndexOf(part, StringComparison.CurrentCultureIgnoreCase) >= 0;

    private void ReviewTweaks()
    {
        var chosen = Supported.Where(t => staged.Contains(t.Setting.Id) && CanStage(t)).ToList();
        if (chosen.Count == 0 || state.RecoveryError is not null) { Status("No applicable tweaks selected"); return; }
        string Desc(Tweak t) => t.Setting.Name + " · " + TweakGuidance.Label(TweakGuidance.Classify(t)) + " · " + TweakGuidance.Value(state.Values.TryGetValue(t.Setting.Id,out var current)?current:null) + " → " + TweakGuidance.Value(t.Target) + (t.Setting.NeedsAdmin ? " · All users" : "") + (t.Note is string note ? " · " + note : "");
        string message = "Vyperia saves each original setting in Recovery.";
        if (chosen.Any(t => TweakGuidance.Classify(t)==TweakRecommendation.Avoid)) message += " Your selection contains NOT RECOMMENDED settings that may disable protections or functionality. Consider deselecting these.";
        else if (chosen.Any(t => t.Deliberate||TweakGuidance.Classify(t)==TweakRecommendation.Situational)) message += " Review the listed side effects before applying." ;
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
