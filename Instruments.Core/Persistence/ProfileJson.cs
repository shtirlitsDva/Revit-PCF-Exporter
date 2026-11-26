using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;

namespace Norsyn.Instruments.Persistence;

/// <summary>Reads and writes profile files (System.Text.Json behind the DTO layer). Never throws for a bad file.</summary>
public static class ProfileJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // Keeps æ ø å ° readable in the file (pipe types like "Stålrør, sømløse sockolet").
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static Result<Profile, InstrumentsError> Read(string json) => ReadDto(json).Bind(ProfileFactory.Create);

    /// <summary>
    /// Edge over System.Text.Json. Numbers are raw JSON in the DTO, so a wrong number ("15" for 15) is a problem the
    /// factory lists with the others. What is left here: broken JSON (json.syntax) and a value of the wrong shape where
    /// the DTO has a text or a list (json.shape). Each is one problem with its line, never a .NET type name.
    /// </summary>
    public static Result<ProfileDto, InstrumentsError> ReadDto(string json)
    {
        try
        {
            using JsonDocument _ = JsonDocument.Parse(json, DocumentOptions);
        }
        catch (JsonException ex)
        {
            return InstrumentsError.Validation("json.syntax", "The profile file is not valid JSON.",
                [$"Line {Line(ex)}: the JSON is broken there (a missing comma, quote or bracket)."]);
        }
        try
        {
            return JsonSerializer.Deserialize<ProfileDto>(json, Options) is { } dto
                ? dto
                : InstrumentsError.Validation("json.empty", "The profile file is empty (it holds JSON null).");
        }
        catch (JsonException ex)
        {
            return InstrumentsError.Validation("json.shape", "The profile file does not have the profile shape.",
                [$"Line {Line(ex)}, {ex.Path ?? "$"}: the value has the wrong kind (a text, list or object is expected there)."]);
        }
    }

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>1-based line of a JSON error.</summary>
    private static long Line(JsonException ex) => (ex.LineNumber ?? 0) + 1;

    public static string Write(Profile profile) => WriteDto(ProfileDtoMapper.ToDto(profile));

    public static string WriteDto(ProfileDto dto) => JsonSerializer.Serialize(dto, Options);
}

/// <summary>Domain → file shape. Leaves out defaults (Roll 0, no parameters) to keep files short.</summary>
public static class ProfileDtoMapper
{
    public static ProfileDto ToDto(Profile profile) => new()
    {
        SchemaVersion = JsonValues.Number(ProfileFactory.SchemaVersion),
        Name = profile.Name.Value,
        Instruments = [.. profile.Instruments.Select(ToDto)],
        Groups = [.. profile.Groups.Select(ToDto)],
    };

    public static InstrumentDto ToDto(Instrument instrument) => new()
    {
        Id = instrument.Id.Value,
        Tag = instrument.Tag.Value,
        Name = instrument.Name.Value,
        InclinationDeg = JsonValues.Number(instrument.Inclination.Degrees),
        Takeoff = new TakeoffDto { PipeType = instrument.Takeoff.PipeType.Value, SizeMm = JsonValues.Number(instrument.Takeoff.Size.Value) },
        Parts = [.. instrument.Parts.Select(ToDto)],
    };

    public static PartDto ToDto(Part part) => new()
    {
        FamilyType = part.FamilyType.Value,
        RollDeg = part.Roll == Angle.Zero ? null : JsonValues.Number(part.Roll.Degrees),
        Parameters = part.Parameters.Count == 0 ? null : [.. part.Parameters.Select(ToDto)],
    };

    public static ParameterDto ToDto(ParameterOverride parameter) => parameter.Value switch
    {
        LengthMm v => new ParameterDto { Name = parameter.Name.Value, Value = JsonValues.Number(v.Value), Unit = ParameterUnits.Millimetres },
        AngleDeg v => new ParameterDto { Name = parameter.Name.Value, Value = JsonValues.Number(v.Value), Unit = ParameterUnits.Degrees },
        Number v => new ParameterDto { Name = parameter.Name.Value, Value = JsonValues.Number(v.Value) },
        Text v => new ParameterDto { Name = parameter.Name.Value, Value = JsonSerializer.SerializeToElement(v.Value) },
    };

    public static GroupDto ToDto(InstrumentGroup group) => new()
    {
        Id = group.Id.Value,
        Tag = group.Tag.Value,
        Name = group.Name.Value,
        Layout = new LayoutDto
        {
            Kind = group.Layout switch
            {
                RowLayout => ProfileFactory.RowKind,
                HedgehogLayout => ProfileFactory.HedgehogKind,
            },
        },
        Members = group.Layout switch
        {
            RowLayout row =>
            [
                new MemberDto { Instrument = row.Lead.Instrument.Value, AngleDeg = JsonValues.Number(row.Lead.AngleOffset.Degrees) },
                .. row.Followers.Select(f => new MemberDto
                {
                    Instrument = f.Instrument.Value, SpacingMm = JsonValues.Number(f.Spacing.Value), AngleDeg = JsonValues.Number(f.AngleOffset.Degrees),
                }),
            ],
            HedgehogLayout hedgehog =>
            [
                .. hedgehog.Members.Select(m => new MemberDto { Instrument = m.Instrument.Value, AngleDeg = JsonValues.Number(m.Angle.Degrees) }),
            ],
        },
    };
}
