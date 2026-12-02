namespace Norsyn.Instruments.Domain;

/// <summary>What kind of thing went wrong. Drives how the UI words and colours the problem.</summary>
public enum ErrorKind
{
    /// <summary>Input or a profile file breaks a rule; the details list every problem.</summary>
    Validation,
    /// <summary>Something the profile names is not in the model or on disk.</summary>
    NotFound,
    /// <summary>Reading or writing a file failed.</summary>
    Io,
    /// <summary>The Revit API refused an operation.</summary>
    Revit,
}

/// <summary>
/// The one error type of the Instruments add-in (repo rule: <c>Result&lt;T, E&gt;</c> always uses this).
/// <see cref="Details"/> carries every individual problem when one operation finds several, so a broken
/// profile file explains itself in full instead of stopping at the first fault.
/// </summary>
public sealed record InstrumentsError(ErrorKind Kind, string Code, string Message, IReadOnlyList<string> Details)
{
    public static InstrumentsError Validation(string code, string message, IReadOnlyList<string> details) =>
        new(ErrorKind.Validation, code, message, details);

    public static InstrumentsError Validation(string code, string message) =>
        new(ErrorKind.Validation, code, message, []);

    public static InstrumentsError NotFound(string code, string message) =>
        new(ErrorKind.NotFound, code, message, []);

    public static InstrumentsError Io(string code, string message) =>
        new(ErrorKind.Io, code, message, []);

    public static InstrumentsError Revit(string code, string message) =>
        new(ErrorKind.Revit, code, message, []);

    /// <summary>The message followed by every detail on its own line.</summary>
    public string FullText => Details.Count == 0 ? Message : Message + Environment.NewLine + string.Join(Environment.NewLine, Details.Select(d => " • " + d));
}
