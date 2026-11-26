using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;

namespace Norsyn.Instruments.Presentation;

/// <summary>A click on the angle dial, relative to its centre, screen y downwards.</summary>
public readonly record struct DialClick(double Dx, double DyDown);

/// <summary>One snap step choice in the segmented control.</summary>
public sealed partial class SnapStepOption(SnapStep step, JigViewModel owner) : ObservableObject
{
    public SnapStep Step { get; } = step;

    public string Text { get; } = $"{(int)step}°";

    public bool IsSelected
    {
        get => owner.Step == Step;
        set
        {
            if (value) owner.Step = Step;
        }
    }

    internal void Refresh() => OnPropertyChanged(nameof(IsSelected));
}

/// <summary>
/// The jig as the place panel shows it (spec, place panel → during placement): dial, angle readout and name, snap step,
/// Lean with Flip (only for inclined chains), row direction (row groups), key hints and status. It is also the
/// <see cref="IJigChannel"/> the Revit edge drives, so the cursor, the dial and the Flip buttons share one state.
/// </summary>
public sealed partial class JigViewModel : ObservableObject, IJigChannel
{
    private Maybe<LastPlacement> last = Maybe<LastPlacement>.None;

    public JigViewModel(SnapStep step)
    {
        StepOptions = [.. SnapSteps.All.Select(s => new SnapStepOption(s, this))]; // before Step: its change handler refreshes them
        Step = step;
    }

    public event EventHandler<PoseChange>? PoseChanged;

    public event EventHandler? PlaceRequested;

    public event EventHandler? StopRequested;

    public IReadOnlyList<SnapStepOption> StepOptions { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsActive { get; private set; }

    /// <summary>Not placing: the view shows the list, snap step, start angle and Place button.</summary>
    public bool IsIdle => !IsActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StartAtText), nameof(StepDegrees))]
    public partial SnapStep Step { get; set; }

    /// <summary>The step in degrees, for the dial's ticks.</summary>
    public double StepDegrees => (int)Step;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AngleReadout), nameof(AngleName), nameof(Pose))]
    public partial Angle Angle { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LeanText), nameof(Pose))]
    public partial AlongPipe Lean { get; private set; } = AlongPipe.Downstream;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowDirectionText), nameof(Pose))]
    public partial AlongPipe RowDirection { get; private set; } = AlongPipe.Downstream;

    /// <summary>The Lean row shows only when the plan has an inclined chain.</summary>
    [ObservableProperty]
    public partial bool ShowLean { get; private set; }

    /// <summary>The row direction shows only for row groups.</summary>
    [ObservableProperty]
    public partial bool ShowRowDirection { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ViewNote), nameof(ShowViewNote))]
    public partial bool PipeFlatOnScreen { get; private set; }

    /// <summary>How this run commits: a click in the view, or the panel's "Place here" (the spike fallback).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceHere), nameof(KeyHints), nameof(ViewNote), nameof(ShowViewNote))]
    public partial CommitBy CommitBy { get; private set; } = CommitBy.ViewClick;

    public bool ShowPlaceHere => CommitBy == CommitBy.PanelButton;

    /// <summary>The key hints under the dial (spec: click in view: place; Esc: stop; click the dial: set angle).</summary>
    public string KeyHints => CommitBy switch
    {
        CommitBy.ViewClick => "Click in view: place · Esc: stop · Click the dial: set angle",
        CommitBy.PanelButton => "Place here: place · Stop: stop · Click the dial or the arrows: set angle",
        _ => throw new ArgumentOutOfRangeException(nameof(CommitBy), CommitBy, null),
    };

    /// <summary>The jig's status line, with its kind (info, warning, done).</summary>
    [ObservableProperty]
    public partial StatusLine Status { get; private set; } = StatusLine.Info("");

    /// <summary>
    /// Every report, also one equal to the last (a status is a record, so PropertyChanged would stay quiet). The panel
    /// shows it on its own line while the jig is not shown.
    /// </summary>
    public event EventHandler<StatusLine>? Reported;

    /// <summary>
    /// The pipe lies flat on screen and the dial or an arrow set the angle in this pick: the cursor (which there only
    /// picks a side) no longer turns the preview, so the click in the view places the angle that was set (decision 11:
    /// "the panel dial sets any angle"). The next pick follows the cursor again.
    /// </summary>
    private bool pinned;

    /// <summary>An angle is being chosen for a picked pipe (from <see cref="Begin"/> until the run waits for the next pipe).</summary>
    private bool choosing;

    public JigPose Pose => new(Angle, Lean, RowDirection);

    public string AngleReadout => $"{Angle.Degrees:0.#}°";

    public string AngleName => AngleText.Describe(Angle);

    public string LeanText => AngleText.Describe(Lean);

    public string RowDirectionText => RowDirection == AlongPipe.Downstream ? "Row runs downstream" : "Row runs upstream";

    public string ViewNote => (CommitBy, PipeFlatOnScreen) switch
    {
        (CommitBy.PanelButton, _) => "Turn the preview with the dial or the arrows, then press Place here.",
        (_, true) => "The pipe lies flat on screen here: the cursor can only pick the visible side. Use the dial for any other angle.",
        _ => "",
    };

    public bool ShowViewNote => ViewNote.Length > 0;

    /// <summary>"Last used · Up" — where the next placement starts.</summary>
    public string StartAtText => last.Match(
        l => $"Last used · {AngleText.Describe(l.Pose.Angle)}",
        () => $"Last used · {AngleText.Describe(Angle.Zero)}");

    public JigPose Begin(PlacementPlan plan, PipeFrame pipe, CommitBy commitBy, bool pipeFlatOnScreen = false)
    {
        CommitBy = commitBy;
        IReadOnlyList<Instrument> instruments = PlacementPlans.Instruments(plan);
        ShowLean = instruments.Any(i => !i.Inclination.IsNormal);
        ShowRowDirection = plan is RowPlan;
        JigPose start = StartPose.For(pipe, last);
        Lean = start.Lean;
        RowDirection = start.RowDirection;
        Angle = start.Angle.SnapTo(Step);
        PipeFlatOnScreen = pipeFlatOnScreen;
        pinned = false;
        choosing = true;
        IsActive = true;
        Status = StatusLine.Info(commitBy == CommitBy.ViewClick
            ? "Move the cursor around the pipe, or click the dial. Click in the view to place; Esc stops."
            : "Turn the preview with the dial or the arrows. Place here places it; Stop stops.");
        return Pose;
    }

    public void FollowCursor(CursorReading reading)
    {
        if (pinned) return;
        PipeFlatOnScreen = reading.PipeFlatOnScreen;
        SetAngle(reading.Angle);
    }

    public void Committed(PipeFrame pipe, JigPose pose)
    {
        last = LastPlacement.Of(pipe, pose);
        OnPropertyChanged(nameof(StartAtText));
    }

    public void UseRowDirection(AlongPipe direction) => RowDirection = direction;

    public void WaitingForPipe()
    {
        choosing = false;
        pinned = false;
    }

    public void Report(StatusLine status)
    {
        Status = status;
        Reported?.Invoke(this, status);
    }

    public void End()
    {
        IsActive = false;
        PipeFlatOnScreen = false;
    }

    [RelayCommand]
    private void DialClicked(DialClick click) => Guard(() => SetFromPanel(Dial.AngleAt(click.Dx, click.DyDown, Step)));

    /// <summary>Arrow buttons: one snap step anticlockwise / clockwise (also the fallback if the live preview fails).</summary>
    [RelayCommand]
    private void TurnBack() => Guard(() => SetFromPanel(Angle.FromDegrees(Angle.Degrees - (int)Step)));

    [RelayCommand]
    private void TurnOn() => Guard(() => SetFromPanel(Angle.FromDegrees(Angle.Degrees + (int)Step)));

    /// <summary>
    /// An angle from the dial or the arrows. In the live jig on a pipe flat on screen it takes over from the cursor for
    /// this pick; elsewhere the cursor keeps turning the preview (placement step 3).
    /// </summary>
    private void SetFromPanel(Angle angle)
    {
        if (choosing && CommitBy == CommitBy.ViewClick && PipeFlatOnScreen && !pinned)
        {
            pinned = true;
            Report(StatusLine.Info("The dial sets the angle now; the cursor no longer turns the preview. Click in the view to place it there."));
        }
        SetAngle(angle);
    }

    [RelayCommand]
    private void PlaceHere() => Guard(() => PlaceRequested?.Invoke(this, EventArgs.Empty));

    [RelayCommand]
    private void Stop() => Guard(() => StopRequested?.Invoke(this, EventArgs.Empty));

    [RelayCommand]
    private void FlipLean() => Guard(() =>
    {
        Lean = Lean.Flipped();
        PoseChanged?.Invoke(this, PoseChange.Shape);
    });

    [RelayCommand]
    private void FlipRowDirection() => Guard(() =>
    {
        RowDirection = RowDirection.Flipped();
        PoseChanged?.Invoke(this, PoseChange.Shape);
    });

    partial void OnStepChanged(SnapStep value)
    {
        foreach (SnapStepOption option in StepOptions) option.Refresh();
        SetAngle(Angle); // re-snap to the new step
    }

    private void Guard(Action work) => EntryGuard.Run(work, Report);

    private void SetAngle(Angle angle)
    {
        Angle snapped = angle.SnapTo(Step);
        if (snapped == Angle) return;
        Angle = snapped;
        PoseChanged?.Invoke(this, PoseChange.Angle);
    }
}
