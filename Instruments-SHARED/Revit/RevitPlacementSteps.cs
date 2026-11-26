using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;
using Norsyn.Instruments.Presentation;
using Norsyn.Instruments.Revit.Preview;

namespace Norsyn.Instruments.Revit;

/// <summary>
/// Revit's half of a placement run (<see cref="IPlacementSteps"/>; the loop itself is Core's <see cref="PlacementRun"/>,
/// owner answer N6). Each method is ONE dispatcher job, so every Revit call, preview redraws included, goes through the
/// dispatcher (spec, architecture). Between calls it keeps the picked pipe and its captures; everything runs on Revit's UI
/// thread, so no locking.
/// </summary>
internal sealed class RevitPlacementSteps(IRevitDispatcher dispatcher, PreviewServer preview, IntPtr revitWindow) : IPlacementSteps
{
    private readonly Dictionary<AlongPipe, IReadOnlyList<MemberMesh>> captures = [];
    private Maybe<PipeOnModel> picked = Maybe<PipeOnModel>.None;

    /// <summary>True only while Revit's own pick loop runs (PickObject, or the dormant PickPoint), which is when Esc reaches it.</summary>
    private bool picking;

    public Task<Result<PipePick, InstrumentsError>> PickPipeAsync(Func<bool> stopped) =>
        dispatcher.InvokeAsync<PipePick>(app =>
        {
            // The Stop check and the "pick waiting" flag live inside the job, next to the pick itself: a Stop that comes
            // before Revit runs the job skips the pick and sends no Esc into an idle Revit.
            if (stopped())
                return (PipePick)PickCancelled.Instance;
            preview.Hide(); // what the last pick left drawn
            captures.Clear();
            picked = Maybe<PipeOnModel>.None;
            app.ActiveUIDocument?.RefreshActiveView();
            if (stopped())
                return (PipePick)PickCancelled.Instance; // a Stop while the view redrew found no pick to cancel (review)
            picking = true;
            try
            {
                return PipePicker.Pick(app).Map(Remember);
            }
            finally
            {
                picking = false;
            }
        });

    public void CancelWaitingPick()
    {
        if (picking)
            NativeMethods.PressEscape(revitWindow);
    }

    public async Task<UnitResult<InstrumentsError>> CaptureAsync(AlongPipe lean, IReadOnlyList<MemberPlacement> members) =>
        Unit(await dispatcher.InvokeAsync(app =>
        {
            captures.Remove(lean);
            return Host()
                .Bind(on => PreviewCapture.Capture(on.Pipe.Document, on.Host, on.Pipe.Pipe.Frame, members))
                .Map(meshes =>
                {
                    captures[lean] = meshes;
                    return meshes.Count;
                });
        }));

    public async Task<UnitResult<InstrumentsError>> ShowAsync(AlongPipe lean, IReadOnlyList<MemberFrame> frames) =>
        Unit(await dispatcher.InvokeAsync(app => ShowNow(lean, frames).Bind(() => Refresh(app))));

    public async Task<UnitResult<InstrumentsError>> MoveAsync(IReadOnlyList<MemberFrame> frames) =>
        Unit(await dispatcher.InvokeAsync(app =>
        {
            preview.Move(frames);
            return Refresh(app);
        }));

    public async Task<UnitResult<InstrumentsError>> HideAsync() =>
        Unit(await dispatcher.InvokeAsync(app =>
        {
            preview.Hide();
            return Refresh(app);
        }));

    public Task<Result<Maybe<JigPose>, InstrumentsError>> WaitForViewClickAsync(PosePreview pose, IJigChannel jig, Func<bool> stopped) =>
        dispatcher.InvokeAsync(app =>
        {
            if (stopped())
                return Maybe<JigPose>.None;
            picking = true;
            try
            {
                return WaitForViewClick(app, pose, jig);
            }
            finally
            {
                picking = false;
            }
        });

    public async Task<UnitResult<InstrumentsError>> BuildAsync(string undoName, IReadOnlyList<MemberPlacement> members) =>
        Unit(await dispatcher.InvokeAsync(app =>
        {
            preview.Hide(); // the placed chains replace it; a refusal below leaves no stale preview either
            return Host()
                .Bind(on => StillFits(on.Pipe, on.Host, members).Map(() => on))
                .Bind(on => Build(on.Pipe, on.Host, undoName, members));
        }));

    /// <summary>
    /// Revit is idle while the panel waits for Place here, so the pipe may have changed since the pick
    /// (<see cref="PipeFit.Unchanged"/>); if not, the members are checked against how far it reaches now (review, 2026-11-26).
    /// </summary>
    private static UnitResult<InstrumentsError> StillFits(PipeOnModel on, Pipe host, IReadOnlyList<MemberPlacement> members)
    {
        Result<(Line Line, double OuterRadiusMm), InstrumentsError> straight = RevitModel.StraightPipe(host);
        if (straight.IsFailure)
            return straight.Error;
        Line line = straight.Value.Line;
        if (line.Project(RevitModel.ToXyz(on.Pipe.Frame.Origin)) is not { } projected) // the API's null: no projection
            return InstrumentsError.Validation("pipe.changed", "The pipe changed since it was picked (moved, turned, resized or shortened). Pick it again.");
        Result<PipeSpan, InstrumentsError> span =
            PipeFrame.Create(RevitModel.ToVec(projected.XYZPoint), RevitModel.ToDirection(line.Direction), straight.Value.OuterRadiusMm)
                .Bind(now => PipeFit.Unchanged(on.Pipe.Frame, now).Map(() => 0))
                .Bind(_ => RevitModel.SpanOf(line, projected.XYZPoint));
        return span.IsFailure ? span.Error : PipeFit.Check(members, on.Pipe.Frame, span.Value);
    }

    private PipePick Remember(RevitPipePick pick) => pick switch
    {
        PipeOnModel on => Keep(on),
        PickCancelled cancelled => cancelled,
        UnusablePick unusable => unusable,
    };

    private PipePick Keep(PipeOnModel on)
    {
        picked = on;
        return on.Pipe;
    }

    /// <summary>The picked pipe, looked up again: the user may have deleted it or closed the model since the pick.</summary>
    private Result<(PipeOnModel Pipe, Pipe Host), InstrumentsError> Host() =>
        picked.ToResult(InstrumentsError.NotFound("pick.none", "No pipe is picked."))
            .Bind(on => RevitModel.HostPipe(on.Document, on.HostId).Map(host => (on, host)));

    private UnitResult<InstrumentsError> ShowNow(AlongPipe lean, IReadOnlyList<MemberFrame> frames)
    {
        Result<(PipeOnModel Pipe, IReadOnlyList<MemberMesh> Meshes), InstrumentsError> found =
            picked.ToResult(InstrumentsError.NotFound("pick.none", "No pipe is picked."))
                .Bind(on => captures.TryFind(lean)
                    .ToResult(InstrumentsError.NotFound("preview.none", "That lean has no preview."))
                    .Map(meshes => (on, meshes)));
        if (found.IsFailure)
            return found.Error;
        preview.Show(found.Value.Pipe.Document, found.Value.Meshes, frames);
        return UnitResult.Success<InstrumentsError>();
    }

    /// <summary>
    /// Dormant (owner answer N3): the live jig. The cursor turns the preview while Revit waits in PickPoint; inside this
    /// job no other job can run, so the preview is drawn directly here.
    /// </summary>
    private Result<Maybe<JigPose>, InstrumentsError> WaitForViewClick(UIApplication app, PosePreview pose, IJigChannel jig)
    {
        if (app.ActiveUIDocument is not { } uidoc)
            return InstrumentsError.NotFound("model.none", "The model was closed.");
        View view = uidoc.ActiveView;
        bool refreshRefused = false;

        // Event handlers are entry points: each has its one guard, which reports on the jig's status line.
        void Moved(object? sender, PoseChange change) => EntryGuard.Run(() =>
        {
            DrawNow(pose, jig, change);
            if (refreshRefused) return;
            if (!RevitModel.TryRefresh(uidoc))
            {
                refreshRefused = true; // say it once, not on every cursor tick
                jig.Report(StatusLine.Warn("Revit does not redraw while it waits for the click; the preview turns when Revit redraws."));
            }
        }, jig.Report);

        try
        {
            jig.PoseChanged += Moved;
            Moved(this, PoseChange.Shape); // a flip or a dial click while Revit was between the preview and this job
            using var tracker = new CursorTracker(uidoc, view, pose.Pipe.Frame, jig);
            NativeMethods.FocusRevit(app.MainWindowHandle);
            Result<Maybe<XYZ>, InstrumentsError> clicked = ViewClick.Wait(uidoc, view, RevitModel.ToXyz(pose.Pipe.Frame.Origin));
            if (clicked.IsSuccess && clicked.Value.HasValue)
                tracker.Update(); // the angle where the cursor was at the click, not at the last tick
            return clicked.Map(click => click.Map(_ => jig.Pose));
        }
        finally
        {
            jig.PoseChanged -= Moved;
        }
    }

    private void DrawNow(PosePreview pose, IJigChannel jig, PoseChange change)
    {
        switch (change)
        {
            case PoseChange.Angle:
                preview.Move(pose.ForAngle(jig.Pose));
                break;
            case PoseChange.Shape:
                UnitResult<InstrumentsError> drawn = pose.ForShape(jig.Pose, jig.Report) switch
                {
                    ShowCapture show => ShowNow(show.Lean, show.Frames),
                    HidePreview => Hidden(),
                };
                if (drawn.IsFailure)
                    jig.Report(StatusLine.Warn(drawn.Error.FullText));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(change), change, null);
        }
    }

    private UnitResult<InstrumentsError> Hidden()
    {
        preview.Hide();
        return UnitResult.Success<InstrumentsError>();
    }

    /// <summary>Step 4: the real chains as ONE undo step; a failure rolls everything back.</summary>
    private static Result<int, InstrumentsError> Build(PipeOnModel on, Pipe host, string undoName, IReadOnlyList<MemberPlacement> members)
    {
        Document doc = on.Document;
        using var group = new TransactionGroup(doc, undoName);
        UnitResult<InstrumentsError> groupStarted = RevitModel.Start(group, undoName);
        if (groupStarted.IsFailure)
            return groupStarted.Error;
        using var transaction = new Transaction(doc, undoName);
        UnitResult<InstrumentsError> started = RevitModel.Start(transaction, undoName);
        if (started.IsFailure)
        {
            group.RollBack();
            return started.Error;
        }
        foreach (MemberPlacement member in members)
        {
            Result<IReadOnlyList<ElementId>, InstrumentsError> chain = ChainBuilder.Build(doc, host, on.Pipe.Frame, member);
            if (chain.IsFailure)
            {
                transaction.RollBack();
                group.RollBack(); // never keep a partial chain
                return chain.Error;
            }
        }
        if (transaction.Commit() != TransactionStatus.Committed)
        {
            group.RollBack();
            return InstrumentsError.Revit("place.commit", $"Revit did not accept {undoName}; nothing was placed.");
        }
        group.Assimilate();
        return members.Count;
    }

    private static Result<int, InstrumentsError> Refresh(UIApplication app)
    {
        app.ActiveUIDocument?.RefreshActiveView();
        return 0;
    }

    private static UnitResult<InstrumentsError> Unit<T>(Result<T, InstrumentsError> result) =>
        result.IsSuccess ? UnitResult.Success<InstrumentsError>() : UnitResult.Failure(result.Error);
}
