using CSharpFunctionalExtensions;

namespace Norsyn.Instruments.Geometry;

/// <summary>A screen pixel, as the OS reports the cursor (y grows downwards).</summary>
public readonly record struct ScreenPixel(int X, int Y);

/// <summary>
/// Where a Revit view sits on screen and what part of the model it shows: its window rectangle in screen pixels and its
/// zoom corners (lower-left, upper-right) in model coordinates, with the view's right and up directions. Maps the cursor
/// to the <see cref="ScreenOffset"/> that <see cref="CursorAngle"/> needs. Linear only in orthographic views, so the
/// Revit edge uses it in plan, section and orthographic 3D views and leaves perspective views to the dial.
/// </summary>
public sealed record ViewWindow(int Left, int Top, int Right, int Bottom, Vec3 LowerLeft, Vec3 UpperRight, Vec3 RightDirection, Vec3 UpDirection)
{
    /// <summary>The cursor minus the picked point along the view's right and up, in model units; None outside the view.</summary>
    public Maybe<ScreenOffset> OffsetOf(ScreenPixel cursor, Vec3 picked)
    {
        if (Right <= Left || Bottom <= Top || cursor.X < Left || cursor.X > Right || cursor.Y < Top || cursor.Y > Bottom)
            return Maybe<ScreenOffset>.None;
        double fx = (cursor.X - Left) / (double)(Right - Left);
        double fy = (Bottom - cursor.Y) / (double)(Bottom - Top);
        Vec3 span = UpperRight - LowerLeft;
        Vec3 fromCorner = picked - LowerLeft;
        return new ScreenOffset(
            fx * span.Dot(RightDirection) - fromCorner.Dot(RightDirection),
            fy * span.Dot(UpDirection) - fromCorner.Dot(UpDirection));
    }
}
