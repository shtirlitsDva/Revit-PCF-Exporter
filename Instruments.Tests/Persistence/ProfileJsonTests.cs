using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Persistence;
using static Norsyn.Instruments.Tests.TestHelpers;

namespace Norsyn.Instruments.Tests.Persistence;

public sealed class ProfileJsonTests
{
    /// <summary>The sample from SPEC.md (profile-file), verbatim apart from the instruments the groups need.</summary>
    public const string SpecSample = """
        {
          "schemaVersion": 1,
          "name": "NN 2022",
          "instruments": [
            { "id": "pt", "tag": "PT", "name": "Pressure transmitter",
              "inclinationDeg": 90,
              "takeoff": { "pipeType": "Pipe_Class_C02_15-500_EN10220_SMLS_WLD_TAP", "sizeMm": 15 },
              "parts": [ { "familyType": "DN15-SM-EL_2022: DN15-SM-EL_2022" },
                         { "familyType": "Sitrans_P200_2022: Sitrans_P200_2022", "rollDeg": 0,
                           "parameters": [ { "name": "connection_diameter1", "value": 15, "unit": "mm" } ] } ] },
            { "id": "tt", "tag": "TT", "name": "Temp. transmitter", "inclinationDeg": 90,
              "takeoff": { "pipeType": "Pipe_Class_C02_15-500_EN10220_SMLS_WLD_TAP", "sizeMm": 15 },
              "parts": [ { "familyType": "WIKA.Termolomme.TW55-6: L200.U65.G1/2.9" }, { "familyType": "Sitrans_TS500: Standard" } ] },
            { "id": "tt45", "tag": "TT", "name": "Temp. transmitter 45°", "inclinationDeg": 45,
              "takeoff": { "pipeType": "Pipe_Class_C02_15-500_EN10220_SMLS_WLD_TAP", "sizeMm": 15 },
              "parts": [ { "familyType": "WIKA.Termolomme.TW55-6: L200.U65.G1/2.9" }, { "familyType": "Sitrans_TS500: Standard", "rollDeg": 90 } ] }
          ],
          "groups": [
            { "id": "hh", "tag": "HH", "name": "Hedgehog 4 × TT 45°", "layout": { "kind": "hedgehog" },
              "members": [ { "instrument": "tt45", "angleDeg": 0 }, { "instrument": "tt45", "angleDeg": 70 },
                           { "instrument": "tt45", "angleDeg": 180 }, { "instrument": "tt45", "angleDeg": 250 } ] },
            { "id": "row", "tag": "ROW", "name": "TT + PT + TI", "layout": { "kind": "row" },
              "members": [ { "instrument": "tt", "angleDeg": 0 }, { "instrument": "pt", "spacingMm": 150, "angleDeg": 0 } ] }
          ]
        }
        """;

    [Fact]
    public void Spec_sample_loads()
    {
        Profile profile = Ok(ProfileJson.Read(SpecSample));
        Assert.Equal("NN 2022", profile.Name.Value);
        Instrument pt = profile.Instruments[0];
        Assert.Equal("Tap DN15 → DN15-SM-EL_2022 → Sitrans_P200_2022", pt.ChainText);
        Assert.True(pt.Parts[1].Parameters.Single().Value is LengthMm { Value: 15 });
        Assert.Equal(Deg(90), profile.Instruments[2].Parts[1].Roll);

        InstrumentGroup hedgehog = profile.Groups[0];
        Assert.True(hedgehog.Layout is HedgehogLayout hh && hh.Members.Select(m => m.Angle).SequenceEqual(HedgehogLayout.DefaultAngles));
        Assert.True(profile.Groups[1].Layout is RowLayout { Lead.Instrument.Value: "tt" } row && row.Followers.Single().Spacing.Value == 150);
    }

    [Fact]
    public void Write_then_read_round_trips()
    {
        string first = ProfileJson.Write(Ok(ProfileJson.Read(SpecSample)));
        string second = ProfileJson.Write(Ok(ProfileJson.Read(first)));
        Assert.Equal(first, second);
        Assert.Contains("\"kind\": \"hedgehog\"", first);
        Assert.Contains("Temp. transmitter 45°", first); // not escaped as °
        Assert.DoesNotContain("\"rollDeg\": 0", first); // defaults left out

        // The values survive, not only the text.
        Profile again = Ok(ProfileJson.Read(first));
        Assert.Equal(Inclination.FortyFive, again.Instruments[2].Inclination);
        Assert.Equal(Deg(90), again.Instruments[2].Parts[1].Roll);
        Assert.Equal(Angle.Zero, again.Instruments[0].Parts[1].Roll);
        Assert.True(again.Instruments[0].Parts[1].Parameters.Single() is { Name.Value: "connection_diameter1", Value: LengthMm { Value: 15 } });
        Assert.Equal(15, again.Instruments[0].Takeoff.Size.Value);
        Assert.True(again.Groups[0].Layout is HedgehogLayout hh && hh.Members.Select(m => m.Angle).SequenceEqual(HedgehogLayout.DefaultAngles));
        Assert.True(again.Groups[1].Layout is RowLayout { Lead: { Instrument.Value: "tt", AngleOffset.Degrees: 0 } } row
                    && row.Followers.Single() is { Instrument.Value: "pt", Spacing.Value: 150, AngleOffset.Degrees: 0 });
    }

    [Fact]
    public void Every_parameter_kind_round_trips()
    {
        foreach ((string value, string unit) in new[] { ("15", "\"mm\""), ("30", "\"deg\""), ("1.5", "null"), ("\"Galvanised\"", "null") })
        {
            Profile once = Ok(ProfileJson.Read(WithParameter(value, unit)));
            Profile twice = Ok(ProfileJson.Read(ProfileJson.Write(once)));
            Assert.Equal(once.Instruments[0].Parts[1].Parameters.Single().Value, twice.Instruments[0].Parts[1].Parameters.Single().Value);
        }
    }

    [Fact]
    public void Every_problem_is_listed_at_once()
    {
        const string json = """
            {
              "schemaVersion": 1, "name": "Broken", "colour": "red",
              "instruments": [
                { "id": "pt", "tag": "PT", "name": "Pressure transmitter", "inclinationDeg": 120,
                  "takeoff": { "pipeType": "Tap", "sizeMm": 15 }, "parts": [ { "familyType": "NoColon" } ] },
                { "id": "pt", "tag": "PI", "name": "Manometer", "inclinationDeg": 90,
                  "takeoff": { "pipeType": "Tap", "sizeMm": 15 }, "parts": [ { "familyType": "A: B" } ] }
              ],
              "groups": [
                { "id": "g1", "tag": "X", "name": "Spiral", "layout": { "kind": "spiral" },
                  "members": [ { "instrument": "pt" }, { "instrument": "pt" } ] },
                { "id": "g2", "tag": "ROW", "name": "Row", "layout": { "kind": "row" },
                  "members": [ { "instrument": "pt", "spacingMm": 100 }, { "instrument": "gone", "spacingMm": 100 } ] }
              ]
            }
            """;
        InstrumentsError error = Fails(ProfileJson.Read(json));
        Assert.Equal(ErrorKind.Validation, error.Kind);
        string all = string.Join("\n", error.Details);
        Assert.Contains("Profile: unknown property 'colour'.", all);
        Assert.Contains("Instrument 1 'pt': Inclination must be from 10° to 90°", all);
        Assert.Contains("Instrument 1 'pt', part 1: Family type 'NoColon' must look like 'Family: Type'.", all);
        Assert.Contains("Instrument 2 'pt': id 'pt' is already used by Instrument 1 'pt'.", all);
        Assert.Contains("Group 1 'g1': layout kind 'spiral' is not known", all);
        Assert.Contains("Group 2 'g2', member 1: the first member sits at the pick, so it takes no spacingMm.", all);
        Assert.Contains("Group 2 'g2', member 2: instrument 'gone' is not in this profile.", all);
        Assert.Equal(7, error.Details.Count);
    }

    [Fact]
    public void A_broken_instrument_is_not_reported_again_by_its_groups()
    {
        string json = SpecSample.Replace("\"familyType\": \"Sitrans_TS500: Standard\", \"rollDeg\": 90", "\"familyType\": \"oops\"");
        InstrumentsError error = Fails(ProfileJson.Read(json));
        Assert.Single(error.Details);
        Assert.StartsWith("Instrument 3 'tt45', part 2:", error.Details[0]);
    }

    [Fact]
    public void Newer_schema_asks_for_an_update() =>
        Assert.Contains("newer Instruments (schema 2)",
            Fails(ProfileJson.Read(SpecSample.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 2"))).Message);

    [Fact]
    public void Syntax_error_is_one_validation_error() =>
        Assert.Equal("json.syntax", Fails(ProfileJson.Read("{ \"schemaVersion\": 1, ")).Code);

    [Fact]
    public void A_number_written_as_text_is_one_problem_among_the_others()
    {
        string json = SpecSample
            .Replace("\"inclinationDeg\": 45", "\"inclinationDeg\": \"45\"")
            .Replace("\"spacingMm\": 150", "\"spacingMm\": \"150\"");
        InstrumentsError error = Fails(ProfileJson.Read(json));
        Assert.Equal("profile.invalid", error.Code);
        Assert.Equal(2, error.Details.Count);
        Assert.Contains("Instrument 3 'tt45': inclinationDeg must be a number, not \"45\".", error.Details);
        Assert.Contains("Group 2 'row', member 2: spacingMm must be a number, not \"150\".", error.Details);
    }

    [Theory]
    [InlineData("\"one\"", "schemaVersion \"one\" is not valid; use 1.")]
    [InlineData("1.5", "schemaVersion 1.5 is not valid; use 1.")]
    [InlineData("0", "schemaVersion 0 is not valid; use 1.")]
    [InlineData("null", "schemaVersion is missing.")]
    public void SchemaVersion_must_be_the_whole_number_1(string raw, string expected) =>
        Assert.Equal($"Profile: {expected}",
            Fails(ProfileJson.Read(SpecSample.Replace("\"schemaVersion\": 1", $"\"schemaVersion\": {raw}"))).Details.Single());

    [Fact]
    public void A_wrong_shape_is_one_problem_with_its_line_and_no_type_names()
    {
        InstrumentsError error = Fails(ProfileJson.Read(SpecSample.Replace("\"name\": \"NN 2022\"", "\"name\": 2022")));
        Assert.Equal("json.shape", error.Code);
        string detail = error.Details.Single();
        Assert.StartsWith("Line 3, $.name:", detail);
        Assert.DoesNotContain("System.", detail);
    }

    [Fact]
    public void Broken_json_names_its_line()
    {
        InstrumentsError error = Fails(ProfileJson.Read("{\n  \"schemaVersion\": 1\n  \"name\": \"x\"\n}"));
        Assert.Equal("json.syntax", error.Code);
        Assert.StartsWith("Line 3:", error.Details.Single());
    }

    [Fact]
    public void Null_entries_are_problems_not_crashes()
    {
        string json = SpecSample
            .Replace("\"instruments\": [", "\"instruments\": [ null,")
            .Replace("\"parts\": [ { \"familyType\": \"DN15-SM-EL_2022: DN15-SM-EL_2022\" },", "\"parts\": [ null, { \"familyType\": \"DN15-SM-EL_2022: DN15-SM-EL_2022\" },")
            .Replace("\"parameters\": [ {", "\"parameters\": [ null, {")
            .Replace("{ \"instrument\": \"pt\", \"spacingMm\": 150, \"angleDeg\": 0 } ]", "{ \"instrument\": \"pt\", \"spacingMm\": 150, \"angleDeg\": 0 }, null ]")
            .Replace("\"groups\": [", "\"groups\": [ null,");
        InstrumentsError error = Fails(ProfileJson.Read(json));
        Assert.Equal(
        [
            "Instrument 1: the entry is empty (null).",
            "Instrument 2 'pt', part 1: the entry is empty (null).",
            "Instrument 2 'pt', part 3, parameter 1: the entry is empty (null).",
            "Group 1: the entry is empty (null).",
            "Group 3 'row', member 3: the entry is empty (null).",
        ], error.Details);
    }

    [Fact]
    public void A_non_finite_number_from_the_editor_is_a_problem()
    {
        ProfileDto dto = ProfileDtoMapper.ToDto(Ok(ProfileJson.Read(SpecSample)));
        InstrumentDto first = dto.Instruments![0]!;
        ProfileDto broken = new()
        {
            SchemaVersion = dto.SchemaVersion, Name = dto.Name, Groups = dto.Groups,
            Instruments = [new InstrumentDto
            {
                Id = first.Id, Tag = first.Tag, Name = first.Name, Takeoff = first.Takeoff, Parts = first.Parts,
                InclinationDeg = JsonValues.Number(double.NaN),
            }, .. dto.Instruments.Skip(1)],
        };
        Assert.Equal("Instrument 1 'pt': inclinationDeg must be a number, not \"NaN\".", Fails(ProfileFactory.Create(broken)).Details.Single());
    }

    [Theory]
    [InlineData("15", "\"mm\"", "LengthMm")]
    [InlineData("30", "\"deg\"", "AngleDeg")]
    [InlineData("1", "null", "Number")]
    [InlineData("\"Galvanised\"", "null", "Text")]
    public void Parameter_value_kind_comes_from_unit_and_json_type(string value, string unit, string expectedCase)
    {
        Profile profile = Ok(ProfileJson.Read(WithParameter(value, unit)));
        string actualCase = profile.Instruments[0].Parts[1].Parameters.Single().Value switch
        {
            LengthMm => nameof(LengthMm),
            AngleDeg => nameof(AngleDeg),
            Number => nameof(Number),
            Text => nameof(Text),
        };
        Assert.Equal(expectedCase, actualCase);
    }

    [Theory]
    [InlineData("15", "\"inch\"", "unit 'inch' is not known")]
    [InlineData("\"15\"", "\"mm\"", "value must be a number, not \"15\".")]
    [InlineData("1e400", "\"mm\"", "value must be a number, not 1e400.")]
    [InlineData("true", "null", "value must be a number or a text, not true.")]
    [InlineData("15", "\"\"", "unit '' is not known")]
    [InlineData("15", "\"MM\"", "unit 'MM' is not known")]
    [InlineData("15", "\" mm\"", "unit ' mm' is not known")]
    public void Bad_parameter_values_are_explained(string value, string unit, string expected) =>
        Assert.Contains(expected, Fails(ProfileJson.Read(WithParameter(value, unit))).Details.Single());

    private static string WithParameter(string value, string unit) =>
        SpecSample.Replace("{ \"name\": \"connection_diameter1\", \"value\": 15, \"unit\": \"mm\" }",
            $"{{ \"name\": \"connection_diameter1\", \"value\": {value}, \"unit\": {unit} }}");
}
