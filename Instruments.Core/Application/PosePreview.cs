using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;

namespace Norsyn.Instruments.Application;

/// <summary>What the preview shows for a pose: one lean's capture at these frames, or nothing.</summary>
public union PreviewStep(ShowCapture, HidePreview);

public sealed record ShowCapture(AlongPipe Lean, IReadOnlyList<MemberFrame> Frames);

public sealed record HidePreview
{
    public static HidePreview Instance { get; } = new();
}

/// <summary>
/// The preview of one pick (spec, implementation-choices: jig preview capture). A turn around the pipe and a row flip
/// are rigid moves of the capture; a lean flip switches to that lean's capture. A pose whose takeoffs do not land on the
/// pipe (<see cref="PipeFit"/>) or whose lean Revit refused shows nothing and says why; flipping back says it fits again.
/// </summary>
public sealed class PosePreview
{
    private readonly PlacementPlan plan;
    private readonly PickedPipe pipe;
    private readonly IReadOnlyDictionary<AlongPipe, UnitResult<InstrumentsError>> byLean;
    private bool warned;

    /// <param name="byLean">The capture result per lean: both leans when a member is inclined (the other may have
    /// failed), else only the start lean, which then serves every pose (the lean does not change the chain).</param>
    public PosePreview(PlacementPlan plan, PickedPipe pipe, IReadOnlyDictionary<AlongPipe, UnitResult<InstrumentsError>> byLean)
    {
        if (byLean.Count == 0)
            throw new ArgumentException("A preview needs at least the start lean's capture.", nameof(byLean));
        this.plan = plan;
        this.pipe = pipe;
        this.byLean = byLean;
    }

    /// <summary>The members at a pose, laid out on the picked pipe.</summary>
    public IReadOnlyList<MemberPlacement> MembersAt(JigPose pose) => Layouts.Lay(plan, pipe.Frame, pose);

    /// <summary>A turn around the pipe: the same capture at the new frames (a turn never moves a takeoff along the pipe).</summary>
    public IReadOnlyList<MemberFrame> ForAngle(JigPose pose) => FramesOf(MembersAt(pose));

    /// <summary>
    /// Whether this pose may be placed: its takeoffs land on the pipe (Revit would build them in the air) and Revit
    /// accepted its lean's capture. The preview shows nothing for a pose that fails here, and Place here refuses it.
    /// </summary>
    public UnitResult<InstrumentsError> Placeable(JigPose pose) => Placeable(pose, MembersAt(pose));

    /// <summary>The start of a pick, or a lean or row flip: which capture to show, or nothing and the reason.</summary>
    public PreviewStep ForShape(JigPose pose, Action<StatusLine> report)
    {
        IReadOnlyList<MemberPlacement> members = MembersAt(pose);
        UnitResult<InstrumentsError> shown = Placeable(pose, members);
        if (shown.IsFailure)
        {
            warned = true;
            report(StatusLine.Warn($"{shown.Error.Message} Flip back to place."));
            return HidePreview.Instance;
        }
        if (warned)
        {
            warned = false; // flipped back: the warning no longer applies
            report(StatusLine.Info("This fits. Place it, or turn it first."));
        }
        return new ShowCapture(CaptureOf(pose), FramesOf(members));
    }

    private UnitResult<InstrumentsError> Placeable(JigPose pose, IReadOnlyList<MemberPlacement> members)
    {
        UnitResult<InstrumentsError> fit = PipeFit.Check(members, pipe.Frame, pipe.Span);
        return fit.IsFailure
            ? fit
            : byLean[CaptureOf(pose)].MapError(error => error with { Message = $"Leaning that way does not fit here: {error.Message}" });
    }

    /// <summary>The lean whose capture serves this pose: its own, or the only one when no member is inclined.</summary>
    private AlongPipe CaptureOf(JigPose pose) => byLean.ContainsKey(pose.Lean) ? pose.Lean : byLean.Keys.Single();

    private IReadOnlyList<MemberFrame> FramesOf(IReadOnlyList<MemberPlacement> members) =>
        [.. members.Select(m => MemberFrame.Of(m, pipe.Frame))];
}
