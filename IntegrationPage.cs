using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Vyperia.Optimizer;

public partial class MainWindow
{
    private bool machineEnv;
    private string envSearch = "";

    private void ShowIntegrator()
    {
        Heading("Integrator", "Add a Vyperia desktop menu entry or edit user and system environment variables.");
        var menu = new StackPanel();
        menu.Children.Add(Text("Desktop context menu", 16, bold: true));
        menu.Children.Add(Body("Add Open Vyperia Optimizer to the desktop background menu. On Windows 11, open Show more options."));
        var settings = IntegrationTools.MenuSettings;
        var existing = settings.Select(item => item.Read()).ToArray();
        var target = new[] { SavedValue.Text("Open Vyperia Optimizer", false), SavedValue.Text(DesktopIntegration.Executable, false),
            SavedValue.Text("\"" + DesktopIntegration.Executable + "\" --show", false) };
        var add = ButtonOf("Add or update shortcut", () =>
        {
            if (Confirm("Add Vyperia to the desktop menu?", "The shortcut opens the current copy of Vyperia.",
                Array.Empty<string>(), "Add shortcut", "layout"))
                _ = ChangeChecked(settings.Select((item, i) => (item, target[i], (SavedValue?)existing[i])).ToArray(), "Adding desktop shortcut…");
        });
        add.IsEnabled = state.RecoveryError is null && !existing.SequenceEqual(target);
        var remove = ButtonOf("Remove shortcut", () =>
        {
            if (Confirm("Remove Vyperia from the desktop menu?", "Windows removes the Vyperia shortcut for this account.",
                Array.Empty<string>(), "Remove shortcut", "layout"))
                _ = ChangeChecked(settings.Select((item, i) => (item, SavedValue.Missing, (SavedValue?)existing[i])).Reverse().ToArray(), "Removing desktop shortcut…");
        });
        remove.IsEnabled = state.RecoveryError is null && existing.Any(value => value.Kind != "absent");
        menu.Children.Add(Buttons(add, remove));
        Full(menu);

        var photoPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Windows Photo Viewer\PhotoViewer.dll");
        if (System.IO.File.Exists(photoPath))
        {
            var image = new StackPanel();
            image.Children.Add(Text("Classic Windows Photo Viewer", 16, bold: true));
            image.Children.Add(Buttons(ButtonOf("Open an image", () =>
            {
                var picker = new Microsoft.Win32.OpenFileDialog { Filter = "Image files|*.jpg;*.jpeg;*.png;*.gif;*.bmp;*.tif;*.tiff;*.ico",
                    CheckFileExists = true, DereferenceLinks = true };
                if (picker.ShowDialog(this) == true)
                    Open(WindowsTools.SystemExe("rundll32.exe"), AppDownloads.QuoteArg(photoPath) + ",ImageView_Fullscreen " + AppDownloads.QuoteArg(picker.FileName));
            })));
            Full(image);
        }

        SectionTitle("Environment variables");
        var view = Choice(new[] { "Current user", "System" }, machineEnv ? "System" : "Current user", "Variable scope");
        view.HorizontalAlignment = HorizontalAlignment.Left;
        view.SelectionChanged += (_, _) => { machineEnv = view.SelectedIndex == 1; Render(); };
        var vars = IntegrationTools.Variables(machineEnv);
        var list = new StackPanel();
        var filter = new StackPanel();
        Page.Children.Add(filter);
        var edit = new StackPanel();
        var name = ToolField(edit, "Variable name", "");
        var valueBox = ToolField(edit, "Variable value", "");
        var expand = PreferenceToggle("Expand references such as %USERPROFILE%", false, _ => { });
        edit.Children.Add(expand);
        var apply = ButtonOf("Save variable", () => SaveEnv(false), "Primary");
        var delete = ButtonOf("Delete variable", () => SaveEnv(true));
        apply.IsEnabled = delete.IsEnabled = (!machineEnv || admin) && state.RecoveryError is null;
        edit.Children.Add(Buttons(apply, delete, ButtonOf("Windows environment variables", () => Open("rundll32.exe", "sysdm.cpl,EditEnvironmentVariables"))));
        if (machineEnv && !admin) edit.Children.Add(ButtonOf("Reopen as administrator", () => ReopenAdmin("--integrator")));
        Full(edit);
        Page.Children.Add(list);
        filter.Children.Add(Split(view, SearchField(SearchBox("Search variables", envSearch, value => { envSearch = value; Draw(); }), "Search variables")));
        Draw();

        void Draw()
        {
            list.Children.Clear();
            foreach (var item in vars.Where(pair => Contains(pair.Key, envSearch)).OrderBy(pair => pair.Key))
            {
                var content = new StackPanel();
                content.Children.Add(Text(item.Key, 14, bold: true));
                var display = Text(item.Value.Data, 11, "Muted");
                display.TextTrimming = TextTrimming.CharacterEllipsis;
                display.TextWrapping = TextWrapping.NoWrap;
                content.Children.Add(display);
                var button = ButtonOf("Edit", () =>
                {
                    name.Text = item.Key;
                    valueBox.Text = item.Value.Data;
                    expand.IsChecked = item.Value.Kind == "expand";
                    name.Focus();
                }, "Quiet");
                var card = Shell(Split(content, button), inset: 9);
                card.Margin = new Thickness(0, 0, 0, 6);
                list.Children.Add(card);
            }
        }

        void SaveEnv(bool deleting)
        {
            try
            {
                var setting = IntegrationTools.Variable(name.Text.Trim(), machineEnv);
                var original = vars.TryGetValue(setting.Name, out var prior) ? prior : SavedValue.Missing;
                if (valueBox.Text.Length > 32767 || valueBox.Text.IndexOf('\0') >= 0)
                    throw new FormatException("Enter a value of up to 32,767 characters.");
                if (!Confirm(deleting ? "Delete environment variable?" : "Save environment variable?",
                    "New processes will see the change. The original value is saved in Recovery.",
                    new[] { (machineEnv ? "System" : "Current user") + " · " + setting.Name },
                    deleting ? "Delete variable" : "Save variable", "layout")) return;
                _ = Run(async () =>
                {
                    var targetVal = deleting ? SavedValue.Missing : SavedValue.Text(valueBox.Text, expand.IsChecked == true);
                    await Task.Run(() =>
                    {
                        recovery.Apply(setting, targetVal, original);
                        IntegrationTools.NotifyEnv();
                    });
                    await ReadLocal();
                    return "Environment variables updated";
                }, "Updating environment variable…");
            }
            catch (Exception error) { Confirm("Invalid environment variable", error.Message, Array.Empty<string>(), "Close", "error", single: true); }
        }
    }
}
