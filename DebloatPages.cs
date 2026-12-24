using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Vyperia.Optimizer;

public partial class MainWindow
{
    private const string CurrentAppsPage = "Current user";
    private const string NewUsersPage = "New accounts";
    private const string ComponentsPage = "Windows features";
    private const string RemovedPage = "Reinstall";
    private const string DesktopAppsPage = "Desktop programs";
    private const string InventoryPage = "Installed packages";

    private readonly HashSet<StoreApp> appPicks = new();
    private readonly HashSet<StoreApp> provisionPicks = new();
    private readonly HashSet<string> featurePicks = new(StringComparer.OrdinalIgnoreCase);
    private string debloatTab = CurrentAppsPage;
    private string debloatGroup = "All categories";
    private string appQuery = "";
    private string appFilter = "Installed";
    private int appPage;
    private bool scannedApps, scannedProvision, scannedFeatures;
    private PackageInfo[] inventory = Array.Empty<PackageInfo>();
    private ProvisionedPackage[] provisioned = Array.Empty<ProvisionedPackage>();
    private FeatureState[] features = Array.Empty<FeatureState>();
    private string? packageError, provisionError, featureError;

    private bool DebloatNeedsScan => debloatTab switch
    {
        DesktopAppsPage => !scannedDesktop,
        NewUsersPage => admin && !scannedProvision,
        ComponentsPage => admin && !scannedFeatures,
        _ => !scannedApps
    };

    private async Task ReadPackages()
    {
        switch (debloatTab)
        {
            case DesktopAppsPage:
                try { desktopApps = await Task.Run(DesktopPrograms.Scan); desktopError = null; }
                catch (Exception e) { desktopError = e.Message; }
                scannedDesktop = true;
                break;
            case NewUsersPage:
                if (!admin) break;
                try { provisioned = await Debloat.ScanProvisioned(); provisionError = null; }
                catch (Exception e) { provisionError = e.Message; }
                scannedProvision = true;
                break;
            case ComponentsPage:
                if (!admin) break;
                try { features = await WindowsFeatures.Scan(); featureError = null; }
                catch (Exception e) { featureError = e.Message; }
                scannedFeatures = true;
                break;
            default:
                try { inventory = await Debloat.ScanApps(); packageError = null; }
                catch (Exception e) { packageError = e.Message; }
                scannedApps = true;
                break;
        }
    }

    private void ShowApps()
    {
        Heading("Windows debloat", "Review installed apps, default apps for new accounts, and optional Windows features.");
        var tabs = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        foreach (string name in new[] { CurrentAppsPage, DesktopAppsPage, NewUsersPage, ComponentsPage, RemovedPage, InventoryPage })
        {
            var tab = ButtonOf(name, () =>
            {
                debloatTab = name;
                Scroll.ScrollToTop();
                Render();
                if (DebloatNeedsScan) _ = Refresh();
            }, name == debloatTab ? "Primary" : "ButtonBase");
            tab.Margin = new Thickness(0, 0, 7, 6);
            tabs.Children.Add(tab);
        }
        Page.Children.Add(tabs);
        switch (debloatTab)
        {
            case DesktopAppsPage: ShowDesktopPrograms(); break;
            case InventoryPage: ShowPackageInventory(); break;
            case NewUsersPage: ShowProvisioned(); break;
            case ComponentsPage: ShowFeatures(); break;
            case RemovedPage: ShowReinstall(); break;
            default: ShowCurrentApps(); break;
        }
    }

    private void AdminRequired(string message, string tab)
    {
        var panel = new StackPanel();
        panel.Children.Add(Body(message));
        var button = ButtonOf("Open as administrator", () => ReopenAdmin(tab), "Primary");
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Margin = new Thickness(0, 10, 0, 0);
        panel.Children.Add(button);
        Full(panel);
    }

    private void ShowCurrentApps()
    {
        if (!scannedApps || packageError is not null)
        {
            Notice(packageError ?? "Reading apps installed for your account…", packageError is null ? "Muted" : "Danger");
            return;
        }

        var catalog = Debloat.Apps.Select(app => (App: app, Items: Debloat.Installed(app, inventory))).ToArray();
        var allowed = new HashSet<StoreApp>(catalog.Where(row => Debloat.CanRemove(row.App, row.Items)).Select(row => row.App));
        appPicks.RemoveWhere(app => !allowed.Contains(app) || IsKept(app.Id));
        if (state.RecoveryError is string err) Notice(err, "Danger");

        var wall = new StackPanel();
        var sum = Text("", 12, "Muted");
        sum.VerticalAlignment = VerticalAlignment.Center;
        var clear = ButtonOf("Clear", null, "Quiet");
        var review = ButtonOf("Review removal", () => _ = RemoveSelected(catalog), "Primary");
        var category = new ComboBox
        {
            Width = 154, HorizontalAlignment = HorizontalAlignment.Left,
            ItemsSource = new[] { "All categories" }.Concat(Debloat.Apps.Select(app => app.Category).Distinct().OrderBy(name => name)),
            SelectedItem = debloatGroup
        };
        AutomationProperties.SetName(category, "App category");

        var prev = ButtonOf("Previous", null);
        var next = ButtonOf("Next", null);
        var range = Text("", 12, "Muted");
        range.VerticalAlignment = VerticalAlignment.Center;
        var pager = Split(range, Buttons(prev, next));
        const int pageSize = 16;
        var select = ButtonOf("Select matches", null);
        Button? recommend = null;
        var search = SearchField(SearchBox("Search apps", appQuery, value => { appQuery = value; appPage = 0; Draw(); }), "Search apps");
        var modes = new WrapPanel();
        var chips = new[] { "Installed", "Recommended", "All catalog apps" }.Select(name => ButtonOf(name, null)).ToArray();
        foreach (var chip in chips)
        {
            chip.Margin = new Thickness(0, 0, 7, 6);
            chip.Click += (_, _) =>
            {
                appFilter = (string)chip.Content;
                appPage = 0;
                UpdateFilters();
                Draw();
            };
            modes.Children.Add(chip);
        }
        modes.Children.Add(category);
        var filters = Split(modes, search);
        filters.Margin = new Thickness(0, 0, 0, 9);
        Page.Children.Add(filters);

        recommend = ButtonOf("Select recommended matches", () =>
        {
            foreach (var row in catalog.Where(row => MatchesFilter(row) && allowed.Contains(row.App) && row.App.Recommended && !IsKept(row.App.Id))) appPicks.Add(row.App);
            Draw();
        });
        recommend.IsEnabled = allowed.Any(app => app.Recommended && !IsKept(app.Id)) && state.RecoveryError is null;
        Full(Split(sum, Buttons(recommend, select, clear, review)));
        Page.Children.Add(wall);
        Page.Children.Add(pager);

        var installed = ButtonOf("Open Windows Installed Apps  →", () => Open("ms-settings:appsfeatures"));
        installed.HorizontalAlignment = HorizontalAlignment.Left;
        Page.Children.Add(installed);

        category.SelectionChanged += (_, _) => { debloatGroup = category.SelectedItem as string ?? "All categories"; appPage = 0; Draw(); };
        clear.Click += (_, _) => { appPicks.Clear(); Draw(); };
        select.Click += (_, _) =>
        {
            foreach (var match in catalog.Where(row => MatchesFilter(row) && allowed.Contains(row.App) && !IsKept(row.App.Id))) appPicks.Add(match.App);
            Draw();
        };
        prev.Click += (_, _) => { appPage--; Draw(); Scroll.ScrollToTop(); };
        next.Click += (_, _) => { appPage++; Draw(); Scroll.ScrollToTop(); };
        UpdateFilters();
        Draw();

        void UpdateFilters()
        {
            foreach (var chip in chips)
                chip.Style = StyleOf((string)chip.Content == appFilter ? "Primary" : "ButtonBase");
        }

        void UpdateSummary()
        {
            sum.Text = $"{appPicks.Count} selected  ·  {catalog.Count(row => row.Items.Length > 0)} catalog apps installed";
            clear.IsEnabled = appPicks.Count != 0;
            review.IsEnabled = appPicks.Count != 0 && state.RecoveryError is null;
        }

        bool MatchesFilter((StoreApp App, PackageInfo[] Items) row) => (appFilter == "All catalog apps" || row.Items.Length != 0) &&
            (appFilter != "Recommended" || row.App.Recommended && allowed.Contains(row.App)) &&
            (debloatGroup == "All categories" || debloatGroup == row.App.Category) && MatchesApp(row.App, appQuery);

        void Draw()
        {
            UpdateSummary();
            wall.Children.Clear();
            var matches = catalog.Where(MatchesFilter).ToArray();
            if (recommend is not null) recommend.IsEnabled = state.RecoveryError is null && matches.Any(row => allowed.Contains(row.App) && row.App.Recommended && !IsKept(row.App.Id));
            select.IsEnabled = state.RecoveryError is null && matches.Any(row => allowed.Contains(row.App) && !IsKept(row.App.Id));
            appPage = Math.Max(0, Math.Min(appPage, (matches.Length - 1) / pageSize));
            int offset = appPage * pageSize;
            range.Text = matches.Length == 0 ? "" : $"{offset + 1}–{Math.Min(offset + pageSize, matches.Length)} of {matches.Length} apps";
            pager.Visibility = matches.Length > pageSize ? Visibility.Visible : Visibility.Collapsed;
            prev.IsEnabled = appPage > 0;
            next.IsEnabled = offset + pageSize < matches.Length;
            foreach (var row in matches.Skip(offset).Take(pageSize))
            {
                var app = row.App;
                var installedHere = row.Items.Length != 0;
                FrameworkElement? action = null;
                if (allowed.Contains(app))
                {
                    var pick = DebloatCheck(app.Name, appPicks.Contains(app), value =>
                    {
                        if (value) appPicks.Add(app);
                        else appPicks.Remove(app);
                        UpdateSummary();
                    }, "Select for removal");
                    pick.IsEnabled = state.RecoveryError is null && !IsKept(app.Id);
                    action = KeepControls(app.Id, pick);
                }
                else if (!installedHere) action = StoreLink(app, "Find in Store");
                string badge = app.Category + (app.Recommended ? "  ·  Recommended if unused" : "  ·  Optional; review") +
                    (installedHere ? (allowed.Contains(app) ? "  ·  Installed" : "  ·  Protected dependency") : "  ·  Not installed");
                DebloatRow(wall, app.Name, app.Description, badge, action, string.Join("\n", app.Packages),
                    row.Items.Select(item => item.Icon).FirstOrDefault(icon => icon is not null), "box");
            }
            if (wall.Children.Count == 0)
                Notice(appQuery.Length == 0 && appFilter == "Installed" && debloatGroup == "All categories"
                    ? "No removable catalog apps were found for this account. Use All catalog apps to browse the catalog."
                    : "No apps match these filters.", parent: wall);
        }
    }

    private Task RemoveSelected((StoreApp App, PackageInfo[] Items)[] catalog)
    {
        var picks = catalog.Where(row => appPicks.Contains(row.App) && !IsKept(row.App.Id) && Debloat.CanRemove(row.App, row.Items)).ToArray();
        string title = picks.Length == 1 ? "Uninstall this app?" : $"Uninstall {picks.Length} apps?";
        if (picks.Length == 0 || !Confirm(title,
            "Only this Windows account is affected. App data may be removed. The Reinstall tab keeps package recovery links.",
            picks.Select(row => row.App.Name), "Uninstall selected", "box")) return Task.CompletedTask;

        return Run(async () =>
        {
            await Task.Run(() => recovery.SaveAppRecovery(picks));
            var results = await Debloat.RemoveApps(picks);
            foreach (var row in picks.Where(row => results.Any(r => r.Id == row.App.Id && r.Status == "Removed")))
                appPicks.Remove(row.App);
            await ReadPackages();
            var summary = Summarize("Apps removed", results, id => picks.First(p => p.App.Id == id).App.Name);
            return summary + await LogAndRead("App removal", summary);
        }, "Removing selected apps…");
    }

    private void ShowProvisioned()
    {
        var description = "These packages are staged by Windows for new accounts. Removing them here affects future accounts. Existing installations can be removed from Current user.";
        if (!admin)
        {
            AdminRequired(description + " Windows requires an administrator to scan and edit provisioning.", "--provisioned");
            return;
        }
        Notice(description);
        if (!scannedProvision || provisionError is not null)
        {
            Notice(provisionError ?? "Reading provisioned packages…", provisionError is null ? "Muted" : "Danger");
            return;
        }
        var rows = Debloat.Apps.Select(app => (App: app, Items: provisioned
            .Where(p => Debloat.Matches(app, p.DisplayName)).ToArray()))
            .Where(row => row.Items.Length != 0).ToArray();
        provisionPicks.RemoveWhere(app => IsKept(app.Id) || !rows.Any(row => row.App == app && Debloat.CanDeprovision(row.App,row.Items)));
        var list = new StackPanel();
        var sum = Text("", 12, "Muted");
        sum.VerticalAlignment = VerticalAlignment.Center;
        var review = ButtonOf("Review provisioning removal", () => _ = RemoveProvisioned(rows), "Primary");
        var clear = ButtonOf("Clear", null, "Quiet");
        clear.Click += (_, _) => { provisionPicks.Clear(); Draw(); };
        Full(Split(sum, Buttons(clear, review)));
        Page.Children.Add(list);
        Draw();

        void UpdateSummary()
        {
            sum.Text = $"{provisionPicks.Count} selected  ·  {rows.Length} catalog apps provisioned";
            review.IsEnabled = clear.IsEnabled = provisionPicks.Count != 0;
        }

        void Draw()
        {
            list.Children.Clear();
            UpdateSummary();
            foreach (var row in rows)
                DebloatRow(list, row.App.Name, row.App.Description, row.App.Category + (Debloat.CanDeprovision(row.App,row.Items) ? "  ·  Provisioned; manual review" : "  ·  Protected dependency"),
                    !Debloat.CanDeprovision(row.App,row.Items) ? null : KeepControls(row.App.Id, DebloatCheck(row.App.Name, provisionPicks.Contains(row.App), value =>
                    {
                        if (value && !IsKept(row.App.Id)) provisionPicks.Add(row.App);
                        else provisionPicks.Remove(row.App);
                        UpdateSummary();
                    }, "Select")));
            if (rows.Length == 0) Notice("No apps from the debloat catalog are staged for new accounts.", parent: list);
        }
    }

    private Task RemoveProvisioned((StoreApp App, ProvisionedPackage[] Items)[] catalog)
    {
        var picks = catalog.Where(row => provisionPicks.Contains(row.App) && !IsKept(row.App.Id) && Debloat.CanDeprovision(row.App,row.Items)).ToArray();
        if (picks.Length == 0 || !Confirm("Remove provisioning for new accounts?",
            "Windows will stop preinstalling these apps for new accounts. Restoring provisioning requires the original packages and any dependencies or licenses.",
            picks.Select(row => row.App.Name), "Remove provisioning", "box")) return Task.CompletedTask;
        return Run(async () =>
        {
            var result = await Debloat.RemoveProvisioned(picks);
            foreach (var row in picks.Where(row => result.Any(r => r.Id == row.App.Id && r.Status == "Removed")))
                provisionPicks.Remove(row.App);
            await ReadPackages();
            string summary = Summarize("Provisioned apps removed", result, id => picks.First(p => p.App.Id == id).App.Name);
            return summary + await LogAndRead("Removed app provisioning", summary);
        }, "Removing Windows app provisioning…");
    }

    private void ShowFeatures()
    {
        if (!admin)
        {
            AdminRequired("Use Windows servicing to disable or restore optional features. Windows requires administrator access.", "--features");
            return;
        }
        if (!scannedFeatures || featureError is not null)
        {
            Notice(featureError ?? "Reading optional Windows features…", featureError is null ? "Muted" : "Danger");
            return;
        }
        var items = WindowsFeatures.Items.SelectMany(feature => features.Where(state => WindowsFeatures.Matches(feature, state))
            .Select(state => (Feature: feature, State: state))).OrderByDescending(row => WindowsFeatures.Enabled(row.State))
            .ThenBy(row => row.Feature.Name).ToArray();
        featurePicks.RemoveWhere(id => !items.Any(row => row.State.Id == id && WindowsFeatures.Enabled(row.State)));
        var sum = Text("", 12, "Muted");
        sum.VerticalAlignment = VerticalAlignment.Center;
        var list = new StackPanel();
        var button = ButtonOf("Review disable", () => _ = ChangeFeatures(items.Where(row => featurePicks.Contains(row.State.Id)).ToArray(), false), "Primary");
        var clear = ButtonOf("Clear", null);
        clear.Click += (_, _) => { featurePicks.Clear(); Draw(); };
        var search = SearchField(SearchBox("Search Windows features", featureQuery, value => { featureQuery = value; Draw(); }), "Search Windows features");
        var filterBox = new ComboBox { Width = 145, ItemsSource = new[] { "All features", "Enabled", "Disabled" }, SelectedItem = featureFilter };
        filterBox.SelectionChanged += (_, _) => { featureFilter = filterBox.SelectedItem as string ?? "All features"; Draw(); };
        Page.Children.Add(Split(filterBox, search));
        Full(Split(sum, Buttons(clear, button)));
        Page.Children.Add(list);
        Draw();

        void Draw()
        {
            list.Children.Clear();
            foreach (var row in items.Where(row =>
                Contains(row.Feature.Name + " " + row.Feature.Description + " " + row.State.Id, featureQuery) &&
                (featureFilter == "All features" || (featureFilter == "Enabled" ? WindowsFeatures.Enabled(row.State) : WindowsFeatures.Disabled(row.State)))))
            {
                FrameworkElement? action = null;
                if (WindowsFeatures.Enabled(row.State))
                    action = DebloatCheck(row.Feature.Name, featurePicks.Contains(row.State.Id), value =>
                    {
                        if (value) featurePicks.Add(row.State.Id);
                        else featurePicks.Remove(row.State.Id);
                        UpdateSummary();
                    }, "Select to disable");
                else if (WindowsFeatures.Disabled(row.State) && row.Feature.Id != "SMB1Protocol" && row.Feature.Id != "MicrosoftWindowsPowerShellV2Root")
                    action = ButtonOf("Enable", () => _ = ChangeFeatures(new[] { row }, true));
                string status = WindowsFeatures.Enabled(row.State) ? "Enabled" :
                    WindowsFeatures.Disabled(row.State) ? "Disabled" : row.State.State;
                DebloatRow(list, row.Feature.Name, row.Feature.Description,
                    (row.Feature.Capability ? "Optional capability" : "Windows component") + "  ·  " + status, action, row.State.Id);
            }
            if (list.Children.Count == 0) Notice("No matching Windows features.", parent: list);
            UpdateSummary();
        }

        void UpdateSummary()
        {
            sum.Text = $"{featurePicks.Count} selected  ·  {items.Count(row => WindowsFeatures.Enabled(row.State))} enabled";
            clear.IsEnabled = button.IsEnabled = featurePicks.Count != 0;
        }
    }

    private string featureQuery = "";
    private string featureFilter = "All features";

    private Task ChangeFeatures((OptionalFeature Feature, FeatureState State)[] picks, bool enable)
    {
        if (picks.Length == 0 || !Confirm(enable ? "Enable optional feature?" : "Disable optional Windows features?",
            enable ? "Windows may download files or request a restart." : "Apps that depend on the selected features may stop working. Windows may request a restart.",
            picks.Select(row => row.Feature.Name), enable ? "Enable feature" : "Disable selected", "box")) return Task.CompletedTask;
        return Run(async () =>
        {
            var result = await WindowsFeatures.Change(picks, enable);
            foreach (var row in result.Where(row => row.Changed)) featurePicks.Remove(row.Id);
            await ReadPackages();
            string summary = Summarize(enable ? "Features enabled" : "Features disabled", result, id => picks.First(p => p.State.Id == id).Feature.Name);
            return summary + await LogAndRead("Changed optional features", summary);
        }, "Updating optional Windows features…");
    }

    private void ShowReinstall()
    {
        if (state.RecoveryError is string err)
        {
            Notice(err, "Danger");
            return;
        }
        if (!scannedApps || packageError is not null)
        {
            Notice(packageError ?? "Reading installed apps…", packageError is null ? "Muted" : "Danger");
            return;
        }
        Notice("Try Windows’ local package first. If it is unavailable, open the app in Microsoft Store. Reinstalling may leave previous app data unavailable.");
        int count = 0;
        foreach (var removed in state.Journal.RemovedApps.AsEnumerable().Reverse())
        {
            var app = Debloat.Apps.FirstOrDefault(item => item.Id == removed.Id);
            if (app is null) continue;
            var present = Debloat.Installed(app, inventory);
            if (present.Length > 0 && (removed.Families.Length == 0 ||
                removed.Families.All(f => present.Any(item => f.Equals(item.Family, StringComparison.OrdinalIgnoreCase))))) continue;
            count++;
            var local = ButtonOf("Try local reinstall", () => _ = Reinstall(app, removed));
            var store = StoreLink(app, "Microsoft Store");
            local.IsEnabled = removed.Families.Length > 0;
            DebloatRow(Page, app.Name, app.Description, app.Category, Buttons(local, store), fallback: "box");
        }
        if (count == 0) Notice("No removed apps need reinstalling.");
    }

    private Task Reinstall(StoreApp app, RemovedApp entry) => Run(async () =>
    {
        try { await Debloat.RegisterApp(app, entry.Families); }
        catch (Exception error)
        {
            if (Confirm("Local package unavailable", error.Message, new[] { app.Name }, "Open Microsoft Store", "box"))
                Open(StoreUri(app));
            await ReadPackages();
            return "Local reinstall incomplete · " + app.Name;
        }
        await ReadPackages();
        return app.Name + " reinstalled" + await LogAndRead("Reinstalled app", app.Name);
    }, "Checking for a local package…");

    private string Summarize(string title, OpResult[] result, Func<string, string> names)
    {
        int changed = result.Count(row => row.Changed);
        int restart = result.Count(row => row.Status == "Restart required");
        var errors = result.Where(row => row.Status == "Failed").Select(row => names(row.Id) + " · " + row.Error).ToArray();
        string summary = $"{title} · {changed} changed" + (restart > 0 ? " · Restart required" : "") +
            (errors.Length == 0 ? "" : $" · {errors.Length} need attention");
        if (errors.Length > 0) Confirm("Review Windows results", summary, errors, "Close", "error", single: true);
        return summary;
    }

    private CheckBox DebloatCheck(string name, bool selected, Action<bool> changed, string label)
    {
        var box = new CheckBox { Content = label, IsChecked = selected, Padding = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, label + " · " + name);
        box.Click += (_, _) => changed(box.IsChecked == true);
        return box;
    }

    private void DebloatRow(Panel list, string name, string desc, string badge, FrameworkElement? action, string? detail = null,
        System.Windows.Media.ImageSource? icon = null, string? fallback = null)
    {
        var info = new StackPanel { Margin = new Thickness(0, 0, 12, 0), ToolTip = detail };
        var title = Text(name, 14, bold: true);
        title.Margin = new Thickness(0, 0, 0, 4);
        info.Children.Add(title);
        info.Children.Add(Body(desc));
        var meta = GuidanceBadge(badge, badge.IndexOf("Protected", StringComparison.OrdinalIgnoreCase) >= 0 ? "Danger" : badge.IndexOf("Recommended", StringComparison.OrdinalIgnoreCase) >= 0 ? "Accent" : "Muted", detail);
        meta.Margin = new Thickness(0, 5, 0, 0);
        info.Children.Add(meta);
        if (action is not null) action.VerticalAlignment = VerticalAlignment.Center;
        FrameworkElement left = info;
        if (icon is not null || fallback is not null)
        {
            var row = new DockPanel();
            var mark = AppMark(icon, fallback ?? "box");
            DockPanel.SetDock(mark, Dock.Left);
            row.Children.Add(mark);
            row.Children.Add(info);
            left = row;
        }
        var card = Shell(action is null ? left : Split(left, action), inset: 10);
        card.Margin = new Thickness(0, 0, 0, 6);
        list.Children.Add(card);
    }

    private string inventoryQuery = "";

    private void ShowPackageInventory()
    {
        if (!scannedApps || packageError is not null)
        {
            Notice(packageError ?? "Reading installed packages…", packageError is null ? "Muted" : "Danger");
            return;
        }
        var list = new StackPanel();
        var search = SearchField(SearchBox("Search package names", inventoryQuery, value => { inventoryQuery = value; Draw(); }), "Search package names");
        Page.Children.Add(Split(Body("All registered app packages for this account. Use the Current user tab to review catalog removals."), search));
        Page.Children.Add(list);
        Draw();

        void Draw()
        {
            list.Children.Clear();
            var matches = inventory.GroupBy(item => item.Family, StringComparer.OrdinalIgnoreCase)
                .Select(group => new { Item = group.First(), Icon = group.Select(item => item.Icon).FirstOrDefault(icon => icon is not null), Protected = group.Any(item => item.NonRemovable || Debloat.IsProtectedName(item.Name)) })
                .Select(row => new { Row = row, App = Debloat.Apps.FirstOrDefault(a => Debloat.Matches(a, row.Item.Name)) })
                .Where(row => Contains((row.App?.Name ?? row.Row.Item.DisplayName) + " " + row.Row.Item.Family, inventoryQuery))
                .OrderBy(row => row.App?.Name ?? row.Row.Item.DisplayName ?? row.Row.Item.Name);
            foreach (var item in matches)
            {
                var package = item.Row.Item;
                var store = item.App is null ? null : StoreLink(item.App, "Find in Store");
                DebloatRow(list, item.App?.Name ?? package.DisplayName ?? package.Name, package.Family,
                    item.Row.Protected ? "Protected dependency" : item.App is null ? "Installed · Outside removal catalog" : "Installed · Catalog match", store, package.FullName, item.Row.Icon, "box");
            }
            if (list.Children.Count == 0) Notice("No packages match this search.", parent: list);
        }
    }

    private static bool MatchesApp(StoreApp app, string input) =>
        Contains(app.Name + " " + app.Description + " " + app.Category + " " + string.Join(" ", app.Packages), input);
    private static string StoreUri(StoreApp app) => "ms-windows-store://search/?query=" + Uri.EscapeDataString(app.Search);
    private Button StoreLink(StoreApp app, string title)
    {
        var button = ButtonOf(title, () => Open(StoreUri(app)), "Quiet");
        AutomationProperties.SetName(button, title + " · " + app.Name);
        return button;
    }
}
