using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Domain;

namespace Norsyn.Instruments.Persistence;

/// <summary>
/// Profiles as files <c>&lt;name&gt;.instruments.json</c> in one folder (owner decision 2: the fixed shared folder; the
/// path is given by the composition root, tests pass a temp folder). An edge: catches the specific IO exceptions and
/// returns them as <see cref="ErrorKind.Io"/> errors.
/// </summary>
public sealed class FileProfileStore(string folder) : IProfileStore
{
    public const string Extension = ".instruments.json";

    public string Folder { get; } = folder;

    public Result<IReadOnlyList<ProfileFile>, InstrumentsError> List() =>
        Io("io.list", $"Cannot read the profiles folder {Folder}.", () =>
        {
            if (!Directory.Exists(Folder))
                return Result.Failure<IReadOnlyList<ProfileFile>, InstrumentsError>(
                    InstrumentsError.NotFound("folder.missing", $"The profiles folder {Folder} does not exist or cannot be reached."));
            IReadOnlyList<ProfileFile> files =
            [
                .. Directory.EnumerateFiles(Folder, "*" + Extension)
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .Select(ReadFile),
            ];
            return Result.Success<IReadOnlyList<ProfileFile>, InstrumentsError>(files);
        });

    public Result<Profile, InstrumentsError> Load(ProfileName name) =>
        ReadFile(PathOf(name)) switch
        {
            ValidProfileFile valid => valid.Profile,
            BrokenProfileFile broken => broken.Error,
        };

    /// <summary>
    /// Writes the profile. <paramref name="previousName"/> is the name it was loaded under (None for a new profile):
    /// saving under another profile's name is refused (profile.exists) instead of silently replacing that file; a rename
    /// removes the old file, and a rename that only changes letter case renames the file too.
    /// </summary>
    public Result<Saved, InstrumentsError> Save(Profile profile, Maybe<ProfileName> previousName)
    {
        bool sameProfile = previousName.HasValue && previousName.Value.SameAs(profile.Name);
        return Io("io.save", $"Cannot save profile '{profile.Name}' in {Folder}.", () => Write(profile, sameProfile))
            .Map(() => previousName.HasValue && !sameProfile ? RemoveOld(previousName.Value, profile.Name) : Saved.Clean);
    }

    private UnitResult<InstrumentsError> Write(Profile profile, bool sameProfile)
    {
        if (!sameProfile && Exists(profile.Name))
            return UnitResult.Failure(InstrumentsError.Validation("profile.exists",
                $"A profile named '{profile.Name}' already exists. Pick another name, or open that profile to change it."));

        Directory.CreateDirectory(Folder);
        string target = PathOf(profile.Name);
        // Unique per save, so two people saving at once on the shared folder never write the same temp file.
        string temp = $"{target}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, ProfileJson.Write(profile));
            // A reader never sees a half-written file. Replacing takes the new spelling, so a case-only rename
            // renames the file too.
            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
        return UnitResult.Success<InstrumentsError>();
    }

    /// <summary>
    /// The new file is already written, so the profile is saved even when its old file stays (read-only, or open on the
    /// share): that is a warning, not a failed save that a retry would turn into a misleading "already exists".
    /// </summary>
    private Saved RemoveOld(ProfileName old, ProfileName renamedTo) =>
        Io("io.delete", $"Saved as '{renamedTo}', but the old file '{old}{Extension}' could not be removed.", () =>
            {
                File.Delete(PathOf(old));
                return UnitResult.Success<InstrumentsError>();
            })
            .Match(() => Saved.Clean, e => new Saved(Maybe.From($"{e.FullText} Delete it in {Folder}.")));

    public UnitResult<InstrumentsError> Delete(ProfileName name) =>
        Io("io.delete", $"Cannot delete profile '{name}' from {Folder}.", () =>
        {
            File.Delete(PathOf(name));
            return UnitResult.Success<InstrumentsError>();
        });

    public bool Exists(ProfileName name) => File.Exists(PathOf(name));

    public string PathOf(ProfileName name) => Path.Combine(Folder, name.Value + Extension);

    private ProfileFile ReadFile(string path)
    {
        string fileName = Path.GetFileName(path);
        Result<Profile, InstrumentsError> loaded =
            Io("io.read", $"Cannot read {fileName}.", () => Result.Success<string, InstrumentsError>(File.ReadAllText(path)))
                .Bind(ProfileJson.Read)
                .Ensure(p => p.Name.Value.Equals(StemOf(fileName), StringComparison.OrdinalIgnoreCase),
                    p => InstrumentsError.Validation("profile.filename",
                        $"Profile '{p.Name}' is stored in {fileName}; its file must be named '{p.Name}{Extension}'. Rename the file or the profile."));
        return loaded.IsSuccess
            ? new ValidProfileFile(path, loaded.Value)
            : new BrokenProfileFile(path, StemOf(fileName), loaded.Error);
    }

    private static string StemOf(string fileName) =>
        fileName.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ? fileName[..^Extension.Length] : fileName;

    private static Result<T, InstrumentsError> Io<T>(string code, string message, Func<Result<T, InstrumentsError>> action)
    {
        try
        {
            return action();
        }
        catch (IOException ex)
        {
            return new InstrumentsError(ErrorKind.Io, code, message, [ex.Message]);
        }
        catch (UnauthorizedAccessException ex)
        {
            return new InstrumentsError(ErrorKind.Io, code, message, [ex.Message]);
        }
    }

    private static UnitResult<InstrumentsError> Io(string code, string message, Func<UnitResult<InstrumentsError>> action)
    {
        try
        {
            return action();
        }
        catch (IOException ex)
        {
            return new InstrumentsError(ErrorKind.Io, code, message, [ex.Message]);
        }
        catch (UnauthorizedAccessException ex)
        {
            return new InstrumentsError(ErrorKind.Io, code, message, [ex.Message]);
        }
    }
}
