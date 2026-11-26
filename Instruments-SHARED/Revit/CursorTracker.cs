using System;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Geometry;
using Norsyn.Instruments.Presentation;

namespace Norsyn.Instruments.Revit;

/// <summary>
/// Placement step 3 (spec): while Revit waits for the placing click, a timer reads the cursor, turns it into an angle
/// around the pipe (<see cref="CursorAngle"/>) and hands it to the jig. Runs on Revit's UI thread. UNPROVEN until the
/// live spike: whether the timer ticks and the view redraws while Revit waits in PickPoint.
/// </summary>
internal sealed class CursorTracker : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(40);

    private readonly UIDocument uidoc;
    private readonly View view;
    private readonly PipeFrame pipe;
    private readonly IJigChannel jig;
    private ViewBasis basis;
    private readonly DispatcherTimer timer;
    private Maybe<ViewWindow> window;
    private Maybe<CursorReading> last = Maybe<CursorReading>.None;
    /// <summary>The preview starts at the remembered angle and follows the cursor once it moves (spec: cursor → angle).</summary>
    private readonly CursorGate gate = new(NativeMethods.Cursor());

    public CursorTracker(UIDocument uidoc, View view, PipeFrame pipe, IJigChannel jig)
    {
        this.uidoc = uidoc;
        this.view = view;
        this.pipe = pipe;
        this.jig = jig;
        basis = JigViews.BasisOf(view);
        window = JigViews.WindowOf(uidoc, view);
        timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = Interval };
        timer.Tick += OnTick;
        timer.Start();
    }

    /// <summary>
    /// Reads the cursor now (also right after the click, so the placed angle is where the cursor was). Until the cursor
    /// has moved away from the pick, the jig keeps the remembered angle (<see cref="CursorGate"/>).
    /// </summary>
    public void Update()
    {
        // The view may have been panned, zoomed or orbited since the last tick; keep the last known window and direction
        // if Revit will not say. Both are read together so they always describe the same view.
        Maybe<(ViewWindow Window, ViewBasis Basis)> now = ReadView();
        if (now.HasValue)
        {
            window = now.Value.Window;
            basis = now.Value.Basis;
        }
        if (window.HasNoValue) return;
        Maybe<ScreenPixel> cursor = NativeMethods.Cursor();
        if (cursor.HasNoValue || !gate.Lets(cursor.Value)) return;
        Maybe<ScreenOffset> offset = window.Value.OffsetOf(cursor.Value, pipe.Origin);
        if (offset.HasNoValue) return;
        CursorReading reading = CursorAngle.Read(pipe, basis, offset.Value, jig.Step);
        if (last.HasValue && last.Value == reading) return;
        last = reading;
        jig.FollowCursor(reading);
    }

    public void Dispose()
    {
        timer.Stop();
        timer.Tick -= OnTick;
    }

    private Maybe<(ViewWindow Window, ViewBasis Basis)> ReadView()
    {
        try
        {
            return JigViews.WindowOf(uidoc, view).Map(w => (w, JigViews.BasisOf(view)));
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return Maybe<(ViewWindow, ViewBasis)>.None; // Revit may refuse outside API context; the cached view is used
        }
    }

    /// <summary>A timer tick is an entry point: its one guard stops the tracker and reports.</summary>
    private void OnTick(object? sender, EventArgs e) =>
        EntryGuard.Run(Update, status =>
        {
            timer.Stop();
            jig.Report(StatusLine.Warn(status.Text + " The cursor no longer turns the preview; use the dial."));
        });
}
