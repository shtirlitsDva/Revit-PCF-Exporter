using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Persistence;
using Norsyn.Instruments.Seeds;
using static Norsyn.Instruments.Tests.TestHelpers;

namespace Norsyn.Instruments.Tests.Application;

public sealed class ModelCheckTests
{
    private static readonly Profile Nn = StarterProfiles.All().Single(p => p.Name.Value == "NN 2022 C02");

    private static ModelInventory ModelWithAllOf(Profile profile, params string[] except) => new(
        "Test model",
        profile.Instruments.SelectMany(i => i.Parts).Select(p => p.FamilyType).DistinctBy(f => f.Value)
            .Where(f => !except.Contains(f.Value))
            .Select(f => new FamilyTypeInfo(f, "Pipe Accessories", Maybe.From(f.Family.StartsWith("Sitrans") || f.Family.StartsWith("WIKA.Manometer") ? 1 : 2))),
        profile.Instruments.Select(i => i.Takeoff.PipeType.Value).Distinct());

    [Fact]
    public void Everything_present_is_ready()
    {
        ModelInventory model = ModelWithAllOf(Nn);
        Assert.All(Nn.Instruments, i => Assert.True(ModelCheck.Check(i, model) is Ready));
        Assert.Equal(new MissingCounts(0, 0), ModelCheck.CountMissing(Nn, model));
    }

    [Fact]
    public void Missing_family_type_greys_out_the_instrument_and_its_groups()
    {
        ModelInventory model = ModelWithAllOf(Nn, "WIKA.Termometer.A52.100: Standard", "FlowSwitch: Standard");
        Instrument ti = Nn.Instruments.Single(i => i.Id.Value == "ti");

        Assert.True(ModelCheck.Check(ti, model) is NotReady { Missing: ["WIKA.Termometer.A52.100: Standard"] });
        InstrumentGroup row = Nn.Groups.Single(g => g.Id.Value == "row");
        Assert.True(ModelCheck.Check(row, Nn, model) is NotReady);
        InstrumentGroup hedgehog = Nn.Groups.Single(g => g.Id.Value == "hh");
        Assert.True(ModelCheck.Check(hedgehog, Nn, model) is Ready);
        Assert.Equal(new MissingCounts(2, 0), ModelCheck.CountMissing(Nn, model));
    }

    [Fact]
    public void Missing_pipe_type_is_named()
    {
        var model = new ModelInventory("Empty", [], []);
        Instrument pt = Nn.Instruments[0];
        Assert.True(ModelCheck.Check(pt, model) is NotReady notReady
                    && notReady.Missing.Contains("pipe type Pipe_Class_C02_15-500_EN10220_SMLS_WLD_TAP"));
    }

    [Fact]
    public void A_missing_pipe_type_is_counted_apart_from_family_types()
    {
        ModelInventory all = ModelWithAllOf(Nn);
        var noPipeTypes = new ModelInventory("No pipe types", all.FamilyTypes, []);
        MissingCounts missing = ModelCheck.CountMissing(Nn, noPipeTypes);
        Assert.Equal(0, missing.FamilyTypes);
        Assert.Equal(Nn.Instruments.Select(i => i.Takeoff.PipeType.Value).Distinct().Count(), missing.PipeTypes);
    }

    [Fact]
    public void One_connector_part_must_be_last()
    {
        // The spec sample's PT with its one-connector transmitter moved first.
        ProfileDto dto = Ok(ProfileJson.ReadDto(Norsyn.Instruments.Tests.Persistence.ProfileJsonTests.SpecSample));
        dto.Instruments![0]!.Parts!.Reverse();
        Profile profile = Ok(ProfileFactory.Create(dto));
        ModelInventory model = ModelWithAllOf(profile);
        Assert.True(ModelCheck.Check(profile.Instruments[0], model) is NotReady { Problems: [var problem] }
                    && problem.Contains("has one connector, so it must be the last part"));
    }
}
