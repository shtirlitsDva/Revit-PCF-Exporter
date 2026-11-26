using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Norsyn.Instruments.Presentation.Editor;

namespace Norsyn.Instruments.UI.Controls;

/// <summary>
/// Base of the editor's group sketches (spec, editor → group): draws in a fixed unit box (the mockup's SVG viewBox),
/// scaled uniformly to the space it gets and centred. Colours are theme resources looked up by key.
/// </summary>
public abstract class GroupSketch : FrameworkElement
{
    public static readonly DependencyProperty MembersProperty = DependencyProperty.Register(
        nameof(Members), typeof(IReadOnlyList<SketchMember>), typeof(GroupSketch),
        new FrameworkPropertyMetadata(Array.Empty<SketchMember>(),
            FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    private static readonly DependencyProperty RingProperty = BrushProperty("Ring");
    private static readonly DependencyProperty TickProperty = BrushProperty("Tick");
    private static readonly DependencyProperty WallProperty = BrushProperty("Wall");
    private static readonly DependencyProperty BoreProperty = BrushProperty("Bore");
    private static readonly DependencyProperty AccentProperty = BrushProperty("Accent");
    private static readonly DependencyProperty AccentHiProperty = BrushProperty("AccentHi");
    private static readonly DependencyProperty AccentLoProperty = BrushProperty("AccentLo");
    private static readonly DependencyProperty TextProperty = BrushProperty("Text");
    private static readonly DependencyProperty LabelProperty = BrushProperty("Label");

    protected GroupSketch(double unitWidth, double unitHeight)
    {
        UnitWidth = unitWidth;
        UnitHeight = unitHeight;
        SetResourceReference(RingProperty, "Brush.Border");
        SetResourceReference(TickProperty, "Brush.Text.Disabled");
        SetResourceReference(WallProperty, "Brush.Pipe.Wall");
        SetResourceReference(BoreProperty, "Brush.Pipe.Bore");
        SetResourceReference(AccentProperty, "Brush.Accent");
        SetResourceReference(AccentHiProperty, "Brush.Accent.Hover");
        SetResourceReference(AccentLoProperty, "Brush.Accent.Press");
        SetResourceReference(TextProperty, "Brush.Text.Primary");
        SetResourceReference(LabelProperty, "Brush.Text.Secondary");
    }

    /// <summary>What to draw: <see cref="GroupDraft.Sketch"/>.</summary>
    public IReadOnlyList<SketchMember> Members
    {
        get => (IReadOnlyList<SketchMember>)GetValue(MembersProperty);
        set => SetValue(MembersProperty, value);
    }

    protected double UnitWidth { get; }

    protected double UnitHeight { get; }

    /// <summary>The unit box's height for these members; a sketch whose content grows (row members underneath) overrides it.</summary>
    protected virtual double UnitHeightFor(IReadOnlyList<SketchMember> members) => UnitHeight;

    private double BoxHeight => UnitHeightFor(Members);

    protected Brush Ring => Get(RingProperty);
    protected Brush Tick => Get(TickProperty);
    protected Brush Wall => Get(WallProperty);
    protected Brush Bore => Get(BoreProperty);
    protected Brush Accent => Get(AccentProperty);
    protected Brush AccentHi => Get(AccentHiProperty);
    protected Brush AccentLo => Get(AccentLoProperty);
    protected Brush Text => Get(TextProperty);
    protected Brush Label => Get(LabelProperty);

    /// <summary>Fills the available width (up to twice the unit size) and keeps the unit box's aspect.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        double boxHeight = BoxHeight;
        double width = double.IsInfinity(availableSize.Width) ? UnitWidth : Math.Min(availableSize.Width, UnitWidth * 2);
        double height = width * boxHeight / UnitWidth;
        if (!double.IsInfinity(availableSize.Height) && height > availableSize.Height)
        {
            height = availableSize.Height;
            width = height * UnitWidth / boxHeight;
        }
        return new Size(width, height);
    }

    /// <summary>WPF calls it: guarded like the mouse handlers.</summary>
    protected sealed override void OnRender(DrawingContext dc) => UiProblem.Guard(this, () => Render(dc), afterRender: true);

    private void Render(DrawingContext dc)
    {
        double scale = Scale;
        if (scale <= 0) return;
        dc.PushTransform(new TranslateTransform((ActualWidth - UnitWidth * scale) / 2, (ActualHeight - BoxHeight * scale) / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));
        Draw(dc, Members);
        dc.Pop();
        dc.Pop();
    }

    protected abstract void Draw(DrawingContext dc, IReadOnlyList<SketchMember> members);

    protected double Scale => Math.Min(ActualWidth / UnitWidth, ActualHeight / BoxHeight);

    /// <summary>A mouse position in unit coordinates.</summary>
    protected Point ToUnits(Point p)
    {
        double scale = Scale;
        return new Point((p.X - (ActualWidth - UnitWidth * scale) / 2) / scale, (p.Y - (ActualHeight - BoxHeight * scale) / 2) / scale);
    }

    protected void DrawText(DrawingContext dc, string text, Point at, Brush brush, double size, bool bold = false, TextAlignment align = TextAlignment.Left)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
            size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        double x = align switch
        {
            TextAlignment.Center => at.X - formatted.Width / 2,
            TextAlignment.Right => at.X - formatted.Width,
            _ => at.X,
        };
        // at.Y is the baseline, as in SVG.
        dc.DrawText(formatted, new Point(x, at.Y - formatted.Baseline));
    }

    protected static Pen Line(Brush brush, double width, bool dashed = false, double[]? dashes = null)
    {
        var pen = new Pen(brush, width);
        if (dashed) pen.DashStyle = new DashStyle(dashes ?? [3, 3], 0);
        return pen;
    }

    protected static double Rad(double degrees) => degrees * Math.PI / 180;

    protected static string DegreesText(double degrees) => $"{Math.Round(degrees, 1).ToString(CultureInfo.CurrentCulture)}°";

    private Brush Get(DependencyProperty property) => GetValue(property) as Brush ?? Brushes.Transparent;

    private static DependencyProperty BrushProperty(string name) => DependencyProperty.Register(
        name + "Brush", typeof(Brush), typeof(GroupSketch),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
}

/// <summary>
/// Hedgehog end view, looking downstream (mockup E): the pipe cross-section with one spoke per member at its angle.
/// Drag a spoke's handle to change its angle: raises <see cref="DragCommand"/> with a <see cref="SpokeDrag"/>; the
/// view model snaps it to 5°.
/// </summary>
public sealed class HedgehogEndSketch : GroupSketch
{
    private const double C = 125, PipeR = 46, RingR = 112, TickR = 104, SpokeEnd = 98, HandleR = 9, LabelR = 76;

    public static readonly DependencyProperty DragCommandProperty = DependencyProperty.Register(
        nameof(DragCommand), typeof(ICommand), typeof(HedgehogEndSketch));

    private int dragging = -1;

    public HedgehogEndSketch()
        : base(250, 250)
    {
        Cursor = Cursors.Hand;
        ToolTip = "Drag a spoke to change its angle (snaps to 5°)";
    }

    public ICommand? DragCommand
    {
        get => (ICommand?)GetValue(DragCommandProperty);
        set => SetValue(DragCommandProperty, value);
    }

    protected override void Draw(DrawingContext dc, IReadOnlyList<SketchMember> members)
    {
        var c = new Point(C, C);
        dc.DrawEllipse(null, Line(Ring, 1), c, RingR, RingR);
        var tick = Line(Tick, 1);
        for (int t = 0; t < 360; t += 15) dc.DrawLine(tick, At(t, TickR), At(t, RingR));
        dc.DrawEllipse(Wall, null, c, PipeR, PipeR);
        dc.DrawEllipse(Bore, null, c, PipeR - 7, PipeR - 7);
        dc.DrawEllipse(Text, null, c, 3, 3);

        var dashed = Line(AccentHi, 1, dashed: true);
        var spoke = Line(Accent, 8);
        var handleEdge = Line(Text, 1.5);
        foreach (SketchMember m in members)
        {
            double a = Rad(m.AngleDeg);
            Point p1 = At(m.AngleDeg, PipeR), p2 = At(m.AngleDeg, SpokeEnd);
            dc.DrawLine(dashed, c, p1);
            dc.DrawLine(spoke, p1, p2);
            dc.DrawEllipse(AccentHi, handleEdge, p2, HandleR, HandleR);
            var label = new Point(C + LabelR * Math.Sin(a) + 12 * Math.Cos(a), C - LabelR * Math.Cos(a) + 12 * Math.Sin(a) + 4);
            DrawText(dc, DegreesText(m.AngleDeg), label, Text, 11, bold: true, TextAlignment.Center);
        }
        DrawText(dc, "UP", new Point(C, 10), Label, 9, align: TextAlignment.Center);
    }

    // The mouse handlers are entry points WPF calls directly: each runs in UiProblem.Guard.
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) => UiProblem.Guard(this, () =>
    {
        base.OnMouseLeftButtonDown(e);
        Point p = ToUnits(e.GetPosition(this));
        IReadOnlyList<SketchMember> members = Members;
        dragging = Enumerable.Range(0, members.Count)
            .Where(i => (At(members[i].AngleDeg, SpokeEnd) - p).Length <= HandleR + 4)
            .DefaultIfEmpty(-1)
            .First();
        if (dragging >= 0)
        {
            CaptureMouse();
            e.Handled = true;
        }
    });

    protected override void OnMouseMove(MouseEventArgs e) => UiProblem.Guard(this, () =>
    {
        base.OnMouseMove(e);
        if (dragging < 0 || e.LeftButton != MouseButtonState.Pressed) return;
        Point p = ToUnits(e.GetPosition(this));
        double degrees = Math.Atan2(p.X - C, -(p.Y - C)) * 180 / Math.PI;
        var drag = new SpokeDrag(dragging, degrees < 0 ? degrees + 360 : degrees);
        if (DragCommand is { } command && command.CanExecute(drag)) command.Execute(drag);
        e.Handled = true;
    });

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => UiProblem.Guard(this, () =>
    {
        base.OnMouseLeftButtonUp(e);
        if (dragging < 0) return;
        dragging = -1;
        ReleaseMouseCapture();
        e.Handled = true;
    });

    protected override void OnLostMouseCapture(MouseEventArgs e) => UiProblem.Guard(this, () =>
    {
        base.OnLostMouseCapture(e);
        dragging = -1;
    });

    private static Point At(double degrees, double radius)
    {
        double a = Rad(degrees);
        return new Point(C + radius * Math.Sin(a), C - radius * Math.Cos(a));
    }
}

/// <summary>
/// Hedgehog side view (mockup E): the pipe from the side, downstream to the right, and every member's centre line
/// running from C at its inclination, turned to its angle; members behind the pipe are drawn dimmer.
/// </summary>
public sealed class HedgehogSideSketch : GroupSketch
{
    private const double Ox = 120, Oy = 130, PipeR = 38, ChainLength = 95;

    public HedgehogSideSketch()
        : base(420, 250)
    {
    }

    protected override void Draw(DrawingContext dc, IReadOnlyList<SketchMember> members)
    {
        dc.DrawRoundedRectangle(Wall, Line(Ring, 1), new Rect(10, Oy - PipeR, 400, PipeR * 2), 3, 3);
        dc.DrawLine(Line(Bore, 1, dashed: true, dashes: [12, 4, 2, 4]), new Point(10, Oy), new Point(410, Oy));

        var dashed = Line(AccentHi, 1.2, dashed: true, dashes: [4, 3]);
        foreach (SketchMember m in members.OrderBy(m => Math.Sin(Rad(m.AngleDeg))))
        {
            double alpha = Rad(Math.Clamp(m.InclinationDeg, 1, 90));
            double along = Math.Cos(alpha), up = Math.Sin(alpha) * Math.Cos(Rad(m.AngleDeg));
            double wall = PipeR / Math.Sin(alpha);
            var s = new Point(Ox + along * wall, Oy - up * wall);
            var e = new Point(Ox + along * (wall + ChainLength), Oy - up * (wall + ChainLength));
            bool front = Math.Sin(Rad(m.AngleDeg)) <= 0;
            dc.DrawLine(dashed, new Point(Ox, Oy), s);
            dc.DrawLine(Line(front ? Accent : AccentLo, 8), s, e);
            dc.DrawEllipse(front ? AccentHi : AccentLo, null, e, 9, 9);
            DrawText(dc, DegreesText(m.AngleDeg), new Point(e.X + 14, e.Y + 4), Label, 11);
        }

        dc.DrawEllipse(Text, null, new Point(Ox, Oy), 4.5, 4.5);
        DrawText(dc, "C", new Point(Ox - 12, Oy + 18), Text, 12, bold: true, TextAlignment.Right);

        // The inclination arc, when every member shares one inclination (the usual hedgehog).
        if (members.Count > 0 && members.All(m => Math.Abs(m.InclinationDeg - members[0].InclinationDeg) < 1e-9))
        {
            double alpha = Rad(Math.Clamp(members[0].InclinationDeg, 1, 90));
            var arc = new StreamGeometry();
            using (StreamGeometryContext g = arc.Open())
            {
                g.BeginFigure(new Point(Ox + 52, Oy), false, false);
                g.ArcTo(new Point(Ox + 52 * Math.Cos(alpha), Oy - 52 * Math.Sin(alpha)), new Size(52, 52), 0, false,
                    SweepDirection.Counterclockwise, true, false);
            }
            arc.Freeze();
            dc.DrawGeometry(null, Line(Label, 1), arc);
            DrawText(dc, DegreesText(members[0].InclinationDeg), new Point(Ox + 58, Oy - 18), Label, 11);
        }
        DrawText(dc, "downstream →", new Point(405, 240), Label, 11, align: TextAlignment.Right);
    }
}

/// <summary>
/// Row side view (mockup D): the members on the pipe at their centre-to-centre spacing, with spacing dimensions.
/// A member turned underneath (angle offset 180°) is drawn below the pipe.
/// </summary>
public sealed class RowSketch : GroupSketch
{
    private const double Left = 70, Right = 600, PipeTop = 96, PipeHeight = 34;

    public RowSketch()
        : base(700, 165)
    {
    }

    /// <summary>A member underneath reaches about 85 units below the pipe; the dimensions then go under it.</summary>
    private static bool AnyUnderneath(IReadOnlyList<SketchMember> members) => members.Any(m => Math.Cos(Rad(m.AngleDeg)) < 0);

    protected override double UnitHeightFor(IReadOnlyList<SketchMember> members) => AnyUnderneath(members) ? 250 : UnitHeight;

    protected override void Draw(DrawingContext dc, IReadOnlyList<SketchMember> members)
    {
        double dimensionY = AnyUnderneath(members) ? 236 : 150;
        dc.DrawRoundedRectangle(Wall, Line(Ring, 1), new Rect(20, PipeTop, 660, PipeHeight), 3, 3);
        double axis = PipeTop + PipeHeight / 2;
        dc.DrawLine(Line(Tick, 1, dashed: true, dashes: [10, 4, 2, 4]), new Point(20, axis), new Point(680, axis));
        if (members.Count == 0) return;

        double total = members[^1].OffsetMm;
        double scale = total > 0 ? Math.Min(1.0, (Right - Left) / total) : 1.0;
        double start = Left + ((Right - Left) - total * scale) / 2; // centred; total * scale never exceeds the width
        double X(SketchMember m) => start + m.OffsetMm * scale;

        var outline = Line(AccentHi, 1);
        foreach (SketchMember m in members)
        {
            double x = X(m);
            double up = Math.Cos(Rad(m.AngleDeg)); // 1 on top, -1 underneath; in between drawn shortened
            double sign = up >= 0 ? -1 : 1;
            double reach = Math.Max(Math.Abs(up), 0.35);
            double baseY = up >= 0 ? PipeTop : PipeTop + PipeHeight;
            double socket = 16 * reach, stem = 34 * reach, head = 22 * reach;
            dc.DrawRectangle(Bore, outline, Box(x, baseY, sign, 0, socket, 14));
            dc.DrawRectangle(Bore, outline, Box(x, baseY, sign, socket, stem, 10));
            dc.DrawRoundedRectangle(Bore, outline, Box(x, baseY, sign, socket + stem, head, 24), 3, 3);
            double labelY = up >= 0 ? baseY - socket - stem - head - 6 : baseY + socket + stem + head + 12;
            DrawText(dc, m.Tag, new Point(x, labelY), Text, 11, bold: true, TextAlignment.Center);
        }

        var dim = Line(Label, 1);
        for (int i = 1; i < members.Count; i++)
        {
            double x0 = X(members[i - 1]), x1 = X(members[i]);
            dc.DrawLine(dim, new Point(x0, dimensionY), new Point(x1, dimensionY));
            dc.DrawLine(dim, new Point(x0, dimensionY - 5), new Point(x0, dimensionY + 5));
            dc.DrawLine(dim, new Point(x1, dimensionY - 5), new Point(x1, dimensionY + 5));
            double spacing = members[i].OffsetMm - members[i - 1].OffsetMm;
            DrawText(dc, Math.Round(spacing, 1).ToString(CultureInfo.CurrentCulture), new Point((x0 + x1) / 2, dimensionY - 4), Label, 11, align: TextAlignment.Center);
        }
        // The "row direction" caption is a TextBlock under the sketch in the view: drawn here it collided with members.
    }

    /// <summary>A box of the given width centred on x, from distance 'from' to 'from + length' away from the pipe.</summary>
    private static Rect Box(double x, double baseY, double sign, double from, double length, double width)
    {
        double y0 = baseY + sign * from, y1 = baseY + sign * (from + length);
        return new Rect(x - width / 2, Math.Min(y0, y1), width, Math.Abs(y1 - y0));
    }
}
