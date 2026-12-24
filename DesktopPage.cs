using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;

namespace Vyperia.Optimizer;

public partial class MainWindow
{
    private const string SettingsPage = "Settings";
    private readonly string prefPath;
    private Preferences prefs;
    private TrayHost? tray;
    private ContextMenu? trayMenu;
    private ReleaseInfo? latest;
    private string updateStatus = "Updates are checked on GitHub.";
    private bool checkingUpdate;
    private bool exitRequested;
    private bool shellEnabled;
    private bool signInLaunch;
    private bool firstShown;
    private string launchAction = "--show";
    private string? pendingShellAction;

    private static readonly (string Name, string Accent, string Hover, string Press, string Soft, string Ink, string Edge)[] Themes =
    {
        ("Purple", "#BFA5FF", "#D0BDFF", "#A786F2", "#32244E", "#1D1132", "#604688"),
        ("Mint", "#52E4B9", "#81EDCE", "#3CCBA3", "#153731", "#0B2621", "#275145"),
        ("Blue", "#82C2FF", "#AAD6FF", "#66AEF3", "#20344C", "#10253D", "#395F84"),
        ("Rose", "#FFAACD", "#FFC3DE", "#EF8AB2", "#49263C", "#341126", "#744160")
    };

    internal void EnableDesktop() => shellEnabled = true;

    private static Color ParseColor(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private void ApplyAppearance()
    {
        var res = Application.Current.Resources;
        var colors = prefs.Light ? new[] { "#F5F1FA", "#EDE6F7", "#FFFFFF", "#F0E9FB", "#F8F4FC", "#D8CAE7", "#251734", "#584B68", "#805011", "#9A3038", "#FCEDEF" } :
            new[] { "#15121E", "#110E19", "#201A2C", "#2B2340", "#181322", "#372D49", "#F3EEFB", "#B9AEC8", "#FFC47E", "#FFAAA6", "#4B292B" };
        var surfaces = new[] { "Bg", "Sidebar", "Panel", "PanelHover", "PanelDeep", "Stroke", "Ink", "Muted", "Amber", "Danger", "DangerSoft" };
        for (int i = 0; i < surfaces.Length; i++) res[surfaces[i]] = new SolidColorBrush(ParseColor(colors[i]));

        var chosen = Themes.FirstOrDefault(item => item.Name == prefs.Theme);
        if (chosen.Name is null) chosen = Themes[0];
        Color accent = ParseColor(chosen.Accent);
        if (prefs.CustomAccent is string custom && System.Text.RegularExpressions.Regex.IsMatch(custom, "^#[0-9a-fA-F]{6}$"))
            accent = ParseColor(custom);
        accent = prefs.Light ? Mix(accent, Colors.Black, .4) : Mix(accent, Colors.White, .14);
        var ink = Luminance(accent) > .19 ? Colors.Black : Colors.White;
        var bg = ParseColor(colors[2]);
        var keys = new[] { "Accent", "AccentHover", "AccentPress", "AccentSoft", "AccentInk", "AccentBorder" };
        var palette = new[] { accent, Mix(accent, ink, .12), Mix(accent, ink, .22),
            Mix(bg, accent, .14), ink, Mix(bg, accent, .46) };
        for (int i = 0; i < keys.Length; i++) res[keys[i]] = new SolidColorBrush(palette[i]);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            int enabled = prefs.Light ? 0 : 1;
            if (DwmSetWindowAttribute(hwnd, 20, ref enabled, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref enabled, sizeof(int));
        }
    }

    private static Color Mix(Color first, Color second, double amount) => Color.FromRgb(
        (byte)(first.R + (second.R - first.R) * amount), (byte)(first.G + (second.G - first.G) * amount),
        (byte)(first.B + (second.B - first.B) * amount));

    private static double Luminance(Color color)
    {
        double Linear(double value) => value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4);
        return .2126 * Linear(color.R / 255d) + .7152 * Linear(color.G / 255d) + .0722 * Linear(color.B / 255d);
    }

    private void SetNavMode()
    {
        NavColumn.Width = new GridLength(prefs.CompactNavigation ? 73 : 207);
        BrandText.Visibility = prefs.CompactNavigation ? Visibility.Collapsed : Visibility.Visible;
        VersionLabel.Visibility = BrandText.Visibility;
        foreach (var button in nav.Values)
            ((StackPanel)button.Content).Children[1].Visibility = BrandText.Visibility;
    }

    private void LoadTray()
    {
        if (!shellEnabled) return;
        if (prefs.Tray)
        {
            tray ??= new TrayHost(Dispatcher, ShowWindow, OpenTrayMenu);
            tray.Visible = true;
        }
        else
        {
            tray?.Dispose();
            tray = null;
        }
    }

    internal async Task StartDesktop()
    {
        LoadTray();
        bool hidden = signInLaunch && prefs.StartInTray && tray is not null;
        // A startup-only overlay inside the real window avoids duplicate
        // taskbar entries, focus-stealing popups, and hidden tray flashes.
        Grid? root = Content as Grid;
        StartupSplash? splash = null;
        if (!hidden && root is not null && prefs.StartupAnimation!="Off")
        {
            splash = new StartupSplash(prefs.StartupAnimation=="Always animate");
            Grid.SetColumnSpan(splash, Math.Max(1, root.ColumnDefinitions.Count));
            Grid.SetRowSpan(splash, Math.Max(1, root.RowDefinitions.Count));
            Panel.SetZIndex(splash, 1000);
            root.Children.Add(splash);
        }
        try
        {
            if (!hidden) ShowWindow();
            else new WindowInteropHelper(this).EnsureHandle();

            if (signInLaunch && SignIn.IsRegistered())
            {
                splash?.SetStage("Applying your saved sign-in settings…");
                await Run(async () => { await RunSignInActions(); return "Sign-in actions finished"; }, "Applying sign-in actions…", render: false);
            }
            splash?.SetStage("Reading Windows settings and recovery state…");
            await Refresh();
            if (section == PerformancePage)
            {
                splash?.SetStage("Sampling live CPU, memory and GPU counters…");
                await ReadPerformance();
            }
            if (splash is not null)
                await splash.Finish(state.Ready && IsVisible);
        }
        finally
        {
            if (splash is not null) root?.Children.Remove(splash);
        }
        if (launchAction == "--updates") await CheckUpdates(true);
        else if (launchAction == "--gaming") ReviewGaming();
        else if (prefs.AutoUpdate) _ = CheckUpdates(false);
    }

    private void ShowWindow()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero) TrayHost.SetForegroundWindow(hwnd);
    }

    internal void HandleShellAction(string action)
    {
        if (action == "--startup") return;
        if (trayMenu is not null) trayMenu.IsOpen = false;
        ShowWindow();
        if (busy)
        {
            pendingShellAction = action;
            return;
        }
        switch (action)
        {
            case "--performance": Go(PerformancePage); break;
            case "--power": Go(Power); break;
            case "--resolution": Go(ResolutionPage); break;
            case "--debloat": Go(Apps); break;
            case "--cleaner": Go(CleanerPage); break;
            case "--hardware": Go(HardwarePage); break;
            case "--gaming": ReviewGaming(); break;
            case "--updates": _ = CheckUpdates(true); break;
        }
    }

    private void ReviewGaming()
    {
        ShowWindow();
        if (!state.Ready || busy) { pendingShellAction = "--gaming"; return; }
        var preset = Catalog.Presets.FirstOrDefault(item => item.Name == "Gaming");
        if (preset is null) return;
        foreach (var tweak in Supported.Where(t => preset.Ids.Contains(t.Setting.Id) && !t.Deliberate && CanStage(t)))
            staged.Add(tweak.Setting.Id);
        filter = "All tweaks";
        tweakStatus = "Any status";
        tweakPage = 0;
        query = "";
        Go(Tweaks);
        if (staged.Count > 0) ReviewTweaks();
        else Status("The gaming preset already matches your settings.");
    }

    private void ExitDesktop()
    {
        if (busy)
        {
            ShowWindow();
            Status("Wait for the current operation to finish before exiting.");
            return;
        }
        exitRequested = true;
        Close();
    }

    private void OpenTrayMenu()
    {
        trayMenu?.SetCurrentValue(ContextMenu.IsOpenProperty, false);
        var menu = new ContextMenu { Style = StyleOf("TrayMenu"), Placement = PlacementMode.MousePoint, StaysOpen = false };
        var header = new StackPanel();
        header.Children.Add(Text("Vyperia Optimizer", 15, bold: true));
        header.Children.Add(Text(state.Ready ? state.PlanName : "Power plan unavailable", 11.5, "Muted"));
        menu.Items.Add(new MenuItem { Header = header, Style = StyleOf("TrayMenuItem"), IsEnabled = false, Padding = new Thickness(11, 6, 11, 5) });
        Line();
        Add(IsVisible && WindowState != WindowState.Minimized ? "Hide window" : "Open Vyperia", "home",
            () => { if (IsVisible && WindowState != WindowState.Minimized) Hide(); else ShowWindow(); });
        Add("Performance lab", "activity", () => HandleShellAction("--performance"));
        Add("Power plans", "bolt", () => HandleShellAction("--power"));
        Add("App resolution", "layout", () => HandleShellAction("--resolution"));
        foreach (var plan in state.Plans.Where(plan => plan.Name.Equals("Balanced", StringComparison.OrdinalIgnoreCase) ||
            plan.Id == Catalog.HighPerformance || plan.Id == Catalog.VyperiaPerformance).Take(2))
        {
            var choice = plan;
            Add("Switch to " + choice.Name, "bolt", () =>
            {
                ShowWindow();
                Go(Power);
                ActivatePlan(choice);
            }, !busy && state.RecoveryError is null && choice.Name != state.PlanName);
        }
        Add("Debloat Windows", "box", () => HandleShellAction("--debloat"));
        Add("Cleaner", "clean", () => HandleShellAction("--cleaner"));
        Add("Hardware report", "memory", () => HandleShellAction("--hardware"));
        Add("Review gaming preset", "game", () => HandleShellAction("--gaming"));
        Line();
        Add("App settings", "settings", () => { ShowWindow(); if (!busy) Go(SettingsPage); }, !busy);
        Add("Check for updates", "refresh", () => HandleShellAction("--updates"));
        Add("Exit Vyperia", "exit", ExitDesktop);
        trayMenu = menu;
        menu.Opened += (_, _) =>
        {
            if (PresentationSource.FromVisual(menu) is HwndSource source) TrayHost.SetForegroundWindow(source.Handle);
            menu.Focus();
        };
        menu.Closed += (_, _) => { if (ReferenceEquals(trayMenu, menu)) trayMenu = null; };
        menu.IsOpen = true;

        void Line() => menu.Items.Add(new Separator { Style = StyleOf("TraySeparator") });
        void Add(string name, string glyph, Action click, bool enabled = true)
        {
            var item = new MenuItem { Header = name, Icon = DrawIcon(glyph, 15, "Accent"), Style = StyleOf("TrayMenuItem"), IsEnabled = enabled };
            item.Click += (_, _) => Dispatcher.BeginInvoke(click);
            menu.Items.Add(item);
        }
    }

    private async Task RunSignInActions()
    {
        var items = new List<(Setting Setting, SavedValue Value)>();
        var preset = Catalog.Presets.FirstOrDefault(p => p.Name == prefs.SignInPreset);
        if (preset is not null)
            items.AddRange(Supported.Where(t => preset.Ids.Contains(t.Setting.Id) && !t.Deliberate && !t.Setting.NeedsAdmin)
                .Select(t => (t.Setting, t.Target)));

        var plan = prefs.SignInPlan;
        if (plan != Guid.Empty) items.Add((Catalog.Power, SavedValue.Plan(plan)));
        if (items.Count == 0) return;

        var result = await Task.Run(() =>
        {
            int applied = 0, skipped = 0;
            foreach (var item in items)
            {
                try
                {
                    if (recovery.Apply(item.Setting, item.Value) is not null) applied++;
                }
                catch (Exception error)
                {
                    skipped++;
                    TraceStartup(item.Setting.Name, error);
                }
            }
            return (applied, skipped);
        });
        string note = $"{result.applied} startup changes applied";
        if (result.skipped > 0) note += $" · {result.skipped} skipped";
        if (result.applied != 0 || result.skipped != 0)
        {
            try { await Task.Run(() => recovery.Record("Sign-in automation", note)); }
            catch (Exception err) { TraceStartup("Activity log", err); }
            tray?.Notify(note);
        }
    }

    private static void TraceStartup(string name, Exception error) =>
        AppLog.Write(name, error);

    private void ShowPreferences()
    {
        Heading("Settings", "Choose how Vyperia looks and what it does when you sign in.");

        var theme = new StackPanel();
        theme.Children.Add(Text("Accent color", 16, bold: true));
        var options = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var item in Themes)
        {
            var name = item.Name;
            var color = new System.Windows.Shapes.Ellipse
            {
                Width = 10, Height = 10, Fill = new SolidColorBrush(ParseColor(item.Accent)),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0)
            };
            var label = Text(name, 12.5);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { color, label } };
            var key = ButtonOf(row, () => SavePreferences(p => { p.Theme = name; p.CustomAccent = null; }));
            var selected = prefs.Theme == name && prefs.CustomAccent is null;
            if (selected) { key.Background = ColorOf("AccentSoft"); key.BorderBrush = ColorOf("AccentBorder"); }
            AutomationProperties.SetName(key, name + " accent" + (selected ? " (selected)" : ""));
            key.Margin = new Thickness(0, 0, 7, 4);
            options.Children.Add(key);
        }
        theme.Children.Add(options);
        theme.Children.Add(Buttons(ButtonOf("Pick a custom color", ChooseAccent)));
        theme.Children.Add(PreferenceToggle("Light appearance", prefs.Light, value => SavePreferences(p => p.Light = value)));
        theme.Children.Add(PreferenceToggle("Compact sidebar", prefs.CompactNavigation, value => SavePreferences(p => p.CompactNavigation = value)));
        var animation=new ComboBox{Width=175,ItemsSource=new[]{"Follow Windows","Always animate","Off"},SelectedItem=prefs.StartupAnimation,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,7,0,4)};
        AutomationProperties.SetName(animation,"Startup animation");
        animation.SelectionChanged+=(_,_)=>{if(animation.SelectedItem is string mode&&mode!=prefs.StartupAnimation)SavePreferences(p=>p.StartupAnimation=mode);};
        theme.Children.Add(Text("Startup animation",13,bold:true));
        theme.Children.Add(animation);
        theme.Children.Add(Body("Follow Windows motion settings, always animate only the startup screen, or skip it. Hidden tray sign-in starts stay silent."));
        Full(theme);

        var desktop = new StackPanel();
        desktop.Children.Add(Text("Taskbar and tray", 16, bold: true));
        desktop.Children.Add(PreferenceToggle("Show the tray icon", prefs.Tray, value =>
            SavePreferences(p => { p.Tray = value; if (!value) p.CloseToTray = false; })));
        var close = PreferenceToggle("Keep Vyperia in the tray when I close the window", prefs.CloseToTray,
            value => SavePreferences(p => p.CloseToTray = value));
        close.IsEnabled = prefs.Tray;
        desktop.Children.Add(close);
        var desktopHelp = Body("Right-click the app on the taskbar for shortcuts. Use Exit Vyperia in the tray menu to quit.");
        desktopHelp.Margin = new Thickness(0, 7, 0, 0);
        desktop.Children.Add(desktopHelp);
        Full(desktop);

        ShowSignInOptions();

        var updates = new StackPanel();
        updates.Children.Add(Text("Updates", 16, bold: true));
        var installed = Body("Installed v" + DesktopIntegration.Version);
        installed.Margin = new Thickness(0, 6, 0, 0);
        updates.Children.Add(installed);
        updates.Children.Add(PreferenceToggle("Check for updates when Vyperia opens", prefs.AutoUpdate,
            value => SavePreferences(p => p.AutoUpdate = value)));
        var note = Body(updateStatus);
        note.Margin = new Thickness(0, 8, 0, 10);
        updates.Children.Add(note);
        var check = ButtonOf("Check for updates", () => _ = CheckUpdates(true), "Primary");
        check.IsEnabled = !checkingUpdate;
        var release = ButtonOf(latest is null ? "Release notes" : "Open latest release",
            () => Open(latest is null ? UpdateCheck.ReleasesUrl : UpdateCheck.Page(latest)));
        updates.Children.Add(Buttons(check, release));
        Full(updates);

        var support = new StackPanel();
        support.Children.Add(Text("Troubleshooting and support", 16, bold: true));
        support.Children.Add(Buttons(ButtonOf("View errors", ViewErrors),
            ButtonOf("Configuration folder", () => { Directory.CreateDirectory(recovery.Folder); Open(recovery.Folder); }),
            ButtonOf("Reset Vyperia preferences", ResetPreferences), ButtonOf("Reapply backed-up tweaks", ReinforceTweaks)));
        support.Children.Add(Buttons(ButtonOf("Help and source", () => Open(UpdateCheck.ProjectUrl)),
            ButtonOf("Report a bug or request a feature", () => Open(UpdateCheck.ProjectUrl + "/issues/new")),
            ButtonOf("License", () => Open(UpdateCheck.ProjectUrl + "/blob/main/LICENSE"))));
        Full(support);
    }

    private void ChooseAccent()
    {
        var c = ColorOf("Accent") is SolidColorBrush brush ? brush.Color : Colors.MediumPurple;
        using var picker = new System.Windows.Forms.ColorDialog
        { FullOpen = true, Color = System.Drawing.Color.FromArgb(c.R, c.G, c.B) };
        if (picker.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            SavePreferences(p => p.CustomAccent = $"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}");
    }

    private void ViewErrors()
    {
        var output = ReportBox("Vyperia error log", AppLog.Read());
        output.Height = 380;
        var dialog = new Window
        {
            Owner = this, Title = "Vyperia error log", Width = 700, Height = 450,
            MinWidth = 450, MinHeight = 350, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = ColorOf("Panel"), Foreground = ColorOf("Ink"), FontFamily = FontFamily
        };
        output.Margin = new Thickness(14);
        dialog.Content = output;
        dialog.ShowDialog();
    }

    private void ResetPreferences()
    {
        if (!Confirm("Reset Vyperia preferences?", "This restores the app’s default appearance, tray, and update preferences and turns off Vyperia sign-in actions.",
            Array.Empty<string>(), "Reset preferences", "settings")) return;
        try
        {
            var defaults = new Preferences();
            defaults.Save(prefPath);
            SignIn.SetRegistered(false);
            prefs = defaults;
            ApplyAppearance();
            SetNavMode();
            LoadTray();
            Render();
            Status("Vyperia preferences reset");
        }
        catch (Exception error) { AppLog.Write("Reset preferences", error); Status(error.Message, "Danger"); }
    }

    private void ReinforceTweaks()
    {
        var items = Supported.Select(tweak => (Tweak: tweak, Backup: state.Journal.Get(tweak.Setting.Id)))
            .Where(row => row.Backup is not null && row.Backup.Pending is null && row.Backup.Target.Equals(row.Tweak.Target)
                && (!row.Tweak.Setting.NeedsAdmin || admin) && !IsStricterDiagnosticSetting(row.Tweak)
                && state.Values.TryGetValue(row.Tweak.Setting.Id, out var now) && now.Equals(row.Backup.Before))
            .ToArray();
        if (items.Length == 0) { Status("No backed-up tweaks have returned to their original values."); return; }
        if (!Confirm("Reapply backed-up tweaks?", "Apply the selected tweaks that Windows returned to their original values.",
            items.Select(row => row.Tweak.Setting.Name), "Reapply tweaks", "sliders")) return;
        _ = ChangeChecked(items.Select(row => (row.Tweak.Setting, row.Tweak.Target, (SavedValue?)row.Backup!.Before)).ToArray(),
            "Reapplying tweaks…");
    }

    private void ShowSignInOptions()
    {
        var panel = new StackPanel();
        panel.Children.Add(Text("Windows sign-in", 16, bold: true));
        bool registered = SignIn.IsRegistered();
        panel.Children.Add(PreferenceToggle("Run Vyperia at sign-in", registered, value =>
        {
            try { SignIn.SetRegistered(value); Status(value ? "Vyperia will launch at sign-in" : "Sign-in launch disabled"); }
            catch (Exception err) { AppLog.Write("Save preferences", err); Status(err.Message, "Danger"); }
            Render();
        }));
        var hidden = PreferenceToggle("Start in the tray", prefs.StartInTray, value => SavePreferences(p => p.StartInTray = value));
        hidden.IsEnabled = registered && prefs.Tray;
        panel.Children.Add(hidden);
        var desc = Body("Choose what to apply once at sign-in. Windows keeps most tweaks after a restart.");
        desc.Margin = new Thickness(0, 7, 0, 9);
        panel.Children.Add(desc);

        var plans = new List<PowerPlan> { new(Guid.Empty, "Keep current plan") };
        plans.AddRange(state.Plans);
        if (prefs.SignInPlan != Guid.Empty && plans.All(p => p.Id != prefs.SignInPlan))
            plans.Add(new PowerPlan(prefs.SignInPlan, "Unavailable plan"));
        var plan = PlanPicker(plans, prefs.SignInPlan, "Plan at sign-in");
        var presets = new[] { "Keep current settings" }.Concat(Catalog.Presets.Select(p => p.Name)).ToArray();
        var tweak = new ComboBox
        {
            ItemsSource = presets, Width = 285, SelectedItem = presets.Contains(prefs.SignInPreset) ? prefs.SignInPreset : presets[0],
            HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetName(tweak, "Preset at sign-in");
        var save = ButtonOf("Save sign-in actions", () =>
        {
            var power = (PowerPlan)plan.SelectedItem;
            string preset = (string)tweak.SelectedItem;
            if (power.Id != Guid.Empty || preset != presets[0])
            {
                if (!Confirm("Apply settings when you sign in?", "Vyperia will apply the selected plan and eligible preset settings once per sign-in.",
                    new[] { power.Name, preset }, "Save actions", "bolt")) return;
            }
            SavePreferences(p => { p.SignInPlan = power.Id; p.SignInPreset = preset == presets[0] ? "" : preset; });
        });
        save.IsEnabled = false;
        plan.SelectionChanged += (_, _) => save.IsEnabled = registered && plan.SelectedItem is PowerPlan && tweak.SelectedItem is string;
        tweak.SelectionChanged += (_, _) => save.IsEnabled = registered && plan.SelectedItem is PowerPlan && tweak.SelectedItem is string;
        plan.IsEnabled = tweak.IsEnabled = registered;
        panel.Children.Add(Text("Power plan", 12, "Muted"));
        plan.Margin = new Thickness(0, 4, 0, 8);
        panel.Children.Add(plan);
        panel.Children.Add(Text("Tweak preset", 12, "Muted"));
        tweak.Margin = new Thickness(0, 4, 0, 8);
        panel.Children.Add(tweak);
        save.HorizontalAlignment = HorizontalAlignment.Left;
        panel.Children.Add(save);
        Full(panel);
    }

    private CheckBox PreferenceToggle(string label, bool active, Action<bool> changed)
    {
        var box = new CheckBox
        {
            Content = label, IsChecked = active, Padding = new Thickness(7, 0, 0, 0),
            Margin = new Thickness(0, 10, 0, 0)
        };
        box.Click += (_, _) => changed(box.IsChecked == true);
        return box;
    }

    private void SavePreferences(Action<Preferences> change)
    {
        try
        {
            var next = prefs.Copy();
            change(next);
            next.Save(prefPath);
            bool changedTheme = prefs.Theme != next.Theme || prefs.Light != next.Light || prefs.CustomAccent != next.CustomAccent;
            prefs = next;
            if (changedTheme) ApplyAppearance();
            SetNavMode();
            LoadTray();
            Status("Settings saved");
        }
        catch (Exception err) { AppLog.Write("Save preferences", err); Status(err.Message, "Danger"); }
        Render();
    }

    private async Task CheckUpdates(bool show)
    {
        if (show)
        {
            ShowWindow();
            if (busy) { pendingShellAction = "--updates"; return; }
            Go(SettingsPage);
        }
        if (checkingUpdate) return;
        checkingUpdate = true;
        updateStatus = "Checking GitHub for updates…";
        if (section == SettingsPage) Render();
        try
        {
            latest = await UpdateCheck.Latest();
            var offered = UpdateCheck.ParseVersion(latest?.PlatformVersion);
            bool newer = offered is not null && offered > DesktopIntegration.Build;
            bool rebuilt = latest is not null && offered == DesktopIntegration.Build && await UpdateCheck.HasSameVersionRebuild(latest);
            updateStatus = latest is null ? "There are no published Windows releases yet." : newer ?
                $"v{latest.PlatformVersion} is available. Open the release to download it." : rebuilt ?
                $"A refreshed build of v{latest.PlatformVersion} is available. Open the release to download it." : $"You have the latest Windows release (v{latest.PlatformVersion}).";
            if ((newer || rebuilt) && !show && tray is not null) tray.Notify(updateStatus);
        }
        catch (Exception err)
        {
            updateStatus = "Could not check for updates. Try again when GitHub is reachable.";
            TraceStartup("Update check", err);
        }
        finally
        {
            checkingUpdate = false;
            if (section == SettingsPage && !busy) Render();
            if (show) Status(updateStatus);
        }
    }
}
