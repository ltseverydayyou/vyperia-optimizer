using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Vyperia.Optimizer;

// A single in-window, theme-aware overlay. Its lifetime follows actual startup
// operations; it creates no additional window, worker, or resident timer.
internal sealed class StartupSplash : Border
{
    private readonly TextBlock stage;
    private readonly ScaleTransform scale;
    private readonly TranslateTransform rise;
    private readonly FrameworkElement pulse;
    private readonly Stopwatch shown = Stopwatch.StartNew();
    private readonly bool motion;
    private bool finished;

    internal StartupSplash(bool alwaysAnimate)
    {
        motion=(alwaysAnimate||SystemParameters.ClientAreaAnimation)&&!SystemParameters.HighContrast;
        Background = BrushOf("Bg");
        var backdrop = new Grid { ClipToBounds = true };
        Child = backdrop;
        if (!SystemParameters.HighContrast)
        {
            var glow = new RadialGradientBrush();
            glow.GradientStops.Add(new GradientStop(Tint("Accent", 32), 0));
            glow.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            glow.RadiusX = .65; glow.RadiusY = .65;
            backdrop.Children.Add(new Border { Background = glow, IsHitTestVisible = false });
        }
        var card = new Border
        {
            Background = BrushOf("PanelDeep"),
            BorderBrush = BrushOf("Stroke"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8, 24, 8, 24),
            Padding = new Thickness(42, 34, 42, 34), Width = 430,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var body = new StackPanel();
        card.Child = body;
        backdrop.Children.Add(card);

        // Logo uses Vyperia's own existing gauge/V mark; the surrounding
        // tracks echo an instrument panel instead of a generic spinner.
        var logo = new Canvas { Width = 116, Height = 116, HorizontalAlignment = HorizontalAlignment.Center };
        var ring = new Ellipse { Width = 104, Height = 104, Stroke = BrushOf("Stroke"), StrokeThickness = 1.5 };
        Canvas.SetLeft(ring, 6); Canvas.SetTop(ring, 6); logo.Children.Add(ring);
        var track = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 32,77 A 30,30 0 1 1 76,77"),
            Stroke = BrushOf("Accent"), StrokeThickness = 5, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        Canvas.SetLeft(track, 4); Canvas.SetTop(track, 4); logo.Children.Add(track);
        var ticks = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 36,43 L 40,47 M 54,35 L 54,41 M 72,43 L 68,47"),
            Stroke = BrushOf("AccentHover"), StrokeThickness = 3, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        Canvas.SetLeft(ticks, 4); Canvas.SetTop(ticks, 4); logo.Children.Add(ticks);
        var mark = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 35.5,53 H 43.3 L 54,72.6 L 64.7,53 H 72.5 L 56,82 H 52 Z"),
            Fill = BrushOf("AccentHover")
        };
        Canvas.SetLeft(mark, 4); Canvas.SetTop(mark, 4); logo.Children.Add(mark);
        var orbit = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 58,6 A 52,52 0 0 1 110,58"),
            Stroke = BrushOf("Accent"), StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        };
        var spin = new RotateTransform(0, 58, 58);
        orbit.RenderTransform = spin; logo.Children.Add(orbit);
        body.Children.Add(logo);

        var eyebrow = Label("V Y P E R I A", 11.5, "Accent", FontWeights.SemiBold);
        eyebrow.Margin = new Thickness(0, 20, 0, 3); body.Children.Add(eyebrow);
        body.Children.Add(Label("Optimizer", 32, "Ink", FontWeights.Bold));
        var edition = Label("WINDOWS  /  " + DesktopIntegration.Version, 10.5, "Muted", FontWeights.Medium);
        edition.Margin = new Thickness(0, 6, 0, 28); body.Children.Add(edition);

        stage = Label("Preparing your workspace…", 13, "Ink", FontWeights.Medium);
        AutomationProperties.SetLiveSetting(stage, AutomationLiveSetting.Polite);
        stage.Margin = new Thickness(0, 0, 0, 13); body.Children.Add(stage);
        var rail = new Border
        {
            Background = BrushOf("Stroke"), Height = 4,
            CornerRadius = new CornerRadius(2), ClipToBounds = true
        };
        var band = new Border
        {
            Background = BrushOf("Accent"), Width = 108, Height = 4,
            CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left
        };
        rail.Child = band; body.Children.Add(rail); pulse = band;

        scale = new ScaleTransform(1, 1); rise = new TranslateTransform();
        var group = new TransformGroup(); group.Children.Add(scale); group.Children.Add(rise);
        card.RenderTransformOrigin = new Point(.5, .5); card.RenderTransform = group;

        if (motion)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            card.BeginAnimation(OpacityProperty, Smooth(.25, 1, 360, ease));
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, Smooth(.94, 1, 420, ease));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, Smooth(.94, 1, 420, ease));
            rise.BeginAnimation(TranslateTransform.YProperty, Smooth(12, 0, 420, ease));
            spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(1250))
            { RepeatBehavior = new RepeatBehavior(4), FillBehavior = FillBehavior.Stop });
            var slide = new TranslateTransform(-108, 0); band.RenderTransform = slide;
            slide.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(-108, 348, TimeSpan.FromMilliseconds(1050))
                { RepeatBehavior = new RepeatBehavior(5), FillBehavior = FillBehavior.Stop,
                  EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        }
    }

    private static DoubleAnimation Smooth(double from, double to, int milliseconds, IEasingFunction ease) =>
        new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = ease };

    private static TextBlock Label(string value, double size, string color, FontWeight weight) => new TextBlock
    {
        Text = value, FontSize = size, FontWeight = weight,
        Foreground = BrushOf(color), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center
    };

    private static Brush BrushOf(string key) => SystemParameters.HighContrast ?
        (key is "Ink" or "Muted" ? SystemColors.WindowTextBrush : key.StartsWith("Accent", StringComparison.Ordinal) ?
            SystemColors.HighlightBrush : key == "Stroke" ? SystemColors.WindowTextBrush : SystemColors.WindowBrush) :
        (Application.Current.TryFindResource(key) as Brush ?? SystemColors.WindowBrush);

    private static Color Tint(string key, byte alpha)
    {
        var c = (BrushOf(key) as SolidColorBrush)?.Color ?? Colors.Transparent;
        return Color.FromArgb(alpha, c.R, c.G, c.B);
    }

    internal void SetStage(string text)
    {
        if (!finished) stage.Text = text;
    }

    internal async Task Finish(bool showCompletion)
    {
        if (finished) return;
        finished = true;
        if (!motion || !showCompletion || !IsVisible) return;
        stage.Text = "Workspace ready";
        pulse.RenderTransform = Transform.Identity;
        pulse.Width = double.NaN;
        pulse.HorizontalAlignment = HorizontalAlignment.Stretch;
        // Allow a single small entrance (at most 420 ms from creation), not
        // a long artificial loading timer. A hidden startup never waits.
        int delay = Math.Max(0, 420 - (int)shown.ElapsedMilliseconds);
        if (delay > 0) await Task.Delay(delay);
        if (!IsVisible) return;
        BeginAnimation(OpacityProperty, Smooth(1, 0, 150,
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        await Task.Delay(150);
    }
}
