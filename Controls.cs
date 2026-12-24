using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;

namespace Vyperia.Optimizer;

public partial class MainWindow
{
    private Style StyleOf(string key) => (Style)FindResource(key);
    private Brush ColorOf(string key) => (Brush)FindResource(key);

    private TextBlock Text(string text, double size = 13, string color = "Ink", bool bold = false)
    {
        var block = new TextBlock { Text = text, FontSize = size, Foreground = ColorOf(color), TextWrapping = TextWrapping.Wrap };
        if (bold) block.FontWeight = FontWeights.Bold;
        return block;
    }

    private TextBlock Body(string text)
    {
        return new TextBlock { Text = text, Style = StyleOf("Body") };
    }

    private Button ButtonOf(object content, Action? action, string style = "ButtonBase")
    {
        var button = new Button { Content = content, Style = StyleOf(style) };
        if (action is not null) button.Click += (_, _) => action();
        return button;
    }

    private Border Shell(UIElement content, string bg = "Panel", double inset = 17)
    {
        return new Border
        {
            Background = ColorOf(bg), BorderBrush = ColorOf("Stroke"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3,12,12,3), Padding = new Thickness(inset), Child = content
        };
    }

    private Border GuidanceBadge(string text, string tone = "Muted", string? tooltip = null)
    {
        var label=Text(text,10.5,tone,bold:true);
        label.TextWrapping=TextWrapping.Wrap;
        return new Border
        {
            Child=label, Background=ColorOf(tone=="Danger"?"DangerSoft":tone=="Accent"?"AccentSoft":"PanelDeep"),
            BorderBrush=ColorOf(tone=="Accent"?"AccentBorder":"Stroke"),BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(3,8,3,8),Padding=new Thickness(7,3,7,3),
            Margin=new Thickness(0,0,5,4),HorizontalAlignment=HorizontalAlignment.Left,
            ToolTip=tooltip
        };
    }

    private Border Glyph(string name, double size = 36)
    {
        return new Border
        {
            Width = size, Height = size, Background = ColorOf("AccentSoft"), CornerRadius = new CornerRadius(3,10,3,10),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = DrawIcon(name, size * 0.52, "Accent")
        };
    }

    private FrameworkElement AppMark(ImageSource? icon, string fallback)
    {
        FrameworkElement element = icon is null ? Glyph(fallback, 34) : new Image
        { Source = icon, Width = 30, Height = 30, Stretch = Stretch.Uniform };
        element.Margin = new Thickness(0, 0, 11, 0);
        element.VerticalAlignment = VerticalAlignment.Center;
        return element;
    }

    private System.Windows.Shapes.Path DrawIcon(string name, double size = 18, string? color = null)
    {
        string data = name switch
        {
            "settings" => "M12,3 L14,5 17,5 19,8 18,11 20,13 19,16 16,17 15,20 11,21 9,19 6,19 4,16 5,13 3,11 4,8 7,7 8,4 Z M12,9 A3,3 0 1 1 11.99,9",
            "exit" => "M10,4 H5 V20 H10 M9,12 H21 M17,8 L21,12 17,16",
            "activity" => "M2,13 H6 L9,5 L13,19 L16,10 L18,13 H22", "home" => "M 3,11 L 12,3 L 21,11 M 5,10 L 5,21 L 19,21 L 19,10 M 9,21 L 9,15 L 15,15 L 15,21",
            "sliders" => "M 3,5 L 9,5 M 13,5 L 21,5 M 11,3 L 11,7 M 3,12 L 14,12 M 18,12 L 21,12 M 16,10 L 16,14 M 3,19 L 6,19 M 10,19 L 21,19 M 8,17 L 8,21",
            "box" => "M 4,8 L 12,4 L 20,8 L 20,17 L 12,21 L 4,17 Z M 4,8 L 12,12 L 20,8 M 12,12 L 12,21 M 8,6 L 16,10",
            "bolt" => "M 13,2 L 4,14 L 11,14 L 10,22 L 20,10 L 13,10 Z",
            "timer" => "M 9,3 L 15,3 M 12,6 A 8,8 0 1 1 11.99,6 M 12,10 L 12,14 L 15,16",
            "network" => "M 3,8 Q 12,0 21,8 M 6,12 Q 12,6 18,12 M 9,16 Q 12,13 15,16 M 12,20 L 12,20.1",
            "shield" => "M 12,3 L 20,6 L 20,12 Q 20,17 12,21 Q 4,17 4,12 L 4,6 Z M 8,12 L 11,15 L 16,9",
            "refresh" => "M 20,9 A 8,8 0 1 0 20,15 M 20,4 L 20,9 L 15,9",
            "game" => "M 7,7 L 17,7 Q 20,7 21,12 L 22,16 Q 22,19 19,18 L 16,15 L 8,15 L 5,18 Q 2,19 2,16 L 3,12 Q 4,7 7,7 Z M 6,11 L 10,11 M 8,9 L 8,13 M 17,10 L 17,10.1 M 19,12 L 19,12.1",
            "layout" => "M 4,5 L 20,5 L 20,19 L 4,19 Z M 4,9 L 20,9 M 11,9 L 11,19",
            "memory" => "M 4,7 L 20,7 L 20,17 L 4,17 Z M 7,10 L 9,10 L 9,14 L 7,14 Z M 11,10 L 13,10 L 13,14 L 11,14 Z M 15,10 L 17,10 L 17,14 L 15,14 Z M 7,17 L 7,20 M 11,17 L 11,20 M 15,17 L 15,20",
            "search" => "M 11,5 A 6,6 0 1 1 10.99,5 M 15.3,15.3 L 20,20",
            "disk" => "M 4,6 L 20,6 L 22,13 L 22,18 L 2,18 L 2,13 Z M 2,13 L 22,13 M 17,15.5 L 17,15.6 M 19.5,15.5 L 19.5,15.6",
            "download" => "M12,3 V16 M6,10 L12,16 18,10 M4,16 V20 H20 V16",
            "clean" => "M15,4 L20,9 13,16 8,11 Z M8,11 L4,13 3,19 9,21 13,16 M6,16 L9,19",
            "lock" => "M6,10 H18 V21 H6 Z M8,10 V7 A4,4 0 0 1 16,7 V10 M12,14 V17",
            "error" => "M 12,3 L 22,20 L 2,20 Z M 12,9 L 12,14 M 12,17 L 12,17.1",
            _ => "M 6,12 L 18,12 M 13,7 L 18,12 L 13,17"
        };
        var icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(data), Width = size, Height = size, Stretch = Stretch.Uniform,
            StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center, Focusable = false, IsHitTestVisible = false
        };
        if (color is not null) icon.Stroke = ColorOf(color);
        else icon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground")
        {
            RelativeSource = new System.Windows.Data.RelativeSource(
                System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1)
        });
        return icon;
    }

    private void Heading(string title, string desc)
    {
        var head = Text(title, 29, bold: true);
        head.Margin = new Thickness(0, 0, 0, 6);
        Page.Children.Add(head);
        var body = Body(desc);
        body.Margin = new Thickness(0, 0, 0, 22);
        Page.Children.Add(body);
    }

    private void SectionTitle(string title, string? link = null, Action? act = null)
    {
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 11) };
        if (link is not null && act is not null)
        {
            var button = ButtonOf(link + "  →", act, "Quiet");
            button.Margin = new Thickness(0, 0, -8, 0);
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);
        }
        var heading = Text(title, 17, bold: true);
        heading.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(heading);
        Page.Children.Add(row);
    }

    private void Notice(string message, string color = "Muted", Panel? parent = null)
    {
        var block = Text(message, 12.5, color);
        block.LineHeight = 21;
        var card = Shell(block, "PanelDeep", 14);
        card.Margin = new Thickness(0, 1, 0, 13);
        (parent ?? Page).Children.Add(card);
    }

    private UniformGrid Cards(int desired = 3, double marginTop = 0)
    {
        var grid = new UniformGrid { Columns = desired, Margin = new Thickness(-6, marginTop, -6, 6) };
        grids.Add((grid, desired));
        Page.Children.Add(grid);
        return grid;
    }

    private void ResizeGrids()
    {
        double width = Math.Max(0, Scroll.ActualWidth - Page.Margin.Left - Page.Margin.Right - SystemParameters.VerticalScrollBarWidth);
        foreach (var item in grids)
            item.Grid.Columns = Math.Min(item.Target, width >= 850 ? 3 : width >= 530 ? 2 : 1);
    }

    private void Card(Panel grid, FrameworkElement child, double inset = 17)
    {
        var border = Shell(child, "Panel", inset);
        border.Margin = new Thickness(6, 0, 6, 12);
        grid.Children.Add(border);
    }

    private void Full(FrameworkElement child)
    {
        var border = Shell(child);
        border.Margin = new Thickness(0, 0, 0, 12);
        Page.Children.Add(border);
    }

    private TextBox SearchBox(string label, string value, Action<string> changed)
    {
        var box = new TextBox
        {
            Text = value, Width = 213, Padding = new Thickness(31, 0, 10, 0),
            ToolTip = label, HorizontalAlignment = HorizontalAlignment.Right
        };
        AutomationProperties.SetName(box, label);
        box.TextChanged += (_, _) => changed(box.Text.Trim());
        return box;
    }

    private FrameworkElement SearchField(TextBox box, string placeholder)
    {
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Right };
        grid.Children.Add(box);
        var icon = DrawIcon("search", 13, "Muted");
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.Margin = new Thickness(11, 0, 0, 0);
        grid.Children.Add(icon);
        var label = Text(placeholder, 12.5, "Muted");
        label.IsHitTestVisible = false;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(31, 0, 9, 0);
        label.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        box.TextChanged += (_, _) => label.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        grid.Children.Add(label);
        return grid;
    }

    private WrapPanel Buttons(params Button[] buttons)
    {
        var row = new WrapPanel();
        foreach (var button in buttons)
        {
            button.Margin = new Thickness(0, 0, 8, 6);
            row.Children.Add(button);
        }
        return row;
    }

    private bool Confirm(string title, string desc, IEnumerable<string> items, string action, string glyph, bool single = false)
    {
        var dialog = new Window
        {
            Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, Title = title,
            Width = 500, MaxHeight = Math.Min(650, SystemParameters.WorkArea.Height),
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            Background = ColorOf("Panel"), FontFamily = FontFamily, Foreground = ColorOf("Ink")
        };
        dialog.SourceInitialized += (_, _) =>
        {
            int enabled = prefs.Light ? 0 : 1;
            DwmSetWindowAttribute(new WindowInteropHelper(dialog).Handle, 20, ref enabled, sizeof(int));
        };
        var root = new StackPanel { Margin = new Thickness(23) };
        root.Children.Add(Glyph(glyph));
        var head = Text(title, 19, bold: true);
        head.Margin = new Thickness(0, 12, 0, 8);
        root.Children.Add(head);
        root.Children.Add(Body(desc));
        string[] names = items.ToArray();
        if (names.Length > 0)
        {
            var list = new StackPanel();
            foreach (var name in names)
            {
                var line = Text("•  " + name, 12.5, "Muted");
                line.Margin = new Thickness(0, 2, 4, 4);
                list.Children.Add(line);
            }
            var wrap = Shell(new ScrollViewer { Content = list, MaxHeight = 231, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
                "PanelDeep", 10);
            wrap.Margin = new Thickness(0, 12, 0, 0);
            root.Children.Add(wrap);
        }

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        if (!single)
        {
            var cancel = ButtonOf("Cancel", () => dialog.DialogResult = false);
            cancel.IsCancel = true;
            cancel.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(cancel);
        }
        var confirm = ButtonOf(action, () => dialog.DialogResult = true, "Primary");
        confirm.IsDefault = single;
        row.Children.Add(confirm);
        root.Children.Add(row);
        dialog.Content = root;
        return dialog.ShowDialog() == true;
    }

    private Grid Split(FrameworkElement left, FrameworkElement right)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(right, 1);
        row.Children.Add(left);
        row.Children.Add(right);
        return row;
    }
}
