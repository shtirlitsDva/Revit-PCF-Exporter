using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Structure;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;
using Units = Norsyn.Instruments.Geometry.Units;
using Part = Norsyn.Instruments.Domain.Part;

namespace Norsyn.Instruments.Revit;

/// <summary>
/// Builds one chain in the model (spec, placement → chain building), kept from the old CreateOlet + createNextElement:
/// a dummy pipe of the instrument's pipe type from the chain's centre-line crossing along its axis (any angle, any
/// inclination), NewTakeoffFitting onto the host pipe, dummy deleted; then each part placed at the previous Out
/// connector and mated by connector frames (<see cref="Mating"/>) with its Roll. Parts are positioned, not connected
/// (v2 default). Needs an open transaction; an edge: Revit API exceptions become Result failures.
/// </summary>
internal static class ChainBuilder
{
    /// <summary>How far the dummy pipe reaches past the outside wall.</summary>
    private const double DummyBeyondWallMm = 300;

    public static Result<IReadOnlyList<ElementId>, InstrumentsError> Build(Document doc, Pipe host, PipeFrame pipe, MemberPlacement member)
    {
        try
        {
            return BuildChain(doc, host, pipe, member);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            return InstrumentsError.Revit("chain.revit", $"Revit refused to build {member.Instrument.Tag} {member.Instrument.Name}: {ex.Message}");
        }
    }

    private static Result<IReadOnlyList<ElementId>, InstrumentsError> BuildChain(Document doc, Pipe host, PipeFrame pipe, MemberPlacement member)
    {
        Instrument instrument = member.Instrument;
        Result<(FamilyInstance Takeoff, ConnectorFrame Out), InstrumentsError> takeoff = Takeoff(doc, host, pipe, member);
        if (takeoff.IsFailure)
            return takeoff.Error;
        var created = new List<ElementId> { takeoff.Value.Takeoff.Id };

        RollReference reference = RollReference.For(pipe, member.Angle);
        Maybe<ConnectorFrame> previousOut = takeoff.Value.Out;
        Element previous = takeoff.Value.Takeoff;
        for (int i = 0; i < instrument.Parts.Count; i++)
        {
            Part part = instrument.Parts[i];
            if (previousOut.HasNoValue)
                return InstrumentsError.Revit("chain.ended",
                    $"{instrument.Tag}: part {i} has one connector, so part {i + 1} {part.FamilyType} has nothing to connect to.");
            // As today (the old createNextElement): each part goes on the nearest level at or below the element before
            // it, so a tall chain that rises past a level puts its upper parts on that level.
            Result<Level, InstrumentsError> level = RevitModel.LevelFor(doc, ElevationOf(previous, previousOut.Value));
            if (level.IsFailure)
                return level.Error;
            Result<(FamilyInstance Instance, Maybe<ConnectorFrame> Out), InstrumentsError> placed =
                PlacePart(doc, part, previousOut.Value, level.Value, reference);
            if (placed.IsFailure)
                return placed.Error;
            created.Add(placed.Value.Instance.Id);
            previousOut = placed.Value.Out;
            previous = placed.Value.Instance;
        }
        return created;
    }

    /// <summary>The element's insertion point height (feet), as the old command read it; its outlet when it has no point.</summary>
    private static double ElevationOf(Element element, ConnectorFrame outlet) =>
        element.Location is LocationPoint point ? point.Point.Z : RevitModel.ToXyz(outlet.Origin).Z;

    private static Result<(FamilyInstance Takeoff, ConnectorFrame Out), InstrumentsError> Takeoff(Document doc, Pipe host, PipeFrame pipe, MemberPlacement member)
    {
        Takeoff takeoff = member.Instrument.Takeoff;
        Maybe<PipeType> pipeType = RevitModel.FindPipeType(doc, takeoff.PipeType);
        if (pipeType.HasNoValue)
            return InstrumentsError.NotFound("pipetype.missing", $"Pipe type {takeoff.PipeType} is not in this model.");

        ElementId systemType = host.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId() ?? ElementId.InvalidElementId;
        if (systemType == ElementId.InvalidElementId)
            return InstrumentsError.Revit("pipe.nosystem", "The picked pipe has no piping system type.");

        double length = TakeoffGeometry.WallDistanceMm(pipe.OuterRadiusMm, member.Instrument.Inclination) + DummyBeyondWallMm;
        XYZ start = RevitModel.ToXyz(member.AxisOrigin);
        XYZ end = RevitModel.ToXyz(member.AxisOrigin + member.Direction * length);
        Pipe dummy = Pipe.Create(doc, systemType, pipeType.Value.Id, host.ReferenceLevel.Id, start, end);
        Parameter? diameter = dummy.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM); // an edge: Revit speaks null
        if (diameter is null || !diameter.Set(Units.MmToFeet(takeoff.Size.Value)))
            return InstrumentsError.Revit("takeoff.size", $"Revit did not take DN{takeoff.Size.Value} for a pipe of type {takeoff.PipeType}.");
        doc.Regenerate();

        Connector branchEnd = RevitModel.PipeConnectors(dummy).OrderBy(c => c.Origin.DistanceTo(start)).First();
        FamilyInstance fitting = doc.Create.NewTakeoffFitting(branchEnd, host);
        doc.Delete(dummy.Id);
        doc.Regenerate();

        // The outlet is the takeoff connector that faces along the chain.
        Maybe<Connector> outlet = RevitModel.PipeConnectors(fitting)
            .OrderByDescending(c => RevitModel.ToDirection(c.CoordinateSystem.BasisZ).Dot(member.Direction))
            .TryFirst();
        return outlet.HasValue
            ? (fitting, RevitModel.FrameOf(outlet.Value))
            : InstrumentsError.Revit("takeoff.nooutlet", $"The takeoff made from {takeoff.PipeType} has no outlet connector.");
    }

    private static Result<(FamilyInstance Instance, Maybe<ConnectorFrame> Out), InstrumentsError> PlacePart(
        Document doc, Part part, ConnectorFrame previousOut, Level level, RollReference reference)
    {
        Maybe<FamilySymbol> symbol = RevitModel.FindFamilyType(doc, part.FamilyType);
        if (symbol.HasNoValue)
            return InstrumentsError.NotFound("familytype.missing", $"Family type {part.FamilyType} is not in this model.");
        if (!symbol.Value.IsActive)
        {
            symbol.Value.Activate();
            doc.Regenerate();
        }

        FamilyInstance instance = doc.Create.NewFamilyInstance(RevitModel.ToXyz(previousOut.Origin), symbol.Value, level, StructuralType.NonStructural);
        doc.Regenerate();
        foreach (ParameterOverride parameter in part.Parameters)
        {
            UnitResult<InstrumentsError> applied = RevitModel.Apply(instance, parameter, part.FamilyType);
            if (applied.IsFailure)
                return applied.Error;
        }
        doc.Regenerate();

        Result<(Connector In, Maybe<Connector> Out), InstrumentsError> connectors = RevitModel.InAndOut(instance, part.FamilyType);
        if (connectors.IsFailure)
            return connectors.Error;
        foreach (RigidStep step in Mating.Solve(previousOut, RevitModel.FrameOf(connectors.Value.In), reference, part.Roll))
            Move(doc, instance.Id, step);
        doc.Regenerate();

        // Read the Out connector again: the connector objects describe the instance as it was when they were fetched.
        return RevitModel.InAndOut(instance, part.FamilyType)
            .Map(moved => (instance, moved.Out.Map(RevitModel.FrameOf)));
    }

    private static void Move(Document doc, ElementId id, RigidStep step)
    {
        switch (step)
        {
            case RotationStep rotation:
                XYZ point = RevitModel.ToXyz(rotation.Point);
                ElementTransformUtils.RotateElement(doc, id,
                    Line.CreateBound(point, point + RevitModel.ToXyzDirection(rotation.Axis)), rotation.AngleRadians);
                break;
            case TranslationStep translation:
                ElementTransformUtils.MoveElement(doc, id, Units.MmToFeet(1) * RevitModel.ToXyzDirection(translation.Delta));
                break;
        }
    }
}
