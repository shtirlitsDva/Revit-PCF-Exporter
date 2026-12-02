using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Persistence;
using static Norsyn.Instruments.Tests.TestHelpers;

namespace Norsyn.Instruments.Tests.Persistence;

/// <summary>The profile file rules of SPEC.md (implementation-choices) that the larger samples don't reach.</summary>
public sealed class ProfileRulesTests
{
    private static string Ins(string id, string name = "", string tag = "PT", string size = "15", string parts = """[ { "familyType": "A: B" } ]""",
        string takeoffExtra = "") =>
        $$"""
        { "id": "{{id}}", "tag": "{{tag}}", "name": "{{(name.Length > 0 ? name : "Instrument " + id)}}", "inclinationDeg": 90,
          "takeoff": { "pipeType": "Tap", "sizeMm": {{size}}{{takeoffExtra}} }, "parts": {{parts}} }
        """;

    private static string Row(string id, string members, string layoutExtra = "") =>
        $$"""{ "id": "{{id}}", "tag": "ROW", "name": "Row {{id}}", "layout": { "kind": "row"{{layoutExtra}} }, "members": {{members}} }""";

    private static string Hedgehog(string id, string members) =>
        $$"""{ "id": "{{id}}", "tag": "HH", "name": "Hedgehog {{id}}", "layout": { "kind": "hedgehog" }, "members": {{members}} }""";

    private static string Profile(string instruments, string groups = "") =>
        $$"""{ "schemaVersion": 1, "name": "Rules", "instruments": [ {{instruments}} ], "groups": [ {{groups}} ] }""";

    private static IReadOnlyList<string> Problems(string json) => Fails(ProfileJson.Read(json)).Details;

    [Fact]
    public void Names_are_unique_per_kind_ignoring_case() =>
        Assert.Contains("Instrument 2 'b': name 'gauge' is already used by Instrument 1 'a'.",
            Problems(Profile(Ins("a", name: "Gauge") + "," + Ins("b", name: "gauge"))));

    [Fact]
    public void An_instrument_and_a_group_may_share_a_name_but_not_an_id()
    {
        IReadOnlyList<string> problems = Problems(Profile(Ins("x", name: "Same"),
            """{ "id": "x", "tag": "ROW", "name": "Same", "layout": { "kind": "row" }, "members": [ { "instrument": "x" }, { "instrument": "x", "spacingMm": 100 } ] }"""));
        Assert.Equal("Group 1 'x': id 'x' is already used by Instrument 1 'x'.", Assert.Single(problems));
    }

    [Fact]
    public void A_group_needs_two_members() =>
        Assert.Contains("Group 1 'g': needs at least 2 members.",
            Problems(Profile(Ins("a"), Row("g", """[ { "instrument": "a" } ]"""))));

    [Fact]
    public void An_instrument_needs_a_part() =>
        Assert.Equal("Instrument 1 'a': needs at least one part after the takeoff.",
            Assert.Single(Problems(Profile(Ins("a", parts: "[]")))));

    [Fact]
    public void A_row_follower_needs_its_spacing() =>
        Assert.Equal("Group 1 'g', member 2: spacingMm is missing.",
            Assert.Single(Problems(Profile(Ins("a"), Row("g", """[ { "instrument": "a" }, { "instrument": "a" } ]""")))));

    [Fact]
    public void A_hedgehog_member_needs_an_angle_and_takes_no_spacing()
    {
        IReadOnlyList<string> problems = Problems(Profile(Ins("a"),
            Hedgehog("h", """[ { "instrument": "a", "angleDeg": 0, "spacingMm": 100 }, { "instrument": "a" } ]""")));
        Assert.Contains("Group 1 'h', member 1: hedgehog members take no spacingMm; their axes all meet in one point.", problems);
        Assert.Contains("Group 1 'h', member 2: angleDeg is missing.", problems);
        Assert.Equal(2, problems.Count);
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("0.5", true)]
    [InlineData("2000", true)]
    [InlineData("2000.1", false)]
    public void Takeoff_size_is_above_0_and_at_most_2000_mm(string size, bool valid) =>
        Assert.Equal(valid, ProfileJson.Read(Profile(Ins("a", size: size))).IsSuccess);

    [Theory]
    [InlineData("0", false)]
    [InlineData("10000", true)]
    [InlineData("10000.1", false)]
    public void Row_spacing_is_above_0_and_at_most_10000_mm(string spacing, bool valid) =>
        Assert.Equal(valid, ProfileJson.Read(Profile(Ins("a"),
            Row("g", $$"""[ { "instrument": "a" }, { "instrument": "a", "spacingMm": {{spacing}} } ]"""))).IsSuccess);

    [Theory]
    [InlineData("ABCDEFGH", true)]
    [InlineData("ABCDEFGHI", false)]
    [InlineData("P T", false)]
    public void Tags_are_1_to_8_characters_without_spaces(string tag, bool valid) =>
        Assert.Equal(valid, ProfileJson.Read(Profile(Ins("a", tag: tag))).IsSuccess);

    [Fact]
    public void Absent_instruments_and_groups_load_as_empty()
    {
        Profile profile = Ok(ProfileJson.Read("""{ "schemaVersion": 1, "name": "Empty" }"""));
        Assert.Empty(profile.Instruments);
        Assert.Empty(profile.Groups);
    }

    [Fact]
    public void Json_null_is_one_empty_file_error() =>
        Assert.Equal("json.empty", Fails(ProfileJson.Read("null")).Code);

    [Fact]
    public void Unknown_properties_are_reported_in_nested_objects()
    {
        IReadOnlyList<string> problems = Problems(Profile(Ins("a", takeoffExtra: """, "sise": 1"""),
            Row("g", """[ { "instrument": "a", "angel": 5 }, { "instrument": "a", "spacingMm": 100 } ]""", layoutExtra: """, "gap": 1""")));
        Assert.Contains(problems, p => p.Contains("unknown property 'sise'"));
        Assert.Contains(problems, p => p.Contains("unknown property 'gap'"));
        Assert.Contains(problems, p => p.Contains("unknown property 'angel'"));
    }

    [Theory]
    [InlineData("2")]
    [InlineData("2.0")]
    [InlineData("3000000000")]
    public void A_newer_schema_stops_with_one_error_and_no_typo_reports(string version)
    {
        string json = $$"""{ "schemaVersion": {{version}}, "name": "Future", "newThing": true }""";
        InstrumentsError error = Fails(ProfileJson.Read(json));
        Assert.Equal("schema.newer", error.Code);
        Assert.Contains($"newer Instruments (schema {version})", error.Message);
        Assert.Empty(error.Details);
    }

    [Fact]
    public void SchemaVersion_1_0_is_the_whole_number_1() =>
        Assert.True(ProfileJson.Read("""{ "schemaVersion": 1.0, "name": "One" }""").IsSuccess);

    [Fact]
    public void Writing_leaves_out_empty_parameters_and_roll_0()
    {
        string written = ProfileJson.Write(Ok(ProfileJson.Read(Profile(Ins("a")))));
        Assert.DoesNotContain("parameters", written);
        Assert.DoesNotContain("rollDeg", written);
    }
}
