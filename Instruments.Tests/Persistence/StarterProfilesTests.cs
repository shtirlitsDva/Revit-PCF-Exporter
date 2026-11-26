using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Persistence;
using Norsyn.Instruments.Seeds;
using static Norsyn.Instruments.Tests.TestHelpers;

namespace Norsyn.Instruments.Tests.Persistence;

public sealed class StarterProfilesTests
{
    [Fact]
    public void Standard_plus_one_NN_profile_per_pipe_class_all_valid()
    {
        IReadOnlyList<Profile> all = StarterProfiles.All();
        Assert.Equal(
            ["Norsyn standard", "NN 2022 C02", "NN 2022 C03", "NN 2022 C08", "NN 2022 C08 10-50", "NN 2022 C08 65-500", "NN 2022 S02", "NN 2022 S03"],
            all.Select(p => p.Name.Value));
    }

    [Fact]
    public void NN_chains_match_the_old_command_and_bake_the_class_tap()
    {
        Profile c08 = StarterProfiles.All().Single(p => p.Name.Value == "NN 2022 C08 10-50");
        Assert.All(c08.Instruments, i => Assert.Equal("Pipe_Class_C08_10-50_EN10255_SMLS_THRD_TAP", i.Takeoff.PipeType.Value));

        Instrument ml = c08.Instruments.Single(i => i.Id.Value == "ml");
        Assert.Equal(
            ["DN15-SM-EL_2022: DN15-SM-EL_2022",
             "PIF_Cast Iron 281 hex nipple RH and LH thread ISO EN N8 R-L_GF: DN10 - DN50, Galvanised",
             "Flexvent Super 1-2: Standard"],
            ml.Parts.Select(p => p.FamilyType.Value));
        Assert.True(ml.Parts[1].Parameters.Single() is { Name.Value: "connection_diameter1", Value: LengthMm { Value: 15 } });

        Assert.Equal(25, c08.Instruments.Single(i => i.Id.Value == "dv").Takeoff.Size.Value);
        Assert.Equal(["pt", "pi", "tt", "tt45", "ti", "ps", "fs", "ml", "dv"], c08.Instruments.Select(i => i.Id.Value));
    }

    [Fact]
    public void Standard_chains_match_the_old_command()
    {
        Profile standard = StarterProfiles.All()[0];
        Assert.Equal("Tap DN15 → DN15-SM-EL → PIF_Cast Iron 281 hex nipple RH and LH thread ISO EN N8 R-L_GF → SpiroTop_AB050-R004",
            standard.Instruments.Single(i => i.Id.Value == "ml").ChainText);
        Assert.Equal("Stålrør, sømløse, termolomme", standard.Instruments.Single(i => i.Id.Value == "tt").Takeoff.PipeType.Value);
        Assert.Equal(45, standard.Instruments.Single(i => i.Id.Value == "tt45").Inclination.Degrees);
    }

    // Copied by hand from MEPUtils 09 CreateInstrumentation (01 CreateInstrumentation.cs, 01 CreateInstrumentation_NN_2022.cs,
    // 04 NN_Schedule.cs), NOT from StarterProfiles, so a typo in a seed fails here. "+d15" = connection_diameter1 = 15 mm.
    private const string Nipple = "PIF_Cast Iron 281 hex nipple RH and LH thread ISO EN N8 R-L_GF: DN10 - DN50, Galvanised+d15";
    private const string Well = "WIKA.Termolomme.TW55-6: L200.U65.G1/2.9";

    private static readonly string[] StandardRows =
    [
        "ml|ML|90|Stålrør, sømløse sockolet|15|DN15-SM-EL: SM-EL > " + Nipple + " > SpiroTop_AB050-R004: Standard",
        "pt|PT|90|Stålrør, sømløse sockolet|15|DN15-SM-EL: SM-EL > Sitrans_P200: Standard",
        "pi|PI|90|Stålrør, sømløse sockolet|15|DN15-SM-EL: SM-EL > WIKA.Manometer.233.50.100: Standard",
        "tt|TT|90|Stålrør, sømløse, termolomme|15|" + Well + " > Sitrans_TS500: Standard",
        "tt45|TT|45|Stålrør, sømløse, termolomme|15|" + Well + " > Sitrans_TS500: Standard",
        "ti|TI|90|Stålrør, sømløse, termolomme|15|" + Well + " > WIKA.Termometer.A52.100: Standard",
        "ps|PS|90|Stålrør, sømløse sockolet|15|DN15-SM-EL: SM-EL > Danfoss_pressostat_017-519166: Standard",
    ];

    private static string[] NnRows(string tap) =>
    [
        $"pt|PT|90|{tap}|15|DN15-SM-EL_2022: DN15-SM-EL_2022 > Sitrans_P200_2022: Sitrans_P200_2022",
        $"pi|PI|90|{tap}|15|DN15-SM-EL_2022: DN15-SM-EL_2022 > WIKA.Manometer.233.50.100: Standard",
        $"tt|TT|90|{tap}|15|{Well} > Sitrans_TS500: Standard",
        $"tt45|TT|45|{tap}|15|{Well} > Sitrans_TS500: Standard",
        $"ti|TI|90|{tap}|15|{Well} > WIKA.Termometer.A52.100: Standard",
        $"ps|PS|90|{tap}|15|DN15-SM-EL_2022: DN15-SM-EL_2022 > Danfoss_pressostat_017-519166: Standard",
        $"fs|FS|90|{tap}|15|FlowSwitch: Standard",
        $"ml|ML|90|{tap}|15|DN15-SM-EL_2022: DN15-SM-EL_2022 > {Nipple} > Flexvent Super 1-2: Standard",
        $"dv|DV|90|{tap}|25|Broen svejse-nippel ventil DN25: Standard",
    ];

    public static TheoryData<string, string[]> EveryStarter => new()
    {
        { "Norsyn standard", StandardRows },
        { "NN 2022 C02", NnRows("Pipe_Class_C02_15-500_EN10220_SMLS_WLD_TAP") },
        { "NN 2022 C03", NnRows("Pipe_Class_C03_15-500_EN10220_SMLS_WLD_TAP") },
        { "NN 2022 C08", NnRows("Pipe_Class_C08_10-500_EN10220_WLD_WLD_TAP") },
        { "NN 2022 C08 10-50", NnRows("Pipe_Class_C08_10-50_EN10255_SMLS_THRD_TAP") },
        { "NN 2022 C08 65-500", NnRows("Pipe_Class_C08_65-500_EN10220_WLD_WLD_TAP") },
        { "NN 2022 S02", NnRows("Pipe_Class_S02_8-600_ISO1127_WLD_WLD_TAP") },
        { "NN 2022 S03", NnRows("Pipe_Class_S03_8-350_ISO1127_WLD_WLD_TAP") },
    };

    [Theory]
    [MemberData(nameof(EveryStarter))]
    public void Every_starter_chain_matches_the_old_command(string profileName, string[] expected)
    {
        Profile profile = StarterProfiles.All().Single(p => p.Name.Value == profileName);
        Assert.Equal(expected, profile.Instruments.Select(Row));
        Assert.All(profile.Instruments.SelectMany(i => i.Parts), part => Assert.Equal(Angle.Zero, part.Roll));
    }

    [Theory]
    [MemberData(nameof(EveryStarter))]
    public void Every_starter_has_the_mockup_groups(string profileName, string[] _)
    {
        Profile profile = StarterProfiles.All().Single(p => p.Name.Value == profileName);
        Assert.Equal(["row|ROW|TT + PT + TI", "hh|HH|Hedgehog 4 × TT 45°"], profile.Groups.Select(g => $"{g.Id}|{g.Tag}|{g.Name}"));
        Assert.True(profile.Groups[0].Layout is RowLayout { Lead: { Instrument.Value: "tt", AngleOffset.Degrees: 0 } } row
                    && row.Followers.Select(f => $"{f.Instrument}@{f.Spacing.Value}/{f.AngleOffset.Degrees}").SequenceEqual(["pt@150/0", "ti@150/0"]));
        Assert.True(profile.Groups[1].Layout is HedgehogLayout hh
                    && hh.Members.Select(m => $"{m.Instrument}@{m.Angle.Degrees}").SequenceEqual(["tt45@0", "tt45@70", "tt45@180", "tt45@250"]));
    }

    private static string Row(Instrument i) =>
        $"{i.Id}|{i.Tag}|{i.Inclination.Degrees}|{i.Takeoff.PipeType}|{i.Takeoff.Size.Value}|" +
        string.Join(" > ", i.Parts.Select(p => p.FamilyType.Value + string.Concat(p.Parameters.Select(Suffix))));

    private static string Suffix(ParameterOverride parameter) => parameter switch
    {
        { Name.Value: "connection_diameter1", Value: LengthMm { Value: 15 } } => "+d15",
        _ => $"+{parameter.Name}?",
    };

    [Fact]
    public void Starters_round_trip_through_json()
    {
        foreach (Profile profile in StarterProfiles.All())
            Assert.Equal(ProfileJson.Write(profile), ProfileJson.Write(Ok(ProfileJson.Read(ProfileJson.Write(profile)))));
    }
}

public sealed class UnionTests
{
    [Fact]
    public void Union_declared_in_core_switches_in_another_assembly()
    {
        Profile nn = StarterProfiles.All()[1];
        string kinds = string.Join(",", nn.Groups.Select(g => g.Layout switch
        {
            RowLayout => "row",
            HedgehogLayout => "hedgehog",
        }));
        Assert.Equal("row,hedgehog", kinds);
    }

    [Fact]
    public void Boxed_union_exposes_its_case_through_IUnion()
    {
        object boxed = StarterProfiles.All()[1].Groups[0].Layout;
        Assert.IsType<RowLayout>(Assert.IsAssignableFrom<System.Runtime.CompilerServices.IUnion>(boxed).Value);
    }
}
