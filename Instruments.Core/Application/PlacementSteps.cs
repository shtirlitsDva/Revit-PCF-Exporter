using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;

namespace Norsyn.Instruments.Application;

/// <summary>
/// Revit's half of a placement run (owner answer N6: the loop lives in Core behind this port). Each method is ONE
/// dispatcher job in the Revit edge, so every Revit call goes through the dispatcher (spec, architecture). The edge keeps
/// the picked pipe and its captures between calls; Core sees only Revit-free data.
/// </summary>
public interface IPlacementSteps
{
    /// <summary>
    /// Clears what the last pick left drawn and picks a point on a pipe (placement step 1). A run that is stopped when the
    /// job starts gets <see cref="PickCancelled"/> without a pick, so no Esc is sent into an idle Revit. Fails only when no
    /// pick is possible at all (no model, a view that can't be used).
    /// </summary>
    Task<Result<PipePick, InstrumentsError>> PickPipeAsync(Func<bool> stopped);

    /// <summary>The panel's Stop while a pick waits in Revit: ends it as Esc would. Does nothing when no pick waits.</summary>
    void CancelWaitingPick();

    /// <summary>
    /// Builds these chains on the picked pipe in a transaction, reads their geometry and rolls back (placement step 2);
    /// keeps it as the capture of <paramref name="lean"/>. A failure keeps no capture for that lean.
    /// </summary>
    Task<UnitResult<InstrumentsError>> CaptureAsync(AlongPipe lean, IReadOnlyList<MemberPlacement> members);

    /// <summary>Shows the capture of <paramref name="lean"/> at these frames and redraws the view.</summary>
    Task<UnitResult<InstrumentsError>> ShowAsync(AlongPipe lean, IReadOnlyList<MemberFrame> frames);

    /// <summary>Moves the shown preview to these frames and redraws; a hidden preview stays hidden.</summary>
    Task<UnitResult<InstrumentsError>> MoveAsync(IReadOnlyList<MemberFrame> frames);

    /// <summary>Hides the preview and redraws the view.</summary>
    Task<UnitResult<InstrumentsError>> HideAsync();

    /// <summary>
    /// Dormant (owner answer N3): the live cursor jig. One job that waits in Revit for the placing click while the cursor
    /// turns the preview, applying <paramref name="preview"/>'s choices directly. None: Esc, or the run was stopped.
    /// </summary>
    Task<Result<Maybe<JigPose>, InstrumentsError>> WaitForViewClickAsync(PosePreview preview, IJigChannel jig, Func<bool> stopped);

    /// <summary>Places these chains as ONE undo step (placement step 4); a failure rolls everything back.</summary>
    Task<UnitResult<InstrumentsError>> BuildAsync(string undoName, IReadOnlyList<MemberPlacement> members);
}

/// <summary>
/// What a pipe pick gave: a usable pipe, Esc (or the panel's Stop), or a pick on something that can't host an instrument
/// (not a pipe, a curved pipe). The run reports the last and picks again (decision 12).
/// </summary>
public union PipePick(PickedPipe, PickCancelled, UnusablePick);

/// <summary>
/// A picked pipe, Revit-free: the frame at the picked cross-section, how far the pipe reaches from there
/// (<see cref="PipeFit"/>), whether the cursor jig works in the view, and whether the view shows the pipe flat (decision 11).
/// </summary>
public sealed record PickedPipe(PipeFrame Frame, PipeSpan Span, bool CursorWorks, bool FlatOnScreen);

public sealed record PickCancelled
{
    public static PickCancelled Instance { get; } = new();
}

public sealed record UnusablePick(InstrumentsError Error);

/// <summary>The error codes the run treats specially (spec, placement run state; owner answer N2).</summary>
public static class PlacementErrors
{
    /// <summary>Revit will not start a transaction (a read-only model): every later pick would meet it too, so the run ends.</summary>
    public const string StartRefused = "transaction.start";

    /// <summary>Revit refused the placing click (dormant cursor jig): the rest of the run places with Place here.</summary>
    public const string ClickRefused = "pick.click";

    /// <summary>Revit refused the temporary work plane for the placing click: as <see cref="ClickRefused"/>.</summary>
    public const string WorkPlaneRefused = "pick.workplane";

    /// <summary>The run was stopped between two steps of a pick; the run ends quietly, it is never reported.</summary>
    public const string Stopped = "run.stopped";
}
