using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;

namespace Norsyn.Instruments.Tests;

internal static class TestHelpers
{
    public const double Tol = 1e-9;

    public static void Near(Vec3 expected, Vec3 actual, double tolerance = 1e-9) =>
        Assert.True(expected.IsAlmostEqualTo(actual, tolerance), $"Expected {expected}, got {actual}.");

    public static void Near(double expected, double actual, double tolerance = 1e-9) =>
        Assert.True(Math.Abs(expected - actual) <= tolerance, $"Expected {expected}, got {actual}.");

    public static T Ok<T>(Result<T, InstrumentsError> result) =>
        result.IsSuccess ? result.Value : throw new Xunit.Sdk.XunitException("Expected success, got: " + result.Error.FullText);

    public static InstrumentsError Fails<T>(Result<T, InstrumentsError> result) =>
        result.IsFailure ? result.Error : throw new Xunit.Sdk.XunitException("Expected failure, got success.");

    public static InstrumentsError Fails(UnitResult<InstrumentsError> result) =>
        result.IsFailure ? result.Error : throw new Xunit.Sdk.XunitException("Expected failure, got success.");

    public static Angle Deg(double degrees) => Angle.FromDegrees(degrees);

    public static PipeFrame Pipe(Vec3 downstream, double outerRadiusMm = 30, Vec3 origin = default) =>
        Ok(PipeFrame.Create(origin, downstream, outerRadiusMm));

    public static PipeSpan Span(double upstreamMm, double downstreamMm) => Ok(PipeSpan.Create(upstreamMm, downstreamMm));

    public static Instrument Instrument(string id, double inclinationDeg = 90, int parts = 2) =>
        new(
            Ok(InstrumentId.Create(id)),
            Ok(Tag.Create(id.ToUpperInvariant()[..Math.Min(id.Length, 8)])),
            Ok(DisplayName.Create("Instrument " + id)),
            Ok(Inclination.Create(inclinationDeg)),
            new Takeoff(Ok(PipeTypeName.Create("Tap pipe")), Ok(NominalSizeMm.Create(15))),
            [.. Enumerable.Range(1, parts).Select(n => new Part(FamilyTypeName.Of("Fam" + n, "Type"), Angle.Zero, []))]);
}
