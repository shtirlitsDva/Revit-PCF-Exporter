using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;
using Units = Norsyn.Instruments.Geometry.Units;

namespace Norsyn.Instruments.Revit;

/// <summary>
/// Edges over the Revit model: lookups that return Maybe instead of null, and conversions between Revit feet/XYZ and
/// the core's millimetre Vec3. Only this folder speaks the Revit API.
/// </summary>
internal static class RevitModel
{
    public static Vec3 ToVec(XYZ feet) => Units.FeetToMm(new Vec3(feet.X, feet.Y, feet.Z));

    public static Vec3 ToDirection(XYZ direction) => new(direction.X, direction.Y, direction.Z);

    public static XYZ ToXyz(Vec3 mm)
    {
        Vec3 feet = Units.MmToFeet(mm);
        return new XYZ(feet.X, feet.Y, feet.Z);
    }

    public static XYZ ToXyzDirection(Vec3 direction) => new(direction.X, direction.Y, direction.Z);

    public static Maybe<FamilySymbol> FindFamilyType(Document doc, FamilyTypeName name) =>
        new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
            .TryFirst(s => s.Name == name.Type && s.FamilyName == name.Family);

    public static Maybe<PipeType> FindPipeType(Document doc, PipeTypeName name) =>
        new FilteredElementCollector(doc).OfClass(typeof(PipeType)).Cast<PipeType>()
            .TryFirst(t => t.Name == name.Value);

    /// <summary>The nearest level at or below the elevation (as the old command did); the lowest level if all are above.</summary>
    public static Result<Level, InstrumentsError> LevelFor(Document doc, double elevationFeet)
    {
        List<Level> levels = [.. new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()];
        if (levels.Count == 0)
            return InstrumentsError.Revit("level.none", "The model has no levels to place the parts on.");
        Maybe<Level> below = levels.Where(l => elevationFeet - l.ProjectElevation > -1e-6)
            .OrderBy(l => elevationFeet - l.ProjectElevation)
            .TryFirst();
        return below.HasValue ? below.Value : levels.OrderBy(l => l.ProjectElevation).First();
    }

    /// <summary>The piping connectors of an element (empty for elements without a connector manager).</summary>
    public static IReadOnlyList<Connector> PipeConnectors(Element element)
    {
        ConnectorSet? set = element switch
        {
            MEPCurve curve => curve.ConnectorManager?.Connectors,
            FamilyInstance instance => instance.MEPModel?.ConnectorManager?.Connectors,
            _ => null,
        };
        return set is null ? [] : [.. set.Cast<Connector>().Where(c => c.Domain == Autodesk.Revit.DB.Domain.DomainPiping)];
    }

    /// <summary>
    /// A part's In (primary) and Out (secondary) connectors, from the family's connector info (spec: "In = the family's
    /// primary connector, Out = secondary"). A one-connector family has no Out.
    /// </summary>
    public static Result<(Connector In, Maybe<Connector> Out), InstrumentsError> InAndOut(FamilyInstance instance, FamilyTypeName name)
    {
        IReadOnlyList<Connector> connectors = PipeConnectors(instance);
        if (connectors.Count == 0)
            return InstrumentsError.Revit("part.noconnector", $"{name} has no pipe connectors, so it can't join a chain.");
        Maybe<Connector> primary = connectors.TryFirst(c => c.GetMEPConnectorInfo() is { IsPrimary: true });
        Maybe<Connector> secondary = connectors.TryFirst(c => c.GetMEPConnectorInfo() is { IsSecondary: true });
        if (connectors.Count == 1)
            return (connectors[0], Maybe<Connector>.None);
        if (primary.HasNoValue || secondary.HasNoValue)
            return InstrumentsError.Revit("part.connectorroles",
                $"{name} has {connectors.Count} pipe connectors but no primary/secondary pair; set them in the family.");
        return (primary.Value, secondary);
    }

    public static ConnectorFrame FrameOf(Connector connector)
    {
        Transform cs = connector.CoordinateSystem;
        return new ConnectorFrame(ToVec(cs.Origin), ToDirection(cs.BasisZ), ToDirection(cs.BasisX));
    }

    /// <summary>Sets one parameter override; a missing or read-only parameter, or a type mismatch, is a Result failure.</summary>
    public static UnitResult<InstrumentsError> Apply(Element element, ParameterOverride parameter, FamilyTypeName part)
    {
        Parameter? p = element.LookupParameter(parameter.Name.Value);
        if (p is null)
            return InstrumentsError.Revit("parameter.missing", $"{part} has no parameter '{parameter.Name}'.");
        if (p.IsReadOnly)
            return InstrumentsError.Revit("parameter.readonly", $"Parameter '{parameter.Name}' of {part} is read-only.");
        bool set = (parameter.Value, p.StorageType) switch
        {
            (LengthMm v, StorageType.Double) => p.Set(Units.MmToFeet(v.Value)),
            (AngleDeg v, StorageType.Double) => p.Set(v.Value * Math.PI / 180.0),
            (Number v, StorageType.Double) => p.Set(v.Value),
            (Number v, StorageType.Integer) when v.Value == Math.Floor(v.Value) => p.Set((int)v.Value),
            (Text v, StorageType.String) => p.Set(v.Value),
            _ => false,
        };
        return set
            ? UnitResult.Success<InstrumentsError>()
            : InstrumentsError.Revit("parameter.type", $"Parameter '{parameter.Name}' of {part} does not take that kind of value ({p.StorageType}).");
    }

    /// <summary>Error code of a transaction Revit will not start (a read-only model): every later pick would meet it too.</summary>
    public const string StartRefused = "transaction.start";

    /// <summary>Starts a transaction group; a read-only model or a running Revit command refuses it.</summary>
    public static UnitResult<InstrumentsError> Start(TransactionGroup group, string what)
    {
        try
        {
            return group.Start() == TransactionStatus.Started
                ? UnitResult.Success<InstrumentsError>()
                : InstrumentsError.Revit(StartRefused, $"Revit did not start {what}; nothing was changed.");
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
        {
            return InstrumentsError.Revit(StartRefused, $"Revit refused {what}: {ex.Message}");
        }
    }

    /// <summary>Starts a transaction; a read-only model or a running Revit command refuses it.</summary>
    public static UnitResult<InstrumentsError> Start(Transaction transaction, string what)
    {
        try
        {
            return transaction.Start() == TransactionStatus.Started
                ? UnitResult.Success<InstrumentsError>()
                : InstrumentsError.Revit(StartRefused, $"Revit did not start {what}; nothing was changed.");
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
        {
            return InstrumentsError.Revit(StartRefused, $"Revit refused {what}: {ex.Message}");
        }
    }

    /// <summary>
    /// Redraws the view from outside a request (a cursor tick, a dial click while Revit waits in a pick). False when Revit
    /// refuses outside API context, which the live spike has to settle.
    /// </summary>
    public static bool TryRefresh(UIDocument uidoc)
    {
        try
        {
            uidoc.RefreshActiveView();
            return true;
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>The host pipe of a pick, looked up again: the user may have deleted it or closed the model meanwhile.</summary>
    public static Result<Pipe, InstrumentsError> HostPipe(Document doc, ElementId id) =>
        doc.IsValidObject && doc.GetElement(id) is Pipe pipe
            ? pipe
            : InstrumentsError.NotFound("pipe.gone", "The picked pipe is no longer in the model.");

    /// <summary>A straight pipe's draw direction and outside radius. Curved pipes are refused.</summary>
    public static Result<(Line Line, double OuterRadiusMm), InstrumentsError> StraightPipe(Pipe pipe)
    {
        if (pipe.Location is not LocationCurve { Curve: Line line })
            return InstrumentsError.Validation("pipe.notstraight", "Pick a straight pipe.");
        double outerDiameterFeet = pipe.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)?.AsDouble() ?? pipe.Diameter;
        return (line, Units.FeetToMm(outerDiameterFeet) / 2);
    }

    /// <summary>How far the pipe reaches from a point on its centre line: end 0 is upstream, end 1 downstream (draw direction).</summary>
    public static PipeSpan SpanOf(Line line, XYZ onAxis) =>
        new(Units.FeetToMm(onAxis.DistanceTo(line.GetEndPoint(0))), Units.FeetToMm(onAxis.DistanceTo(line.GetEndPoint(1))));
}
