using CSharpFunctionalExtensions;

namespace Norsyn.Instruments.Domain;

/// <summary>A pipe size in millimetres (the takeoff's DN), greater than 0 and at most 2000.</summary>
public readonly record struct NominalSizeMm
{
    public const double Max = 2000;

    private NominalSizeMm(double value) => Value = value;

    public double Value { get; }

    public static Result<NominalSizeMm, InstrumentsError> Create(double mm) =>
        double.IsFinite(mm) && mm > 0 && mm <= Max
            ? new NominalSizeMm(mm)
            : InstrumentsError.Validation("size.range", $"Size must be more than 0 and at most {Max:0} mm, not {mm:0.###} mm.");

    public override string ToString() => $"DN{Value:0.#}";
}

/// <summary>Centre-to-centre distance between two neighbouring takeoffs of a row group (owner decision 8), in mm.</summary>
public readonly record struct SpacingMm
{
    public const double Max = 10_000;

    private SpacingMm(double value) => Value = value;

    public double Value { get; }

    public static Result<SpacingMm, InstrumentsError> Create(double mm) =>
        double.IsFinite(mm) && mm > 0 && mm <= Max
            ? new SpacingMm(mm)
            : InstrumentsError.Validation("spacing.range", $"Spacing must be more than 0 and at most {Max:0} mm, not {mm:0.###} mm.");

    public override string ToString() => $"{Value:0.#} mm";
}

/// <summary>
/// The value of a per-part parameter override. In the file: <c>"unit": "mm"</c> is a length, <c>"deg"</c> an angle,
/// no unit with a number is a plain number, no unit with a string is text.
/// </summary>
public union ParameterValue(LengthMm, AngleDeg, Number, Text);

/// <summary>A length in millimetres (Revit stores feet; the edge converts).</summary>
public sealed record LengthMm(double Value);

/// <summary>An angle in degrees (Revit stores radians; the edge converts).</summary>
public sealed record AngleDeg(double Value);

/// <summary>A unitless number (integer and yes/no parameters take 0/1).</summary>
public sealed record Number(double Value);

/// <summary>A text value.</summary>
public sealed record Text(string Value);

/// <summary>One parameter a part sets after it is placed, e.g. the hex nipple's <c>connection_diameter1 = 15 mm</c>.</summary>
public sealed record ParameterOverride(ParameterName Name, ParameterValue Value);

/// <summary>
/// One family type in a chain. It is placed at the free (Out) connector of the part before it with its In connector
/// facing that connector, then turned about the connection axis by <see cref="Roll"/>.
/// </summary>
public sealed record Part(FamilyTypeName FamilyType, Angle Roll, IReadOnlyList<ParameterOverride> Parameters);

/// <summary>
/// How every chain starts: an olet made by Revit's NewTakeoffFitting from a dummy pipe of this pipe type and size.
/// Baked into the instrument (owner decision 3); nothing is asked at placement.
/// </summary>
public sealed record Takeoff(PipeTypeName PipeType, NominalSizeMm Size);

/// <summary>One placeable chain: a takeoff followed by at least one part.</summary>
public sealed record Instrument(
    InstrumentId Id,
    Tag Tag,
    DisplayName Name,
    Inclination Inclination,
    Takeoff Takeoff,
    IReadOnlyList<Part> Parts)
{
    /// <summary>Chain text for the panel, e.g. "Tap DN15 → DN15-SM-EL_2022 → Sitrans_P200_2022".</summary>
    public string ChainText =>
        string.Join(" → ", Parts.Select(p => p.FamilyType.Family).Prepend($"Tap {Takeoff.Size}"));
}

/// <summary>How a group lays its member instruments out on the pipe.</summary>
public union GroupLayout(RowLayout, HedgehogLayout);

/// <summary>
/// Members spaced along the pipe. The lead sits at the pick; each follower sits <see cref="RowFollower.Spacing"/>
/// further on (centre to centre of the takeoffs). The whole row turns around the pipe together.
/// </summary>
public sealed record RowLayout(RowLead Lead, IReadOnlyList<RowFollower> Followers);

/// <summary>The first row member, at the pick. <see cref="AngleOffset"/> turns it relative to the group (180° = underneath).</summary>
public sealed record RowLead(InstrumentId Instrument, Angle AngleOffset);

/// <summary>A later row member, <see cref="Spacing"/> after the one before it.</summary>
public sealed record RowFollower(InstrumentId Instrument, SpacingMm Spacing, Angle AngleOffset);

/// <summary>
/// All member centre lines meet in one point C on the pipe centre line. Each member sits at its own angle around the
/// pipe and at its instrument's inclination. Default angles 0°, 70°, 180°, 250° (owner decision 5).
/// </summary>
public sealed record HedgehogLayout(IReadOnlyList<HedgehogMember> Members)
{
    public static IReadOnlyList<Angle> DefaultAngles { get; } =
        [Angle.FromDegrees(0), Angle.FromDegrees(70), Angle.FromDegrees(180), Angle.FromDegrees(250)];
}

public sealed record HedgehogMember(InstrumentId Instrument, Angle Angle);

/// <summary>Several instruments placed in one go, as one undo step.</summary>
public sealed record InstrumentGroup(GroupId Id, Tag Tag, DisplayName Name, GroupLayout Layout)
{
    /// <summary>The instruments the group uses, in member order (repeats kept).</summary>
    public IReadOnlyList<InstrumentId> MemberInstruments => Layout switch
    {
        RowLayout row => [row.Lead.Instrument, .. row.Followers.Select(f => f.Instrument)],
        HedgehogLayout hedgehog => [.. hedgehog.Members.Select(m => m.Instrument)],
    };
}

/// <summary>
/// A named set of instruments and groups: one JSON file. Only <see cref="Persistence.ProfileFactory"/> makes one, so
/// every profile that exists has unique ids and names and groups that point at real instruments.
/// </summary>
public sealed record Profile
{
    internal Profile(ProfileName name, IReadOnlyList<Instrument> instruments, IReadOnlyList<InstrumentGroup> groups)
    {
        Name = name;
        Instruments = instruments;
        Groups = groups;
    }

    public ProfileName Name { get; }

    public IReadOnlyList<Instrument> Instruments { get; }

    public IReadOnlyList<InstrumentGroup> Groups { get; }

    public Maybe<Instrument> FindInstrument(InstrumentId id) => Instruments.TryFirst(i => i.Id == id);

    /// <summary>The instrument a group member points at. Present by construction (see the class summary).</summary>
    public Instrument InstrumentOf(InstrumentId id) =>
        FindInstrument(id).Match(i => i, () => throw new InvalidOperationException($"Profile '{Name}' has no instrument '{id}'."));

    public IEnumerable<InstrumentGroup> GroupsUsing(InstrumentId id) => Groups.Where(g => g.MemberInstruments.Contains(id));
}
