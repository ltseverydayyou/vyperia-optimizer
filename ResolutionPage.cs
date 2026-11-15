using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;

namespace Vyperia.Optimizer;

public partial class MainWindow
{
    private const string ResolutionPage = "Resolution";
    private static readonly string[] Sizes = { "App default", "Pixels", "Percent of display" };
    private static readonly string[] Engines = { "Standard app", "Unity", "Unreal Engine" };
    private static readonly string[] Priorities = { "Below normal", "Normal", "Above normal" };
    private static readonly int[] PriorityCodes = { 0x4000, 0x20, 0x8000 };
    private readonly Dictionary<IntPtr, (long Started, ResolutionTools.Placement Before)> placements = new();
    private readonly Dictionary<uint, (long Started, int Before)> priorityBefore = new();
    private List<WindowChoice>? resList;
    private WindowChoice? resWindow;
    private AppResolution? resDraft;
    private bool windowSizing;

    private void ShowResolution()
    {
        Heading("App resolution", "Adjust how many pixels a compatible game renders, or change a window's dimensions.");
        resList ??= ResolutionTools.Windows();
        var target = new StackPanel();
        target.Children.Add(Text("Choose an app", 17, bold: true));
        var running = Picker(resList, "Running window", resWindow is null ? -1 : resList.IndexOf(resWindow), 380);
        running.SelectionChanged += (_, _) =>
        {
            if (running.SelectedItem is WindowChoice win) SelectResolution(win.Path, win);
        };
        var saved = prefs.ResolutionProfiles.OrderBy(row => Path.GetFileName(row.Path), StringComparer.OrdinalIgnoreCase).ToArray();
        var savedPaths = saved.Select(row => Path.GetFileName(row.Path) + " · " + Path.GetDirectoryName(row.Path)).ToArray();
        var profiles = Picker(savedPaths, "Saved app profile", -1, 380);
        profiles.SelectionChanged += (_, _) =>
        {
            if (profiles.SelectedIndex >= 0) SelectResolution(saved[profiles.SelectedIndex].Path, FindResolutionWindow(saved[profiles.SelectedIndex].Path));
        };
        var pick = new WrapPanel { Margin = new Thickness(0, 9, 0, 4) };
        pick.Children.Add(ResolutionField("Running window", running));
        if (saved.Length != 0) pick.Children.Add(ResolutionField("Saved app profile", profiles));
        target.Children.Add(pick);
        target.Children.Add(Buttons(ButtonOf("Refresh windows", RefreshResolution), ButtonOf("Browse executable", BrowseResolution)));
        if (resDraft is AppResolution current)
        {
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 0, 0) };
            bar.Children.Add(AppMark(AppIcons.FileIcon(current.Path), "layout"));
            var labels = new StackPanel();
            labels.Children.Add(Text(Path.GetFileName(current.Path), 15, bold: true));
            var caption = Body(resWindow?.Title ?? "No running window selected");
            caption.ToolTip = current.Path;
            labels.Children.Add(caption);
            bar.Children.Add(labels);
            target.Children.Add(bar);
        }
        else target.Children.Add(Body("Select a running game or browse for its executable."));
        Full(target);
        if (resDraft is not AppResolution draft) return;

        Page.Children.Add(Buttons(
            ButtonOf("Internal render resolution", () => { windowSizing = false; Render(); }, windowSizing ? "ButtonBase" : "Primary"),
            ButtonOf("Window size", () => { windowSizing = true; Render(); }, windowSizing ? "Primary" : "ButtonBase")));
        if (windowSizing) ShowWindowSizing(draft);
        else ShowRenderScale(draft);
        ShowResolutionPerformance(draft);
    }

    private void ShowRenderScale(AppResolution draft)
    {
        var form = new StackPanel();
        Full(form);
        if (ResolutionTools.IsRoblox(draft.Path))
        {
            form.Children.Add(Text("Roblox render resolution", 17, bold: true));
            form.Children.Add(Body("Roblox controls its own render resolution. Its Windows player offers graphics quality levels, with no custom resolution scale."));
            form.Children.Add(Buttons(ButtonOf("Roblox graphics settings help",
                () => Open("https://en.help.roblox.com/hc/en-us/articles/203314310-Graphics-Quality"))));
            return;
        }

        form.Children.Add(Text("Render scale", 17, bold: true));
        form.Children.Add(Body("Reduce the 3D render resolution and keep the game window at its current size."));
        var engine = Picker(Engines, "Game engine", draft.Engine, 170);
        form.Children.Add(ResolutionField("Game engine", engine));
        var support = Body("");
        support.Margin = new Thickness(0, 0, 0, 9);
        form.Children.Add(support);
        var unreal = new StackPanel();
        form.Children.Add(unreal);
        var scale = ResolutionInput("Render scale percentage", draft.Render?.ToString("0.################", CultureInfo.InvariantCulture) ?? "", 125);
        var fps = ResolutionInput("FPS cap", draft.Fps?.ToString(CultureInfo.InvariantCulture) ?? "", 109);
        var fields = new WrapPanel();
        fields.Children.Add(ResolutionField("Render scale (%)", scale));
        fields.Children.Add(ResolutionField("FPS cap", fps));
        unreal.Children.Add(fields);
        var pixelated = new CheckBox
        {
            Content = "Pixelated upscaling", IsChecked = draft.Pixelated, Margin = new Thickness(0, 0, 0, 8),
            ToolTip = "Requests nearest-neighbor filtering and turns off anti-aliasing where the game supports it."
        };
        unreal.Children.Add(pixelated);
        var preview = Body("");
        preview.Margin = new Thickness(0, 0, 0, 8);
        unreal.Children.Add(preview);
        var cmd = Text("", 12.5, "Muted");
        cmd.Margin = new Thickness(0, 0, 0, 9);
        unreal.Children.Add(cmd);
        var play = ButtonOf("Launch with render settings", () => TryResolution(() =>
        {
            var item = ReadDraft();
            string args = item.RenderArgs();
            if (args.Length == 0 || !Confirm("Launch " + Path.GetFileName(item.Path) + "?",
                    admin ? "The game will receive these options and may inherit Vyperia's administrator access."
                          : "The game will receive these render settings on launch.",
                    new[] { args }, "Launch", "game")) return;
            resDraft = item;
            _ = Run(async () =>
            {
                await Task.Run(() => ResolutionTools.Launch(item.Path, args));
                return "Game launched with the requested render settings";
            }, "Launching game…");
        }), "Primary");
        var copy = ButtonOf("Copy launch arguments", () => TryResolution(() => CopyText(ReadDraft().RenderArgs(), "Launch arguments copied")));
        var console = ButtonOf("Copy console commands", () => TryResolution(() =>
            CopyText(string.Join(Environment.NewLine, ReadDraft().RenderCommands()), "Console commands copied")));
        var save = ButtonOf("Save for this app", () => TryResolution(() => SaveResolution(ReadDraft())));
        unreal.Children.Add(Buttons(play, copy, console));
        form.Children.Add(Buttons(save, RemoveResolutionButton(draft)));
        var client = resWindow is WindowChoice win ? ResolutionTools.CurrentClientSize(win) : null;

        AppResolution ReadDraft()
        {
            var item = draft.Copy();
            item.Engine = engine.SelectedIndex;
            if (item.Engine == 2)
            {
                item.Render = string.IsNullOrWhiteSpace(scale.Text) ? null : ReadPercent(scale.Text, 200, "Render scale");
                item.Fps = string.IsNullOrWhiteSpace(fps.Text) ? null : ReadWhole(fps.Text, 0, 1000, "FPS cap");
                item.Pixelated = pixelated.IsChecked == true;
            }
            return item;
        }

        void Preview()
        {
            bool supported = engine.SelectedIndex == 2;
            unreal.Visibility = supported ? Visibility.Visible : Visibility.Collapsed;
            support.Text = supported
                ? "Close the game before relaunching. Games can ignore launch arguments. Leave fields blank to use the game's settings. An FPS cap of 0 requests no cap."
                : "Check the game's graphics settings for Render Scale or Resolution Scale. Vyperia can send internal render settings to compatible Unreal games.";
            try
            {
                var item = ReadDraft();
                if (supported && item.Render is double percent && client is { } size)
                {
                    var (width, height) = size;
                    int rw = Math.Max(1, (int)Math.Round(width * percent / 100));
                    int rh = Math.Max(1, (int)Math.Round(height * percent / 100));
                    preview.Text = $"Estimated 3D render size {rw} × {rh}  ·  Window {width} × {height}";
                }
                else preview.Text = "";
                resDraft = item;
                cmd.Text = item.RenderArgs();
                play.IsEnabled = copy.IsEnabled = console.IsEnabled = cmd.Text.Length != 0;
                pixelated.IsEnabled = item.Render is > 0 and < 100;
                save.IsEnabled = supported;
            }
            catch (ArgumentException error)
            {
                preview.Text = error.Message;
                cmd.Text = "";
                play.IsEnabled = copy.IsEnabled = console.IsEnabled = save.IsEnabled = false;
            }
        }

        engine.SelectionChanged += (_, _) => Preview();
        scale.TextChanged += (_, _) => Preview();
        fps.TextChanged += (_, _) => Preview();
        pixelated.Click += (_, _) => Preview();
        Preview();
    }

    private void ShowWindowSizing(AppResolution draft)
    {
        var form = new StackPanel();
        form.Children.Add(Text("Window size", 17, bold: true));
        var dim = ResolutionTools.DisplaySize(resWindow, new WindowInteropHelper(this).Handle);
        var fields = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var sizing = Picker(Sizes, "Window size input", draft.Sizing, 170);
        var width = ResolutionInput("Width in pixels", draft.Width.ToString(CultureInfo.InvariantCulture), 103);
        var height = ResolutionInput("Height in pixels", draft.Height.ToString(CultureInfo.InvariantCulture), 103);
        var percent = ResolutionInput("Size percentage", draft.Percent.ToString("0.####", CultureInfo.InvariantCulture), 111);
        var wField = ResolutionField("Width (px)", width);
        var hField = ResolutionField("Height (px)", height);
        var pField = ResolutionField("Percent (%)", percent);
        fields.Children.Add(ResolutionField("Input", sizing));
        fields.Children.Add(wField);
        fields.Children.Add(hField);
        fields.Children.Add(pField);
        form.Children.Add(fields);
        var center = new CheckBox { Content = "Center when resizing", IsChecked = draft.Center, Margin = new Thickness(0, 4, 0, 8) };
        form.Children.Add(center);
        var readout = Body("");
        readout.Margin = new Thickness(0, 0, 0, 7);
        form.Children.Add(readout);
        var client = resWindow is WindowChoice open ? ResolutionTools.CurrentClientSize(open) : null;
        string currentSize = client is { } actual ? $"  ·  Current {actual.Width} × {actual.Height}" : "";
        var resize = ButtonOf("Resize running window", null, "Primary");
        var undo = ButtonOf("Restore window", RestoreResolutionWindow);
        undo.IsEnabled = resWindow is WindowChoice restore && placements.TryGetValue(restore.Handle, out var original) && original.Started == restore.Started;
        form.Children.Add(Buttons(resize, undo));
        Full(form);

        var launch = new StackPanel();
        launch.Children.Add(Text("Launch options", 17, bold: true));
        var hint = Body("Launch the selected app at a different window size. Unity and Unreal games may override these settings.");
        hint.Margin = new Thickness(0, 5, 0, 9);
        launch.Children.Add(hint);
        var engine = Picker(Engines, "Game engine", draft.Engine, 170);
        var windowed = new CheckBox { Content = "Request windowed mode", IsChecked = draft.ForceWindowed, Margin = new Thickness(0, 5, 0, 7) };
        launch.Children.Add(ResolutionField("Game engine", engine));
        launch.Children.Add(windowed);
        var args = ResolutionInput("Additional launch arguments", draft.Arguments, double.NaN, max: 4096);
        args.HorizontalAlignment = HorizontalAlignment.Stretch;
        launch.Children.Add(ResolutionField("Additional launch arguments", args));
        var launchLine = Text("", 12.5, "Muted");
        launchLine.Margin = new Thickness(0, 1, 0, 10);
        launch.Children.Add(launchLine);
        var copy = ButtonOf("Copy launch arguments", () =>
        {
            TryResolution(() =>
            {
                var item = ReadDraft();
                string options = item.WindowArgs(dim.Width, dim.Height);
                if (options.Length == 0) return;
                Clipboard.SetText(options);
                Status("Launch arguments copied");
            });
        });
        var play = ButtonOf("Launch with profile", () => TryResolution(() =>
        {
            var item = ReadDraft();
            string options = item.WindowArgs(dim.Width, dim.Height);
            if (!Confirm("Launch " + Path.GetFileName(item.Path) + "?", admin
                    ? "The app will receive these options and may inherit Vyperia's administrator access."
                    : "The app will receive these startup options.",
                    options.Length == 0 ? Array.Empty<string>() : new[] { options }, "Launch", "game")) return;
            resDraft = item;
            _ = Run(async () =>
            {
                uint pid = await Task.Run(() => ResolutionTools.Launch(item.Path, options));
                if (item.Engine != 0 || item.Sizing == 0) return "Launched " + Path.GetFileName(item.Path);
                var win = await Task.Run(() => ResolutionTools.WaitForWindow(item.Path, pid));
                if (win is null) return "App launched. Refresh windows to apply its saved size.";
                var screen = ResolutionTools.DisplaySize(win, IntPtr.Zero);
                if (item.Size(screen.Width, screen.Height) is not { } size) return "App launched";
                resList = ResolutionTools.Windows();
                resWindow = resList.FirstOrDefault(row => row.Handle == win.Handle && row.Started == win.Started) ?? win;
                return await ResizeSelected(win, size, item.Center);
            }, "Launching app…");
        }), "Primary");
        var save = ButtonOf("Save for this app", () => TryResolution(() => SaveResolution(ReadDraft())));
        launch.Children.Add(Buttons(play, copy, save, RemoveResolutionButton(draft)));
        Full(launch);

        AppResolution ReadDraft()
        {
            var result = draft.Copy();
            result.Sizing = sizing.SelectedIndex;
            result.Center = center.IsChecked == true;
            result.Engine = engine.SelectedIndex;
            result.ForceWindowed = windowed.IsChecked == true;
            result.Arguments = args.Text.Trim();
            if (result.Sizing == 1)
            {
                result.Width = ReadWhole(width.Text, 1, 16384, "Width");
                result.Height = ReadWhole(height.Text, 1, 16384, "Height");
            }
            if (result.Sizing == 2) result.Percent = ReadPercent(percent.Text, 100, "Window percentage");
            return result;
        }

        void Preview()
        {
            wField.Visibility = hField.Visibility = sizing.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            pField.Visibility = sizing.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
            windowed.Visibility = engine.SelectedIndex == 0 ? Visibility.Collapsed : Visibility.Visible;
            try
            {
                var item = ReadDraft();
                var size = item.Size(dim.Width, dim.Height);
                string screen = $"{dim.Width} × {dim.Height} display" + currentSize;
                readout.Text = size is { } value ? $"{value.Width} × {value.Height} requested  ·  {screen}" : screen;
                string options = item.WindowArgs(dim.Width, dim.Height);
                launchLine.Text = options;
                resDraft = item;
                copy.IsEnabled = options.Length > 0;
                resize.IsEnabled = size.HasValue && resWindow is not null;
                save.IsEnabled = play.IsEnabled = true;
            }
            catch (ArgumentException error)
            {
                readout.Text = error.Message;
                launchLine.Text = "";
                copy.IsEnabled = resize.IsEnabled = save.IsEnabled = play.IsEnabled = false;
            }
        }
        sizing.SelectionChanged += (_, _) => Preview();
        engine.SelectionChanged += (_, _) => Preview();
        center.Click += (_, _) => Preview();
        windowed.Click += (_, _) => Preview();
        foreach (var input in new[] { width, height, percent, args }) input.TextChanged += (_, _) => Preview();
        resize.Click += (_, _) => ResizeWindow(ReadDraft);
        Preview();
    }

    private Button RemoveResolutionButton(AppResolution draft)
    {
        var button = ButtonOf("Remove saved profile", () => DeleteResolution(draft.Path), "Quiet");
        button.IsEnabled = prefs.ResolutionProfiles.Any(row => SamePath(row.Path, draft.Path));
        return button;
    }

    private void ShowResolutionPerformance(AppResolution draft)
    {
        var extra = new StackPanel();
        extra.Children.Add(Text("App performance", 17, bold: true));
        extra.Children.Add(Body("Set CPU priority for the selected running process. Set its GPU preference for future launches."));
        var priority = Picker(Priorities, "CPU priority", 1, 157);
        var controls = new WrapPanel { Margin = new Thickness(0, 9, 0, 0) };
        controls.Children.Add(ResolutionField("CPU priority", priority));
        var applyCpu = ButtonOf("Apply CPU priority", () => ApplyPriority(priority.SelectedIndex));
        var undoCpu = ButtonOf("Restore CPU priority", RestorePriority);
        controls.Children.Add(Buttons(applyCpu, undoCpu,
            ButtonOf("GPU preference", () => { gpuExe = draft.Path; Go(Power); _ = Refresh(); })));
        priority.IsEnabled = applyCpu.IsEnabled = resWindow is not null;
        undoCpu.IsEnabled = resWindow is WindowChoice chosen && priorityBefore.TryGetValue(chosen.Pid, out var savedCpu) &&
            savedCpu.Started == chosen.Started;
        extra.Children.Add(controls);
        Full(extra);
    }

    private static ComboBox Picker(System.Collections.IEnumerable items, string name, int index, double width)
    {
        var box = new ComboBox { ItemsSource = items, SelectedIndex = index, Width = width, MaxDropDownHeight = 300 };
        AutomationProperties.SetName(box, name);
        return box;
    }

    private TextBox ResolutionInput(string name, string value, double width, int max = 16)
    {
        var box = new TextBox { Width = width, Text = value, MaxLength = max };
        AutomationProperties.SetName(box, name);
        return box;
    }

    private StackPanel ResolutionField(string name, FrameworkElement input)
    {
        input.Margin = new Thickness(0, 4, 0, 0);
        return new StackPanel { Margin = new Thickness(0, 0, 9, 8), Children = { Text(name, 12, "Muted"), input } };
    }

    private static int ReadWhole(string value, int min, int max, string name)
    {
        if (int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number >= min && number <= max)
            return number;
        throw new ArgumentException($"{name} must be a whole number from {min} to {max}.");
    }

    private static double ReadPercent(string value, int max, string name)
    {
        if (double.TryParse(value.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number)
                && number > 0 && number <= max)
            return number;
        throw new ArgumentException($"{name} must be greater than 0 and at most {max}%.");
    }

    private static bool SamePath(string first, string second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
    private WindowChoice? FindResolutionWindow(string path) => resList?.FirstOrDefault(win => SamePath(win.Path, path));

    private void SelectResolution(string path, WindowChoice? win)
    {
        resWindow = win;
        resDraft = prefs.ResolutionProfiles.FirstOrDefault(row => SamePath(row.Path, path)) ??
            new AppResolution { Path = path, Sizing = 1, Center = true, ForceWindowed = true };
        Render();
    }

    private void RefreshResolution()
    {
        resList = ResolutionTools.Windows();
        resWindow = resWindow is WindowChoice old ? resList.FirstOrDefault(win => win.Handle == old.Handle && win.Started == old.Started) : null;
        if (resWindow is null && resDraft is AppResolution draft) resWindow = FindResolutionWindow(draft.Path);
        foreach (var key in placements.Keys.Where(key => !resList.Any(win => win.Handle == key && win.Started == placements[key].Started)).ToArray())
            placements.Remove(key);
        foreach (var pid in priorityBefore.Keys.Where(pid => !resList.Any(win => win.Pid == pid && win.Started == priorityBefore[pid].Started)).ToArray())
            priorityBefore.Remove(pid);
        Render();
    }

    private void BrowseResolution()
    {
        var file = new OpenFileDialog { Title = "Choose a game or app", Filter = "Windows executables (*.exe)|*.exe", CheckFileExists = true };
        if (file.ShowDialog(this) == true && Catalog.IsGpuPath(file.FileName))
            SelectResolution(file.FileName, FindResolutionWindow(file.FileName));
    }

    private void SaveResolution(AppResolution row)
    {
        resDraft = row;
        SavePreferences(next => next.ResolutionProfiles = next.ResolutionProfiles.Where(item => !SamePath(item.Path, row.Path)).Append(row).ToList());
    }

    private void DeleteResolution(string path)
    {
        if (!Confirm("Remove saved profile?", "Delete the saved launch and size settings for " + Path.GetFileName(path) + ".",
                Array.Empty<string>(), "Remove", "layout")) return;
        SavePreferences(next => next.ResolutionProfiles = next.ResolutionProfiles.Where(item => !SamePath(item.Path, path)).ToList());
    }

    private void ResizeWindow(Func<AppResolution> read)
    {
        if (resWindow is not WindowChoice win) return;
        TryResolution(() =>
        {
            var item = read();
            var display = ResolutionTools.DisplaySize(win, IntPtr.Zero);
            if (item.Size(display.Width, display.Height) is not { } size) return;
            resDraft = item;
            _ = Run(() => ResizeSelected(win, size, item.Center), "Resizing the selected window…");
        });
    }

    private async Task<string> ResizeSelected(WindowChoice win, (int Width, int Height) size, bool center)
    {
        if (!placements.TryGetValue(win.Handle, out var orig) || orig.Started != win.Started)
            placements[win.Handle] = (win.Started, await Task.Run(() => ResolutionTools.ReadPlacement(win)));
        var actual = await Task.Run(() => ResolutionTools.Resize(win, size.Width, size.Height, center));
        return actual == size ? $"Window set to {actual.Width} × {actual.Height}" :
            $"App accepted {actual.Width} × {actual.Height} for the {size.Width} × {size.Height} request";
    }

    private void RestoreResolutionWindow()
    {
        if (resWindow is not WindowChoice win || !placements.TryGetValue(win.Handle, out var row) || row.Started != win.Started) return;
        _ = Run(async () =>
        {
            await Task.Run(() => ResolutionTools.Restore(win, row.Before));
            placements.Remove(win.Handle);
            return "Window placement restored";
        }, "Restoring the selected window…");
    }

    private void ApplyPriority(int chosen)
    {
        if (resWindow is not WindowChoice win || chosen < 0) return;
        _ = Run(async () =>
        {
            if (!priorityBefore.TryGetValue(win.Pid, out var prior) || prior.Started != win.Started)
                priorityBefore[win.Pid] = (win.Started, await Task.Run(() => ResolutionTools.Priority(win)));
            await Task.Run(() => ResolutionTools.SetPriority(win, PriorityCodes[chosen]));
            return $"CPU priority set to {Priorities[chosen].ToLowerInvariant()}";
        }, "Setting CPU priority…");
    }

    private void RestorePriority()
    {
        if (resWindow is not WindowChoice win || !priorityBefore.TryGetValue(win.Pid, out var prior) || prior.Started != win.Started)
        { Status("No CPU priority change to restore for this window."); return; }
        _ = Run(async () =>
        {
            await Task.Run(() => ResolutionTools.SetPriority(win, prior.Before));
            priorityBefore.Remove(win.Pid);
            return "CPU priority restored";
        }, "Restoring CPU priority…");
    }

    private void TryResolution(Action action)
    {
        try { action(); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        { Status(error.Message, "Danger"); }
    }
}
