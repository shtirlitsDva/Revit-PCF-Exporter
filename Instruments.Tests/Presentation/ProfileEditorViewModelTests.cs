using System.Globalization;
using System.Text.Json;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Persistence;
using Norsyn.Instruments.Presentation;
using Norsyn.Instruments.Presentation.Editor;
using Norsyn.Instruments.Seeds;
using static Norsyn.Instruments.Tests.TestHelpers;

namespace Norsyn.Instruments.Tests.Presentation;

public sealed class ProfileEditorViewModelTests
{
    private readonly InMemoryStore store = new();
    private readonly ProfileLibrary library;
    private readonly List<string> asked = [];
    private readonly Profile standard = StarterProfiles.All().Single(p => p.Name.Value == StarterProfiles.StandardName);
    private bool answer = true;
    private FakeModel model = new(ModelInventory.Empty);

    public ProfileEditorViewModelTests()
    {
        library = new ProfileLibrary(store);
        foreach (Profile p in StarterProfiles.All()) store.Save(p, Maybe<ProfileName>.None);
    }

    private Task<ProfileEditorViewModel> Editor(params string[] missing) =>
        Editor(FakeModel.With(standard, missing));

    private async Task<ProfileEditorViewModel> Editor(ModelInventory inventory, string open = StarterProfiles.StandardName)
    {
        model = new FakeModel(inventory);
        var vm = new ProfileEditorViewModel(library, model, question =>
        {
            asked.Add(question);
            return answer;
        });
        await vm.InitializeAsync(Maybe.From(Ok(ProfileName.Create(open))));
        return vm;
    }

    private static InstrumentDraft Find(ProfileEditorViewModel vm, string id) => vm.Draft.Instruments.Single(i => i.Id == id);

    [Fact]
    public async Task Opens_the_requested_profile_clean()
    {
        ProfileEditorViewModel vm = await Editor();
        Assert.Equal(StarterProfiles.StandardName, vm.Draft.Name);
        Assert.False(vm.IsDirty);
        Assert.Empty(vm.Problems);
        Assert.Equal(StarterProfiles.All().Count, vm.Entries.Count);
        Assert.Equal(StarterProfiles.StandardName, vm.SelectedEntry?.Name);
        Assert.Equal($"{standard.Instruments.Count} · {standard.Groups.Count}", vm.SelectedEntry?.Counts);
        Assert.Equal(standard.Instruments.Count + standard.Groups.Count, vm.Draft.Items.Count);
        Assert.Equal(StatusKind.Ok, vm.ModelLine.Kind);
        Assert.StartsWith("✓ All ", vm.ModelLine.Text);
        Assert.Equal(@"X:\Test\Instrument Profiles", vm.Folder);
    }

    [Fact]
    public async Task The_editor_counts_connectors_of_every_family_type()
    {
        await Editor();
        Assert.True(model.Reads[^1] is CountAll);
    }

    [Fact]
    public void Every_starter_profile_round_trips_through_the_draft()
    {
        var catalog = new FamilyCatalog();
        foreach (Profile profile in StarterProfiles.All())
        {
            Profile back = Ok(ProfileFactory.Create(ProfileDraft.From(profile, catalog).ToDto()));
            Assert.Equal(ProfileJson.Write(profile), ProfileJson.Write(back));
        }
    }

    [Fact]
    public void A_round_trip_keeps_numbers_in_a_comma_culture()
    {
        CultureInfo before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("da-DK");
            Profile profile = StarterProfiles.All().Single(p => p.Name.Value == "NN 2022 C02");
            Profile back = Ok(ProfileFactory.Create(ProfileDraft.From(profile, new FamilyCatalog()).ToDto()));
            Assert.Equal(ProfileJson.Write(profile), ProfileJson.Write(back));
            Assert.Equal(15.5, NumberText.Parse("15,5").Value);
            Assert.Equal(15.5, NumberText.Parse("15.5").Value);
            Assert.Equal("0,0001", NumberText.Format(0.0001));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Typed_numbers_become_numbers_text_or_nothing()
    {
        Assert.Null(NumberText.ToJson("  "));
        Assert.Equal(JsonValueKind.Number, NumberText.ToJson("150")?.ValueKind);
        Assert.Equal(JsonValueKind.String, NumberText.ToJson("abc")?.ValueKind);
        Assert.True(NumberText.Parse("1e400").HasNoValue);
    }

    [Fact]
    public async Task An_edit_marks_the_profile_unsaved()
    {
        ProfileEditorViewModel vm = await Editor();
        Find(vm, "pt").Name = "Pressure transmitter 2";
        Assert.True(vm.IsDirty);
        Assert.True(vm.CanSave);
        Assert.EndsWith(" ●", vm.Title);
        Assert.Equal("●", vm.SelectedEntry?.Marker);
        Assert.True(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task Selecting_an_item_or_toggling_parameters_is_not_an_edit()
    {
        ProfileEditorViewModel vm = await Editor();
        vm.SelectedItem = vm.Draft.Items[2];
        Find(vm, "pt").Parts[1].ToggleParametersCommand.Execute(null);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public async Task A_bad_value_blocks_save_and_the_list_says_what_to_fix()
    {
        ProfileEditorViewModel vm = await Editor();
        InstrumentDraft pt = Find(vm, "pt");
        pt.Tag = "";
        pt.Size = "abc";
        Assert.False(vm.CanSave);
        Assert.False(vm.SaveCommand.CanExecute(null));
        Assert.True(vm.HasProblems);
        Assert.Contains(vm.Problems, p => p.Contains("tag", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(vm.Problems, p => p.Contains("must be a number", StringComparison.Ordinal));

        pt.Tag = "PT";
        pt.Size = "15";
        Assert.Empty(vm.Problems);
        Assert.True(vm.CanSave);
    }

    [Fact]
    public async Task A_custom_inclination_out_of_range_is_a_problem()
    {
        ProfileEditorViewModel vm = await Editor();
        InstrumentDraft pt = Find(vm, "pt");
        pt.IsCustom = true;
        pt.CustomInclination = "5";
        Assert.Contains(vm.Problems, p => p.Contains("nclination", StringComparison.Ordinal));
        pt.CustomInclination = "60";
        Assert.Empty(vm.Problems);
        Assert.Equal("60°", pt.InclinationText);
    }

    [Fact]
    public async Task A_type_missing_in_the_model_is_marked_but_does_not_block_save()
    {
        string sitrans = "Sitrans_P200: Standard";
        ProfileEditorViewModel vm = await Editor(sitrans);
        PartDraft part = Find(vm, "pt").Parts.Single(p => p.FamilyType == sitrans);
        Assert.True(part.IsMissing);
        Assert.False(Find(vm, "pt").Parts[0].IsMissing);
        Assert.Empty(vm.Problems);
        vm.SelectedItem = Find(vm, "pt");
        Assert.Equal(StatusKind.Warn, vm.ModelLine.Kind);
        Assert.Contains(sitrans, vm.ModelLine.Text);

        Find(vm, "pt").Name = "PT edited";
        Assert.True(vm.CanSave);
    }

    [Fact]
    public async Task The_model_line_counts_the_selected_item()
    {
        // Mockup C: "✓ All 3 types found" for TT while another instrument is ▲.
        ProfileEditorViewModel vm = await Editor("Sitrans_P200: Standard");
        vm.SelectedItem = Find(vm, "tt");
        Assert.Equal(StatusLine.Ok("✓ All 3 types found in the active model"), vm.ModelLine);
        vm.SelectedItem = vm.Draft.Groups.Single(g => g.Id == "row"); // TT + PT + TI: PT's head is missing
        Assert.Equal(StatusKind.Warn, vm.ModelLine.Kind);
        Assert.StartsWith("▲ 1 of ", vm.ModelLine.Text);
        vm.SelectedItem = null; // nothing selected: the whole profile
        Assert.Equal(StatusKind.Warn, vm.ModelLine.Kind);
        Assert.Contains("Sitrans_P200: Standard", vm.ModelLine.Text);
    }

    [Fact]
    public async Task The_model_line_follows_edits_while_the_file_rules_fail()
    {
        ProfileEditorViewModel vm = await Editor();
        InstrumentDraft tt = Find(vm, "tt");
        vm.SelectedItem = tt;
        tt.Tag = ""; // a file rule fails
        Assert.NotEmpty(vm.Problems);
        tt.Parts[^1].FamilyType = "Not in this model: Standard";
        Assert.Equal(StatusKind.Warn, vm.ModelLine.Kind);
        Assert.Contains("Not in this model: Standard", vm.ModelLine.Text);
    }

    [Fact]
    public async Task A_failed_model_read_says_why_and_empties_the_pickers()
    {
        ProfileEditorViewModel vm = await Editor();
        model.Open = false;
        model.RaiseChanged();
        await Task.Yield();
        Assert.Equal(StatusKind.Warn, vm.ModelLine.Kind);
        Assert.Contains("No model is open.", vm.ModelLine.Text);
        Assert.False(vm.Catalog.IsLoaded);
        Assert.Empty(vm.Catalog.PipeTypes);
        Assert.False(Find(vm, "pt").HasMissingTypes); // nothing is marked ▲ without a model

        Find(vm, "pt").Name = "PT edited"; // an edit does not turn it back into "Reading…"
        Assert.Contains("No model is open.", vm.ModelLine.Text);

        model.Open = true;
        model.RaiseChanged();
        await Task.Yield();
        Assert.Equal(StatusKind.Ok, vm.ModelLine.Kind);
        Assert.True(vm.Catalog.IsLoaded);
    }

    [Fact]
    public async Task A_family_type_typed_with_a_space_before_the_colon_is_found()
    {
        // The profile stores "A : B" as "A: B" (FamilyTypeName), and the panel finds it; the editor must agree.
        ProfileEditorViewModel vm = await Editor();
        PartDraft head = Find(vm, "pt").Parts[^1];
        head.FamilyType = "Sitrans_P200 : Standard";
        Assert.False(head.IsMissing);
        Assert.Equal("2 connectors", head.ConnectorText);
        vm.SelectedItem = Find(vm, "pt");
        Assert.Equal(StatusKind.Ok, vm.ModelLine.Kind);
    }

    [Fact]
    public async Task A_one_connector_part_that_is_not_last_is_a_problem()
    {
        Instrument pt = standard.Instruments.Single(i => i.Id.Value == "pt");
        FamilyTypeName first = pt.Parts[0].FamilyType;
        var inventory = new ModelInventory("Test model",
            standard.Instruments.SelectMany(i => i.Parts).Select(p => p.FamilyType).DistinctBy(f => f.Value)
                .Select(f => new FamilyTypeInfo(f, "Pipe Accessories", f == first ? 1 : 2)),
            standard.Instruments.Select(i => i.Takeoff.PipeType.Value).Distinct());
        ProfileEditorViewModel vm = await Editor(inventory);
        Assert.Contains(vm.Problems, p => p.Contains("must be the last part", StringComparison.Ordinal));
        Assert.Equal("1 connector", Find(vm, "pt").Parts[0].ConnectorText);
    }

    [Fact]
    public async Task Save_writes_the_profile_and_clears_the_marker()
    {
        ProfileEditorViewModel vm = await Editor();
        Find(vm, "pt").Name = "Trykmåler";
        vm.SaveCommand.Execute(null);
        Assert.False(vm.IsDirty);
        Assert.Equal(StatusKind.Ok, vm.Status.Kind);
        Assert.Equal("Trykmåler", store.Profiles[StarterProfiles.StandardName].Instruments.Single(i => i.Id.Value == "pt").Name.Value);
        Assert.Equal("", vm.SelectedEntry?.Marker);
    }

    [Fact]
    public async Task Renaming_the_profile_replaces_its_file()
    {
        ProfileEditorViewModel vm = await Editor();
        vm.RenameProfileCommand.Execute(null);
        Assert.True(vm.IsRenaming);
        vm.Draft.Name = "Norsyn 2027";
        vm.SaveCommand.Execute(null);
        Assert.True(store.Profiles.ContainsKey("Norsyn 2027"));
        Assert.False(store.Profiles.ContainsKey(StarterProfiles.StandardName));
        Assert.Contains(vm.Entries, e => e.Name == "Norsyn 2027");
        Assert.DoesNotContain(vm.Entries, e => e.Name == StarterProfiles.StandardName);
        Assert.Equal("Norsyn 2027", vm.SelectedEntry?.Name);
        Assert.False(vm.IsRenaming);
    }

    [Fact]
    public async Task Saving_under_another_profiles_name_is_refused()
    {
        ProfileEditorViewModel vm = await Editor();
        int nnInstruments = store.Profiles["NN 2022 C02"].Instruments.Count;
        vm.Draft.Name = "NN 2022 C02";
        vm.SaveCommand.Execute(null);
        Assert.Equal(StatusKind.Warn, vm.Status.Kind);
        Assert.Contains("already exists", vm.Status.Text);
        Assert.True(vm.IsDirty);
        Assert.Equal(nnInstruments, store.Profiles["NN 2022 C02"].Instruments.Count);
        Assert.True(store.Profiles.ContainsKey(StarterProfiles.StandardName));
    }

    [Fact]
    public async Task Switching_away_from_unsaved_changes_asks_first()
    {
        ProfileEditorViewModel vm = await Editor();
        Find(vm, "pt").Name = "Edited";
        EditorProfileEntry nn = vm.Entries.Single(e => e.Name == "NN 2022 C02");

        answer = false;
        vm.SelectedEntry = nn;
        Assert.Single(asked);
        Assert.Equal(StarterProfiles.StandardName, vm.Draft.Name);
        Assert.True(vm.IsDirty);
        Assert.Equal(StarterProfiles.StandardName, vm.SelectedEntry?.Name);

        answer = true;
        vm.SelectedEntry = vm.Entries.Single(e => e.Name == "NN 2022 C02");
        Assert.Equal("NN 2022 C02", vm.Draft.Name);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public async Task Switching_without_changes_does_not_ask()
    {
        ProfileEditorViewModel vm = await Editor();
        vm.SelectedEntry = vm.Entries.Single(e => e.Name == "NN 2022 S02");
        Assert.Empty(asked);
        Assert.Equal("NN 2022 S02", vm.Draft.Name);
    }

    [Fact]
    public async Task A_new_profile_is_listed_unsaved_until_saved()
    {
        ProfileEditorViewModel vm = await Editor();
        vm.NewProfileCommand.Execute(null);
        Assert.Equal(ProfileEditorViewModel.NewProfileName, vm.Draft.Name);
        Assert.True(vm.IsDirty);
        Assert.True(vm.IsRenaming);
        EditorProfileEntry entry = vm.Entries.Single(e => e.File.HasNoValue);
        Assert.Equal("●", entry.Marker);
        Assert.Same(entry, vm.SelectedEntry);

        vm.Draft.Name = "Client X";
        vm.AddInstrumentCommand.Execute(null);
        InstrumentDraft added = vm.Draft.Instruments.Single();
        added.Parts[0].FamilyType = "Sitrans_P200: Standard";
        added.PipeType = "Tap pipe";
        Assert.Empty(vm.Problems);
        vm.SaveCommand.Execute(null);
        Assert.True(store.Profiles.ContainsKey("Client X"));
        Assert.DoesNotContain(vm.Entries, e => e.File.HasNoValue);
        Assert.Equal("Client X", vm.SelectedEntry?.Name);
    }

    [Fact]
    public async Task A_new_instrument_starts_with_one_part_row_and_a_unique_id()
    {
        ProfileEditorViewModel vm = await Editor();
        vm.AddInstrumentCommand.Execute(null);
        vm.AddInstrumentCommand.Execute(null);
        InstrumentDraft[] added = [.. vm.Draft.Instruments.TakeLast(2)];
        Assert.NotEqual(added[0].Id, added[1].Id);
        Assert.Equal("New instrument 2", added[1].Name);
        Assert.Single(added[1].Parts);
        Assert.Same(added[1], vm.SelectedItem);
        Assert.Contains(added[1], vm.Draft.Items);
        Assert.Contains(vm.Problems, p => p.Contains("amily", StringComparison.Ordinal)); // the empty part row
    }

    [Fact]
    public async Task Parts_are_renumbered_when_moved_and_removed()
    {
        ProfileEditorViewModel vm = await Editor();
        InstrumentDraft pt = Find(vm, "pt");
        PartDraft second = pt.Parts[1];
        pt.MoveUpCommand.Execute(second);
        Assert.Same(second, pt.Parts[0]);
        Assert.Equal([1, 2], pt.Parts.Select(p => p.Number));
        pt.AddPartCommand.Execute(null);
        Assert.Equal(3, pt.Parts[2].Number);
        pt.RemovePartCommand.Execute(pt.Parts[0]);
        Assert.Equal([1, 2], pt.Parts.Select(p => p.Number));
        Assert.True(vm.IsDirty);
    }

    [Fact]
    public async Task Deleting_an_instrument_a_group_uses_asks_and_flags_the_group()
    {
        ProfileEditorViewModel vm = await Editor();
        vm.SelectedItem = Find(vm, "ti");

        answer = false;
        vm.DeleteItemCommand.Execute(null);
        Assert.Single(asked);
        Assert.Contains(vm.Draft.Instruments, i => i.Id == "ti");

        answer = true;
        vm.SelectedItem = Find(vm, "ti");
        vm.DeleteItemCommand.Execute(null);
        Assert.DoesNotContain(vm.Draft.Instruments, i => i.Id == "ti");
        Assert.Contains(vm.Problems, p => p.Contains("ti", StringComparison.Ordinal));
        Assert.False(vm.CanSave);
    }

    [Fact]
    public async Task Duplicating_an_item_gives_a_new_id_and_name()
    {
        ProfileEditorViewModel vm = await Editor();
        vm.SelectedItem = Find(vm, "pt");
        vm.DuplicateItemCommand.Execute(null);
        InstrumentDraft copy = Assert.IsType<InstrumentDraft>(vm.SelectedItem);
        Assert.Equal("pt-2", copy.Id);
        Assert.Equal("Pressure transmitter copy", copy.Name);
        Assert.Equal(Find(vm, "pt").Parts.Count, copy.Parts.Count);
        Assert.Empty(vm.Problems);
    }

    [Fact]
    public async Task Duplicate_profile_is_a_new_unsaved_profile()
    {
        ProfileEditorViewModel vm = await Editor();
        vm.DuplicateProfileCommand.Execute(null);
        Assert.Equal($"{StarterProfiles.StandardName} copy", vm.Draft.Name);
        Assert.True(vm.IsDirty);
        Assert.Equal(standard.Instruments.Count, vm.Draft.Instruments.Count);
        vm.SaveCommand.Execute(null);
        Assert.True(store.Profiles.ContainsKey($"{StarterProfiles.StandardName} copy"));
        Assert.True(store.Profiles.ContainsKey(StarterProfiles.StandardName));
    }

    [Fact]
    public async Task Duplicating_with_unsaved_changes_says_the_copy_takes_them()
    {
        ProfileEditorViewModel vm = await Editor();
        Find(vm, "pt").Name = "PT edited";
        vm.DuplicateProfileCommand.Execute(null);
        Assert.Equal($"The copy will include the unsaved changes; '{StarterProfiles.StandardName}' stays as saved. Duplicate it?", asked.Single());
        Assert.Equal("PT edited", Find(vm, "pt").Name);
        Assert.Equal("Pressure transmitter", store.Profiles[StarterProfiles.StandardName].Instruments.Single(i => i.Id.Value == "pt").Name.Value);
    }

    [Fact]
    public async Task Reverting_a_new_profile_asks_to_discard_it()
    {
        ProfileEditorViewModel vm = await Editor();
        vm.NewProfileCommand.Execute(null);
        string name = vm.Draft.Name;
        vm.RevertCommand.Execute(null);
        Assert.Equal($"Discard the new profile '{name}'?", asked.Single());
    }

    [Fact]
    public async Task A_failing_draft_command_shows_on_the_status_line()
    {
        ProfileEditorViewModel vm = await Editor();
        InstrumentDraft pt = Find(vm, "pt");
        pt.Parts.CollectionChanged += (_, _) => throw new InvalidOperationException("boom");
        pt.AddPartCommand.Execute(null); // WPF would crash Revit with this; the draft's guard reports it instead
        Assert.Equal(StatusKind.Warn, vm.Status.Kind);
        Assert.Contains("boom", vm.Status.Text);
    }

    [Fact]
    public async Task Delete_profile_asks_and_opens_another()
    {
        ProfileEditorViewModel vm = await Editor();
        vm.DeleteProfileCommand.Execute(null);
        Assert.Single(asked);
        Assert.False(store.Profiles.ContainsKey(StarterProfiles.StandardName));
        Assert.NotEqual(StarterProfiles.StandardName, vm.Draft.Name);
        Assert.DoesNotContain(vm.Entries, e => e.Name == StarterProfiles.StandardName);
    }

    [Fact]
    public async Task Revert_restores_the_saved_file()
    {
        ProfileEditorViewModel vm = await Editor();
        Find(vm, "pt").Name = "Edited";
        vm.RevertCommand.Execute(null);
        Assert.Equal("Pressure transmitter", Find(vm, "pt").Name);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public async Task A_change_in_the_library_keeps_the_draft()
    {
        ProfileEditorViewModel vm = await Editor();
        Find(vm, "pt").Name = "Edited";
        library.Delete(Ok(ProfileName.Create("NN 2022 S03")));
        Assert.DoesNotContain(vm.Entries, e => e.Name == "NN 2022 S03");
        Assert.Equal("Edited", Find(vm, "pt").Name);
        Assert.True(vm.IsDirty);
        Assert.Equal("●", vm.SelectedEntry?.Marker);
    }

    [Fact]
    public async Task A_model_change_reloads_the_catalog()
    {
        ProfileEditorViewModel vm = await Editor();
        PartDraft part = Find(vm, "pt").Parts[1];
        Assert.False(part.IsMissing);
        model.Inventory = FakeModel.With(standard, part.FamilyType);
        model.RaiseChanged();
        await Task.Yield();
        Assert.True(part.IsMissing);
    }

    [Fact]
    public async Task Close_asks_only_when_something_is_unsaved()
    {
        ProfileEditorViewModel vm = await Editor();
        Assert.True(vm.ConfirmClose());
        Assert.Empty(asked);
        Find(vm, "pt").Name = "Edited";
        answer = false;
        Assert.False(vm.ConfirmClose());
        Assert.Single(asked);
    }

    [Fact]
    public async Task Group_spacing_is_written_only_for_row_followers()
    {
        ProfileEditorViewModel vm = await Editor();
        vm.AddGroupCommand.Execute(null);
        GroupDraft group = Assert.IsType<GroupDraft>(vm.SelectedItem);
        GroupDto row = group.ToDto();
        Assert.Null(row.Members![0]!.SpacingMm);
        Assert.Equal(150, row.Members![1]!.SpacingMm!.Value.GetDouble());
        Assert.Empty(vm.Problems);

        group.IsHedgehog = true;
        GroupDto hedgehog = group.ToDto();
        Assert.All(hedgehog.Members!, m => Assert.Null(m!.SpacingMm));
        Assert.Equal(["0", "70"], group.Members.Select(m => m.Angle));
        Assert.Empty(vm.Problems);
    }

    [Fact]
    public async Task Dragging_a_spoke_snaps_to_five_degrees()
    {
        ProfileEditorViewModel vm = await Editor();
        GroupDraft hh = vm.Draft.Groups.Single(g => g.Tag == "HH");
        hh.DragSpokeCommand.Execute(new SpokeDrag(1, 93));
        Assert.Equal("95", hh.Members[1].Angle);
        hh.DragSpokeCommand.Execute(new SpokeDrag(1, -7));
        Assert.Equal("355", hh.Members[1].Angle);
        Assert.Equal(355, hh.Sketch[1].AngleDeg);
        Assert.Equal(45, hh.Sketch[1].InclinationDeg);
        Assert.True(vm.IsDirty);
    }

    [Fact]
    public void Row_sketch_offsets_add_up_the_spacings()
    {
        var draft = ProfileDraft.From(standard, new FamilyCatalog());
        GroupDraft row = draft.Groups.Single(g => g.Tag == "ROW");
        Assert.Equal([0, 150, 300], row.Sketch.Select(s => s.OffsetMm));
        Assert.Equal(["TT", "PT", "TI"], row.Sketch.Select(s => s.Tag));
    }

    [Theory]
    [InlineData("PT", "pt-2")]
    [InlineData("Temp. transmitter", "temp-transmitter")]
    [InlineData("Ø!!", "item")]
    public void New_ids_are_unused_slugs(string from, string expected) =>
        Assert.Equal(expected, ProfileEditorViewModel.NewId(from, ["pt", "tt"]));

    [Fact]
    public void A_null_from_the_member_combo_is_not_a_pick()
    {
        var member = new MemberDraft { InstrumentId = "ti" };
        member.PickedInstrumentId = null; // WPF writes null when the id is not among the choices
        Assert.Equal("ti", member.InstrumentId);
        member.PickedInstrumentId = "pt";
        Assert.Equal("pt", member.InstrumentId);
    }

    [Fact]
    public void Unique_names_count_up() =>
        Assert.Equal("New group 3", ProfileEditorViewModel.UniqueName("New group", ["new group", "New group 2"]));
}
