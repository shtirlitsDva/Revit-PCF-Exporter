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
/// Lean with Flip (only for inclined chains), row direction (row groups), key hints, Place here, Stop and status. It is
/// also the <see cref="IJigChannel"/> the placement run drives, so the preview follows the dial, the arrows and the Flip
/// buttons (owner answers N3 and D5).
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

    /// <summary>The key hints under the dial (spec, place panel; owner answer N3: Place here commits).</summary>
    public string KeyHints => "Place here: place · Stop: stop · Click the dial or the arrows: set angle";

    /// <summary>The jig's status line, with its kind (info, warning, done).</summary>
    [ObservableProperty]
    public partial StatusLine Status { get; private set; } = StatusLine.Info("");

    /// <summary>
    /// Every report, also one equal to the last (a status is a record, so PropertyChanged would stay quiet). The panel
    /// shows it on its own line while the jig is not shown.
    /// </summary>
    public event EventHandler<StatusLine>? Reported;

    public JigPose Pose => new(Angle, Lean, RowDirection);

    public string AngleReadout => $"{Angle.Degrees:0.#}°";

    public string AngleName => AngleText.Describe(Angle);

    public string LeanText => AngleText.Describe(Lean);

    public string RowDirectionText => RowDirection == AlongPipe.Downstream ? "Row runs downstream" : "Row runs upstream";

    /// <summary>"Last used · Up" — where the next placement starts.</summary>
    public string StartAtText => last.Match(
        l => $"Last used · {AngleText.Describe(l.Pose.Angle)}",
        () => $"Last used · {AngleText.Describe(Angle.Zero)}");

    public JigPose Begin(PlacementPlan plan, PipeFrame pipe)
    {
        IReadOnlyList<Instrument> instruments = PlacementPlans.Instruments(plan);
        ShowLean = instruments.Any(i => !i.Inclination.IsNormal);
        ShowRowDirection = plan is RowPlan;
        JigPose start = StartPose.For(pipe, last);
        Lean = start.Lean;
        RowDirection = start.RowDirection;
        Angle = start.Angle.SnapTo(Step);
        IsActive = true;
        Status = StatusLine.Info("Turn the preview with the dial or the arrows. Place here places it; Stop stops.");
        return Pose;
    }

    public void Committed(PipeFrame pipe, JigPose pose)
    {
        last = LastPlacement.Of(pipe, pose);
        OnPropertyChanged(nameof(StartAtText));
    }

    public void UseRowDirection(AlongPipe direction) => RowDirection = direction;

    public void Report(StatusLine status)
    {
        Status = status;
        Reported?.Invoke(this, status);
    }

    public void End() => IsActive = false;

    [RelayCommand]
    private void DialClicked(DialClick click) => Guard(() => SetAngle(Dial.AngleAt(click.Dx, click.DyDown, Step)));

    /// <summary>Arrow buttons: one snap step anticlockwise / clockwise.</summary>
    [RelayCommand]
    private void TurnBack() => Guard(() => SetAngle(Angle.FromDegrees(Angle.Degrees - (int)Step)));

    [RelayCommand]
    private void TurnOn() => Guard(() => SetAngle(Angle.FromDegrees(Angle.Degrees + (int)Step)));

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
