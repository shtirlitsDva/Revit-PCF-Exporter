using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;

namespace Norsyn.Instruments.Revit;

/// <summary>A picked pipe as the Revit edge keeps it: its model and host pipe, plus the Revit-free pick Core sees.</summary>
internal sealed record PipeOnModel(Document Document, ElementId HostId, PickedPipe Pipe);

/// <summary>
/// What a pipe pick gave: a usable pipe, Esc (or the panel's Stop), or a pick on something that can't host an instrument
/// (not a pipe, a curved pipe). The run reports the last and picks again (decision 12); only a failure to pick at all
/// (no model, a view that can't be used) ends it.
/// </summary>
internal union RevitPipePick(PipeOnModel, PickCancelled, UnusablePick);

/// <summary>Placement step 1 (spec): pick a point on any pipe; the point is projected onto the pipe centre line.</summary>
internal static class PipePicker
{
    public const string Prompt = "Instruments: pick a point on a pipe (Esc stops)";

    public static Result<RevitPipePick, InstrumentsError> Pick(UIApplication app)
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
            return (RevitPipePick)PickCancelled.Instance;
        }

        Document doc = uidoc.Document;
        if (doc.GetElement(reference) is not Pipe pipe || reference.GlobalPoint is not { } point)
            return (RevitPipePick)new UnusablePick(InstrumentsError.Validation("pick.notpipe", "That is not a pipe."));
        Result<(PipeFrame Frame, PipeSpan Span), InstrumentsError> picked = RevitModel.StraightPipe(pipe)
            .Bind(straight =>
            {
                if (straight.Line.Project(point) is not { XYZPoint: { } onAxis }) // the API's null: no projection
                    return CSharpFunctionalExtensions.Result.Failure<(PipeFrame, PipeSpan), InstrumentsError>(
                        InstrumentsError.Validation("pick.offpipe", "That point does not lie on the pipe's centre line. Pick the pipe again."));
                return PipeFrame.Create(
                        RevitModel.ToVec(onAxis),
                        RevitModel.ToDirection(straight.Line.Direction), // the draw direction is downstream (glossary)
                        straight.OuterRadiusMm)
                    .Bind(frame => RevitModel.SpanOf(straight.Line, onAxis).Map(span => (Frame: frame, Span: span)));
            });
        return picked.IsSuccess
            ? (RevitPipePick)new PipeOnModel(doc, pipe.Id, new PickedPipe(picked.Value.Frame, picked.Value.Span,
                JigViews.CursorWorks(view.Value), CursorAngle.IsFlatOnScreen(picked.Value.Frame, JigViews.BasisOf(view.Value))))
            : (RevitPipePick)new UnusablePick(picked.Error);
    }

    private sealed class PipesOnly : ISelectionFilter
    {
        public bool AllowElement(Element elem) => elem is Pipe;

        public bool AllowReference(Reference reference, XYZ position) => true;
    }
}
