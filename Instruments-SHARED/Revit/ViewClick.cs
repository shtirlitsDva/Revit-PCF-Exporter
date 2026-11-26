using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;

namespace Norsyn.Instruments.Revit;

/// <summary>
/// Placement step 4 (spec): waits for the click that places. PickPoint needs a work plane, so one is set through the
/// picked point, facing the viewer, inside a transaction group that is rolled back afterwards: the model and the undo
/// list are left as they were. UNPROVEN until the live spike: whether Revit allows PickPoint inside an open group.
/// </summary>
internal static class ViewClick
{
    public const string Prompt = "Instruments: click to place (Esc stops)";

    /// <summary>Error codes of a refused click: every later pick would meet them too, so they end the run.</summary>
    public const string ClickRefused = "pick.click";
    public const string WorkPlaneRefused = "pick.workplane";

    /// <summary>The clicked point; None when the user presses Esc.</summary>
    public static Result<Maybe<XYZ>, InstrumentsError> Wait(UIDocument uidoc, View view, XYZ through)
    {
        Document doc = uidoc.Document;
        using var group = new TransactionGroup(doc, "Instruments pick");
        try
        {
            group.Start(); // inside the try: a refusal is the InvalidOperationException below
            using (var plane = new Transaction(doc, "Instruments work plane"))
            {
                plane.Start();
                view.SketchPlane = SketchPlane.Create(doc, Plane.CreateByNormalAndOrigin(view.ViewDirection, through));
                plane.Commit();
            }
            return Maybe.From(uidoc.Selection.PickPoint(ObjectSnapTypes.None, Prompt));
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            return Maybe<XYZ>.None;
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
        {
            return InstrumentsError.Revit(ClickRefused, $"Revit refused the placing click: {ex.Message}");
        }
        catch (Autodesk.Revit.Exceptions.ArgumentException ex)
        {
            return InstrumentsError.Revit(WorkPlaneRefused, $"Revit refused the work plane for the placing click: {ex.Message}");
        }
        finally
        {
            if (group.HasStarted())
                group.RollBack();
        }
    }
}
