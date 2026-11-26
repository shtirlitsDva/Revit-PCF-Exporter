namespace Norsyn.Instruments.Application;

public enum StatusKind
{
    Info,
    Warn,
    Ok,
}

/// <summary>
/// A status line. Views show it in a Border with the theme's "Status" style, whose triggers read <see cref="Kind"/>.
/// </summary>
public sealed record StatusLine(StatusKind Kind, string Text)
{
    public static StatusLine Info(string text) => new(StatusKind.Info, text);

    public static StatusLine Warn(string text) => new(StatusKind.Warn, text);

    public static StatusLine Ok(string text) => new(StatusKind.Ok, text);
}
