using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;

namespace Norsyn.Instruments.Revit;

/// <summary>The views the jig works in.</summary>
internal static class JigViews
{
    /// <summary>Plan, section/elevation and 3D views; the preview server draws in these.</summary>
    public static Result<View, InstrumentsError> Supported(UIDocument uidoc) =>
        uidoc.ActiveView is View3D or ViewPlan or ViewSection
            ? uidoc.ActiveView
            : InstrumentsError.Validation("view.unsupported", "Open a plan, section, elevation or 3D view to place instruments.");
}
