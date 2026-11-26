using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;

namespace Norsyn.Instruments.Application;

// Ports: what the view models need from Revit and the disk, as Revit-free interfaces. The Revit edges in
// Instruments-SHARED implement them; every Revit call they make goes through the one ExternalEvent dispatcher
// (spec, architecture: the windows never call the Revit API directly).

/// <summary>
/// The dispatcher's own failures: Revit did not run the job (busy), or the job threw something unexpected. Either says
/// nothing about the model, so the placement run never reads one as "this does not fit" (review, 2026-11-26).
/// </summary>
public static class DispatcherErrors
{
    public const string Busy = "revit.busy";

    public const string Unexpected = "revit.unexpected";

    public static bool Contains(InstrumentsError error) => error.Code is Busy or Unexpected;
}

/// <summary>The active Revit model, as the family check and the editor's pickers need it.</summary>
public interface IModelSource
{
    /// <summary>
    /// Reads the active model's family types and pipe types. Connector counts are filled in as <paramref name="counting"/>
    /// asks: the panel counts only its profile's types (fast), the editor's family picker counts all candidates.
    /// Fails with revit.busy while a placement holds Revit (the caller tries again when it ends).
    /// </summary>
    Task<Result<ModelInventory, InstrumentsError>> ReadAsync(ConnectorCounting counting);

    /// <summary>Raised when the active model changes or families are loaded, so the family check runs again.</summary>
    event EventHandler ModelChanged;
}

/// <summary>Which family types get their pipe connectors counted.</summary>
public union ConnectorCounting(CountListed, CountAll);

/// <summary>Count only these types (the place panel: the types of the selected profile).</summary>
public sealed record CountListed(IReadOnlyCollection<FamilyTypeName> Types);

/// <summary>Count every family type that may have pipe connectors (the editor's family picker).</summary>
public sealed record CountAll
{
    public static CountAll Instance { get; } = new();
}

/// <summary>Places instruments in Revit with the jig (spec, placement).</summary>
public interface IPlacementService
{
    /// <summary>
    /// Picks and places until the user presses Esc (decision 12): pick a point on a pipe, turn the preview with the
    /// cursor or the panel, click to place as one undo step, next pick at once. The jig channel carries the shared state.
    /// </summary>
    Task<Result<PlacementOutcome, InstrumentsError>> PlaceAsync(PlacementRequest request, IJigChannel jig);
}

/// <summary>What to place and the undo name of each placement (e.g. "Place PT").</summary>
public sealed record PlacementRequest(PlacementPlan Plan, string UndoName);

/// <summary>How a placement run ended: how many placements were made before Esc.</summary>
public sealed record PlacementOutcome(int Placed);

/// <summary>Per-user choices the place panel remembers between sessions.</summary>
public sealed record PanelSettings(Maybe<ProfileName> LastProfile, SnapStep SnapStep)
{
    public static PanelSettings Default { get; } = new(Maybe<ProfileName>.None, SnapStep.Fifteen);
}

public interface ISettingsStore
{
    PanelSettings Load();

    UnitResult<InstrumentsError> Save(PanelSettings settings);
}

/// <summary>What changed in the pose: the angle (cursor, dial, arrows) or the shape (lean or row direction flipped).</summary>
public enum PoseChange
{
    Angle,
    Shape,
}

/// <summary>
/// How the click that places is given (spec, placement → preview tech). Cursor: the live jig, a click in the view.
/// Panel: the fallback if Revit does not redraw during a pick; the preview turns via the dial and arrows, and the
/// panel's "Place here" button commits.
/// </summary>
public enum CommitBy
{
    ViewClick,
    PanelButton,
}

/// <summary>
/// The jig state shared by the Revit edge (preview, cursor timer, commit) and the place panel (dial, readout, Flip).
/// Implemented by the panel's jig view model; both sides run on Revit's UI thread.
/// </summary>
public interface IJigChannel
{
    /// <summary>
    /// A new pick: shows the jig for this plan and returns where it starts (decision 7). <paramref name="pipeFlatOnScreen"/>:
    /// the view shows the pipe flat (decision 11), so the cursor only picks a side and the dial sets any angle.
    /// </summary>
    JigPose Begin(PlacementPlan plan, PipeFrame pipe, CommitBy commitBy, bool pipeFlatOnScreen = false);

    /// <summary>The run waits for the next pipe pick: no angle is being chosen until the next <see cref="Begin"/>.</summary>
    void WaitingForPipe();

    /// <summary>The current pose; the preview reads it on every redraw, the commit at the click.</summary>
    JigPose Pose { get; }

    /// <summary>The snap step the cursor angle is rounded to (rounded once, so a 10° step never double-rounds).</summary>
    SnapStep Step { get; }

    /// <summary>Raised when the pose changes from the cursor or the panel.</summary>
    event EventHandler<PoseChange> PoseChanged;

    /// <summary>Raised by the panel's "Place here" button (<see cref="CommitBy.PanelButton"/> only).</summary>
    event EventHandler PlaceRequested;

    /// <summary>Raised by the panel's Stop button: ends the run like Esc.</summary>
    event EventHandler StopRequested;

    /// <summary>The cursor moved over the view.</summary>
    void FollowCursor(CursorReading reading);

    /// <summary>A placement was made at <paramref name="pose"/> on this pipe; the next one starts from it.</summary>
    void Committed(PipeFrame pipe, JigPose pose);

    /// <summary>The preview could only be built with the row running the other way: the jig shows that direction.</summary>
    void UseRowDirection(AlongPipe direction);

    /// <summary>A line for the jig's status line (the panel's one status line while the jig shows).</summary>
    void Report(StatusLine status);

    /// <summary>The run is over (Esc or an error); the panel leaves the jig.</summary>
    void End();
}
