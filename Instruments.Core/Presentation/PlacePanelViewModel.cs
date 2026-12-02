using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;
using Norsyn.Instruments.Seeds;

namespace Norsyn.Instruments.Presentation;

/// <summary>
/// A profile in the panel's combo: a valid profile, or a broken file that explains itself in the tooltip.
/// <see cref="Name"/> is the profile (file) name, used to find it again; <see cref="DisplayName"/> adds the ▲.
/// </summary>
public sealed record ProfileChoice(string Name, Maybe<Profile> Profile, string ToolTip)
{
    public bool IsAvailable => Profile.HasValue;

    public string DisplayName => IsAvailable ? Name : Name + " ▲";

    public bool IsNamed(string name) => string.Equals(Name, name, StringComparison.OrdinalIgnoreCase);

    public static ProfileChoice From(ProfileFile file) => file switch
    {
        ValidProfileFile valid => new ProfileChoice(valid.Profile.Name.Value, valid.Profile, valid.Path),
        BrokenProfileFile broken => new ProfileChoice(broken.DisplayName, Maybe<Profile>.None, broken.Error.FullText),
    };
}

/// <summary>One row of the panel's list: an instrument or a group.</summary>
public sealed partial class PlaceItem(string tag, string name, string detail, bool isGroup, PlacementPlan plan, Readiness readiness)
    : ObservableObject
{
    public string Tag { get; } = tag;

    public string Name { get; } = name;

    /// <summary>Chain text ("Tap DN15 → DN15-SM-EL_2022 → Sitrans_P200_2022") or group summary.</summary>
    public string Detail { get; } = detail;

    public bool IsGroup { get; } = isGroup;

    public bool IsInstrument => !IsGroup;

    /// <summary>The list section the row sits in.</summary>
    public string Section => IsGroup ? "Groups" : "Instruments";

    public PlacementPlan Plan { get; } = plan;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAvailable), nameof(IsBlocked), nameof(ToolTip), nameof(ShownDetail))]
    public partial Readiness Readiness { get; set; } = readiness;

    public bool IsAvailable => Readiness is Ready;

    /// <summary>Marked ▲ in the list (mockup A).</summary>
    public bool IsBlocked => !IsAvailable;

    /// <summary>
    /// The detail line. An instrument the model can't place shows "Missing: …" instead (mockup A); a flagged group keeps
    /// its summary and only gains the ▲ and the tooltip.
    /// </summary>
    public string ShownDetail => (IsGroup, Readiness) switch
    {
        (_, Ready) => Detail,
        (true, NotReady) => Detail,
        (false, NotReady { Missing.Count: > 0 } notReady) => "Missing: " + string.Join(", ", notReady.Missing),
        (false, NotReady) => "Can't be placed in this model",
    };

    public string ToolTip => Readiness switch
    {
        Ready => Detail,
        NotReady notReady => notReady.Text,
    };

    public bool Matches(string search) =>
        search.Length == 0
        || Tag.Contains(search, StringComparison.CurrentCultureIgnoreCase)
        || Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
        || Detail.Contains(search, StringComparison.CurrentCultureIgnoreCase);
}

/// <summary>
/// The place panel (spec, place-panel): profile combo with Edit…, family check, search, the Instruments and Groups
/// lists, snap step, start angle, Place, status line, and the jig while placing.
/// </summary>
public sealed partial class PlacePanelViewModel : ObservableObject
{
    private readonly ProfileLibrary library;
    private readonly IModelSource model;
    private readonly IPlacementService placement;
    private readonly ISettingsStore settings;
    private readonly Action<Maybe<ProfileName>> openEditor;
    private List<PlaceItem> allItems = [];
    private ModelInventory inventory = ModelInventory.Empty;
    private bool modelRead;
    /// <summary>The model changed while a placement held Revit: read it again when the placement ends.</summary>
    private bool modelReadPending;

    public PlacePanelViewModel(ProfileLibrary library, IModelSource model, IPlacementService placement, ISettingsStore settings,
        Action<Maybe<ProfileName>> openEditor)
    {
        this.library = library;
        this.model = model;
        this.placement = placement;
        this.settings = settings;
        this.openEditor = openEditor;
        PanelSettings saved = settings.Load();
        Jig = new JigViewModel(saved.SnapStep);
        Jig.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(JigViewModel.Step)) Guard(SaveSettings);
        };
        library.Changed += (_, change) => Guard(() => ReloadProfiles(change.Rename));
        model.ModelChanged += (_, _) => EntryGuard.Fire(RefreshModelAsync, Show);
        Jig.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(JigViewModel.IsActive)) OnPropertyChanged(nameof(ShowStopBeforePick));
        };
        // The other direction of the one status line: what the run reports while the jig is not shown yet (Revit
        // waits for the first pick) appears on the panel's line.
        Jig.Reported += (_, status) =>
        {
            if (!Jig.IsActive) Status = status;
        };
    }

    /// <summary>
    /// From the Place click until the run ends, also while Revit waits for the first pipe pick (before the jig shows):
    /// Place and the list are off, the panel refuses to close, and model reads wait (the API is held by the pick).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotPlacing), nameof(ShowStopBeforePick))]
    [NotifyCanExecuteChangedFor(nameof(PlaceCommand))]
    public partial bool IsPlacing { get; private set; }

    public bool IsNotPlacing => !IsPlacing;

    /// <summary>Waiting for the first pipe pick: the jig is not shown yet, so the idle section offers Stop.</summary>
    public bool ShowStopBeforePick => IsPlacing && !Jig.IsActive;

    public JigViewModel Jig { get; }

    public ObservableCollection<ProfileChoice> Profiles { get; } = [];

    public ObservableCollection<PlaceItem> Instruments { get; } = [];

    public ObservableCollection<PlaceItem> Groups { get; } = [];

    /// <summary>Instruments then groups, as the view lists them (grouped by <see cref="PlaceItem.Section"/>).</summary>
    public ObservableCollection<PlaceItem> Items { get; } = [];

    public string Folder => library.Folder;

    /// <summary>WPF binding edge: null while nothing is selected.</summary>
    [ObservableProperty]
    public partial ProfileChoice? SelectedProfile { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlaceText))]
    [NotifyCanExecuteChangedFor(nameof(PlaceCommand))]
    public partial PlaceItem? SelectedItem { get; set; }

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    /// <summary>The family-check summary under the profile combo; empty when everything is found.</summary>
    [ObservableProperty]
    public partial StatusLine CheckLine { get; private set; } = StatusLine.Info("");

    [ObservableProperty]
    public partial bool HasCheckLine { get; private set; }

    [ObservableProperty]
    public partial StatusLine Status { get; private set; } = StatusLine.Info("");

    /// <summary>The profiles folder is empty or missing: offer "Install starter profiles".</summary>
    [ObservableProperty]
    public partial bool OfferStarters { get; private set; }

    public string PlaceText => SelectedItem is { } item ? $"Place {item.Tag}" : "Place";

    /// <summary>Called once by the window after it is shown.</summary>
    public Task InitializeAsync() => GuardAsync(async () =>
    {
        ReloadProfiles(Maybe<ProfileRename>.None);
        await RefreshModelAsync();
    });

    /// <summary>
    /// A Revit edge hit a problem outside a request (preview drawing, a model event): shown on the status line that is
    /// visible now, the jig's while it shows.
    /// </summary>
    public void ReportProblem(string text) => Show(StatusLine.Warn(text));

    /// <summary>The window is closing: refused while a placement holds Revit (Esc or Stop ends it first).</summary>
    public bool ConfirmClose()
    {
        if (!IsPlacing) return true;
        Show(StatusLine.Warn("Placing is still running. Press Esc in the view, or Stop, before closing."));
        return false;
    }

    /// <summary>
    /// The panel has one status line (spec, implementation-choices: placement run state): the jig's while the jig
    /// shows, the panel's otherwise. Everything the panel says while it may be placing goes through here.
    /// </summary>
    private void Show(StatusLine status)
    {
        if (Jig.IsActive) Jig.Report(status);
        else Status = status;
    }

    [RelayCommand]
    private void Edit() => Guard(() => openEditor(SelectedProfile?.Profile.Map(p => p.Name) ?? Maybe<ProfileName>.None));

    [RelayCommand]
    private void InstallStarters() => Guard(() =>
        Status = library.InstallStarters(StarterProfiles.All()).Match(
            () => StatusLine.Ok($"Starter profiles installed in {library.Folder}."),
            e => StatusLine.Warn(e.FullText)));

    [RelayCommand(CanExecute = nameof(CanPlace))]
    private Task PlaceAsync() => SelectedItem is { } item ? PlaceItemAsync(item) : Task.CompletedTask;

    private bool CanPlace() => SelectedItem is not null && !IsPlacing;

    /// <summary>Double-click on a list row: select it and place straight away.</summary>
    [RelayCommand]
    private Task PlaceItemAsync(PlaceItem item) => GuardAsync(async () =>
    {
        if (IsPlacing) return; // one run at a time (a double-click while Revit waits for the first pick)
        SelectedItem = item;
        if (item.Readiness is NotReady notReady)
        {
            Status = StatusLine.Warn($"{item.Tag} {item.Name} can't be placed: {notReady.Text}");
            return;
        }
        Status = StatusLine.Info("Pick a point on a pipe. The preview starts at the last angle used.");
        Result<PlacementOutcome, InstrumentsError> result;
        IsPlacing = true;
        try
        {
            result = await placement.PlaceAsync(new PlacementRequest(item.Plan, $"Place {item.Tag}"), Jig);
        }
        finally
        {
            // Also when the run threw: the panel must never stay stuck in "placing".
            Jig.End();
            IsPlacing = false;
        }
        Status = result.Match(
            outcome => outcome.Placed == 0
                ? StatusLine.Info($"Stopped. Click Place {item.Tag} to start again.")
                : StatusLine.Ok($"Placed {outcome.Placed} × {item.Tag} {item.Name}."),
            error => StatusLine.Warn(error.FullText));
    });

    partial void OnSelectedProfileChanged(ProfileChoice? value)
    {
        Guard(() =>
        {
            SaveSettings();
            RebuildItems();
            if (value is { Profile.HasNoValue: true })
                Show(StatusLine.Warn(value.ToolTip)); // an editor save can break the profile during a run
        });
        // The new profile's types need their connectors counted (spec: the check runs when a profile is selected).
        if (value is { Profile.HasValue: true })
            EntryGuard.Fire(RefreshModelAsync, Show);
    }

    partial void OnSearchChanged(string value) => Guard(ApplyFilter);

    private void Guard(Action work) => EntryGuard.Run(work, Show);

    private Task GuardAsync(Func<Task> work) => EntryGuard.RunAsync(work, Show);

    /// <summary>
    /// Lists the profiles again (start, or the library changed). The selected profile stays selected, also when the
    /// save renamed it, and so does the selected instrument or group when the profile still has one of that name.
    /// </summary>
    private void ReloadProfiles(Maybe<ProfileRename> rename)
    {
        string was = SelectedProfile?.Name ?? settings.Load().LastProfile.Match(n => n.Value, () => "");
        string keep = rename.Where(r => string.Equals(r.From.Value, was, StringComparison.OrdinalIgnoreCase))
            .Match(r => r.To.Value, () => was);
        Maybe<(bool IsGroup, string Name)> keepItem = SelectedItem is { } item ? (item.IsGroup, item.Name) : Maybe<(bool, string)>.None;
        Result<IReadOnlyList<ProfileFile>, InstrumentsError> listed = library.List();
        Profiles.Clear();
        if (listed.IsFailure)
        {
            OfferStarters = listed.Error.Kind == ErrorKind.NotFound;
            Show(StatusLine.Warn(listed.Error.FullText));
            SelectedProfile = null;
            return;
        }
        foreach (ProfileFile file in listed.Value) Profiles.Add(ProfileChoice.From(file));
        OfferStarters = Profiles.Count == 0;
        if (OfferStarters)
            Show(StatusLine.Info($"No profiles in {library.Folder} yet. Install the starter profiles, or make one with Edit…."));
        Maybe<ProfileChoice> same = Profiles.TryFirst(p => p.IsNamed(keep));
        SelectedProfile = same.Or(Profiles.TryFirst(p => p.IsAvailable)).Match(p => (ProfileChoice?)p, () => null);
        RebuildItems(); // the selection may be unchanged while the profile's content changed
        if (same.HasValue)
            SelectedItem = keepItem
                .Bind(k => allItems.TryFirst(i => i.IsGroup == k.IsGroup && i.Name == k.Name))
                .Where(i => Items.Contains(i)) // not hidden by the search
                .Match(i => (PlaceItem?)i, () => null);
    }

    /// <summary>The model changed while a placement held Revit: read it now.</summary>
    partial void OnIsPlacingChanged(bool value)
    {
        if (!value && modelReadPending)
            EntryGuard.Fire(RefreshModelAsync, Show);
    }

    private async Task RefreshModelAsync()
    {
        if (IsPlacing)
        {
            modelReadPending = true;
            return;
        }
        modelReadPending = false;
        IReadOnlyCollection<FamilyTypeName> used = SelectedProfile?.Profile.Match(ModelInventory.TypesUsedBy, () => []) ?? [];
        Result<ModelInventory, InstrumentsError> read = await model.ReadAsync(new CountListed(used));
        modelRead = read.IsSuccess;
        inventory = read.IsSuccess ? read.Value : ModelInventory.Empty;
        if (read.IsFailure)
            Show(StatusLine.Warn(read.Error.FullText)); // a read that ends after a run started goes to the jig's line
        RecheckItems();
    }

    private void RebuildItems()
    {
        allItems = SelectedProfile?.Profile.Match(BuildItems, () => []) ?? [];
        RecheckItems();
    }

    private List<PlaceItem> BuildItems(Profile profile) =>
    [
        .. profile.Instruments.Select(i => new PlaceItem(i.Tag.Value, i.Name.Value, i.ChainText, false,
            PlacementPlans.For(i), ModelCheck.Check(i, inventory))),
        .. profile.Groups.Select(g => new PlaceItem(g.Tag.Value, g.Name.Value, GroupSummary(g), true,
            PlacementPlans.For(g, profile), ModelCheck.Check(g, profile, inventory))),
    ];

    private void RecheckItems()
    {
        Maybe<Profile> selected = SelectedProfile?.Profile ?? Maybe<Profile>.None;
        selected.Match(
            profile =>
            {
                foreach ((PlaceItem item, Readiness readiness) in allItems.Zip(ReadinessOf(profile)))
                    item.Readiness = readiness;
                UpdateCheckLine(profile);
            },
            () =>
            {
                // A broken profile or none: there is nothing to check (its problem is on the status line).
                CheckLine = StatusLine.Info("");
                HasCheckLine = false;
            });
        ApplyFilter();
    }

    private IEnumerable<Readiness> ReadinessOf(Profile profile) =>
        profile.Instruments.Select(i => ModelCheck.Check(i, inventory))
            .Concat(profile.Groups.Select(g => ModelCheck.Check(g, profile, inventory)));

    private void UpdateCheckLine(Profile profile)
    {
        if (!modelRead)
        {
            CheckLine = StatusLine.Warn("No model is open, so the families can't be checked.");
            HasCheckLine = true;
            return;
        }
        MissingCounts missing = ModelCheck.CountMissing(profile, inventory);
        List<string> blocked = [.. profile.Instruments.Where(i => ModelCheck.Check(i, inventory) is NotReady).Select(i => i.Tag.Value).Distinct()];
        HasCheckLine = missing.Total > 0 || blocked.Count > 0;
        CheckLine = HasCheckLine
            ? StatusLine.Warn((missing.Total > 0 ? $"▲ {MissingText(missing)} missing in this model. " : "▲ ")
                              + $"{Join(blocked)} can't be placed.")
            : StatusLine.Info("");
    }

    /// <summary>Mockup A: "2 family types"; a missing pipe type is named as one ("1 family type and 1 pipe type").</summary>
    private static string MissingText(MissingCounts missing) => string.Join(" and ",
        new[] { (Count: missing.FamilyTypes, What: "family type"), (Count: missing.PipeTypes, What: "pipe type") }
            .Where(c => c.Count > 0)
            .Select(c => $"{c.Count} {c.What}{(c.Count == 1 ? "" : "s")}"));

    private void ApplyFilter()
    {
        string search = Search.Trim();
        Maybe<PlaceItem> selected = SelectedItem is { } s ? s : Maybe<PlaceItem>.None;
        Instruments.Clear();
        Groups.Clear();
        Items.Clear();
        foreach (PlaceItem item in allItems.Where(i => i.Matches(search)))
            (item.IsGroup ? Groups : Instruments).Add(item);
        foreach (PlaceItem item in Instruments.Concat(Groups))
            Items.Add(item);
        SelectedItem = selected.Where(s => allItems.Contains(s)).Match(s => (PlaceItem?)s, () => null);
    }

    private void SaveSettings() =>
        settings.Save(new PanelSettings(
                SelectedProfile?.Profile.Map(p => p.Name) ?? Maybe<ProfileName>.None,
                Jig.Step))
            .TapError(e => Show(StatusLine.Warn(e.FullText))); // the snap step can change while the jig shows

    public static string GroupSummary(InstrumentGroup group) => group.Layout switch
    {
        RowLayout row when row.Followers.Select(f => f.Spacing.Value).Distinct().Count() == 1 =>
            $"{row.Followers.Count + 1} instruments, {row.Followers[0].Spacing.Value:0.#} mm apart",
        RowLayout row => $"{row.Followers.Count + 1} instruments in a row",
        HedgehogLayout hedgehog => $"{hedgehog.Members.Count} instruments meeting at one point",
    };

    private static string Join(IReadOnlyList<string> tags) => tags.Count switch
    {
        0 => "Nothing",
        1 => tags[0],
        _ => string.Join(", ", tags.Take(tags.Count - 1)) + " and " + tags[^1],
    };
}
