using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;

namespace Norsyn.Instruments.Revit;

/// <summary>The views the jig works in, and how the cursor maps onto them.</summary>
internal static class JigViews
{
    /// <summary>Plan, section/elevation and 3D views; the preview server draws in these.</summary>
    public static Result<View, InstrumentsError> Supported(UIDocument uidoc) =>
        uidoc.ActiveView is View3D or ViewPlan or ViewSection
            ? uidoc.ActiveView
            : InstrumentsError.Validation("view.unsupported", "Open a plan, section, elevation or 3D view to place instruments.");

    /// <summary>
    /// The cursor maps linearly onto orthographic views only. In a perspective 3D view the angle comes from the dial and
    /// the panel's Place here button commits.
    /// </summary>
    public static bool CursorWorks(View view) => view is not View3D { IsPerspective: true };

    public static ViewBasis BasisOf(View view) => new(
        RevitModel.ToDirection(view.RightDirection),
        RevitModel.ToDirection(view.UpDirection),
        -RevitModel.ToDirection(view.ViewDirection)); // ViewDirection points at the viewer; Forward points into the screen

    /// <summary>Where the view sits on screen and what it shows now (it changes when the user pans or zooms).</summary>
    public static Maybe<ViewWindow> WindowOf(UIDocument uidoc, View view)
    {
        Maybe<UIView> open = uidoc.GetOpenUIViews().TryFirst(v => v.ViewId == view.Id);
        if (open.HasNoValue)
            return Maybe<ViewWindow>.None;
        Rectangle rect = open.Value.GetWindowRectangle();
        System.Collections.Generic.IList<XYZ> corners = open.Value.GetZoomCorners();
        if (corners.Count < 2)
            return Maybe<ViewWindow>.None;
        return new ViewWindow(rect.Left, rect.Top, rect.Right, rect.Bottom,
            RevitModel.ToVec(corners[0]), RevitModel.ToVec(corners[1]),
            RevitModel.ToDirection(view.RightDirection), RevitModel.ToDirection(view.UpDirection));
    }
}
