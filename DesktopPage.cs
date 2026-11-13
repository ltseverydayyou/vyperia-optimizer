using System;
using System.Collections.Generic;
using System.Linq;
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
    private string updateStatus = "Updates are checked on GitLab.";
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

    private void ApplyAccent(string name)
    {
        var theme = Themes.FirstOrDefault(item => item.Name == name);
        if (theme.Name is null) theme = Themes[0];
        var keys = new[] { "Accent", "AccentHover", "AccentPress", "AccentSoft", "AccentInk", "AccentBorder" };
        var colors = new[] { theme.Accent, theme.Hover, theme.Press, theme.Soft, theme.Ink, theme.Edge };
        for (int i = 0; i < keys.Length; i++)
            Application.Current.Resources[keys[i]] = new SolidColorBrush(ParseColor(colors[i]));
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
        if (!hidden) ShowWindow();
        else new WindowInteropHelper(this).EnsureHandle();

        if (signInLaunch && SignIn.IsRegistered())
            await Run(async () => { await RunSignInActions(); return "Sign-in actions finished"; }, "Applying sign-in actions…", render: false);
        await Refresh();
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
            case "--power": Go(Power); break;
            case "--debloat": Go(Apps); break;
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
        Add("Power plans", "bolt", () => HandleShellAction("--power"));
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
        System.Diagnostics.Trace.TraceWarning("Sign-in action {0}: {1}", name, error.Message);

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
            var key = ButtonOf(row, () => SavePreferences(p => p.Theme = name));
            var selected = prefs.Theme == name;
            if (selected) { key.Background = ColorOf("AccentSoft"); key.BorderBrush = ColorOf("AccentBorder"); }
            AutomationProperties.SetName(key, name + " accent" + (selected ? " (selected)" : ""));
            key.Margin = new Thickness(0, 0, 7, 4);
            options.Children.Add(key);
        }
        theme.Children.Add(options);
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
    }

    private void ShowSignInOptions()
    {
        var panel = new StackPanel();
        panel.Children.Add(Text("Windows sign-in", 16, bold: true));
        bool registered = SignIn.IsRegistered();
        panel.Children.Add(PreferenceToggle("Run Vyperia at sign-in", registered, value =>
        {
            try { SignIn.SetRegistered(value); Status(value ? "Vyperia will launch at sign-in" : "Sign-in launch disabled"); }
            catch (Exception err) { Status(err.Message, "Danger"); }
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
            bool changedTheme = prefs.Theme != next.Theme;
            prefs = next;
            if (changedTheme) ApplyAccent(prefs.Theme);
            LoadTray();
            Status("Settings saved");
        }
        catch (Exception err) { Status(err.Message, "Danger"); }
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
        updateStatus = "Checking GitLab for updates…";
        if (section == SettingsPage) Render();
        try
        {
            latest = await UpdateCheck.Latest();
            bool newer = latest is not null && UpdateCheck.ParseVersion(latest.Tag) is Version offered && offered > DesktopIntegration.Build;
            updateStatus = latest is null ? "There are no published releases yet." : newer ?
                $"{latest.Tag} is available. Open the release to download it." : $"You have the latest release ({latest.Tag}).";
            if (newer && !show && tray is not null) tray.Notify(updateStatus);
        }
        catch (Exception err)
        {
            updateStatus = "Could not check for updates. Try again when GitLab is reachable.";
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
