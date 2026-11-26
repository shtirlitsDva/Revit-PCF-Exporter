using System;
using System.Collections.Generic;
using System.Linq;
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
/// The placement loop (spec, placement 1–4 and decision 12): pick a pipe → preview at the remembered pose → turn it →
/// commit as one undo step → next pick at once; Esc (or the panel's Stop) ends the run. Each Revit step is its own
/// dispatcher call, so between steps the API is free and the panel stays live. A pick that can't be placed (not a
/// straight pipe, the preview or the chain does not fit) is reported and the next pick starts; only a refusal that every
/// pick would meet ends the run (no pick possible, Revit refusing the placing click or any change to the model), so every
/// new round starts with a real pick by the user.
/// <para>
/// Two ways to commit (<see cref="CommitBy"/>). ViewClick is the live jig: the cursor turns the preview while Revit waits
/// in PickPoint, and a click places. PanelButton is the spec's fallback if the live spike shows Revit does not redraw
/// during a pick: the dial and arrows turn the preview, Place here commits. A perspective view always uses PanelButton.
/// The composition root picks the default; switching is a one-line change after the spike.
/// </para>
/// </summary>
internal sealed class RevitPlacementService(IRevitDispatcher dispatcher, PreviewServer preview, CommitBy commitBy, IntPtr revitWindow)
    : IPlacementService
{
    public async Task<Result<PlacementOutcome, InstrumentsError>> PlaceAsync(PlacementRequest request, IJigChannel jig)
    {
        var run = new Run();
        // The panel's Stop works at every step of the run (spec, implementation-choices: placement run state).
        void Stop(object? sender, EventArgs e) => EntryGuard.Run(() =>
        {
            if (run.RequestStop())
                NativeMethods.PressEscape(revitWindow); // a pick is waiting: end it as Esc would
        }, jig.Report);

        jig.StopRequested += Stop;
        try
        {
            while (!run.Stopped)
            {
                jig.WaitingForPipe();
                // The Stop check and the "pick waiting" flag live inside the job, next to the pick itself: a Stop that
                // comes before Revit runs the job skips the pick and sends no Esc into an idle Revit.
                Result<PipePick, InstrumentsError> picked = await dispatcher.InvokeAsync(app => run.Pick(() =>
                {
                    preview.Hide(); // what a failed pick left drawn; inside a job, as every Revit call (spec, architecture)
                    app.ActiveUIDocument?.RefreshActiveView();
                    return PipePicker.Pick(app);
                }, (PipePick)PickCancelled.Instance));
                if (picked.IsFailure)
                    return picked.Error; // no pick was possible at all (no model, a view that can't be used)
                if (run.Stopped)
                    break;
                Result<bool, InstrumentsError> nextPick = picked.Value switch
                {
                    PickCancelled => CSharpFunctionalExtensions.Result.Success<bool, InstrumentsError>(false), // Esc or Stop
                    UnusablePick unusable => Recovered(unusable.Error, jig, run),
                    PickedPipe pipe => await PlaceOnAsync(request, pipe, jig, run),
                };
                if (nextPick.IsFailure)
                    return nextPick.Error;
                if (!nextPick.Value)
                    break;
            }
            return new PlacementOutcome(run.Placed);
        }
        finally
        {
            jig.StopRequested -= Stop;
            await dispatcher.InvokeAsync(app =>
            {
                preview.Hide();
                return Refresh(app);
            });
        }
    }

    /// <summary>
    /// Steps 2–4 for one picked pipe: preview, turn, place. True: pick the next pipe; false: Esc or Stop; a failure ends
    /// the run (<see cref="Recovered"/>).
    /// </summary>
    private async Task<Result<bool, InstrumentsError>> PlaceOnAsync(PlacementRequest request, PickedPipe pipe, IJigChannel jig, Run run)
    {
        CommitBy mode = pipe.CursorWorks && !run.PanelOnly ? commitBy : CommitBy.PanelButton;
        JigPose start = jig.Begin(request.Plan, pipe.Frame, mode, pipe.FlatOnScreen);
        Result<PreviewSet, InstrumentsError> shown = await dispatcher.InvokeAsync(app => ShowPreview(app, request.Plan, pipe, start, jig));
        if (shown.IsFailure)
            return Recovered(shown.Error, jig, run);
        if (run.Stopped)
            return false;

        Result<Maybe<JigPose>, InstrumentsError> committed = mode switch
        {
            CommitBy.ViewClick => await dispatcher.InvokeAsync(app =>
                run.Pick(() => WaitForViewClick(app, request.Plan, pipe, shown.Value, jig), Maybe<JigPose>.None)),
            CommitBy.PanelButton => await WaitForPanel(request.Plan, pipe, shown.Value, jig, run),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
        if (committed.IsFailure)
            return Recovered(committed.Error, jig, run);
        if (committed.Value.HasNoValue || run.Stopped)
            return false; // Esc or Stop

        JigPose pose = committed.Value.Value;
        Result<int, InstrumentsError> built = await dispatcher.InvokeAsync(app => Build(request, pipe, pose));
        if (built.IsFailure)
            return Recovered(built.Error, jig, run);
        jig.Committed(pipe.Frame, pose); // the pose that was placed, not a dial click since
        jig.Report(StatusLine.Ok($"Placed {run.PlacedOne()}. Pick the next pipe, or press Esc to stop."));
        return true;
    }

    /// <summary>
    /// This pick can't be placed (Build and the capture roll back on failure, so nothing is left behind; the next pick's
    /// job hides the preview): say why on the visible status line and go on with the next pick (true); Esc still stops.
    /// Owner answer N2 (2026-11-26): a refused placing click switches the rest of the run to Place here; only a model
    /// Revit will not let us change ends the run, like a failed pipe pick.
    /// </summary>
    private static Result<bool, InstrumentsError> Recovered(InstrumentsError error, IJigChannel jig, Run run)
    {
        if (error.Code is RevitModel.StartRefused)
            return error;
        if (error.Code is ViewClick.ClickRefused or ViewClick.WorkPlaneRefused)
        {
            run.UsePanel();
            jig.Report(StatusLine.Warn($"{error.FullText} The rest of this run places with Place here. Pick another point on a pipe, or press Esc to stop."));
            return true;
        }
        jig.Report(StatusLine.Warn($"{error.FullText} Pick another point on a pipe, or press Esc to stop."));
        return true;
    }

    /// <summary>
    /// Step 2: build the chains in a transaction, read their geometry, roll back, and show them. A plan with an inclined
    /// member is captured for both leans (a lean flip is not a rigid move of the capture). A row that does not fit along
    /// the pipe at the start direction is tried once the other way.
    /// </summary>
    private Result<PreviewSet, InstrumentsError> ShowPreview(UIApplication app, PlacementPlan plan, PickedPipe pipe, JigPose start, IJigChannel jig)
    {
        Result<Pipe, InstrumentsError> host = RevitModel.HostPipe(pipe.Document, pipe.HostId);
        if (host.IsFailure)
            return host.Error;
        Result<PreviewSet, InstrumentsError> set = CaptureLeans(pipe, host.Value, plan, start);
        if (set.IsFailure && plan is RowPlan)
        {
            JigPose otherWay = start with { RowDirection = start.RowDirection.Flipped() };
            Result<PreviewSet, InstrumentsError> retry = CaptureLeans(pipe, host.Value, plan, otherWay);
            if (retry.IsSuccess)
            {
                jig.UseRowDirection(otherWay.RowDirection);
                jig.Report(StatusLine.Info("The row does not fit that way along this pipe, so it runs the other way."));
                set = retry;
            }
        }
        return set.Tap(captured =>
        {
            ShowPose(plan, pipe, captured, jig);
            app.ActiveUIDocument?.RefreshActiveView();
        });
    }

    /// <summary>
    /// The start lean must fit; the other lean is captured too when a member is inclined, but may not fit (near a pipe
    /// end, say): then flipping to it shows no preview and says why, and placing there is refused. Each lean is first
    /// checked to land on the pipe (<see cref="PipeFit"/>: Revit does not refuse a takeoff past the pipe end), so a row
    /// that runs off the pipe fails here and is retried the other way.
    /// </summary>
    private static Result<PreviewSet, InstrumentsError> CaptureLeans(PickedPipe pipe, Pipe host, PlacementPlan plan, JigPose start)
    {
        Result<IReadOnlyList<MemberMesh>, InstrumentsError> Capture(AlongPipe lean)
        {
            IReadOnlyList<MemberPlacement> members = Layouts.Lay(plan, pipe.Frame, start with { Lean = lean });
            UnitResult<InstrumentsError> fit = PipeFit.Check(members, pipe.Frame, pipe.Span);
            if (fit.IsFailure)
                return fit.Error;
            return PreviewCapture.Capture(pipe.Document, host, pipe.Frame, members);
        }

        Result<IReadOnlyList<MemberMesh>, InstrumentsError> first = Capture(start.Lean);
        if (first.IsFailure)
            return first.Error;
        var byLean = new Dictionary<AlongPipe, Result<IReadOnlyList<MemberMesh>, InstrumentsError>> { [start.Lean] = first };
        if (PlacementPlans.Instruments(plan).Any(i => !i.Inclination.IsNormal))
            byLean[start.Lean.Flipped()] = Capture(start.Lean.Flipped());
        return new PreviewSet(byLean);
    }

    /// <summary>
    /// Shows the capture of the jig's lean at the jig's pose, or no preview and the reason when that pose does not fit
    /// here: a takeoff past the pipe end (a row or lean flip toward an end) or a lean Revit refused.
    /// </summary>
    private void ShowPose(PlacementPlan plan, PickedPipe pipe, PreviewSet captured, IJigChannel jig)
    {
        IReadOnlyList<MemberPlacement> members = Layouts.Lay(plan, pipe.Frame, jig.Pose);
        UnitResult<InstrumentsError> fit = PipeFit.Check(members, pipe.Frame, pipe.Span);
        Result<IReadOnlyList<MemberMesh>, InstrumentsError> meshes = fit.IsFailure
            ? fit.Error
            : captured.For(jig.Pose.Lean).MapError(error => error with { Message = $"Leaning that way does not fit here: {error.Message}" });
        meshes.Match(
            shown =>
            {
                preview.Show(pipe.Document, shown, [.. members.Select(m => MemberFrame.Of(m, pipe.Frame))]);
                if (!captured.Warned) return;
                captured.Warned = false; // flipped back: the warning no longer applies
                jig.Report(StatusLine.Info("This fits. Place it, or turn it first."));
            },
            error =>
            {
                preview.Hide();
                captured.Warned = true;
                jig.Report(StatusLine.Warn($"{error.Message} Flip back to place."));
            });
    }

    /// <summary>Steps 3–4, live jig: the cursor turns the preview while Revit waits for the placing click.</summary>
    private Result<Maybe<JigPose>, InstrumentsError> WaitForViewClick(UIApplication app, PlacementPlan plan, PickedPipe pipe, PreviewSet captured, IJigChannel jig)
    {
        if (app.ActiveUIDocument is not { } uidoc)
            return InstrumentsError.NotFound("model.none", "The model was closed.");
        View view = uidoc.ActiveView;
        bool refreshRefused = false;

        // Event handlers are entry points: each has its one guard, which reports on the jig's status line.
        void Moved(object? sender, PoseChange change) => EntryGuard.Run(() =>
        {
            Follow(plan, pipe, captured, jig, change);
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
            using var tracker = new CursorTracker(uidoc, view, pipe.Frame, jig);
            NativeMethods.FocusRevit(app.MainWindowHandle);
            Result<Maybe<XYZ>, InstrumentsError> clicked = ViewClick.Wait(uidoc, view, RevitModel.ToXyz(pipe.Frame.Origin));
            if (clicked.IsSuccess && clicked.Value.HasValue)
                tracker.Update(); // the angle where the cursor was at the click, not at the last tick
            return clicked.Map(click => click.Map(_ => jig.Pose));
        }
        finally
        {
            jig.PoseChanged -= Moved;
        }
    }

    /// <summary>Steps 3–4, fallback: the dial and arrows turn the preview; the panel's Place here commits, Stop ends.</summary>
    private async Task<Result<Maybe<JigPose>, InstrumentsError>> WaitForPanel(PlacementPlan plan, PickedPipe pipe, PreviewSet captured, IJigChannel jig, Run run)
    {
        var decided = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Place(object? sender, EventArgs e) => decided.TrySetResult(true);
        void Moved(object? sender, PoseChange change) => EntryGuard.Fire(async () =>
        {
            // Every Revit call goes through the dispatcher (spec, architecture), the preview's buffers included.
            Result<int, InstrumentsError> redrawn = await dispatcher.InvokeAsync(app =>
            {
                Follow(plan, pipe, captured, jig, change);
                return Refresh(app);
            });
            if (redrawn.IsFailure)
                jig.Report(StatusLine.Warn(redrawn.Error.FullText));
        }, jig.Report);

        jig.PlaceRequested += Place;
        jig.PoseChanged += Moved;
        Moved(this, PoseChange.Shape); // a flip or a dial click while Revit was between the preview and this wait
        run.Deciding(decided);
        try
        {
            return await decided.Task ? Maybe.From(jig.Pose) : Maybe<JigPose>.None;
        }
        finally
        {
            run.Decided();
            jig.PlaceRequested -= Place;
            jig.PoseChanged -= Moved;
        }
    }

    /// <summary>A turn or a row flip moves the capture; a lean flip switches to the capture of that lean.</summary>
    private void Follow(PlacementPlan plan, PickedPipe pipe, PreviewSet captured, IJigChannel jig, PoseChange change)
    {
        switch (change)
        {
            case PoseChange.Angle: // the angle never moves a takeoff along the pipe, so the fit is unchanged
                preview.Move(FramesAt(plan, pipe.Frame, jig.Pose));
                break;
            case PoseChange.Shape:
                ShowPose(plan, pipe, captured, jig);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(change), change, null);
        }
    }

    /// <summary>Step 4: the real chains at the committed pose, as ONE undo step; a failure rolls everything back.</summary>
    private Result<int, InstrumentsError> Build(PlacementRequest request, PickedPipe pipe, JigPose pose)
    {
        preview.Hide();
        Result<Pipe, InstrumentsError> host = RevitModel.HostPipe(pipe.Document, pipe.HostId);
        if (host.IsFailure)
            return host.Error;
        Document doc = pipe.Document;
        IReadOnlyList<MemberPlacement> members = Layouts.Lay(request.Plan, pipe.Frame, pose);
        UnitResult<InstrumentsError> fit = PipeFit.Check(members, pipe.Frame, pipe.Span); // Revit would build it in the air
        if (fit.IsFailure)
            return fit.Error;

        using var group = new TransactionGroup(doc, request.UndoName);
        UnitResult<InstrumentsError> groupStarted = RevitModel.Start(group, request.UndoName);
        if (groupStarted.IsFailure)
            return groupStarted.Error;
        using var transaction = new Transaction(doc, request.UndoName);
        UnitResult<InstrumentsError> started = RevitModel.Start(transaction, request.UndoName);
        if (started.IsFailure)
        {
            group.RollBack();
            return started.Error;
        }
        foreach (MemberPlacement member in members)
        {
            Result<IReadOnlyList<ElementId>, InstrumentsError> chain = ChainBuilder.Build(doc, host.Value, pipe.Frame, member);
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
            return InstrumentsError.Revit("place.commit", $"Revit did not accept {request.UndoName}; nothing was placed.");
        }
        group.Assimilate();
        return members.Count;
    }

    private static IReadOnlyList<MemberFrame> FramesAt(PlacementPlan plan, PipeFrame pipe, JigPose pose) =>
        [.. Layouts.Lay(plan, pipe, pose).Select(m => MemberFrame.Of(m, pipe))];

    private static Result<int, InstrumentsError> Refresh(UIApplication app)
    {
        app.ActiveUIDocument?.RefreshActiveView();
        return 0;
    }

    /// <summary>
    /// The capture of one pick, per lean: both leans when a member is inclined (the other may have failed), else only the
    /// start lean, which then serves every pose (the lean does not change the chain).
    /// </summary>
    private sealed record PreviewSet(IReadOnlyDictionary<AlongPipe, Result<IReadOnlyList<MemberMesh>, InstrumentsError>> ByLean)
    {
        public Result<IReadOnlyList<MemberMesh>, InstrumentsError> For(AlongPipe lean) =>
            ByLean.TryFind(lean).Match(captured => captured, () => ByLean.Values.Single());

        /// <summary>The jig says the pose does not fit; cleared when the user flips back.</summary>
        public bool Warned { get; set; }
    }

    /// <summary>
    /// The state of one run shared by the loop and the Stop button: whether a pick is waiting in Revit (Stop then
    /// presses Esc) and the pending panel decision (Stop then answers "stop"). Stop and the picks all run on Revit's UI
    /// thread, so <see cref="Pick{T}"/> is only "picking" while Revit's pick loop runs, which is when Esc reaches it.
    /// </summary>
    private sealed class Run
    {
        private bool picking;
        private Maybe<TaskCompletionSource<bool>> deciding = Maybe<TaskCompletionSource<bool>>.None;

        public bool Stopped { get; private set; }

        public int Placed { get; private set; }

        /// <summary>Revit refused a placing click: the rest of the run commits with Place here.</summary>
        public bool PanelOnly { get; private set; }

        public void UsePanel() => PanelOnly = true;

        /// <summary>One more pick placed; the count so far.</summary>
        public int PlacedOne() => ++Placed;

        /// <summary>Marks the run stopped; true when a pick is waiting in Revit and must be ended with Esc.</summary>
        public bool RequestStop()
        {
            Stopped = true;
            deciding.Tap(d => d.TrySetResult(false));
            return picking;
        }

        /// <summary>Runs a pick inside its dispatcher job; a run stopped before the job ran does not pick at all.</summary>
        public Result<T, InstrumentsError> Pick<T>(Func<Result<T, InstrumentsError>> pick, T whenStopped)
        {
            if (Stopped)
                return whenStopped;
            picking = true;
            try
            {
                return pick();
            }
            finally
            {
                picking = false;
            }
        }

        public void Deciding(TaskCompletionSource<bool> decision)
        {
            deciding = decision;
            if (Stopped) decision.TrySetResult(false);
        }

        public void Decided() => deciding = Maybe<TaskCompletionSource<bool>>.None;
    }
}
