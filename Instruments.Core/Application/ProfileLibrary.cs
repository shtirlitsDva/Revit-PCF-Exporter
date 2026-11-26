using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;

namespace Norsyn.Instruments.Application;

/// <summary>
/// The profiles both windows share. Wraps the store and raises <see cref="Changed"/> after every save or delete, so the
/// place panel picks up an editor save at once (spec, editor: "Save writes the JSON file; the place panel picks up
/// the change at once").
/// </summary>
public sealed class ProfileLibrary(IProfileStore store)
{
    public event EventHandler<LibraryChange>? Changed;

    public string Folder => store.Folder;

    public Result<IReadOnlyList<ProfileFile>, InstrumentsError> List() => store.List();

    public Result<Profile, InstrumentsError> Load(ProfileName name) => store.Load(name);

    public bool Exists(ProfileName name) => store.Exists(name);

    public Result<Saved, InstrumentsError> Save(Profile profile, Maybe<ProfileName> previousName) =>
        store.Save(profile, previousName).Tap(_ => RaiseChanged(
            previousName.Where(old => old != profile.Name).Map(old => new ProfileRename(old, profile.Name))));

    public UnitResult<InstrumentsError> Delete(ProfileName name) => store.Delete(name).Tap(() => RaiseChanged());

    /// <summary>Writes the starter profiles that are not there yet; never overwrites a profile someone made.</summary>
    public UnitResult<InstrumentsError> InstallStarters(IEnumerable<Profile> starters)
    {
        var failures = new List<InstrumentsError>();
        foreach (Profile starter in starters.Where(s => !store.Exists(s.Name)))
            store.Save(starter, Maybe<ProfileName>.None).TapError(failures.Add);
        RaiseChanged();
        // The kind of the first failure (Io for a folder that can't be written, Validation for a name clash).
        return failures.Count == 0
            ? UnitResult.Success<InstrumentsError>()
            : new InstrumentsError(failures[0].Kind, "starters.install", "Some starter profiles could not be written.",
                [.. failures.Select(f => f.FullText)]);
    }

    private void RaiseChanged(Maybe<ProfileRename> rename = default) =>
        Changed?.Invoke(this, new LibraryChange(rename));
}

/// <summary>A save, delete or install changed the library; a save that renamed a profile says from what to what.</summary>
public sealed class LibraryChange(Maybe<ProfileRename> rename) : EventArgs
{
    public Maybe<ProfileRename> Rename { get; } = rename;
}

public sealed record ProfileRename(ProfileName From, ProfileName To);
