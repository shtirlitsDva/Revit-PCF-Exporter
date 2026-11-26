using System.Text.RegularExpressions;
using CSharpFunctionalExtensions;

namespace Norsyn.Instruments.Domain;

// Small validated text values. Each one can only be made through Create, so a value that exists is a valid one.
// Messages are whole sentences: the profile loader prefixes them with where the problem is.

/// <summary>Key of an instrument inside its profile (groups point at it). Lowercase letters, digits, '-' and '_'.</summary>
public sealed record InstrumentId
{
    private InstrumentId(string value) => Value = value;

    public string Value { get; }

    public static Result<InstrumentId, InstrumentsError> Create(string raw) =>
        Ids.Check(raw).Map(v => new InstrumentId(v));

    public override string ToString() => Value;
}

/// <summary>Key of a group inside its profile. Same rules as <see cref="InstrumentId"/>.</summary>
public sealed record GroupId
{
    private GroupId(string value) => Value = value;

    public string Value { get; }

    public static Result<GroupId, InstrumentsError> Create(string raw) =>
        Ids.Check(raw).Map(v => new GroupId(v));

    public override string ToString() => Value;
}

internal static partial class Ids
{
    // \z, not $: $ also matches before a final line break, which would let "pt" + newline through.
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]{0,31}\z")]
    private static partial Regex Pattern();

    public static Result<string, InstrumentsError> Check(string raw) =>
        Pattern().IsMatch(raw)
            ? raw
            : InstrumentsError.Validation("id.format",
                $"Id '{raw}' must be 1–32 characters: lowercase letters, digits, '-' or '_', starting with a letter or digit.");
}

/// <summary>The short monogram shown in the panel (PT, TT, ROW, HH…). Not unique: "TT" and "TT 45°" share it.</summary>
public sealed record Tag
{
    public const int MaxLength = 8;

    private Tag(string value) => Value = value;

    public string Value { get; }

    public static Result<Tag, InstrumentsError> Create(string raw)
    {
        string v = raw.Trim();
        return v.Length is >= 1 and <= MaxLength && !v.Any(char.IsWhiteSpace) && !v.Any(char.IsControl)
            ? new Tag(v)
            : InstrumentsError.Validation("tag.format", $"Tag '{raw}' must be 1–{MaxLength} characters without spaces.");
    }

    public override string ToString() => Value;
}

/// <summary>A human name of an instrument or group, e.g. "Pressure transmitter". Trimmed, never empty.</summary>
public sealed record DisplayName
{
    public const int MaxLength = 80;

    private DisplayName(string value) => Value = value;

    public string Value { get; }

    public static Result<DisplayName, InstrumentsError> Create(string raw)
    {
        string v = raw.Trim();
        return v.Length is >= 1 and <= MaxLength && !v.Any(char.IsControl)
            ? new DisplayName(v)
            : InstrumentsError.Validation("name.format", $"Name '{raw}' must be 1–{MaxLength} characters.");
    }

    public override string ToString() => Value;
}

/// <summary>
/// A Revit family type as "Family: Type" — the text of Revit's "Family and Type" parameter, which is how the old
/// command looked parts up. Revit forbids ':' in family names, so the first ": " splits the two halves.
/// </summary>
public sealed record FamilyTypeName
{
    public const string Separator = ": ";

    private FamilyTypeName(string family, string type)
    {
        Family = family;
        Type = type;
    }

    public string Family { get; }

    public string Type { get; }

    /// <summary>"Family: Type".</summary>
    public string Value => Family + Separator + Type;

    public static Result<FamilyTypeName, InstrumentsError> Create(string raw)
    {
        int at = raw.IndexOf(Separator, StringComparison.Ordinal);
        if (at < 0)
            return InstrumentsError.Validation("familytype.format", $"Family type '{raw}' must look like 'Family: Type'.");
        string family = raw[..at].Trim();
        string type = raw[(at + Separator.Length)..].Trim();
        return family.Length > 0 && type.Length > 0
            ? new FamilyTypeName(family, type)
            : InstrumentsError.Validation("familytype.format", $"Family type '{raw}' must look like 'Family: Type', with both halves filled in.");
    }

    public static FamilyTypeName Of(string family, string type) =>
        Create(family + Separator + type).Match(
            v => v,
            e => throw new ArgumentException(e.Message, nameof(family)));

    public override string ToString() => Value;
}

/// <summary>The name of a Revit pipe type (a takeoff's dummy pipe uses it).</summary>
public sealed record PipeTypeName
{
    private PipeTypeName(string value) => Value = value;

    public string Value { get; }

    public static Result<PipeTypeName, InstrumentsError> Create(string raw)
    {
        string v = raw.Trim();
        return v.Length > 0
            ? new PipeTypeName(v)
            : InstrumentsError.Validation("pipetype.empty", "Pipe type name must not be empty.");
    }

    public override string ToString() => Value;
}

/// <summary>The name of a family instance parameter a part overrides, e.g. "connection_diameter1".</summary>
public sealed record ParameterName
{
    private ParameterName(string value) => Value = value;

    public string Value { get; }

    public static Result<ParameterName, InstrumentsError> Create(string raw)
    {
        string v = raw.Trim();
        return v.Length > 0
            ? new ParameterName(v)
            : InstrumentsError.Validation("parameter.name", "Parameter name must not be empty.");
    }

    public override string ToString() => Value;
}

/// <summary>
/// The name of a profile. It is also the file name (<c>&lt;name&gt;.instruments.json</c>), so it must be a valid
/// Windows file name.
/// </summary>
public sealed record ProfileName
{
    public const int MaxLength = 100;

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    // Windows' forbidden file-name characters, written out so the rule is the same on every OS the tests run on.
    private static readonly char[] Forbidden = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    private ProfileName(string value) => Value = value;

    public string Value { get; }

    public static Result<ProfileName, InstrumentsError> Create(string raw)
    {
        string v = raw.Trim();
        if (v.Length is 0 or > MaxLength)
            return InstrumentsError.Validation("profilename.length", $"Profile name must be 1–{MaxLength} characters.");
        if (v.IndexOfAny(Forbidden) >= 0 || v.Any(char.IsControl))
            return InstrumentsError.Validation("profilename.chars", $"Profile name '{v}' must not contain any of < > : \" / \\ | ? *");
        if (v.EndsWith('.'))
            return InstrumentsError.Validation("profilename.dot", $"Profile name '{v}' must not end with a dot.");
        if (ReservedDeviceNames.Contains(v.Split('.')[0]))
            return InstrumentsError.Validation("profilename.reserved", $"'{v}' is reserved by Windows and cannot be a profile name.");
        return new ProfileName(v);
    }

    /// <summary>Profile names compare like Windows file names: case does not matter.</summary>
    public bool SameAs(ProfileName other) => string.Equals(Value, other.Value, StringComparison.OrdinalIgnoreCase);

    public override string ToString() => Value;
}
