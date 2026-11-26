using System.Text.Json;
using System.Text.Json.Serialization;

namespace Norsyn.Instruments.Persistence;

// The profile file exactly as written on disk (spec, profile-file), and the editor's unvalidated working copy.
// The ONLY place in the add-in where null is allowed: a missing field is null here, and ProfileFactory turns every
// null into a named problem (a null list entry too). Unknown properties land in Unknown so typos are reported, not
// silently ignored. Numbers are kept as raw JSON so a wrong kind of value ("15" for 15) is one problem among the others
// instead of stopping the whole read; build them with JsonValues.Number.

public sealed class ProfileDto
{
    public JsonElement? SchemaVersion { get; init; }
    public string? Name { get; init; }
    public List<InstrumentDto?>? Instruments { get; init; }
    public List<GroupDto?>? Groups { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }
}

public sealed class InstrumentDto
{
    public string? Id { get; init; }
    public string? Tag { get; init; }
    public string? Name { get; init; }
    public JsonElement? InclinationDeg { get; init; }
    public TakeoffDto? Takeoff { get; init; }
    public List<PartDto?>? Parts { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }
}

public sealed class TakeoffDto
{
    public string? PipeType { get; init; }
    public JsonElement? SizeMm { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }
}

public sealed class PartDto
{
    public string? FamilyType { get; init; }
    public JsonElement? RollDeg { get; init; }
    public List<ParameterDto?>? Parameters { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }
}

public sealed class ParameterDto
{
    public string? Name { get; init; }

    /// <summary>A JSON number or string; which one decides the value kind together with <see cref="Unit"/>.</summary>
    public JsonElement? Value { get; init; }

    /// <summary>"mm", "deg", or absent.</summary>
    public string? Unit { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }
}

public sealed class GroupDto
{
    public string? Id { get; init; }
    public string? Tag { get; init; }
    public string? Name { get; init; }
    public LayoutDto? Layout { get; init; }
    public List<MemberDto?>? Members { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }
}

public sealed class LayoutDto
{
    /// <summary>"row" or "hedgehog".</summary>
    public string? Kind { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }
}

public sealed class MemberDto
{
    public string? Instrument { get; init; }

    /// <summary>Row: the member's angle offset (optional, 0). Hedgehog: its angle around the pipe (required).</summary>
    public JsonElement? AngleDeg { get; init; }

    /// <summary>Row followers only: centre-to-centre distance from the previous member's takeoff, mm.</summary>
    public JsonElement? SpacingMm { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }
}

/// <summary>Raw JSON numbers for the DTO's number fields.</summary>
public static class JsonValues
{
    /// <summary>
    /// A JSON number. JSON has no NaN or infinity, so a non-finite value (e.g. typed into the editor) becomes its text,
    /// which <see cref="ProfileFactory"/> reports as "must be a number" instead of the serializer throwing.
    /// </summary>
    public static JsonElement Number(double value) => double.IsFinite(value)
        ? JsonSerializer.SerializeToElement(value)
        : JsonSerializer.SerializeToElement(value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public static JsonElement? Number(double? value) => value is { } v ? Number(v) : null;
}
