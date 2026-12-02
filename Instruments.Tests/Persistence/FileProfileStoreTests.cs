using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Persistence;
using Norsyn.Instruments.Seeds;
using static Norsyn.Instruments.Tests.TestHelpers;

namespace Norsyn.Instruments.Tests.Persistence;

public sealed class FileProfileStoreTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "instruments-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (!Directory.Exists(folder))
            return;
        foreach (string file in Directory.GetFiles(folder))
            File.SetAttributes(file, FileAttributes.Normal); // a test leaves a read-only file
        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void A_rename_whose_old_file_cannot_be_removed_is_saved_with_a_warning()
    {
        var store = new FileProfileStore(folder);
        Profile original = StarterProfiles.All()[0];
        store.Save(original, Maybe<ProfileName>.None);
        File.SetAttributes(store.PathOf(original.Name), FileAttributes.ReadOnly);

        Profile renamed = Renamed(original, "Renamed");
        Saved saved = Ok(store.Save(renamed, original.Name));
        Assert.True(saved.Warning.HasValue);
        Assert.Contains("could not be removed", saved.Warning.Value);
        Assert.True(store.Exists(renamed.Name));

        // The editor now holds the new name, so saving again is an ordinary save, not "already exists".
        Assert.True(store.Save(renamed, renamed.Name).IsSuccess);
    }

    private static Profile Renamed(Profile profile, string name)
    {
        ProfileDto dto = ProfileDtoMapper.ToDto(profile);
        return Ok(ProfileFactory.Create(new ProfileDto
        {
            SchemaVersion = dto.SchemaVersion, Name = name, Instruments = dto.Instruments, Groups = dto.Groups,
        }));
    }

    [Fact]
    public void Missing_folder_is_not_found()
    {
        var store = new FileProfileStore(folder);
        Assert.Equal(ErrorKind.NotFound, Fails(store.List()).Kind);
    }

    [Fact]
    public void Save_list_load_round_trip_with_danish_names()
    {
        var store = new FileProfileStore(folder);
        Profile standard = StarterProfiles.All()[0];
        Assert.True(store.Save(standard, Maybe<ProfileName>.None).IsSuccess);

        ProfileFile file = Ok(store.List()).Single();
        Assert.True(file is ValidProfileFile { Profile.Name.Value: StarterProfiles.StandardName });
        Assert.EndsWith("Norsyn standard.instruments.json", store.PathOf(standard.Name));
        Profile loaded = Ok(store.Load(standard.Name));
        Assert.Equal("Stålrør, sømløse sockolet", loaded.Instruments[0].Takeoff.PipeType.Value);
        Assert.Equal(ProfileJson.Write(standard), ProfileJson.Write(loaded));
    }

    [Fact]
    public void Rename_removes_the_old_file()
    {
        var store = new FileProfileStore(folder);
        Profile original = StarterProfiles.All()[1];
        store.Save(original, Maybe<ProfileName>.None);
        Profile renamed = Renamed(original, "Client X");
        Assert.True(store.Save(renamed, original.Name).IsSuccess);

        Assert.False(store.Exists(original.Name));
        Assert.True(store.Exists(renamed.Name));
        Assert.Single(Ok(store.List()));
    }

    [Fact]
    public void Saving_a_new_profile_under_an_existing_name_is_refused()
    {
        var store = new FileProfileStore(folder);
        Profile standard = StarterProfiles.All()[0];
        store.Save(standard, Maybe<ProfileName>.None);
        string before = File.ReadAllText(store.PathOf(standard.Name));

        Profile impostor = Renamed(StarterProfiles.All()[1], "NORSYN STANDARD");
        Assert.Equal("profile.exists", Fails(store.Save(impostor, Maybe<ProfileName>.None)).Code);
        Assert.Equal(before, File.ReadAllText(store.PathOf(standard.Name)));
    }

    [Fact]
    public void Renaming_onto_another_profile_is_refused_and_keeps_both()
    {
        var store = new FileProfileStore(folder);
        Profile a = StarterProfiles.All()[0], b = StarterProfiles.All()[1];
        store.Save(a, Maybe<ProfileName>.None);
        store.Save(b, Maybe<ProfileName>.None);

        Assert.Equal("profile.exists", Fails(store.Save(Renamed(b, a.Name.Value), b.Name)).Code);
        Assert.Equal(2, Ok(store.List()).Count);
        Assert.Equal(ProfileJson.Write(a), ProfileJson.Write(Ok(store.Load(a.Name))));
    }

    [Fact]
    public void Saving_again_under_its_own_name_replaces_the_file()
    {
        var store = new FileProfileStore(folder);
        Profile standard = StarterProfiles.All()[0];
        store.Save(standard, Maybe<ProfileName>.None);
        Assert.True(store.Save(standard, standard.Name).IsSuccess);
        Assert.Single(Directory.GetFiles(folder));
    }

    [Fact]
    public void A_case_only_rename_renames_the_file()
    {
        var store = new FileProfileStore(folder);
        Profile standard = StarterProfiles.All()[0];
        store.Save(standard, Maybe<ProfileName>.None);
        Profile upper = Renamed(standard, "NORSYN STANDARD");

        Assert.True(store.Save(upper, standard.Name).IsSuccess);
        Assert.Equal("NORSYN STANDARD.instruments.json", Path.GetFileName(Directory.GetFiles(folder).Single()));
        Assert.True(Ok(store.List()).Single() is ValidProfileFile { Profile.Name.Value: "NORSYN STANDARD" });
    }

    [Fact]
    public void Delete_removes_the_file()
    {
        var store = new FileProfileStore(folder);
        Profile profile = StarterProfiles.All()[0];
        store.Save(profile, Maybe<ProfileName>.None);
        Assert.True(store.Delete(profile.Name).IsSuccess);
        Assert.Empty(Ok(store.List()));
    }

    [Fact]
    public void Broken_files_are_listed_with_their_problem()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Bad.instruments.json"), "{ not json");
        File.WriteAllText(Path.Combine(folder, "Other name.instruments.json"), ProfileJson.Write(StarterProfiles.All()[0]));
        var store = new FileProfileStore(folder);

        IReadOnlyList<ProfileFile> files = Ok(store.List());
        Assert.Equal(2, files.Count);
        Assert.True(files[0] is BrokenProfileFile { DisplayName: "Bad", Error.Code: "json.syntax" });
        Assert.True(files[1] is BrokenProfileFile { DisplayName: "Other name", Error.Code: "profile.filename" });
    }

    [Fact]
    public void Other_files_in_the_folder_are_ignored()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "hello");
        Assert.Empty(Ok(new FileProfileStore(folder).List()));
    }
}
