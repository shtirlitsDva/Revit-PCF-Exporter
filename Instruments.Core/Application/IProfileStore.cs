using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;

namespace Norsyn.Instruments.Application;

/// <summary>Where profiles live. The place panel lists them; the editor saves, renames and deletes them.</summary>
public interface IProfileStore
{
    /// <summary>Human-readable location (shown in the editor's footer).</summary>
    string Folder { get; }

    /// <summary>Every profile file, the broken ones included, so the panel can say what is wrong with each.</summary>
    Result<IReadOnlyList<ProfileFile>, InstrumentsError> List();

    Result<Profile, InstrumentsError> Load(ProfileName name);

    /// <summary>
    /// Writes the profile; with <paramref name="previousName"/> (a rename) the old file is removed afterwards. The profile
    /// counts as saved once its own file is written: an old file that cannot be removed is a warning on <see cref="Saved"/>.
    /// </summary>
    Result<Saved, InstrumentsError> Save(Profile profile, Maybe<ProfileName> previousName);

    UnitResult<InstrumentsError> Delete(ProfileName name);

    bool Exists(ProfileName name);
}

/// <summary>A save that went through, with anything the user should still know (e.g. the old file of a rename is left).</summary>
public sealed record Saved(Maybe<string> Warning)
{
    public static readonly Saved Clean = new(Maybe<string>.None);
}

/// <summary>One file in the profiles folder: it either holds a valid profile or explains why not.</summary>
public union ProfileFile(ValidProfileFile, BrokenProfileFile);

public sealed record ValidProfileFile(string Path, Profile Profile);

/// <summary>A file that failed to load. <see cref="DisplayName"/> is the file name without the extension.</summary>
public sealed record BrokenProfileFile(string Path, string DisplayName, InstrumentsError Error);
