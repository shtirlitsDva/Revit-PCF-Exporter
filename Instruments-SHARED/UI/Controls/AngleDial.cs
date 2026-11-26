using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Norsyn.Instruments.Presentation;

namespace Norsyn.Instruments.UI.Controls;

/// <summary>
/// The jig's dial (spec, place panel → during placement): the pipe cross-section seen looking downstream, 0° up, ticks
/// every snap step, a needle at the current angle. A click raises <see cref="Command"/> with a <see cref="DialClick"/>
/// relative to the centre; the view model snaps it. Drawn as in the approved mockup (150 × 150 units, scaled to fit).
/// Colours are theme resources looked up by key, so the control holds no colour of its own.
/// </summary>
public sealed class AngleDial : FrameworkElement
{
    private const double Units = 150;
    private const double FaceRadius = 62, TickInner = 50, TickOuter = 56, TickCurrent = 60;
    private const double PipeRadius = 34, BoreRadius = 28, NeedleEnd = 47, KnobRadius = 6;

    public static readonly DependencyProperty AngleProperty = DependencyProperty.Register(
        nameof(Angle), typeof(double), typeof(AngleDial), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StepProperty = DependencyProperty.Register(
        nameof(Step), typeof(double), typeof(AngleDial), new FrameworkPropertyMetadata(15.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(
        nameof(Command), typeof(ICommand), typeof(AngleDial));

    private static readonly DependencyProperty FaceProperty = Brush(nameof(FaceProperty));
    private static readonly DependencyProperty RimProperty = Brush(nameof(RimProperty));
    private static readonly DependencyProperty TickProperty = Brush(nameof(TickProperty));
    private static readonly DependencyProperty CurrentProperty = Brush(nameof(CurrentProperty));
    private static readonly DependencyProperty WallProperty = Brush(nameof(WallProperty));
    private static readonly DependencyProperty BoreProperty = Brush(nameof(BoreProperty));
    private static readonly DependencyProperty NeedleProperty = Brush(nameof(NeedleProperty));
    private static readonly DependencyProperty LabelProperty = Brush(nameof(LabelProperty));

    public AngleDial()
    {
        SetResourceReference(FaceProperty, "Brush.Dial.Face");
        SetResourceReference(RimProperty, "Brush.Border");
        SetResourceReference(TickProperty, "Brush.Text.Disabled");
        SetResourceReference(CurrentProperty, "Brush.Accent.Hover");
        SetResourceReference(WallProperty, "Brush.Pipe.Wall");
        SetResourceReference(BoreProperty, "Brush.Pipe.Bore");
        SetResourceReference(NeedleProperty, "Brush.Accent");
        SetResourceReference(LabelProperty, "Brush.Text.Secondary");
        Cursor = Cursors.Hand;
        Width = Units;
        Height = Units;
    }

    /// <summary>The needle, degrees from up, clockwise looking downstream.</summary>
    public double Angle
    {
        get => (double)GetValue(AngleProperty);
        set => SetValue(AngleProperty, value);
    }

    /// <summary>Degrees between ticks (the snap step).</summary>
    public double Step
    {
        get => (double)GetValue(StepProperty);
        set => SetValue(StepProperty, value);
    }

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    /// <summary>An entry point WPF calls directly, so it runs in <see cref="UiProblem.Guard"/>.</summary>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => UiProblem.Guard(this, () =>
    {
        base.OnMouseLeftButtonUp(e);
        Point p = e.GetPosition(this);
        var click = new DialClick(p.X - ActualWidth / 2, p.Y - ActualHeight / 2);
        if (Command is { } command && command.CanExecute(click))
            command.Execute(click);
        e.Handled = true;
    });

    /// <summary>WPF calls it: guarded like the mouse handler.</summary>
    protected override void OnRender(DrawingContext dc) => UiProblem.Guard(this, () => Render(dc), afterRender: true);

    private void Render(DrawingContext dc)
    {
        double scale = Math.Min(ActualWidth, ActualHeight) / Units;
        if (scale <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        Point At(double degrees, double radius)
        {
            double a = degrees * Math.PI / 180;
            return new Point(c.X + radius * scale * Math.Sin(a), c.Y - radius * scale * Math.Cos(a));
        }

        dc.DrawEllipse(Get(FaceProperty), new Pen(Get(RimProperty), 1), c, FaceRadius * scale, FaceRadius * scale);

        double step = Step >= 1 ? Step : 15;
        double angle = ((Angle % 360) + 360) % 360;
        var tick = new Pen(Get(TickProperty), 1);
        var current = new Pen(Get(CurrentProperty), 2.5);
        for (double t = 0; t < 360 - 1e-9; t += step)
        {
            bool on = Math.Abs(t - angle) < 1e-6;
            dc.DrawLine(on ? current : tick, At(t, TickInner), At(t, on ? TickCurrent : TickOuter));
        }

        dc.DrawEllipse(Get(WallProperty), null, c, PipeRadius * scale, PipeRadius * scale);
        dc.DrawEllipse(Get(BoreProperty), null, c, BoreRadius * scale, BoreRadius * scale);
        dc.DrawLine(new Pen(Get(NeedleProperty), 9 * scale) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat },
            At(angle, PipeRadius), At(angle, NeedleEnd));
        dc.DrawEllipse(Get(CurrentProperty), null, At(angle, NeedleEnd), KnobRadius * scale, KnobRadius * scale);

        var up = new FormattedText("UP", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 9 * scale, Get(LabelProperty), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(up, new Point(c.X - up.Width / 2, c.Y - Units / 2 * scale + 1));
    }

    private Brush Get(DependencyProperty property) => GetValue(property) as Brush ?? Brushes.Transparent;

    private static DependencyProperty Brush(string name) => DependencyProperty.Register(
        name.Replace("Property", ""), typeof(Brush), typeof(AngleDial),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
}
