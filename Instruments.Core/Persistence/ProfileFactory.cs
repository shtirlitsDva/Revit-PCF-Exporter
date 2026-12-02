using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;

namespace Norsyn.Instruments.Persistence;

/// <summary>
/// The only way to make a <see cref="Profile"/>: validates an unvalidated <see cref="ProfileDto"/> (read from a file or
/// built by the editor) and reports EVERY problem at once, each prefixed with where it is (spec, profile-file).
/// Rules that need the Revit model (a missing family, a one-connector part that is not last) are NOT here: a profile
/// must open in any model. They live in <see cref="Application.ModelCheck"/>.
/// </summary>
public static class ProfileFactory
{
    public const int SchemaVersion = 1;

    public const string RowKind = "row";
    public const string HedgehogKind = "hedgehog";

    public const int MinGroupMembers = 2;

    public static Result<Profile, InstrumentsError> Create(ProfileDto dto)
    {
        // A newer file is not a broken file: its new properties would read as typos, so stop with one clear error.
        if (NewerSchema(dto.SchemaVersion) is { HasValue: true } newer)
            return InstrumentsError.Validation("schema.newer",
                $"Profile '{dto.Name ?? "(no name)"}' was written by a newer Instruments (schema {newer.Value}); this version reads schema {SchemaVersion}. Update the add-in.");

        var p = new Problems();
        const string here = "Profile";
        p.Unknown(here, dto.Unknown);
        CheckSchemaVersion(p, here, dto.SchemaVersion);
        Maybe<ProfileName> name = p.Text(here, "name", dto.Name, ProfileName.Create);

        List<InstrumentDto?> instrumentDtos = dto.Instruments ?? [];
        List<GroupDto?> groupDtos = dto.Groups ?? [];

        // Ids the file declares, also by instruments with other problems, so one broken instrument is reported once
        // and not again by every group that uses it.
        HashSet<string> declared = instrumentDtos.Select(i => i?.Id).OfType<string>().ToHashSet(StringComparer.Ordinal);

        List<Maybe<Instrument>> instruments = [.. instrumentDtos.Select((d, i) => p.Entry("Instrument", i, d, x => Instrument(p, x, i)))];
        List<Maybe<InstrumentGroup>> groups = [.. groupDtos.Select((d, i) => p.Entry("Group", i, d, x => Group(p, x, i, declared)))];
        CheckUnique(p, instrumentDtos, groupDtos);

        // Every None above added a problem, so no problems means every value is there.
        return p.Count > 0
            ? InstrumentsError.Validation("profile.invalid",
                $"Profile '{dto.Name ?? "(no name)"}' has {p.Count} problem{(p.Count == 1 ? "" : "s")}.", p.Items)
            : new Profile(name.Value, [.. instruments.Select(m => m.Value)], [.. groups.Select(m => m.Value)]);
    }

    /// <summary>The raw text of a schemaVersion above the one this version reads (2, 2.0, 3000000000), if it is one.</summary>
    private static Maybe<string> NewerSchema(JsonElement? raw) =>
        Problems.IsPresent(raw) && raw.Value.ValueKind == JsonValueKind.Number && raw.Value.TryGetDouble(out double version)
            && double.IsFinite(version) && version == Math.Floor(version) && version > SchemaVersion // 1.5 is no version
            ? raw.Value.GetRawText()
            : Maybe<string>.None;

    /// <summary>schemaVersion must be the whole number 1 (1 or 1.0). Newer versions never get here (<see cref="NewerSchema"/>).</summary>
    private static void CheckSchemaVersion(Problems p, string where, JsonElement? raw)
    {
        if (!Problems.IsPresent(raw))
            p.Add(where, "schemaVersion is missing.");
        else if (raw.Value.ValueKind != JsonValueKind.Number || !raw.Value.TryGetDouble(out double version) || version != SchemaVersion)
            p.Add(where, $"schemaVersion {raw.Value.GetRawText()} is not valid; use {SchemaVersion}.");
    }

    private static Maybe<Instrument> Instrument(Problems p, InstrumentDto dto, int index)
    {
        string where = Problems.Where("Instrument", index, dto.Id);
        p.Unknown(where, dto.Unknown);
        Maybe<InstrumentId> id = p.Text(where, "id", dto.Id, InstrumentId.Create);
        Maybe<Tag> tag = p.Text(where, "tag", dto.Tag, Tag.Create);
        Maybe<DisplayName> name = p.Text(where, "name", dto.Name, DisplayName.Create);
        Maybe<Inclination> inclination = p.Number(where, "inclinationDeg", dto.InclinationDeg, Inclination.Create);
        Maybe<Takeoff> takeoff = dto.Takeoff is { } t ? Takeoff(p, where, t) : p.Missing<Takeoff>(where, "takeoff");
        Maybe<IReadOnlyList<Part>> parts = Parts(p, where, dto.Parts ?? []);

        return id.HasValue && tag.HasValue && name.HasValue && inclination.HasValue && takeoff.HasValue && parts.HasValue
            ? new Instrument(id.Value, tag.Value, name.Value, inclination.Value, takeoff.Value, parts.Value)
            : Maybe<Instrument>.None;
    }

    private static Maybe<Takeoff> Takeoff(Problems p, string instrumentWhere, TakeoffDto dto)
    {
        string where = instrumentWhere + ", takeoff";
        p.Unknown(where, dto.Unknown);
        Maybe<PipeTypeName> pipeType = p.Text(where, "pipeType", dto.PipeType, PipeTypeName.Create);
        Maybe<NominalSizeMm> size = p.Number(where, "sizeMm", dto.SizeMm, NominalSizeMm.Create);
        return pipeType.HasValue && size.HasValue ? new Takeoff(pipeType.Value, size.Value) : Maybe<Takeoff>.None;
    }

    private static Maybe<IReadOnlyList<Part>> Parts(Problems p, string instrumentWhere, List<PartDto?> dtos)
    {
        if (dtos.Count == 0)
        {
            p.Add(instrumentWhere, "needs at least one part after the takeoff.");
            return Maybe<IReadOnlyList<Part>>.None;
        }
        List<Maybe<Part>> parts = [.. dtos.Select((d, j) => p.Entry($"{instrumentWhere}, part", j, d, x => Part(p, $"{instrumentWhere}, part {j + 1}", x)))];
        return parts.All(m => m.HasValue) ? parts.Select(m => m.Value).ToList() : Maybe<IReadOnlyList<Part>>.None;
    }

    private static Maybe<Part> Part(Problems p, string where, PartDto dto)
    {
        p.Unknown(where, dto.Unknown);
        Maybe<FamilyTypeName> familyType = p.Text(where, "familyType", dto.FamilyType, FamilyTypeName.Create);
        Maybe<Angle> roll = p.OptionalNumber(where, "rollDeg", dto.RollDeg, d => Angle.Create(d, "rollDeg"), Angle.Zero);
        List<ParameterDto?> parameterDtos = dto.Parameters ?? [];
        List<Maybe<ParameterOverride>> parameters =
            [.. parameterDtos.Select((d, k) => p.Entry($"{where}, parameter", k, d, x => Parameter(p, Problems.Where($"{where}, parameter", k, x.Name), x)))];

        foreach (IGrouping<string, string> duplicate in parameterDtos
                     .Select(d => d?.Name?.Trim()).OfType<string>()
                     .GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            p.Add(where, $"parameter '{duplicate.Key}' is set more than once.");

        return familyType.HasValue && roll.HasValue && parameters.All(m => m.HasValue)
            ? new Part(familyType.Value, roll.Value, [.. parameters.Select(m => m.Value)])
            : Maybe<Part>.None;
    }

    private static Maybe<ParameterOverride> Parameter(Problems p, string where, ParameterDto dto)
    {
        p.Unknown(where, dto.Unknown);
        Maybe<ParameterName> name = p.Text(where, "name", dto.Name, ParameterName.Create);
        Maybe<ParameterValue> value = ParameterValueOf(p, where, dto);
        return name.HasValue && value.HasValue ? new ParameterOverride(name.Value, value.Value) : Maybe<ParameterOverride>.None;
    }

    /// <summary>The value kind (spec, parameter units): the unit exactly as written, and whether the value is a number or a text.</summary>
    private static Maybe<ParameterValue> ParameterValueOf(Problems p, string where, ParameterDto dto)
    {
        if (!Problems.IsPresent(dto.Value))
            return p.Missing<ParameterValue>(where, "value");
        JsonElement value = dto.Value.Value;

        switch (dto.Unit, value.ValueKind)
        {
            case (null, JsonValueKind.String):
                return (ParameterValue)new Text(value.GetString() ?? "");
            case (null, JsonValueKind.Number):
                return p.Number(where, "value", value, v => Result.Success<ParameterValue, InstrumentsError>(new Number(v)));
            case (null, _):
                p.Add(where, $"value must be a number or a text, not {value.GetRawText()}.");
                return Maybe<ParameterValue>.None;
            case (ParameterUnits.Millimetres, _):
                return p.Number(where, "value", value, v => Result.Success<ParameterValue, InstrumentsError>(new LengthMm(v)));
            case (ParameterUnits.Degrees, _):
                return p.Number(where, "value", value, v => Result.Success<ParameterValue, InstrumentsError>(new AngleDeg(v)));
            default:
                p.Add(where, $"unit '{dto.Unit}' is not known; use \"{ParameterUnits.Millimetres}\", \"{ParameterUnits.Degrees}\" or leave the unit out.");
                return Maybe<ParameterValue>.None;
        }
    }

    private static Maybe<InstrumentGroup> Group(Problems p, GroupDto dto, int index, HashSet<string> declared)
    {
        string where = Problems.Where("Group", index, dto.Id);
        p.Unknown(where, dto.Unknown);
        Maybe<GroupId> id = p.Text(where, "id", dto.Id, GroupId.Create);
        Maybe<Tag> tag = p.Text(where, "tag", dto.Tag, Tag.Create);
        Maybe<DisplayName> name = p.Text(where, "name", dto.Name, DisplayName.Create);

        List<MemberDto?> memberDtos = dto.Members ?? [];
        if (memberDtos.Count < MinGroupMembers)
            p.Add(where, $"needs at least {MinGroupMembers} members.");
        // A null entry is reported here, once; the layouts below skip it.
        List<Maybe<MemberDto>> members = [.. memberDtos.Select((m, k) => p.Entry($"{where}, member", k, m, x => Maybe.From(x)))];
        List<Maybe<InstrumentId>> instruments =
            [.. members.Select((m, k) => m.Bind(x => MemberInstrument(p, $"{where}, member {k + 1}", x, declared)))];

        Maybe<GroupLayout> layout = Kind(p, where, dto.Layout) switch
        {
            { HasValue: true, Value: RowKind } => Row(p, where, members, instruments),
            { HasValue: true, Value: HedgehogKind } => Hedgehog(p, where, members, instruments),
            _ => Maybe<GroupLayout>.None,
        };

        return id.HasValue && tag.HasValue && name.HasValue && layout.HasValue && members.Count >= MinGroupMembers
            ? new InstrumentGroup(id.Value, tag.Value, name.Value, layout.Value)
            : Maybe<InstrumentGroup>.None;
    }

    private static Maybe<string> Kind(Problems p, string where, LayoutDto? dto)
    {
        if (dto is null)
            return p.Missing<string>(where, "layout");
        p.Unknown(where + ", layout", dto.Unknown);
        if (dto.Kind is null)
            return p.Missing<string>(where, "layout kind");
        if (dto.Kind is RowKind or HedgehogKind)
            return dto.Kind;
        p.Add(where, $"layout kind '{dto.Kind}' is not known; use \"{RowKind}\" or \"{HedgehogKind}\".");
        return Maybe<string>.None;
    }

    private static Maybe<InstrumentId> MemberInstrument(Problems p, string where, MemberDto dto, HashSet<string> declared)
    {
        p.Unknown(where, dto.Unknown);
        Maybe<InstrumentId> id = p.Text(where, "instrument", dto.Instrument, InstrumentId.Create);
        if (id.HasValue && !declared.Contains(id.Value.Value))
        {
            p.Add(where, $"instrument '{id.Value}' is not in this profile.");
            return Maybe<InstrumentId>.None;
        }
        return id;
    }

    private static Maybe<GroupLayout> Row(Problems p, string where, List<Maybe<MemberDto>> members, List<Maybe<InstrumentId>> instruments)
    {
        if (members.Count == 0)
            return Maybe<GroupLayout>.None;

        Maybe<RowLead> lead = members[0].Bind(m => Lead(p, $"{where}, member 1", m, instruments[0]));
        var followers = new List<Maybe<RowFollower>>();
        for (int k = 1; k < members.Count; k++)
        {
            int at = k;
            followers.Add(members[k].Bind(m => Follower(p, $"{where}, member {at + 1}", m, instruments[at])));
        }

        return lead.HasValue && followers.All(f => f.HasValue)
            ? (GroupLayout)new RowLayout(lead.Value, [.. followers.Select(f => f.Value)])
            : Maybe<GroupLayout>.None;
    }

    private static Maybe<RowLead> Lead(Problems p, string where, MemberDto dto, Maybe<InstrumentId> instrument)
    {
        bool hasSpacing = Problems.IsPresent(dto.SpacingMm);
        if (hasSpacing)
            p.Add(where, "the first member sits at the pick, so it takes no spacingMm.");
        Maybe<Angle> angle = OptionalAngle(p, where, dto.AngleDeg);
        return instrument.HasValue && angle.HasValue && !hasSpacing
            ? new RowLead(instrument.Value, angle.Value)
            : Maybe<RowLead>.None;
    }

    private static Maybe<RowFollower> Follower(Problems p, string where, MemberDto dto, Maybe<InstrumentId> instrument)
    {
        Maybe<SpacingMm> spacing = p.Number(where, "spacingMm", dto.SpacingMm, SpacingMm.Create);
        Maybe<Angle> angle = OptionalAngle(p, where, dto.AngleDeg);
        return instrument.HasValue && spacing.HasValue && angle.HasValue
            ? new RowFollower(instrument.Value, spacing.Value, angle.Value)
            : Maybe<RowFollower>.None;
    }

    private static Maybe<GroupLayout> Hedgehog(Problems p, string where, List<Maybe<MemberDto>> members, List<Maybe<InstrumentId>> instruments)
    {
        List<Maybe<HedgehogMember>> result =
            [.. members.Select((m, k) => m.Bind(x => Spoke(p, $"{where}, member {k + 1}", x, instruments[k])))];
        return result.Count > 0 && result.All(m => m.HasValue)
            ? (GroupLayout)new HedgehogLayout([.. result.Select(m => m.Value)])
            : Maybe<GroupLayout>.None;
    }

    private static Maybe<HedgehogMember> Spoke(Problems p, string where, MemberDto dto, Maybe<InstrumentId> instrument)
    {
        bool hasSpacing = Problems.IsPresent(dto.SpacingMm);
        if (hasSpacing)
            p.Add(where, "hedgehog members take no spacingMm; their axes all meet in one point.");
        Maybe<Angle> angle = p.Number(where, "angleDeg", dto.AngleDeg, d => Angle.Create(d, "angleDeg"));
        return instrument.HasValue && angle.HasValue && !hasSpacing
            ? new HedgehogMember(instrument.Value, angle.Value)
            : Maybe<HedgehogMember>.None;
    }

    private static Maybe<Angle> OptionalAngle(Problems p, string where, JsonElement? degrees) =>
        p.OptionalNumber(where, "angleDeg", degrees, d => Angle.Create(d, "angleDeg"), Angle.Zero);

    private static void CheckUnique(Problems p, List<InstrumentDto?> instruments, List<GroupDto?> groups)
    {
        // Ids share one namespace across instruments and groups, so the panel and the editor can key on them.
        var firstUse = new Dictionary<string, string>(StringComparer.Ordinal);
        void Id(string? id, string where)
        {
            if (id is null) return;
            Maybe<string> first = firstUse.TryFind(id);
            if (first.HasValue)
                p.Add(where, $"id '{id}' is already used by {first.Value}.");
            else
                firstUse[id] = where;
        }
        for (int i = 0; i < instruments.Count; i++)
            if (instruments[i] is { } instrument) Id(instrument.Id, Problems.Where("Instrument", i, instrument.Id));
        for (int g = 0; g < groups.Count; g++)
            if (groups[g] is { } group) Id(group.Id, Problems.Where("Group", g, group.Id));

        UniqueNames(p, "Instrument", [.. instruments.Select(i => (i?.Id, i?.Name))]);
        UniqueNames(p, "Group", [.. groups.Select(g => (g?.Id, g?.Name))]);
    }

    private static void UniqueNames(Problems p, string kind, List<(string? Id, string? Name)> items)
    {
        var firstUse = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].Name?.Trim() is not { Length: > 0 } name) continue;
            string where = Problems.Where(kind, i, items[i].Id);
            Maybe<string> first = firstUse.TryFind(name);
            if (first.HasValue)
                p.Add(where, $"name '{name}' is already used by {first.Value}.");
            else
                firstUse[name] = where;
        }
    }
}

/// <summary>The unit strings of a parameter override in the profile file, matched exactly.</summary>
public static class ParameterUnits
{
    public const string Millimetres = "mm";
    public const string Degrees = "deg";
}

/// <summary>Collects problems with their location; turns failed values into None so validation can carry on.</summary>
internal sealed class Problems
{
    private readonly List<string> items = [];

    public IReadOnlyList<string> Items => items;

    public int Count => items.Count;

    /// <summary>"Instrument 2 'pt'", 1-based, with the id when the file has one.</summary>
    public static string Where(string kind, int index, string? id) =>
        id is { Length: > 0 } ? $"{kind} {index + 1} '{id}'" : $"{kind} {index + 1}";

    /// <summary>A JSON value that is there: neither left out nor written as null.</summary>
    public static bool IsPresent([NotNullWhen(true)] JsonElement? raw) =>
        raw is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined };

    public void Add(string where, string message) => items.Add($"{where}: {message}");

    /// <summary>One list entry: a null entry (e.g. a stray "null," in the file) is a problem, not a crash.</summary>
    public Maybe<T> Entry<TDto, T>(string kind, int index, TDto? dto, Func<TDto, Maybe<T>> read) where TDto : class
    {
        if (dto is not null)
            return read(dto);
        Add(Where(kind, index, null), "the entry is empty (null).");
        return Maybe<T>.None;
    }

    public Maybe<T> Missing<T>(string where, string field)
    {
        Add(where, $"{field} is missing.");
        return Maybe<T>.None;
    }

    public Maybe<T> Take<T>(string where, Result<T, InstrumentsError> result)
    {
        if (result.IsSuccess)
            return result.Value;
        Add(where, result.Error.Message);
        return Maybe<T>.None;
    }

    public Maybe<T> Text<T>(string where, string field, string? raw, Func<string, Result<T, InstrumentsError>> create) =>
        raw is null ? Missing<T>(where, field) : Take(where, create(raw));

    /// <summary>A required number: missing, not a finite JSON number, or out of range are each one problem.</summary>
    public Maybe<T> Number<T>(string where, string field, JsonElement? raw, Func<double, Result<T, InstrumentsError>> create)
    {
        if (!IsPresent(raw))
            return Missing<T>(where, field);
        if (raw.Value.ValueKind == JsonValueKind.Number && raw.Value.TryGetDouble(out double value) && double.IsFinite(value))
            return Take(where, create(value));
        Add(where, $"{field} must be a number, not {raw.Value.GetRawText()}.");
        return Maybe<T>.None;
    }

    /// <summary>An optional number: left out or null gives <paramref name="fallback"/>; otherwise as <see cref="Number{T}"/>.</summary>
    public Maybe<T> OptionalNumber<T>(string where, string field, JsonElement? raw, Func<double, Result<T, InstrumentsError>> create, T fallback) =>
        IsPresent(raw) ? Number(where, field, raw, create) : fallback;

    public void Unknown(string where, Dictionary<string, JsonElement>? unknown)
    {
        foreach (string key in unknown?.Keys ?? Enumerable.Empty<string>())
            Add(where, $"unknown property '{key}'.");
    }
}
