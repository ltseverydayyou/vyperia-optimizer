using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Vyperia.Optimizer;

public partial class MainWindow
{
    private void ShowPower()
    {
        Heading("Power", "Change your active plan, Windows power mode, and screen and sleep timers.");
        if (state.PlanError is string err) Notice(err, "Danger");
        if (state.RecoveryError is string recoveryError) Notice(recoveryError, "Danger");
        var plans = state.Plans;
        if (plans.Count > 0)
        {
            var active = state.Values.TryGetValue(Catalog.Power.Id, out var value) ? value.AsPlan() : Guid.Empty;
            var panel = new StackPanel();
            panel.Children.Add(Text("Active Windows power plan", 16, bold: true));
            var current = Body(state.PlanName);
            current.Margin = new Thickness(0, 4, 0, 12);
            panel.Children.Add(current);
            var list = PlanPicker(plans, active, "Windows power plan");
            var use = ButtonOf("Activate plan", () =>
            {
                if (list.SelectedItem is PowerPlan plan) ActivatePlan(plan);
            }, "Primary");
            use.IsEnabled = false;
            list.SelectionChanged += (_, _) => use.IsEnabled = state.RecoveryError is null &&
                list.SelectedItem is PowerPlan plan && plan.Id != active;
            panel.Children.Add(PowerRow(list, use));
            Full(panel);

            ShowTimeouts(plans, active);
            ShowPlanPresets(plans);
        }

        ShowPowerModes();
        ShowGraphics();
        SectionTitle("Windows settings");
        Page.Children.Add(Buttons(
            ButtonOf("Power & battery", () => Open("ms-settings:powersleep")),
            ButtonOf("Advanced power options", () => Open(WindowsTools.SystemExe("control.exe"), "/name Microsoft.PowerOptions")),
            ButtonOf("Graphics preferences", () => Open("ms-settings:display-advancedgraphics")),
            ButtonOf("Game Mode", () => Open("ms-settings:gaming-gamemode")),
            ButtonOf("Capture settings", () => Open("ms-settings:gaming-gamedvr"))));
    }

    private ComboBox PlanPicker(IEnumerable<PowerPlan> plans, Guid active, string label)
    {
        var items = plans.ToArray();
        var picker = new ComboBox
        {
            ItemsSource = items, DisplayMemberPath = nameof(PowerPlan.Name), Width = 285,
            SelectedItem = items.FirstOrDefault(plan => plan.Id == active), HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetName(picker, label);
        return picker;
    }

    private static StackPanel PowerRow(FrameworkElement picker, Button action)
    {
        action.Margin = new Thickness(9, 0, 0, 0);
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { picker, action } };
    }

    private void ShowPlanPresets(List<PowerPlan> plans)
    {
        var missing = PowerControls.Templates.Where(t => !plans.Exists(p => p.Id == t.Source || p.Id == t.Copy)).ToArray();
        if (missing.Length == 0) return;
        var panel = new StackPanel();
        panel.Children.Add(Text("Built-in power plans", 16, bold: true));
        var desc = Body("Add a copy of a Windows plan when its template is available on this PC. Performance plans can use more battery and run hotter.");
        desc.Margin = new Thickness(0, 5, 0, 11);
        panel.Children.Add(desc);
        var list = new ComboBox
        {
            ItemsSource = missing, DisplayMemberPath = nameof(PlanTemplate.Name),
            SelectedItem = missing.FirstOrDefault(item => item.Name == "High Performance") ?? missing[0], Width = 235
        };
        AutomationProperties.SetName(list, "Built-in plan template");
        var add = ButtonOf("Add plan", () => { if (list.SelectedItem is PlanTemplate item) _ = AddPlan(item); });
        panel.Children.Add(PowerRow(list, add));
        Full(panel);
    }

    private Task AddPlan(PlanTemplate template)
    {
        if (!Confirm($"Add {template.Name}?", "Windows will add this plan if the template is available.", Array.Empty<string>(), "Add plan", "bolt"))
            return Task.CompletedTask;
        return Run(async () =>
        {
            var plan = await WindowsTools.CreatePowerPlan(template);
            return plan.Name + " available" + await LogAndRead("Added a power plan", plan.Name);
        }, "Adding Windows power plan…");
    }

    private void ShowPowerModes()
    {
        if (build < 22000) return;
        var panel = new StackPanel();
        panel.Children.Add(Text("Windows power mode", 16, bold: true));
        var desc = Body("Choose the Windows 11 power preference. Windows uses this setting with a compatible power plan, typically Balanced.");
        desc.Margin = new Thickness(0, 5, 0, 12);
        panel.Children.Add(desc);
        AddMode(PowerControls.PluggedMode);
        if (PowerControls.HasBattery) AddMode(PowerControls.BatteryMode);
        Full(panel);

        void AddMode(ModeSetting mode)
        {
            var label = Text(mode.Name, 12, "Muted");
            label.Margin = new Thickness(0, 2, 0, 5);
            panel.Children.Add(label);
            if (!state.Values.TryGetValue(mode.Id, out var value))
            {
                var unavailable = Body("Windows does not expose this mode on this device.");
                unavailable.Margin = new Thickness(0, 0, 0, 8);
                panel.Children.Add(unavailable);
                return;
            }
            var list = PlanPicker(PowerControls.Modes, value.AsPlan(), mode.Name);
            var use = ButtonOf("Save mode", () =>
            {
                if (list.SelectedItem is PowerPlan choice &&
                    Confirm("Change Windows power mode?", "Vyperia saves the original mode in Recovery.",
                        new[] { $"{mode.Name} · {choice.Name}" }, "Save mode", "bolt"))
                    _ = ChangeSettings(new[] { ((Setting)mode, SavedValue.Plan(choice.Id)) }, "Changing Windows power mode…");
            });
            use.IsEnabled = false;
            list.SelectionChanged += (_, _) => use.IsEnabled = state.RecoveryError is null &&
                list.SelectedItem is PowerPlan choice && choice.Id != value.AsPlan();
            var row = PowerRow(list, use);
            row.Margin = new Thickness(0, 0, 0, 8);
            panel.Children.Add(row);
        }
    }

    private void ShowTimeouts(List<PowerPlan> plans, Guid active)
    {
        var panel = new StackPanel();
        panel.Children.Add(Text("Screen and sleep timers", 16, bold: true));
        var label = Body("Edit the selected plan. Use 0 minutes for Never.");
        label.Margin = new Thickness(0, 5, 0, 10);
        panel.Children.Add(label);
        var list = PlanPicker(plans, active, "Plan to edit");
        panel.Children.Add(list);
        var fields = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        panel.Children.Add(fields);
        Full(panel);
        list.SelectionChanged += (_, _) => FillFields();
        FillFields();

        void FillFields()
        {
            fields.Children.Clear();
            if (list.SelectedItem is not PowerPlan plan) return;
            var inputs = new List<(TimeoutSetting Setting, SavedValue Before, TextBox Box, string Text)>();
            var grid = new WrapPanel();
            fields.Children.Add(grid);
            foreach (bool plugged in PowerControls.HasBattery ? new[] { true, false } : new[] { true })
            {
                var column = new StackPanel { Width = 184, Margin = new Thickness(0, 0, 15, 8) };
                column.Children.Add(Text(plugged ? "Plugged in" : "On battery", 12, "Accent", true));
                grid.Children.Add(column);
                foreach (bool screen in new[] { true, false })
                {
                    string caption = screen ? "Turn off the screen" : "Put the PC to sleep";
                    var setting = new TimeoutSetting(plan.Id, screen, plugged);
                    var line = Text(caption, 12, "Muted");
                    line.Margin = new Thickness(0, 7, 0, 4);
                    column.Children.Add(line);
                    try
                    {
                        var before = setting.Read();
                        uint seconds = uint.Parse(before.Data, CultureInfo.InvariantCulture);
                        string display = (seconds / 60m).ToString("0.###", CultureInfo.CurrentCulture);
                        var input = new TextBox { Text = display, MaxLength = 14, Width = 135, HorizontalAlignment = HorizontalAlignment.Left };
                        AutomationProperties.SetName(input, caption + (plugged ? " while plugged in" : " on battery") + " in minutes");
                        column.Children.Add(input);
                        inputs.Add((setting, before, input, display));
                    }
                    catch (Exception err)
                    {
                        var info = Body("Unavailable");
                        info.ToolTip = err.Message;
                        column.Children.Add(info);
                    }
                }
            }
            var save = ButtonOf("Save timers", () =>
            {
                var changes = new List<(Setting Setting, SavedValue Value, SavedValue? Expected)>();
                foreach (var row in inputs.Where(row => row.Box.Text.Trim() != row.Text))
                {
                    if (!decimal.TryParse(row.Box.Text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out decimal mins) ||
                        mins < 0 || mins > 1440)
                    {
                        Status("Enter a timer from 0 to 1440 minutes.", "Danger");
                        row.Box.Focus();
                        return;
                    }
                    uint seconds = (uint)Math.Round(mins * 60, MidpointRounding.AwayFromZero);
                    var value = SavedValue.Text(seconds.ToString(CultureInfo.InvariantCulture), false);
                    if (!row.Before.Equals(value)) changes.Add((row.Setting, value, row.Before));
                }
                if (changes.Count > 0 &&
                    Confirm("Change power-plan timers?", "Recovery saves each original timer.",
                        changes.Select(row => row.Setting.Name), "Save timers", "bolt"))
                    _ = ChangeChecked(changes, "Saving power-plan timers…");
            });
            save.HorizontalAlignment = HorizontalAlignment.Left;
            save.IsEnabled = false;
            foreach (var row in inputs)
                row.Box.TextChanged += (_, _) => save.IsEnabled = state.RecoveryError is null && inputs.Any(item => item.Box.Text.Trim() != item.Text);
            fields.Children.Add(save);
        }
    }
}
