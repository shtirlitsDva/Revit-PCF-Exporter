using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;

namespace Norsyn.Instruments.Revit;

/// <summary>
/// A picked pipe: its model, the host pipe, the frame at the picked cross-section, how far the pipe reaches from there
/// (<see cref="PipeFit"/>), whether the cursor jig works in the view, and whether the view shows the pipe flat (decision 11).
/// </summary>
internal sealed record PickedPipe(Document Document, ElementId HostId, PipeFrame Frame, PipeSpan Span, bool CursorWorks, bool FlatOnScreen);

/// <summary>
/// What a pipe pick gave: a usable pipe, Esc (or the panel's Stop), or a pick on something that can't host an instrument
/// (not a pipe, a curved pipe). The run reports the last and picks again (decision 12); only a failure to pick at all
/// (no model, a view that can't be used) ends it.
/// </summary>
internal union PipePick(PickedPipe, PickCancelled, UnusablePick);

internal sealed record PickCancelled
{
    public static PickCancelled Instance { get; } = new();
}

internal sealed record UnusablePick(InstrumentsError Error);

/// <summary>Placement step 1 (spec): pick a point on any pipe; the point is projected onto the pipe centre line.</summary>
internal static class PipePicker
{
    public const string Prompt = "Instruments: pick a point on a pipe (Esc stops)";

    public static Result<PipePick, InstrumentsError> Pick(UIApplication app)
    {
        if (app.ActiveUIDocument is not { } uidoc)
            return InstrumentsError.NotFound("model.none", "Open a model to place instruments.");
        Result<View, InstrumentsError> view = JigViews.Supported(uidoc);
        if (view.IsFailure)
            return view.Error;

        NativeMethods.FocusRevit(app.MainWindowHandle);
        Reference reference;
        try
        {
            reference = uidoc.Selection.PickObject(ObjectType.PointOnElement, new PipesOnly(), Prompt);
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            return (PipePick)PickCancelled.Instance;
        }

        Document doc = uidoc.Document;
        if (doc.GetElement(reference) is not Pipe pipe || reference.GlobalPoint is not { } point)
            return (PipePick)new UnusablePick(InstrumentsError.Validation("pick.notpipe", "That is not a pipe."));
        Result<(PipeFrame Frame, PipeSpan Span), InstrumentsError> picked = RevitModel.StraightPipe(pipe)
            .Bind(straight =>
            {
                XYZ onAxis = straight.Line.Project(point).XYZPoint;
                return PipeFrame.Create(
                        RevitModel.ToVec(onAxis),
                        RevitModel.ToDirection(straight.Line.Direction), // the draw direction is downstream (glossary)
                        straight.OuterRadiusMm)
                    .Map(frame => (Frame: frame, Span: RevitModel.SpanOf(straight.Line, onAxis)));
            });
        return picked.IsSuccess
            ? (PipePick)new PickedPipe(doc, pipe.Id, picked.Value.Frame, picked.Value.Span, JigViews.CursorWorks(view.Value),
                CursorAngle.IsFlatOnScreen(picked.Value.Frame, JigViews.BasisOf(view.Value)))
            : (PipePick)new UnusablePick(picked.Error);
    }

    private sealed class PipesOnly : ISelectionFilter
    {
        public bool AllowElement(Element elem) => elem is Pipe;

        public bool AllowReference(Reference reference, XYZ position) => true;
    }
}
