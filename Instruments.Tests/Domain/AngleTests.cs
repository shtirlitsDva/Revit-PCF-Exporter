using Norsyn.Instruments.Domain;
using static Norsyn.Instruments.Tests.TestHelpers;

namespace Norsyn.Instruments.Tests.Domain;

public sealed class AngleTests
{
    [Theory]
    [InlineData(-90, 270)]
    [InlineData(360, 0)]
    [InlineData(725, 5)]
    [InlineData(-1e-15, 0)]
    [InlineData(-0.0, 0)]
    public void FromDegrees_wraps_into_0_to_360(double input, double expected) =>
        Assert.Equal(expected, Angle.FromDegrees(input).Degrees);

    [Theory]
    [InlineData(7.4, SnapStep.Five, 5)]
    [InlineData(7.5, SnapStep.Five, 10)] // half step rounds up, as the artifact's Math.round
    [InlineData(357.6, SnapStep.Five, 0)]
    [InlineData(37, SnapStep.Fifteen, 30)]
    [InlineData(23, SnapStep.FortyFive, 45)]
    [InlineData(300, SnapStep.Ninety, 270)]
    public void SnapTo_rounds_to_the_nearest_step(double input, SnapStep step, double expected) =>
        Assert.Equal(expected, Deg(input).SnapTo(step).Degrees);

    [Theory]
    [InlineData(60, 300)]
    [InlineData(0, 0)]
    [InlineData(180, 180)]
    [InlineData(90, 270)]
    public void Mirrored_is_360_minus_the_angle(double input, double expected) =>
        Assert.Equal(expected, Deg(input).Mirrored.Degrees);

    [Theory]
    [InlineData(360)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    public void Create_rejects_values_outside_0_to_360(double degrees) =>
        Assert.Equal("angle.range", Fails(Angle.Create(degrees, "angleDeg")).Code);

    [Theory]
    [InlineData(0, "Up")]
    [InlineData(90, "Right, looking downstream")]
    [InlineData(180, "Down")]
    [InlineData(270, "Left, looking downstream")]
    [InlineData(45, "45° from up, clockwise")]
    [InlineData(89.96, "Right, looking downstream")] // rounded like the readout first
    [InlineData(359.96, "Up")]
    public void Panel_names_the_angle(double degrees, string expected) =>
        Assert.Equal(expected, AngleText.Describe(Deg(degrees)));

    [Theory]
    [InlineData(9.9)]
    [InlineData(90.1)]
    public void Inclination_must_be_10_to_90(double degrees) =>
        Assert.Equal("inclination.range", Fails(Inclination.Create(degrees)).Code);
}

public sealed class NameTests
{
    [Fact]
    public void FamilyTypeName_splits_at_the_first_separator() =>
        Assert.Equal(
            ("PIF_Cast Iron 281 hex nipple RH and LH thread ISO EN N8 R-L_GF", "DN10 - DN50, Galvanised"),
            Ok(FamilyTypeName.Create("PIF_Cast Iron 281 hex nipple RH and LH thread ISO EN N8 R-L_GF: DN10 - DN50, Galvanised")) is var n
                ? (n.Family, n.Type)
                : default);

    [Theory]
    [InlineData("NoSeparator")]
    [InlineData(": Type")]
    [InlineData("Family: ")]
    public void FamilyTypeName_needs_both_halves(string raw) =>
        Assert.Equal("familytype.format", Fails(FamilyTypeName.Create(raw)).Code);

    [Theory]
    [InlineData("NN 2022 C08 10-50")]
    [InlineData("Stålrør · test")]
    public void ProfileName_accepts_file_safe_names(string raw) => Ok(ProfileName.Create(raw));

    [Theory]
    [InlineData("a/b")]
    [InlineData("what?")]
    [InlineData("CON")]
    [InlineData("name.")]
    [InlineData("  ")]
    public void ProfileName_rejects_names_that_are_not_file_names(string raw) => Fails(ProfileName.Create(raw));

    [Theory]
    [InlineData("pt")]
    [InlineData("tt45")]
    [InlineData("row_1-a")]
    public void Ids_accept_slugs(string raw) => Ok(InstrumentId.Create(raw));

    [Theory]
    [InlineData("PT")]
    [InlineData("-pt")]
    [InlineData("p t")]
    [InlineData("")]
    [InlineData("pt\n")]
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456")]
    public void Ids_reject_other_text(string raw) => Assert.Equal("id.format", Fails(InstrumentId.Create(raw)).Code);
}
