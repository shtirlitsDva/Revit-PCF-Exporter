using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;
using static Norsyn.Instruments.Tests.TestHelpers;

namespace Norsyn.Instruments.Tests.Application;

/// <summary>The placement loop in Core (owner answer N6), driven through a fake step port and a fake jig.</summary>
public sealed class PlacementRunTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);
    private static readonly PipeFrame Horizontal = Pipe(new Vec3(1, 0, 0), 57);

    private static PickedPipe PipeWith(double upstreamMm, double downstreamMm, bool cursorWorks = false) =>
        new(Horizontal, Span(upstreamMm, downstreamMm), cursorWorks, FlatOnScreen: false);

    private static PickedPipe LongPipe(bool cursorWorks = false) => PipeWith(5000, 5000, cursorWorks);

    private static PlacementRequest Single(string id = "pt", double inclinationDeg = 90) =>
        new(PlacementPlans.For(Instrument(id, inclinationDeg)), "Place " + id.ToUpperInvariant());

    private static PlacementRequest Row() => new(new RowPlan(
    [
        new RowSlot(Instrument("tt"), 0, Angle.Zero),
        new RowSlot(Instrument("pt"), 150, Angle.Zero),
        new RowSlot(Instrument("ti"), 300, Angle.Zero),
    ]), "Place ROW");

    private static async Task<Result<PlacementOutcome, InstrumentsError>> Finish(Task<Result<PlacementOutcome, InstrumentsError>> run) =>
        await run.WaitAsync(Patience);

    [Fact]
    public async Task The_other_lean_is_judged_at_the_pose_it_is_shown_in_not_at_the_start_row_direction()
    {
        // Review, 2026-11-26: a fit failure of the other lean, cached at the start row direction, was replayed after a row
        // flip with a false reason, and Place here then built it anyway.
        var steps = new FakeSteps();
        steps.Picks.Enqueue(PipeWith(2000, 200));
        var jig = new FakeJig();
        var request = new PlacementRequest(new RowPlan(
        [
            new RowSlot(Instrument("pt"), 0, Angle.Zero),
            new RowSlot(Instrument("tt45", 45), 150, Angle.Zero),
        ]), "Place ROW");
        Task<Result<PlacementOutcome, InstrumentsError>> run = new PlacementRun(steps, CommitBy.PanelButton).PlaceAsync(request, jig);
        Assert.Equal(2, steps.Captures.Count);

        jig.FlipLean(); // row downstream, lean upstream: TT45's axis crosses the centre line 150 + 57 mm from the pick
        Assert.Equal("hide", steps.Calls[^1]);
        Assert.Equal(StatusLine.Warn("TT45 would reach 7 mm past the downstream end of this pipe. Flip back to place."), jig.Reports[^1]);

        jig.FlipRow(); // the row runs upstream: the same lean fits
        Assert.Equal("show Upstream", steps.Calls[^1]);
        jig.PressPlace();

        Assert.Equal(1, Ok(await Finish(run)).Placed);
    }

    [Fact]
    public async Task Esc_at_the_first_pick_ends_the_run_with_nothing_placed()
    {
        var steps = new FakeSteps();
        var jig = new FakeJig();

        PlacementOutcome outcome = Ok(await Finish(new PlacementRun(steps, CommitBy.PanelButton).PlaceAsync(Single(), jig)));

        Assert.Equal(0, outcome.Placed);
        Assert.Empty(steps.Builds);
        Assert.Equal("hide", steps.Calls[^1]); // the run always leaves the view clean
    }

    [Fact]
    public async Task Place_here_builds_the_chain_at_the_jig_pose_as_one_step_and_the_next_pick_starts()
    {
        var steps = new FakeSteps();
        steps.Picks.Enqueue(LongPipe());
        var jig = new FakeJig();
        Task<Result<PlacementOutcome, InstrumentsError>> run = new PlacementRun(steps, CommitBy.PanelButton).PlaceAsync(Single(), jig);

        jig.Turn(Deg(90));
        Assert.Equal("move", steps.Calls[^1]);
        jig.PressPlace();
        PlacementOutcome outcome = Ok(await Finish(run));

        Assert.Equal(1, outcome.Placed);
        MemberPlacement built = Assert.Single(Assert.Single(steps.Builds));
        Assert.Equal(Deg(90), built.Angle);
        Assert.Equal(Deg(90), Assert.Single(jig.Committed).Angle);
        Assert.Contains(jig.Reports, r => r == StatusLine.Ok("Placed 1. Pick the next pipe, or press Esc to stop."));
        Assert.Equal(2, jig.WaitingCount); // the next pick started at once (decision 12)
    }

    [Fact]
    public async Task An_unusable_pick_is_reported_and_the_next_pick_starts()
    {
        var steps = new FakeSteps();
        steps.Picks.Enqueue(new UnusablePick(InstrumentsError.Validation("pick.notpipe", "That is not a pipe.")));
        var jig = new FakeJig();

        PlacementOutcome outcome = Ok(await Finish(new PlacementRun(steps, CommitBy.PanelButton).PlaceAsync(Single(), jig)));

        Assert.Equal(0, outcome.Placed);
        Assert.Contains(StatusLine.Warn("That is not a pipe. Pick another point on a pipe, or press Esc to stop."), jig.Reports);
        Assert.Equal(2, jig.WaitingCount);
    }

    [Fact]
    public async Task When_no_pick_is_possible_the_run_ends_with_the_reason()
    {
        var steps = new FakeSteps { PickFailure = Maybe.From(InstrumentsError.NotFound("model.none", "Open a model to place instruments.")) };

        InstrumentsError error = Fails(await Finish(new PlacementRun(steps, CommitBy.PanelButton).PlaceAsync(Single(), new FakeJig())));

        Assert.Equal("model.none", error.Code);
    }

    [Fact]
    public async Task A_row_that_runs_off_the_pipe_end_is_captured_running_the_other_way()
    {
        // Live, 2026-11-26: Revit built PT and TI past the end of the pipe instead of refusing, so the retry never ran.
        var steps = new FakeSteps();
        steps.Picks.Enqueue(PipeWith(2490, 100));
        var jig = new FakeJig();
        Task<Result<PlacementOutcome, InstrumentsError>> run = new PlacementRun(steps, CommitBy.PanelButton).PlaceAsync(Row(), jig);

        (AlongPipe lean, IReadOnlyList<MemberPlacement> captured) = Assert.Single(steps.Captures); // downstream never reached Revit
        Assert.All(captured, m => Assert.True((m.WallPoint - Horizontal.Origin).Dot(Horizontal.Axis) <= 0));
        Assert.Equal(AlongPipe.Upstream, Assert.Single(jig.RowDirections));
        Assert.Contains(StatusLine.Info("The row does not fit that way along this pipe, so it runs the other way."), jig.Reports);
        Assert.Equal($"show {lean}", steps.Calls[^1]);

        jig.PressStop();
        Assert.Equal(0, Ok(await Finish(run)).Placed);
    }

    [Fact]
    public async Task Flipping_the_row_toward_the_end_hides_the_preview_and_flipping_back_shows_it()
    {
        var steps = new FakeSteps();
        steps.Picks.Enqueue(PipeWith(2490, 100));
        var jig = new FakeJig();
        Task<Result<PlacementOutcome, InstrumentsError>> run = new PlacementRun(steps, CommitBy.PanelButton).PlaceAsync(Row(), jig);

        jig.FlipRow();
        Assert.Equal("hide", steps.Calls[^1]);
        Assert.Equal(StatusLine.Warn("PT would reach 58 mm past the downstream end of this pipe. Flip back to place."), jig.Reports[^1]);

        jig.FlipRow();
        Assert.StartsWith("show", steps.Calls[^1]);
        Assert.Equal(StatusLine.Info("This fits. Place it, or turn it first."), jig.Reports[^1]);

        jig.PressStop();
        await Finish(run);
    }

    [Fact]
    public async Task Place_at_a_pose_that_does_not_fit_builds_nothing_and_the_next_pick_starts()
    {
        var steps = new FakeSteps();
        steps.Picks.Enqueue(PipeWith(2490, 100));
        var jig = new FakeJig();
        Task<Result<PlacementOutcome, InstrumentsError>> run = new PlacementRun(steps, CommitBy.PanelButton).PlaceAsync(Row(), jig);

        jig.FlipRow(); // toward the end
        jig.PressPlace();
        PlacementOutcome outcome = Ok(await Finish(run));

        Assert.Equal(0, outcome.Placed);
        Assert.Empty(steps.Builds);
        Assert.Contains(StatusLine.Warn("PT would reach 58 mm past the downstream end of this pipe. Pick another point on a pipe, or press Esc to stop."), jig.Reports);
    }

    [Fact]
    public async Task A_model_Revit_will_not_change_ends_the_run()
    {
        var steps = new FakeSteps { Build = _ => InstrumentsError.Revit(PlacementErrors.StartRefused, "Revit did not start Place PT; nothing was changed.") };
        steps.Picks.Enqueue(LongPipe());
        steps.Picks.Enqueue(LongPipe()); // never picked
        var jig = new FakeJig();
        Task<Result<PlacementOutcome, InstrumentsError>> run = new PlacementRun(steps, CommitBy.PanelButton).PlaceAsync(Single(), jig);

        jig.PressPlace();

        Assert.Equal(PlacementErrors.StartRefused, Fails(await Finish(run)).Code);
        Assert.Single(steps.Picks);
    }

    [Fact]
    public async Task A_chain_Revit_refuses_is_reported_and_the_run_goes_on()
    {
        var steps = new FakeSteps { Build = _ => InstrumentsError.Revit("chain.part", "Revit refused the part.") };
        steps.Picks.Enqueue(LongPipe());
        var jig = new FakeJig();
        Task<Result<PlacementOutcome, InstrumentsError>> run = new PlacementRun(steps, CommitBy.PanelButton).PlaceAsync(Single(), jig);

        jig.PressPlace();
        PlacementOutcome outcome = Ok(await Finish(run));

        Assert.Equal(0, outcome.Placed);
        Assert.Contains(StatusLine.Warn("Revit refused the part. Pick another point on a pipe, or press Esc to stop."), jig.Reports);
        Assert.Equal(2, jig.WaitingCount);
    }

    [Fact]
    public async Task Stop_while_waiting_for_Place_here_ends_the_run_without_building()
    {
        var steps = new FakeSteps();
        steps.Picks.Enqueue(LongPipe());
        var jig = new FakeJig();
        Task<Result<PlacementOutcome, InstrumentsError>> run = new PlacementRun(steps, CommitBy.PanelButton).PlaceAsync(Single(), jig);

        jig.PressStop();

        Assert.Equal(0, Ok(await Finish(run)).Placed);
        Assert.Empty(steps.Builds);
        Assert.Equal(1, jig.WaitingCount);
    }

    [Fact]
    public async Task Stop_while_a_pick_waits_in_Revit_ends_it_as_Esc_would()
    {
        var steps = new FakeSteps { HoldPick = true };
        var jig = new FakeJig();
        Task<Result<PlacementOutcome, InstrumentsError>> run = new PlacementRun(steps, CommitBy.PanelButton).PlaceAsync(Single(), jig);

        jig.PressStop();

        Assert.Equal(0, Ok(await Finish(run)).Placed);
        Assert.Equal(1, steps.Cancels);
    }

    [Fact]
    public async Task A_refused_placing_click_switches_the_rest_of_the_run_to_Place_here()
    {
        var steps = new FakeSteps { ViewClick = InstrumentsError.Revit(PlacementErrors.ClickRefused, "Revit refused the click.") };
        steps.Picks.Enqueue(LongPipe(cursorWorks: true));
        steps.Picks.Enqueue(LongPipe(cursorWorks: true));
        var jig = new FakeJig();
        Task<Result<PlacementOutcome, InstrumentsError>> run = new PlacementRun(steps, CommitBy.ViewClick).PlaceAsync(Single(), jig);

        jig.PressStop(); // the second pick waits for Place here

        Assert.Equal(0, Ok(await Finish(run)).Placed);
        Assert.Equal([CommitBy.ViewClick, CommitBy.PanelButton], jig.CommitModes);
        Assert.Contains(jig.Reports, r => r.Text.Contains("The rest of this run places with Place here."));
    }

    [Fact]
    public async Task An_inclined_chain_shows_nothing_on_the_lean_Revit_refused()
    {
        var steps = new FakeSteps
        {
            Capture = (lean, _) => lean == AlongPipe.Upstream
                ? InstrumentsError.Revit("chain.takeoff", "Revit refused the takeoff.")
                : UnitResult.Success<InstrumentsError>(),
        };
        steps.Picks.Enqueue(LongPipe());
        var jig = new FakeJig();
        Task<Result<PlacementOutcome, InstrumentsError>> run =
            new PlacementRun(steps, CommitBy.PanelButton).PlaceAsync(Single("tt45", 45), jig);

        Assert.Equal(2, steps.Captures.Count); // both leans captured: a lean flip is not a rigid move
        jig.FlipLean();
        Assert.Equal("hide", steps.Calls[^1]);
        Assert.Equal(StatusLine.Warn("Leaning that way does not fit here: Revit refused the takeoff. Flip back to place."), jig.Reports[^1]);

        jig.PressStop();
        await Finish(run);
    }

    [Fact]
    public async Task Place_here_on_the_lean_Revit_refused_builds_nothing()
    {
        // Review, 2026-11-26: the preview hid the refused lean, but Place here built it anyway.
        var steps = new FakeSteps
        {
            Capture = (lean, _) => lean == AlongPipe.Upstream
                ? InstrumentsError.Revit("chain.takeoff", "Revit refused the takeoff.")
                : UnitResult.Success<InstrumentsError>(),
        };
        steps.Picks.Enqueue(LongPipe());
        var jig = new FakeJig();
        Task<Result<PlacementOutcome, InstrumentsError>> run =
            new PlacementRun(steps, CommitBy.PanelButton).PlaceAsync(Single("tt45", 45), jig);

        jig.FlipLean();
        jig.PressPlace();

        Assert.Equal(0, Ok(await Finish(run)).Placed);
        Assert.Empty(steps.Builds);
        Assert.Contains(StatusLine.Warn("Leaning that way does not fit here: Revit refused the takeoff. Pick another point on a pipe, or press Esc to stop."), jig.Reports);
    }

    [Fact]
    public async Task A_busy_Revit_at_the_capture_is_not_taken_for_a_row_that_runs_off_the_pipe()
    {
        // Review, 2026-11-26: a refused dispatcher job turned the row round with a false "does not fit that way".
        int calls = 0;
        var steps = new FakeSteps
        {
            Capture = (_, _) => ++calls == 1
                ? InstrumentsError.Revit(DispatcherErrors.Busy, "Revit refused the request (Denied). Try again when Revit is idle.")
                : UnitResult.Success<InstrumentsError>(),
        };
        steps.Picks.Enqueue(LongPipe());
        var jig = new FakeJig();

        PlacementOutcome outcome = Ok(await Finish(new PlacementRun(steps, CommitBy.PanelButton).PlaceAsync(Row(), jig)));

        Assert.Equal(0, outcome.Placed);
        Assert.Single(steps.Captures); // no retry the other way
        Assert.Empty(jig.RowDirections);
        Assert.DoesNotContain(steps.Calls, c => c.StartsWith("show"));
        Assert.Contains(StatusLine.Warn("Revit refused the request (Denied). Try again when Revit is idle. Pick another point on a pipe, or press Esc to stop."), jig.Reports);
    }

    [Fact]
    public async Task A_busy_Revit_at_the_other_lean_fails_the_pick_instead_of_marking_the_lean_unfit()
    {
        var steps = new FakeSteps
        {
            Capture = (lean, _) => lean == AlongPipe.Upstream
                ? InstrumentsError.Revit(DispatcherErrors.Busy, "Revit refused the request (TimedOut). Try again when Revit is idle.")
                : UnitResult.Success<InstrumentsError>(),
        };
        steps.Picks.Enqueue(LongPipe());
        var jig = new FakeJig();

        PlacementOutcome outcome = Ok(await Finish(new PlacementRun(steps, CommitBy.PanelButton).PlaceAsync(Single("tt45", 45), jig)));

        Assert.Equal(0, outcome.Placed);
        Assert.DoesNotContain(steps.Calls, c => c.StartsWith("show"));
        Assert.Contains(StatusLine.Warn("Revit refused the request (TimedOut). Try again when Revit is idle. Pick another point on a pipe, or press Esc to stop."), jig.Reports);
    }

    [Fact]
    public async Task Stop_during_a_capture_captures_and_draws_nothing_more_and_says_nothing()
    {
        var steps = new FakeSteps { HoldCapture = true };
        steps.Picks.Enqueue(LongPipe());
        var jig = new FakeJig();
        Task<Result<PlacementOutcome, InstrumentsError>> run =
            new PlacementRun(steps, CommitBy.PanelButton).PlaceAsync(Single("tt45", 45), jig);

        jig.PressStop();
        steps.ReleaseCapture();

        Assert.Equal(0, Ok(await Finish(run)).Placed);
        Assert.Single(steps.Captures); // the other lean was not captured
        Assert.DoesNotContain(steps.Calls, c => c.StartsWith("show"));
        Assert.Empty(jig.Reports);
        Assert.Equal("hide", steps.Calls[^1]);
    }

    [Fact]
    public async Task A_flip_during_the_capture_is_shown_once_the_capture_is_done()
    {
        var steps = new FakeSteps { HoldCapture = true };
        steps.Picks.Enqueue(LongPipe());
        var jig = new FakeJig();
        Task<Result<PlacementOutcome, InstrumentsError>> run =
            new PlacementRun(steps, CommitBy.PanelButton).PlaceAsync(Single("tt45", 45), jig);

        jig.FlipLean(); // nothing listens yet: the pose changes, nothing is drawn
        Assert.DoesNotContain(steps.Calls, c => c.StartsWith("show"));
        steps.ReleaseCapture(); // the start lean; the other lean's capture starts at once
        Assert.Equal(2, steps.Captures.Count);
        steps.ReleaseCapture();

        Assert.Equal("show Upstream", steps.Calls.First(c => c.StartsWith("show")));
        jig.PressStop();
        await Finish(run);
    }

    private sealed class FakeSteps : IPlacementSteps
    {
        private Maybe<TaskCompletionSource<Result<PipePick, InstrumentsError>>> held = Maybe<TaskCompletionSource<Result<PipePick, InstrumentsError>>>.None;
        private Maybe<(TaskCompletionSource<UnitResult<InstrumentsError>> Done, UnitResult<InstrumentsError> Result)> heldCapture =
            Maybe<(TaskCompletionSource<UnitResult<InstrumentsError>>, UnitResult<InstrumentsError>)>.None;
        /// <summary>
        /// Each capture waits for <see cref="ReleaseCapture"/>, so a test can act between the jobs. The release runs the
        /// loop on in the test's own thread, up to its next wait, as Revit's UI thread would.
        /// </summary>
        public bool HoldCapture { get; init; }

        public void ReleaseCapture()
        {
            (TaskCompletionSource<UnitResult<InstrumentsError>> done, UnitResult<InstrumentsError> result) = heldCapture.Value;
            heldCapture = Maybe<(TaskCompletionSource<UnitResult<InstrumentsError>>, UnitResult<InstrumentsError>)>.None;
            done.SetResult(result);
        }

        public Queue<PipePick> Picks { get; } = new();

        public Maybe<InstrumentsError> PickFailure { get; init; } = Maybe<InstrumentsError>.None;

        public bool HoldPick { get; init; }

        public Func<AlongPipe, IReadOnlyList<MemberPlacement>, UnitResult<InstrumentsError>> Capture { get; init; } =
            (_, _) => UnitResult.Success<InstrumentsError>();

        public Func<IReadOnlyList<MemberPlacement>, UnitResult<InstrumentsError>> Build { get; init; } =
            _ => UnitResult.Success<InstrumentsError>();

        /// <summary>What the dormant view click gives; by default a click at the jig's pose.</summary>
        public Maybe<InstrumentsError> ViewClick { get; init; } = Maybe<InstrumentsError>.None;

        public List<string> Calls { get; } = [];

        public List<(AlongPipe Lean, IReadOnlyList<MemberPlacement> Members)> Captures { get; } = [];

        public List<IReadOnlyList<MemberPlacement>> Builds { get; } = [];

        public int Cancels { get; private set; }

        public Task<Result<PipePick, InstrumentsError>> PickPipeAsync(Func<bool> stopped)
        {
            Calls.Add("pick");
            if (stopped())
                return Task.FromResult<Result<PipePick, InstrumentsError>>((PipePick)PickCancelled.Instance);
            if (PickFailure.HasValue)
                return Task.FromResult<Result<PipePick, InstrumentsError>>(PickFailure.Value);
            if (HoldPick)
            {
                var pick = new TaskCompletionSource<Result<PipePick, InstrumentsError>>(TaskCreationOptions.RunContinuationsAsynchronously);
                held = pick;
                return pick.Task;
            }
            PipePick next = Picks.Count > 0 ? Picks.Dequeue() : PickCancelled.Instance;
            return Task.FromResult<Result<PipePick, InstrumentsError>>(next);
        }

        public void CancelWaitingPick()
        {
            held.Tap(pick =>
            {
                Cancels++;
                pick.TrySetResult((PipePick)PickCancelled.Instance);
            });
            held = Maybe<TaskCompletionSource<Result<PipePick, InstrumentsError>>>.None;
        }

        public Task<UnitResult<InstrumentsError>> CaptureAsync(AlongPipe lean, IReadOnlyList<MemberPlacement> members)
        {
            Captures.Add((lean, members));
            if (!HoldCapture)
                return Task.FromResult(Capture(lean, members));
            var done = new TaskCompletionSource<UnitResult<InstrumentsError>>();
            heldCapture = (done, Capture(lean, members));
            return done.Task;
        }

        public Task<UnitResult<InstrumentsError>> ShowAsync(AlongPipe lean, IReadOnlyList<MemberFrame> frames) => Done($"show {lean}");

        public Task<UnitResult<InstrumentsError>> MoveAsync(IReadOnlyList<MemberFrame> frames) => Done("move");

        public Task<UnitResult<InstrumentsError>> HideAsync() => Done("hide");

        public Task<Result<Maybe<JigPose>, InstrumentsError>> WaitForViewClickAsync(PosePreview preview, IJigChannel jig, Func<bool> stopped)
        {
            Calls.Add("viewclick");
            Result<Maybe<JigPose>, InstrumentsError> clicked = ViewClick.HasValue ? ViewClick.Value : Maybe.From(jig.Pose);
            return Task.FromResult(clicked);
        }

        public Task<UnitResult<InstrumentsError>> BuildAsync(string undoName, IReadOnlyList<MemberPlacement> members)
        {
            Builds.Add(members);
            return Task.FromResult(Build(members));
        }

        private Task<UnitResult<InstrumentsError>> Done(string call)
        {
            Calls.Add(call);
            return Task.FromResult(UnitResult.Success<InstrumentsError>());
        }
    }

    private sealed class FakeJig : IJigChannel
    {
        public JigPose Pose { get; private set; } = JigPose.Default;

        public SnapStep Step => SnapStep.Fifteen;

        public event EventHandler<PoseChange>? PoseChanged;

        public event EventHandler? PlaceRequested;

        public event EventHandler? StopRequested;

        public List<StatusLine> Reports { get; } = [];

        public List<CommitBy> CommitModes { get; } = [];

        public List<AlongPipe> RowDirections { get; } = [];

        public List<JigPose> Committed { get; } = [];

        public int WaitingCount { get; private set; }

        public JigPose Begin(PlacementPlan plan, PipeFrame pipe, CommitBy commitBy, bool pipeFlatOnScreen = false)
        {
            CommitModes.Add(commitBy);
            return Pose;
        }

        public void WaitingForPipe() => WaitingCount++;

        public void FollowCursor(CursorReading reading)
        {
        }

        void IJigChannel.Committed(PipeFrame pipe, JigPose pose) => Committed.Add(pose);

        public void UseRowDirection(AlongPipe direction)
        {
            RowDirections.Add(direction);
            Pose = Pose with { RowDirection = direction };
        }

        public void Report(StatusLine status) => Reports.Add(status);

        public void End()
        {
        }

        public void Turn(Angle angle)
        {
            Pose = Pose with { Angle = angle };
            PoseChanged?.Invoke(this, PoseChange.Angle);
        }

        public void FlipRow()
        {
            Pose = Pose with { RowDirection = Pose.RowDirection.Flipped() };
            PoseChanged?.Invoke(this, PoseChange.Shape);
        }

        public void FlipLean()
        {
            Pose = Pose with { Lean = Pose.Lean.Flipped() };
            PoseChanged?.Invoke(this, PoseChange.Shape);
        }

        public void PressPlace() => PlaceRequested?.Invoke(this, EventArgs.Empty);

        public void PressStop() => StopRequested?.Invoke(this, EventArgs.Empty);
    }
}
