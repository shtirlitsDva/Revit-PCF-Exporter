using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;
using Norsyn.Instruments.Presentation;
using Norsyn.Instruments.Seeds;
using static Norsyn.Instruments.Tests.TestHelpers;

namespace Norsyn.Instruments.Tests.Presentation;

public sealed class PlacePanelViewModelTests
{
    private readonly InMemoryStore store = new();
    private readonly MemorySettings settings = new();
    private readonly FakePlacement placement = new();
    private readonly List<Maybe<ProfileName>> editorOpened = [];
    private readonly Profile nn = StarterProfiles.All().Single(p => p.Name.Value == "NN 2022 C02");
    private FakeModel model = new(ModelInventory.Empty);
    private readonly ProfileLibrary library;

    public PlacePanelViewModelTests() => library = new ProfileLibrary(store);

    private async Task<PlacePanelViewModel> Panel(params string[] missing)
    {
        foreach (Profile p in StarterProfiles.All().Take(3)) store.Save(p, Maybe<ProfileName>.None);
        model = new FakeModel(FakeModel.With(nn, missing));
        settings.Current = new PanelSettings(Ok(ProfileName.Create("NN 2022 C02")), SnapStep.Fifteen);
        var vm = new PlacePanelViewModel(library, model, placement, settings, n => editorOpened.Add(n));
        await vm.InitializeAsync();
        return vm;
    }

    [Fact]
    public async Task Remembered_profile_is_selected_and_listed()
    {
        PlacePanelViewModel vm = await Panel();
        Assert.Equal(3, vm.Profiles.Count);
        Assert.Equal("NN 2022 C02", vm.SelectedProfile?.DisplayName);
        Assert.Equal(9, vm.Instruments.Count);
        Assert.Equal(["ROW", "HH"], vm.Groups.Select(g => g.Tag));
        Assert.Equal("Tap DN15 → DN15-SM-EL_2022 → Sitrans_P200_2022", vm.Instruments[0].Detail);
        Assert.False(vm.HasCheckLine);
    }

    [Fact]
    public async Task Missing_types_grey_out_instruments_and_their_groups()
    {
        PlacePanelViewModel vm = await Panel("WIKA.Termometer.A52.100: Standard", "FlowSwitch: Standard");
        PlaceItem ti = vm.Instruments.Single(i => i.Tag == "TI");
        Assert.False(ti.IsAvailable);
        Assert.Equal("Missing: WIKA.Termometer.A52.100: Standard", ti.ShownDetail);
        Assert.False(vm.Groups.Single(g => g.Tag == "ROW").IsAvailable);
        Assert.True(vm.Groups.Single(g => g.Tag == "HH").IsAvailable);
        Assert.True(vm.HasCheckLine);
        Assert.Equal("▲ 2 family types missing in this model. TI and FS can't be placed.", vm.CheckLine.Text); // mockup A
    }

    [Fact]
    public async Task Model_change_runs_the_family_check_again()
    {
        PlacePanelViewModel vm = await Panel("FlowSwitch: Standard");
        Assert.False(vm.Instruments.Single(i => i.Tag == "FS").IsAvailable);
        model.Inventory = FakeModel.With(nn);
        model.RaiseChanged();
        await Task.Yield();
        Assert.True(vm.Instruments.Single(i => i.Tag == "FS").IsAvailable);
    }

    [Fact]
    public async Task The_panel_counts_connectors_of_the_selected_profiles_types_only()
    {
        PlacePanelViewModel vm = await Panel();
        Assert.True(model.Reads[^1] is CountListed listed
                    && listed.Types.Select(t => t.Value).Order().SequenceEqual(ModelInventory.TypesUsedBy(nn).Select(t => t.Value).Order()));
        Assert.NotNull(vm.SelectedProfile);
    }

    [Fact]
    public async Task A_model_change_during_placement_is_read_after_it_ends()
    {
        PlacePanelViewModel vm = await Panel("FlowSwitch: Standard");
        int readsBefore = model.Reads.Count;
        placement.DuringPick = _ =>
        {
            model.Inventory = FakeModel.With(nn);
            model.RaiseChanged(); // Revit is busy placing: no read now
            Assert.Equal(readsBefore, model.Reads.Count);
        };
        await vm.PlaceItemCommand.ExecuteAsync(vm.Instruments.Single(i => i.Tag == "PT"));
        await Task.Yield();
        Assert.Equal(readsBefore + 1, model.Reads.Count);
        Assert.True(vm.Instruments.Single(i => i.Tag == "FS").IsAvailable);
    }

    [Fact]
    public async Task Search_filters_instruments_and_groups()
    {
        PlacePanelViewModel vm = await Panel();
        vm.Search = "temp";
        Assert.Equal(["TT", "TT"], vm.Instruments.Select(i => i.Tag));
        Assert.Empty(vm.Groups);
        vm.Search = "hedgehog";
        Assert.Empty(vm.Instruments);
        Assert.Single(vm.Groups);
    }

    [Fact]
    public async Task Place_runs_the_jig_and_reports()
    {
        PlacePanelViewModel vm = await Panel();
        vm.SelectedItem = vm.Instruments.Single(i => i.Tag == "PT");
        Assert.Equal("Place PT", vm.PlaceText);
        placement.Commits = 2;
        await vm.PlaceCommand.ExecuteAsync(null);

        Assert.Equal("Place PT", placement.Requests.Single().UndoName);
        Assert.True(placement.Requests[0].Plan is SinglePlan { Instrument.Tag.Value: "PT" });
        Assert.Equal(StatusKind.Ok, vm.Status.Kind);
        Assert.Equal("Placed 2 × PT Pressure transmitter.", vm.Status.Text);
        Assert.False(vm.Jig.IsActive);
    }

    [Fact]
    public async Task While_Revit_waits_for_the_first_pick_the_panel_is_placing()
    {
        PlacePanelViewModel vm = await Panel();
        var firstPick = new TaskCompletionSource<bool>();
        placement.FirstPick = firstPick;
        PlaceItem pt = vm.Instruments.Single(i => i.Tag == "PT");
        vm.SelectedItem = pt;

        Task run = vm.PlaceCommand.ExecuteAsync(null);
        Assert.True(vm.IsPlacing);
        Assert.False(vm.Jig.IsActive);              // no pipe picked yet, so no dial
        Assert.True(vm.ShowStopBeforePick);
        Assert.False(vm.PlaceCommand.CanExecute(null));
        await vm.PlaceItemCommand.ExecuteAsync(vm.Instruments.Single(i => i.Tag == "PI")); // a double-click meanwhile
        Assert.Single(placement.Requests);
        Assert.Same(pt, vm.SelectedItem);
        Assert.False(vm.ConfirmClose());

        firstPick.SetResult(true);
        await run;
        Assert.False(vm.IsPlacing);
        Assert.True(vm.ConfirmClose());
    }

    [Fact]
    public async Task A_run_that_throws_leaves_the_panel_usable()
    {
        PlacePanelViewModel vm = await Panel();
        placement.Throws = true;
        vm.SelectedItem = vm.Instruments.Single(i => i.Tag == "PT");
        await vm.PlaceCommand.ExecuteAsync(null);
        Assert.False(vm.IsPlacing);
        Assert.False(vm.Jig.IsActive);
        Assert.True(vm.ConfirmClose());
        Assert.True(vm.PlaceCommand.CanExecute(null));
        Assert.Equal(StatusKind.Warn, vm.Status.Kind);
        Assert.Contains("external event was disposed", vm.Status.Text);
    }

    [Fact]
    public async Task A_problem_during_the_jig_shows_on_the_jig_status_line()
    {
        PlacePanelViewModel vm = await Panel();
        placement.DuringPick = _ => vm.ReportProblem("The preview could not be drawn.");
        vm.SelectedItem = vm.Instruments.Single(i => i.Tag == "PT");
        await vm.PlaceCommand.ExecuteAsync(null);
        Assert.Equal(StatusLine.Warn("The preview could not be drawn."), vm.Jig.Status);
    }

    [Fact]
    public async Task Unavailable_instrument_is_not_placed_and_says_why()
    {
        PlacePanelViewModel vm = await Panel("FlowSwitch: Standard");
        await vm.PlaceItemCommand.ExecuteAsync(vm.Instruments.Single(i => i.Tag == "FS"));
        Assert.Empty(placement.Requests);
        Assert.Equal(StatusKind.Warn, vm.Status.Kind);
        Assert.Contains("Missing: FlowSwitch: Standard", vm.Status.Text);
    }

    [Fact]
    public async Task Editor_save_is_picked_up_at_once()
    {
        // The composition root gives both windows the same library, so an editor save reaches the panel.
        var library = new ProfileLibrary(store);
        foreach (Profile p in StarterProfiles.All().Take(3)) store.Save(p, Maybe<ProfileName>.None);
        var vm = new PlacePanelViewModel(library, model, placement, settings, _ => { });
        await vm.InitializeAsync();
        library.Save(StarterProfiles.All()[5], Maybe<ProfileName>.None);
        Assert.Equal(4, vm.Profiles.Count);
    }

    [Fact]
    public async Task An_editor_save_keeps_the_selected_instrument_selected()
    {
        PlacePanelViewModel vm = await Panel();
        vm.SelectedItem = vm.Instruments.Single(i => i.Tag == "TI");
        library.Save(nn, nn.Name);
        Assert.Equal("NN 2022 C02", vm.SelectedProfile?.Name);
        Assert.True(vm.SelectedItem is { Tag: "TI", IsGroup: false });
        Assert.Same(vm.SelectedItem, vm.Instruments.Single(i => i.Tag == "TI")); // the rebuilt row, not the old one
    }

    [Fact]
    public async Task Renaming_the_selected_profile_in_the_editor_keeps_it_selected()
    {
        PlacePanelViewModel vm = await Panel();
        vm.SelectedItem = vm.Groups.Single(g => g.Tag == "ROW");
        var renamed = new Profile(Ok(ProfileName.Create("NN 2022 C02 site B")), nn.Instruments, nn.Groups);
        Assert.True(library.Save(renamed, nn.Name).IsSuccess);
        Assert.Equal("NN 2022 C02 site B", vm.SelectedProfile?.Name);
        Assert.True(vm.SelectedItem is { Tag: "ROW", IsGroup: true });
        Assert.Equal("NN 2022 C02 site B", settings.Current.LastProfile.Value.Value);
    }

    [Fact]
    public async Task A_broken_profile_clears_the_family_check_line()
    {
        PlacePanelViewModel vm = await Panel("FlowSwitch: Standard");
        Assert.True(vm.HasCheckLine);
        vm.SelectedProfile = new ProfileChoice("Bad", Maybe<Profile>.None, "Line 3: the JSON is not valid.");
        Assert.False(vm.HasCheckLine);
        Assert.Equal("", vm.CheckLine.Text);
        Assert.Equal("Bad ▲", vm.SelectedProfile.DisplayName);
        Assert.Empty(vm.Items);
    }

    [Fact]
    public async Task A_settings_file_that_cannot_be_written_is_reported()
    {
        PlacePanelViewModel vm = await Panel();
        settings.Failure = InstrumentsError.Io("settings.write", "The panel settings could not be saved: access denied.");
        vm.Jig.StepOptions.Single(o => o.Step == SnapStep.FortyFive).IsSelected = true;
        Assert.Equal(StatusKind.Warn, vm.Status.Kind);
        Assert.Contains("could not be saved", vm.Status.Text);
    }

    [Fact]
    public async Task A_refused_close_during_the_jig_says_why_on_the_jig_status_line()
    {
        PlacePanelViewModel vm = await Panel();
        Assert.True(vm.ConfirmClose());
        bool? closed = null;
        string shown = "";
        placement.DuringPick = _ =>
        {
            closed = vm.ConfirmClose();
            shown = vm.Jig.Status.Text; // the jig shows: its status line is the visible one
        };
        await vm.PlaceItemCommand.ExecuteAsync(vm.Instruments[0]);
        Assert.False(closed);
        Assert.Contains("Placing is still running", shown);
    }

    [Fact]
    public async Task A_settings_failure_during_the_jig_shows_on_the_jig_status_line()
    {
        PlacePanelViewModel vm = await Panel();
        settings.Failure = InstrumentsError.Io("settings.write", "The panel settings could not be saved: access denied.");
        string shown = "";
        placement.DuringPick = _ =>
        {
            vm.Jig.StepOptions.Single(o => o.Step == SnapStep.FortyFive).IsSelected = true;
            shown = vm.Jig.Status.Text;
        };
        await vm.PlaceItemCommand.ExecuteAsync(vm.Instruments[0]);
        Assert.Contains("could not be saved", shown);
    }

    [Fact]
    public async Task What_the_run_reports_before_the_jig_shows_appears_on_the_panel_status_line()
    {
        PlacePanelViewModel vm = await Panel();
        vm.Jig.Report(StatusLine.Warn("That pipe is curved. Pick a point on a straight pipe, or press Esc to stop."));
        Assert.Equal(StatusKind.Warn, vm.Status.Kind);
        Assert.StartsWith("That pipe is curved.", vm.Status.Text);
    }

    [Fact]
    public async Task The_same_report_in_a_second_run_shows_again_on_the_panel_line()
    {
        PlacePanelViewModel vm = await Panel();
        StatusLine notAPipe = StatusLine.Warn("That is not a pipe. Pick another point on a pipe, or press Esc to stop.");
        vm.Jig.Report(notAPipe);
        await vm.PlaceItemCommand.ExecuteAsync(vm.Instruments[0]); // run B starts with its own text
        placement.FirstPick = new TaskCompletionSource<bool>();
        Task run = vm.PlaceItemCommand.ExecuteAsync(vm.Instruments[0]);
        vm.Jig.Report(notAPipe); // the same unusable pick again, before the jig shows
        Assert.Equal(notAPipe, vm.Status);
        placement.FirstPick.Value.SetResult(true);
        await run;
    }

    [Fact]
    public async Task Empty_folder_offers_the_starter_profiles()
    {
        model = new FakeModel(ModelInventory.Empty);
        var vm = new PlacePanelViewModel(new ProfileLibrary(store), model, placement, settings, _ => { });
        await vm.InitializeAsync();
        Assert.True(vm.OfferStarters);
        vm.InstallStartersCommand.Execute(null);
        Assert.Equal(8, vm.Profiles.Count);
        Assert.False(vm.OfferStarters);
    }

    [Fact]
    public async Task Edit_opens_the_editor_on_the_selected_profile()
    {
        PlacePanelViewModel vm = await Panel();
        vm.EditCommand.Execute(null);
        Assert.Equal("NN 2022 C02", editorOpened.Single().Value.Value);
    }

    [Fact]
    public async Task Snap_step_is_remembered()
    {
        PlacePanelViewModel vm = await Panel();
        vm.Jig.StepOptions.Single(o => o.Step == SnapStep.FortyFive).IsSelected = true;
        Assert.Equal(SnapStep.FortyFive, settings.Current.SnapStep);
    }
}

public sealed class JigViewModelTests
{
    private static readonly PipeFrame East = Pipe(Vec3.UnitX);
    private static readonly PipeFrame West = Pipe(-Vec3.UnitX);
    private static readonly PlacementPlan Tt45 = PlacementPlans.For(Instrument("tt45", 45));

    [Fact]
    public void Cursor_and_dial_set_the_snapped_angle_and_raise_a_turn()
    {
        var jig = new JigViewModel(SnapStep.Fifteen);
        var changes = new List<PoseChange>();
        jig.PoseChanged += (_, c) => changes.Add(c);
        jig.Begin(Tt45, East, CommitBy.ViewClick);

        jig.FollowCursor(new CursorReading(Deg(62), PipeFlatOnScreen: false));
        Assert.Equal(60, jig.Angle.Degrees);
        Assert.Equal("60°", jig.AngleReadout);
        Assert.Equal("60° from up, clockwise", jig.AngleName);

        jig.DialClickedCommand.Execute(new DialClick(10, 0));
        Assert.Equal("Right, looking downstream", jig.AngleName);
        Assert.Equal([PoseChange.Angle, PoseChange.Angle], changes);
    }

    [Fact]
    public void The_dial_takes_over_from_the_cursor_until_the_next_pick()
    {
        // Decision 11: in a plan view the cursor gives only the visible sides; the dial must be able to set any angle and
        // the click in the view must place it.
        var jig = new JigViewModel(SnapStep.Fifteen);
        jig.Begin(Tt45, East, CommitBy.ViewClick, pipeFlatOnScreen: true);
        jig.FollowCursor(new CursorReading(Deg(90), PipeFlatOnScreen: true));
        jig.DialClickedCommand.Execute(new DialClick(0, -10)); // Up
        Assert.Equal(0, jig.Angle.Degrees);
        Assert.Contains("Click in the view to place it there", jig.Status.Text);
        jig.FollowCursor(new CursorReading(Deg(270), PipeFlatOnScreen: true)); // the click lands left of the pipe
        Assert.Equal(0, jig.Angle.Degrees);

        jig.WaitingForPipe();
        jig.Begin(Tt45, East, CommitBy.ViewClick, pipeFlatOnScreen: true);
        jig.FollowCursor(new CursorReading(Deg(270), PipeFlatOnScreen: true));
        Assert.Equal(270, jig.Angle.Degrees);
    }

    [Fact]
    public void In_a_view_that_shows_the_pipe_round_the_cursor_keeps_turning_after_a_dial_click()
    {
        // Placement step 3: moving the cursor turns the preview; the dial jumps to an angle.
        var jig = new JigViewModel(SnapStep.Fifteen);
        jig.Begin(Tt45, East, CommitBy.ViewClick);
        jig.DialClickedCommand.Execute(new DialClick(10, 0)); // Right
        Assert.Equal(90, jig.Angle.Degrees);
        jig.FollowCursor(new CursorReading(Deg(135), PipeFlatOnScreen: false));
        Assert.Equal(135, jig.Angle.Degrees);
    }

    [Fact]
    public void A_dial_click_between_picks_does_not_take_over_or_ask_for_a_click()
    {
        var jig = new JigViewModel(SnapStep.Fifteen);
        jig.Begin(Tt45, East, CommitBy.ViewClick, pipeFlatOnScreen: true);
        jig.WaitingForPipe(); // placed; Revit waits for the next pipe
        StatusLine before = jig.Status;
        jig.DialClickedCommand.Execute(new DialClick(0, -10));
        Assert.Equal(before, jig.Status);
    }

    [Fact]
    public void Every_report_is_raised_also_when_it_repeats()
    {
        var jig = new JigViewModel(SnapStep.Fifteen);
        var reported = new List<StatusLine>();
        jig.Reported += (_, s) => reported.Add(s);
        StatusLine notAPipe = StatusLine.Warn("That is not a pipe.");
        jig.Report(notAPipe);
        jig.Report(notAPipe);
        Assert.Equal([notAPipe, notAPipe], reported);
    }

    [Fact]
    public void Flip_changes_the_shape_and_shows_only_for_inclined_chains()
    {
        var jig = new JigViewModel(SnapStep.Fifteen);
        jig.Begin(PlacementPlans.For(Instrument("pt")), East, CommitBy.ViewClick);
        Assert.False(jig.ShowLean);

        jig.Begin(Tt45, East, CommitBy.ViewClick);
        Assert.True(jig.ShowLean);
        var changes = new List<PoseChange>();
        jig.PoseChanged += (_, c) => changes.Add(c);
        jig.FlipLeanCommand.Execute(null);
        Assert.Equal(AlongPipe.Upstream, jig.Lean);
        Assert.Equal("Tip points upstream", jig.LeanText);
        Assert.Equal([PoseChange.Shape], changes);
    }

    [Fact]
    public void Next_pick_starts_from_the_last_placement_mirrored_on_a_reversed_pipe()
    {
        var jig = new JigViewModel(SnapStep.Fifteen);
        jig.Begin(Tt45, East, CommitBy.ViewClick);
        jig.FollowCursor(new CursorReading(Deg(60), false));
        jig.FlipLeanCommand.Execute(null);
        jig.Committed(East, jig.Pose);
        Assert.Equal("Last used · 60° from up, clockwise", jig.StartAtText);

        JigPose next = jig.Begin(Tt45, West, CommitBy.ViewClick);
        Assert.Equal(300, next.Angle.Degrees);
        Assert.Equal(AlongPipe.Downstream, next.Lean); // upstream on the east pipe = downstream on the west pipe
    }

    [Fact]
    public void Changing_the_step_resnaps_the_angle()
    {
        var jig = new JigViewModel(SnapStep.Five);
        jig.Begin(Tt45, East, CommitBy.ViewClick);
        jig.FollowCursor(new CursorReading(Deg(35), false));
        jig.Step = SnapStep.FortyFive;
        Assert.Equal(45, jig.Angle.Degrees);
        Assert.True(jig.StepOptions.Single(o => o.Step == SnapStep.FortyFive).IsSelected);
    }

    [Fact]
    public void Panel_commit_mode_shows_Place_here_and_raises_it()
    {
        var jig = new JigViewModel(SnapStep.Fifteen);
        int placed = 0, stopped = 0;
        jig.PlaceRequested += (_, _) => placed++;
        jig.StopRequested += (_, _) => stopped++;

        jig.Begin(Tt45, East, CommitBy.ViewClick);
        Assert.False(jig.ShowPlaceHere);
        Assert.Equal("Click in view: place · Esc: stop · Click the dial: set angle", jig.KeyHints);

        jig.Begin(Tt45, East, CommitBy.PanelButton);
        Assert.True(jig.ShowPlaceHere);
        jig.TurnOnCommand.Execute(null);
        Assert.Equal(15, jig.Angle.Degrees);
        jig.PlaceHereCommand.Execute(null);
        jig.StopCommand.Execute(null);
        Assert.Equal((1, 1), (placed, stopped));
    }

    [Fact]
    public void Row_groups_show_the_row_direction()
    {
        var jig = new JigViewModel(SnapStep.Fifteen);
        Profile standard = StarterProfiles.All()[0];
        jig.Begin(PlacementPlans.For(standard.Groups[0], standard), East, CommitBy.ViewClick);
        Assert.True(jig.ShowRowDirection);
        jig.FlipRowDirectionCommand.Execute(null);
        Assert.Equal("Row runs upstream", jig.RowDirectionText);
    }
}
