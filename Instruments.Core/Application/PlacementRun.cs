using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;
using Norsyn.Instruments.Presentation;

namespace Norsyn.Instruments.Application;

/// <summary>
/// The placement loop (spec, placement 1–4 and decision 12), in Core behind <see cref="IPlacementSteps"/> (owner answer
/// N6): pick a pipe → preview at the remembered pose → turn it → commit as one undo step → next pick at once; Esc (or the
/// panel's Stop) ends the run. Each Revit step is its own dispatcher job, so between steps the API is free and the panel
/// stays live. A pick that can't be placed (not a straight pipe, the preview or the chain does not fit) is reported and
/// the next pick starts. A refused placing click switches the rest of the run to Place here; only no pick at all or a
/// model Revit will not change ends the run (owner answer N2).
/// <para>
/// <see cref="CommitBy.PanelButton"/> is the default (owner answer N3): the dial and arrows turn the preview, Place here
/// commits. <see cref="CommitBy.ViewClick"/>, the live cursor jig, is dormant.
/// </para>
/// </summary>
public sealed class PlacementRun(IPlacementSteps steps, CommitBy commitBy) : IPlacementService
{
    public async Task<Result<PlacementOutcome, InstrumentsError>> PlaceAsync(PlacementRequest request, IJigChannel jig)
    {
        var run = new RunState();
        // The panel's Stop works at every step of the run (spec, implementation-choices: placement run state).
        void Stop(object? sender, EventArgs e) => EntryGuard.Run(() =>
        {
            run.RequestStop();
            steps.CancelWaitingPick(); // a pick waiting in Revit ends as Esc would
        }, jig.Report);

        jig.StopRequested += Stop;
        try
        {
            while (!run.Stopped)
            {
                jig.WaitingForPipe();
                Result<PipePick, InstrumentsError> picked = await steps.PickPipeAsync(() => run.Stopped);
                if (picked.IsFailure)
                    return picked.Error; // no pick was possible at all (no model, a view that can't be used)
                if (run.Stopped)
                    break;
                Result<bool, InstrumentsError> nextPick = picked.Value switch
                {
                    PickCancelled => Result.Success<bool, InstrumentsError>(false), // Esc or Stop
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
            await steps.HideAsync(); // best effort: a failure here has nowhere better to go than the result above
        }
    }

    /// <summary>
    /// Steps 2–4 for one picked pipe: preview, turn, place. True: pick the next pipe; false: Esc or Stop; a failure ends
    /// the run (<see cref="Recovered"/>).
    /// </summary>
    private async Task<Result<bool, InstrumentsError>> PlaceOnAsync(PlacementRequest request, PickedPipe pipe, IJigChannel jig, RunState run)
    {
        CommitBy mode = pipe.CursorWorks && !run.PanelOnly ? commitBy : CommitBy.PanelButton;
        JigPose start = jig.Begin(request.Plan, pipe.Frame, mode, pipe.FlatOnScreen);
        Result<PosePreview, InstrumentsError> shown = await ShowPreviewAsync(request.Plan, pipe, start, jig, run);
        if (run.Stopped)
            return false; // a Stop between the capture jobs: nothing more to say or draw
        if (shown.IsFailure)
            return Recovered(shown.Error, jig, run);

        Result<Maybe<JigPose>, InstrumentsError> committed = mode switch
        {
            CommitBy.ViewClick => await steps.WaitForViewClickAsync(shown.Value, jig, () => run.Stopped),
            CommitBy.PanelButton => await WaitForPanelAsync(shown.Value, jig, run),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
        if (committed.IsFailure)
            return Recovered(committed.Error, jig, run);
        if (committed.Value.HasNoValue || run.Stopped)
            return false; // Esc or Stop

        JigPose pose = committed.Value.Value;
        UnitResult<InstrumentsError> placeable = shown.Value.Placeable(pose); // off the pipe end, or a lean Revit refused
        if (placeable.IsFailure)
            return Recovered(placeable.Error, jig, run);
        UnitResult<InstrumentsError> built = await steps.BuildAsync(request.UndoName, shown.Value.MembersAt(pose));
        if (built.IsFailure)
            return Recovered(built.Error, jig, run);
        jig.Committed(pipe.Frame, pose); // the pose that was placed, not a dial click since
        jig.Report(StatusLine.Ok($"Placed {run.PlacedOne()}. Pick the next pipe, or press Esc to stop."));
        return true;
    }

    /// <summary>
    /// This pick can't be placed (Build and the capture roll back on failure, so nothing is left behind; the next pick's
    /// job hides the preview): say why on the visible status line and go on with the next pick (true); Esc still stops.
    /// Owner answer N2: a refused placing click switches the rest of the run to Place here; only a model Revit will not
    /// let us change ends the run, like a failed pipe pick.
    /// </summary>
    private static Result<bool, InstrumentsError> Recovered(InstrumentsError error, IJigChannel jig, RunState run)
    {
        if (error.Code is PlacementErrors.StartRefused)
            return error;
        if (error.Code is PlacementErrors.ClickRefused or PlacementErrors.WorkPlaneRefused)
        {
            run.UsePanel();
            jig.Report(StatusLine.Warn($"{error.FullText} The rest of this run places with Place here. Pick another point on a pipe, or press Esc to stop."));
            return true;
        }
        jig.Report(StatusLine.Warn($"{error.FullText} Pick another point on a pipe, or press Esc to stop."));
        return true;
    }

    /// <summary>
    /// Step 2: capture the chains and show them. A plan with an inclined member is captured for both leans (a lean flip is
    /// not a rigid move of the capture). A row that does not fit along the pipe at the start direction is tried once the
    /// other way, unless Revit did not run the capture at all (busy): that says nothing about the fit. After a Stop
    /// nothing more is captured or drawn; the caller ends the pick.
    /// </summary>
    private async Task<Result<PosePreview, InstrumentsError>> ShowPreviewAsync(PlacementPlan plan, PickedPipe pipe, JigPose start, IJigChannel jig, RunState run)
    {
        Result<PosePreview, InstrumentsError> set = await CaptureLeansAsync(plan, pipe, start, run);
        if (set.IsFailure && plan is RowPlan && !run.Stopped && !DispatcherErrors.Contains(set.Error))
        {
            JigPose otherWay = start with { RowDirection = start.RowDirection.Flipped() };
            Result<PosePreview, InstrumentsError> retry = await CaptureLeansAsync(plan, pipe, otherWay, run);
            if (retry.IsSuccess)
            {
                jig.UseRowDirection(otherWay.RowDirection);
                jig.Report(StatusLine.Info("The row does not fit that way along this pipe, so it runs the other way."));
                set = retry;
            }
        }
        if (set.IsFailure)
            return set.Error;
        if (run.Stopped)
            return set;
        UnitResult<InstrumentsError> drawn = await ApplyAsync(set.Value.ForShape(jig.Pose, jig.Report));
        return drawn.IsFailure ? drawn.Error : set.Value;
    }

    /// <summary>
    /// The start pose must fit: it is first checked to land on the pipe (<see cref="PipeFit"/>: Revit does not refuse a
    /// takeoff past the pipe end), so a row that runs off the pipe fails here and is retried the other way. The other lean
    /// is captured too when a member is inclined, WITHOUT that check: whether it fits depends on the row direction it is
    /// shown with, so <see cref="PosePreview"/> judges it at the live pose. Only Revit refusing it is kept; then flipping
    /// to it shows no preview and says why, and placing there is refused (<see cref="PosePreview.Placeable"/>). Revit not
    /// running that capture at all (busy) fails the pick instead. After a Stop the other lean is not captured: the caller
    /// ends the pick, so this gives <see cref="PlacementErrors.Stopped"/> rather than a preview missing that lean.
    /// </summary>
    private async Task<Result<PosePreview, InstrumentsError>> CaptureLeansAsync(PlacementPlan plan, PickedPipe pipe, JigPose start, RunState run)
    {
        IReadOnlyList<MemberPlacement> LaidOut(AlongPipe lean) => Layouts.Lay(plan, pipe.Frame, start with { Lean = lean });

        IReadOnlyList<MemberPlacement> startMembers = LaidOut(start.Lean);
        UnitResult<InstrumentsError> fit = PipeFit.Check(startMembers, pipe.Frame, pipe.Span);
        if (fit.IsFailure)
            return fit.Error;
        UnitResult<InstrumentsError> first = await steps.CaptureAsync(start.Lean, startMembers);
        if (first.IsFailure)
            return first.Error;
        var byLean = new Dictionary<AlongPipe, UnitResult<InstrumentsError>> { [start.Lean] = first };
        if (PlacementPlans.Instruments(plan).Any(i => !i.Inclination.IsNormal))
        {
            if (run.Stopped)
                return InstrumentsError.Validation(PlacementErrors.Stopped, "The run was stopped.");
            AlongPipe other = start.Lean.Flipped();
            UnitResult<InstrumentsError> second = await steps.CaptureAsync(other, LaidOut(other));
            if (second.IsFailure && DispatcherErrors.Contains(second.Error))
                return second.Error;
            byLean[other] = second;
        }
        return new PosePreview(plan, pipe, byLean);
    }

    /// <summary>Steps 3–4: the dial and arrows turn the preview; the panel's Place here commits, Stop ends.</summary>
    private async Task<Result<Maybe<JigPose>, InstrumentsError>> WaitForPanelAsync(PosePreview preview, IJigChannel jig, RunState run)
    {
        var decided = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Place(object? sender, EventArgs e) => decided.TrySetResult(true);
        // Event handlers are entry points: each has its one guard, which reports on the jig's status line.
        void Moved(object? sender, PoseChange change) => EntryGuard.Fire(async () =>
        {
            UnitResult<InstrumentsError> redrawn = await FollowAsync(preview, jig, change);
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

    /// <summary>A turn moves the capture; a lean or row flip may switch the capture, or hide it when the pose does not fit.</summary>
    private Task<UnitResult<InstrumentsError>> FollowAsync(PosePreview preview, IJigChannel jig, PoseChange change) => change switch
    {
        PoseChange.Angle => steps.MoveAsync(preview.ForAngle(jig.Pose)),
        PoseChange.Shape => ApplyAsync(preview.ForShape(jig.Pose, jig.Report)),
        _ => throw new ArgumentOutOfRangeException(nameof(change), change, null),
    };

    private Task<UnitResult<InstrumentsError>> ApplyAsync(PreviewStep step) => step switch
    {
        ShowCapture show => steps.ShowAsync(show.Lean, show.Frames),
        HidePreview => steps.HideAsync(),
    };

    /// <summary>
    /// The state of one run shared by the loop and the Stop button: stopped, the count placed, Place-here-only after a
    /// refused click, and the pending panel decision (Stop then answers "stop"). All of it runs on Revit's UI thread.
    /// </summary>
    private sealed class RunState
    {
        private Maybe<TaskCompletionSource<bool>> deciding = Maybe<TaskCompletionSource<bool>>.None;

        public bool Stopped { get; private set; }

        public int Placed { get; private set; }

        /// <summary>Revit refused a placing click: the rest of the run commits with Place here.</summary>
        public bool PanelOnly { get; private set; }

        public void UsePanel() => PanelOnly = true;

        /// <summary>One more pick placed; the count so far.</summary>
        public int PlacedOne() => ++Placed;

        public void RequestStop()
        {
            Stopped = true;
            deciding.Tap(d => d.TrySetResult(false));
        }

        public void Deciding(TaskCompletionSource<bool> decision)
        {
            deciding = decision;
            if (Stopped) decision.TrySetResult(false);
        }

        public void Decided() => deciding = Maybe<TaskCompletionSource<bool>>.None;
    }
}
