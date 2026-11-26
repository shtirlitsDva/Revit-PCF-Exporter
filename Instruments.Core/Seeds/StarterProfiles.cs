using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Persistence;

namespace Norsyn.Instruments.Seeds;

/// <summary>
/// The starter profiles the place panel offers to install when the profiles folder is empty (v2 default: nothing is
/// written to the shared folder until a person clicks "Install starter profiles").
/// The chains are today's hard-coded ones, copied from MEPUtils 09 CreateInstrumentation:
/// "Norsyn standard" from CreateInstrumentation.cs, and one "NN 2022 &lt;class&gt;" profile per NN pipe class from
/// CreateInstrumentation_NN_2022.cs + NN_Schedule.cs, each takeoff baked to that class's _TAP pipe type (decision 3).
/// Both also get a 45° TT and the two example groups from the mockups (row TT + PT + TI, hedgehog 4 × TT 45°).
/// </summary>
public static class StarterProfiles
{
    public const string StandardName = "Norsyn standard";

    /// <summary>The NN pipe classes: profile suffix and _TAP pipe type (NN_Schedule.cs).</summary>
    public static IReadOnlyList<(string Suffix, string TapPipeType)> NnClasses { get; } =
    [
        ("C02", "Pipe_Class_C02_15-500_EN10220_SMLS_WLD_TAP"),
        ("C03", "Pipe_Class_C03_15-500_EN10220_SMLS_WLD_TAP"),
        ("C08", "Pipe_Class_C08_10-500_EN10220_WLD_WLD_TAP"),
        ("C08 10-50", "Pipe_Class_C08_10-50_EN10255_SMLS_THRD_TAP"),
        ("C08 65-500", "Pipe_Class_C08_65-500_EN10220_WLD_WLD_TAP"),
        ("S02", "Pipe_Class_S02_8-600_ISO1127_WLD_WLD_TAP"),
        ("S03", "Pipe_Class_S03_8-350_ISO1127_WLD_WLD_TAP"),
    ];

    private const string HexNipple = "PIF_Cast Iron 281 hex nipple RH and LH thread ISO EN N8 R-L_GF: DN10 - DN50, Galvanised";
    private const string Thermowell = "WIKA.Termolomme.TW55-6: L200.U65.G1/2.9";
    private const string Ts500 = "Sitrans_TS500: Standard";
    private const string Manometer = "WIKA.Manometer.233.50.100: Standard";
    private const string Thermometer = "WIKA.Termometer.A52.100: Standard";
    private const string Pressostat = "Danfoss_pressostat_017-519166: Standard";

    /// <summary>All starter profiles, validated. A starter that fails validation is a defect in this file.</summary>
    public static IReadOnlyList<Profile> All() => [.. AllDtos().Select(Validated)];

    public static IReadOnlyList<ProfileDto> AllDtos() =>
        [Standard(), .. NnClasses.Select(c => Nn("NN 2022 " + c.Suffix, c.TapPipeType))];

    public static ProfileDto Standard()
    {
        const string sockolet = "Stålrør, sømløse sockolet";
        const string termolomme = "Stålrør, sømløse, termolomme";
        const string ballValve = "DN15-SM-EL: SM-EL";
        return Profile(StandardName,
        [
            Instrument("ml", "ML", "Auto air vent", 90, sockolet, 15,
                Part(ballValve), Part(HexNipple, ("connection_diameter1", 15)), Part("SpiroTop_AB050-R004: Standard")),
            Instrument("pt", "PT", "Pressure transmitter", 90, sockolet, 15, Part(ballValve), Part("Sitrans_P200: Standard")),
            Instrument("pi", "PI", "Manometer", 90, sockolet, 15, Part(ballValve), Part(Manometer)),
            Instrument("tt", "TT", "Temp. transmitter", 90, termolomme, 15, Part(Thermowell), Part(Ts500)),
            Instrument("tt45", "TT", "Temp. transmitter 45°", 45, termolomme, 15, Part(Thermowell), Part(Ts500)),
            Instrument("ti", "TI", "Thermometer", 90, termolomme, 15, Part(Thermowell), Part(Thermometer)),
            Instrument("ps", "PS", "Pressostat", 90, sockolet, 15, Part(ballValve), Part(Pressostat)),
        ]);
    }

    public static ProfileDto Nn(string name, string tap)
    {
        const string ballValve = "DN15-SM-EL_2022: DN15-SM-EL_2022";
        return Profile(name,
        [
            Instrument("pt", "PT", "Pressure transmitter", 90, tap, 15, Part(ballValve), Part("Sitrans_P200_2022: Sitrans_P200_2022")),
            Instrument("pi", "PI", "Manometer", 90, tap, 15, Part(ballValve), Part(Manometer)),
            Instrument("tt", "TT", "Temp. transmitter", 90, tap, 15, Part(Thermowell), Part(Ts500)),
            Instrument("tt45", "TT", "Temp. transmitter 45°", 45, tap, 15, Part(Thermowell), Part(Ts500)),
            Instrument("ti", "TI", "Thermometer", 90, tap, 15, Part(Thermowell), Part(Thermometer)),
            Instrument("ps", "PS", "Pressostat", 90, tap, 15, Part(ballValve), Part(Pressostat)),
            Instrument("fs", "FS", "Flow switch", 90, tap, 15, Part("FlowSwitch: Standard")),
            Instrument("ml", "ML", "Auto air vent", 90, tap, 15,
                Part(ballValve), Part(HexNipple, ("connection_diameter1", 15)), Part("Flexvent Super 1-2: Standard")),
            Instrument("dv", "DV", "Drain valve", 90, tap, 25, Part("Broen svejse-nippel ventil DN25: Standard")),
        ]);
    }

    private static ProfileDto Profile(string name, List<InstrumentDto> instruments) => new()
    {
        SchemaVersion = JsonValues.Number(ProfileFactory.SchemaVersion),
        Name = name,
        Instruments = [.. instruments],
        Groups =
        [
            new GroupDto
            {
                Id = "row", Tag = "ROW", Name = "TT + PT + TI", Layout = new LayoutDto { Kind = ProfileFactory.RowKind },
                Members =
                [
                    new MemberDto { Instrument = "tt", AngleDeg = JsonValues.Number(0) },
                    new MemberDto { Instrument = "pt", SpacingMm = JsonValues.Number(150), AngleDeg = JsonValues.Number(0) },
                    new MemberDto { Instrument = "ti", SpacingMm = JsonValues.Number(150), AngleDeg = JsonValues.Number(0) },
                ],
            },
            new GroupDto
            {
                Id = "hh", Tag = "HH", Name = "Hedgehog 4 × TT 45°", Layout = new LayoutDto { Kind = ProfileFactory.HedgehogKind },
                Members = [.. HedgehogLayout.DefaultAngles.Select(a => new MemberDto { Instrument = "tt45", AngleDeg = JsonValues.Number(a.Degrees) })],
            },
        ],
    };

    private static InstrumentDto Instrument(string id, string tag, string name, double inclination, string pipeType, double sizeMm,
        params PartDto[] parts) => new()
    {
        Id = id,
        Tag = tag,
        Name = name,
        InclinationDeg = JsonValues.Number(inclination),
        Takeoff = new TakeoffDto { PipeType = pipeType, SizeMm = JsonValues.Number(sizeMm) },
        Parts = [.. parts],
    };

    private static PartDto Part(string familyType) => new() { FamilyType = familyType };

    private static PartDto Part(string familyType, (string Name, double Mm) length) => new()
    {
        FamilyType = familyType,
        Parameters =
        [
            new ParameterDto
            {
                Name = length.Name,
                Value = JsonValues.Number(length.Mm),
                Unit = ParameterUnits.Millimetres,
            },
        ],
    };

    private static Profile Validated(ProfileDto dto) =>
        ProfileFactory.Create(dto).Match(
            p => p,
            e => throw new InvalidOperationException($"Starter profile '{dto.Name}' is invalid: {e.FullText}"));
}
