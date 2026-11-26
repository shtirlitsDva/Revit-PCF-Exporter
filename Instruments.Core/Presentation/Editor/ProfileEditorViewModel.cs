using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Persistence;

namespace Norsyn.Instruments.Presentation.Editor;

/// <summary>The profile being edited: its name and its instruments and groups.</summary>
public sealed partial class ProfileDraft : DraftNode
{
    private readonly FamilyCatalog catalog;

    public ProfileDraft(string name, FamilyCatalog catalog)
    {
        this.catalog = catalog;
        Name = name;
        Instruments.Changed += (_, _) => OnContentChanged();
        Groups.Changed += (_, _) => OnContentChanged();
        Instruments.Faulted += (_, s) => RaiseFaulted(s);
        Groups.Faulted += (_, s) => RaiseFaulted(s);
    }

    [ObservableProperty]
    public partial string Name { get; set; }

    public DraftList<InstrumentDraft> Instruments { get; } = [];

    public DraftList<GroupDraft> Groups { get; } = [];

    /// <summary>Instruments then groups, as the middle list shows them (grouped by Section).</summary>
    public ObservableCollection<DraftNode> Items { get; } = [];

    public string Counts => $"{Instruments.Count} · {Groups.Count}";

    public static ProfileDraft From(Profile profile, FamilyCatalog catalog)
    {
        var draft = new ProfileDraft(profile.Name.Value, catalog);
        foreach (Instrument i in profile.Instruments) draft.Instruments.Add(InstrumentDraft.From(i, catalog));
        foreach (InstrumentGroup g in profile.Groups) draft.Groups.Add(GroupDraft.From(g, draft.FindInstrument));
        return draft;
    }

    public ProfileDto ToDto() => new()
    {
        SchemaVersion = JsonValues.Number(ProfileFactory.SchemaVersion),
        Name = Name,
        Instruments = [.. Instruments.Select(i => (InstrumentDto?)i.ToDto())],
        Groups = [.. Groups.Select(g => (GroupDto?)g.ToDto())],
    };

    public ProfileDraft Copy(string name)
    {
        var copy = new ProfileDraft(name, catalog);
        foreach (InstrumentDraft i in Instruments) copy.Instruments.Add(i.Copy(i.Id, i.Name));
        foreach (GroupDraft g in Groups)
        {
            var group = new GroupDraft(g.Id, copy.FindInstrument) { Name = g.Name, Tag = g.Tag, Layout = g.Layout };
            foreach (MemberDraft m in g.Members) group.Members.Add(m.Copy());
            copy.Groups.Add(group);
        }
        return copy;
    }

    public Maybe<InstrumentDraft> FindInstrument(string id) => Instruments.TryFirst(i => i.Id == id);

    /// <summary>Every id in use: instruments and groups share one namespace (spec, profile file rules).</summary>
    public IEnumerable<string> Ids => Instruments.Select(i => i.Id).Concat(Groups.Select(g => g.Id));

    protected override bool IsViewState(string? propertyName) => propertyName is nameof(Counts);

    private void OnContentChanged()
    {
        if (!Items.SequenceEqual(Instruments.Cast<DraftNode>().Concat(Groups)))
        {
            Items.Clear();
            foreach (DraftNode item in Instruments.Cast<DraftNode>().Concat(Groups)) Items.Add(item);
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Counts)));
        }
        foreach (GroupDraft g in Groups) g.InstrumentsChanged();
        RaiseChanged();
    }
}

/// <summary>A profile in the editor's left list: a file in the folder, or the new profile not saved yet.</summary>
public sealed record EditorProfileEntry(string Name, string Counts, string Marker, Maybe<ProfileName> File, string ToolTip)
{
    public bool IsBroken => Marker == "▲";

    /// <summary>A broken file is dimmed in the list (its tooltip says what to fix).</summary>
    public bool IsAvailable => !IsBroken;
}

/// <summary>
/// The profile editor (spec, editor): profiles (New, Duplicate, Rename, Delete), the profile's instruments and groups,
/// the instrument and group detail panes, validation as you type through the same <see cref="ProfileFactory"/> rules a
/// file gets plus the model rules (<see cref="ModelCheck"/>), and Save / Revert. Save is blocked while problems exist.
/// </summary>
public sealed partial class ProfileEditorViewModel : ObservableObject, IDisposable
{
    public const string NewProfileName = "New profile";

    private readonly ProfileLibrary library;
    private readonly IModelSource model;
    private readonly Func<string, bool> confirm;
    private ModelInventory inventory = ModelInventory.Empty;
    /// <summary>The last model read failed: the model line says why until a read succeeds.</summary>
    private Maybe<InstrumentsError> readFailure;
    private Maybe<ProfileName> loadedName = Maybe<ProfileName>.None;
    private bool switching;

    public ProfileEditorViewModel(ProfileLibrary library, IModelSource model, Func<string, bool> confirm)
    {
        this.library = library;
        this.model = model;
        this.confirm = confirm;
        Draft = NewDraft(NewProfileName);
        library.Changed += OnLibraryChanged;
        model.ModelChanged += OnModelChanged;
    }

    /// <summary>The window closed: stop following the library and the model (they live as long as the panel).</summary>
    public void Dispose()
    {
        library.Changed -= OnLibraryChanged;
        model.ModelChanged -= OnModelChanged;
    }

    private void OnLibraryChanged(object? sender, LibraryChange e) => Guard(ReloadEntries);

    private void OnModelChanged(object? sender, EventArgs e) => EntryGuard.Fire(RefreshModelAsync, s => Status = s);

    public FamilyCatalog Catalog { get; } = new();

    public string Folder => library.Folder;

    public ObservableCollection<EditorProfileEntry> Entries { get; } = [];

    public ObservableCollection<string> Problems { get; } = [];

    /// <summary>WPF binding edge: null while the list has no selection (a new, unsaved profile).</summary>
    [ObservableProperty]
    public partial EditorProfileEntry? SelectedEntry { get; set; }

    [ObservableProperty]
    public partial ProfileDraft Draft { get; private set; }

    /// <summary>WPF binding edge: the instrument or group shown on the right; null when none is selected.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DuplicateItemCommand), nameof(DeleteItemCommand))]
    public partial DraftNode? SelectedItem { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(CanSave))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(RevertCommand))]
    public partial bool IsDirty { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotRenaming))]
    public partial bool IsRenaming { get; set; }

    /// <summary>For the view: the profile name shows as text unless it is being renamed.</summary>
    public bool IsNotRenaming => !IsRenaming;

    [ObservableProperty]
    public partial StatusLine Status { get; private set; } = StatusLine.Info("");

    /// <summary>
    /// The footer's model line for the selected item (spec, implementation-choices: editor footer scope): "✓ All 3 types
    /// found in the active model", what is missing, or why the model could not be read.
    /// </summary>
    [ObservableProperty]
    public partial StatusLine ModelLine { get; private set; } = StatusLine.Info("Reading the active model…");

    public bool HasProblems => Problems.Count > 0;

    public bool CanSave => IsDirty && Problems.Count == 0;

    public string Title => $"{Draft.Name}{(IsDirty ? " ●" : "")}";

    /// <summary>The instruments of the draft, for the group member pickers.</summary>
    public IReadOnlyList<InstrumentDraft> InstrumentChoices => Draft.Instruments;

    /// <summary>Called once by the window; opens the given profile, or the first one.</summary>
    public Task InitializeAsync(Maybe<ProfileName> open) => GuardAsync(async () =>
    {
        ReloadEntries();
        Maybe<EditorProfileEntry> entry = open.Bind(name => Entries.TryFirst(e => e.File.HasValue && e.File.Value.SameAs(name)))
            .Or(Entries.TryFirst(e => !e.IsBroken));
        entry.Match(Open, () => StartNew(NewProfileName));
        await RefreshModelAsync();
    });

    /// <summary>The editor was asked to show another profile (Edit… on the panel with the editor already open).</summary>
    public void Show(Maybe<ProfileName> name) => Guard(() =>
        name.Bind(n => Entries.TryFirst(e => e.File.HasValue && e.File.Value.SameAs(n)))
            .Tap(e => SelectedEntry = e));

    /// <summary>The window is closing: true when there is nothing unsaved or the user agrees to drop it.</summary>
    public bool ConfirmClose() => !IsDirty || confirm($"Close the editor and discard the unsaved changes to '{Draft.Name}'?");

    partial void OnSelectedEntryChanged(EditorProfileEntry? oldValue, EditorProfileEntry? newValue) => Guard(() =>
    {
        if (switching || newValue is null || IsCurrent(newValue))
            return;
        if (IsDirty && !confirm($"Discard the unsaved changes to '{Draft.Name}'?"))
        {
            RestoreSelection(oldValue);
            return;
        }
        Open(newValue);
    });

    partial void OnDraftChanged(ProfileDraft value)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(InstrumentChoices));
    }

    [RelayCommand]
    private void NewProfile() => Guard(() =>
    {
        if (IsDirty && !confirm($"Discard the unsaved changes to '{Draft.Name}'?")) return;
        StartNew(UniqueProfileName(NewProfileName));
    });

    [RelayCommand]
    private void DuplicateProfile() => Guard(() =>
    {
        // The copy is made from what is on screen, so unsaved changes are not lost: they move into the copy.
        string question = loadedName.HasValue
            ? $"The copy will include the unsaved changes; '{Draft.Name}' stays as saved. Duplicate it?"
            : $"The copy replaces the new profile '{Draft.Name}', which was never saved. Duplicate it?";
        if (IsDirty && !confirm(question)) return;
        ProfileDraft copy = Draft.Copy(UniqueProfileName($"{Draft.Name} copy"));
        Load(copy, Maybe<ProfileName>.None, dirty: true);
        Status = StatusLine.Info($"'{copy.Name}' is a copy. Save it to write the file.");
    });

    [RelayCommand]
    private void RenameProfile() => IsRenaming = !IsRenaming;

    [RelayCommand]
    private void DeleteProfile() => Guard(() =>
    {
        if (loadedName.HasNoValue)
        {
            if (!confirm($"Discard the new profile '{Draft.Name}'?")) return;
            OpenFirstOrNew();
            return;
        }
        ProfileName name = loadedName.Value;
        if (!confirm($"Delete profile '{name}'? Its file is removed from {library.Folder} for everyone.")) return;
        library.Delete(name).Match(
            () =>
            {
                Status = StatusLine.Ok($"Deleted '{name}'.");
                loadedName = Maybe<ProfileName>.None;
                IsDirty = false;
                ReloadEntries();
                OpenFirstOrNew();
            },
            e => Status = StatusLine.Warn(e.FullText));
    });

    [RelayCommand]
    private void AddInstrument() => Guard(() =>
    {
        Maybe<InstrumentDraft> previous = Draft.Instruments.TryLast();
        var instrument = new InstrumentDraft(NewId("instrument", Draft.Ids), Catalog)
        {
            Name = UniqueName("New instrument", Draft.Instruments.Select(i => i.Name)),
            Tag = "NEW",
            PipeType = previous.Match(p => p.PipeType, () => Catalog.PipeTypes.TryFirst().GetValueOrDefault("")),
            Size = previous.Match(p => p.Size, () => "15"),
        };
        instrument.Parts.Add(new PartDraft(Catalog)); // spec: starts with one row
        Draft.Instruments.Add(instrument);
        SelectedItem = instrument;
    });

    [RelayCommand]
    private void AddGroup() => Guard(() =>
    {
        var group = new GroupDraft(NewId("group", Draft.Ids), Draft.FindInstrument)
        {
            Name = UniqueName("New group", Draft.Groups.Select(g => g.Name)),
            Tag = "ROW",
        };
        string first = Draft.Instruments.TryFirst().Match(i => i.Id, () => "");
        group.Members.Add(new MemberDraft { InstrumentId = first, Spacing = "" });
        group.Members.Add(new MemberDraft { InstrumentId = first, Spacing = "150" });
        Draft.Groups.Add(group);
        SelectedItem = group;
    });

    [RelayCommand(CanExecute = nameof(HasSelectedItem))]
    private void DuplicateItem() => Guard(() =>
    {
        switch (SelectedItem)
        {
            case InstrumentDraft instrument:
                InstrumentDraft copy = instrument.Copy(NewId(instrument.Id, Draft.Ids),
                    UniqueName($"{instrument.Name} copy", Draft.Instruments.Select(i => i.Name)));
                Draft.Instruments.Insert(Draft.Instruments.IndexOf(instrument) + 1, copy);
                SelectedItem = copy;
                break;
            case GroupDraft group:
                GroupDraft groupCopy = group.Copy(NewId(group.Id, Draft.Ids),
                    UniqueName($"{group.Name} copy", Draft.Groups.Select(g => g.Name)));
                Draft.Groups.Insert(Draft.Groups.IndexOf(group) + 1, groupCopy);
                SelectedItem = groupCopy;
                break;
        }
    });

    [RelayCommand(CanExecute = nameof(HasSelectedItem))]
    private void DeleteItem() => Guard(() =>
    {
        switch (SelectedItem)
        {
            case InstrumentDraft instrument:
                List<string> users = [.. Draft.Groups.Where(g => g.Members.Any(m => m.InstrumentId == instrument.Id)).Select(g => g.Name)];
                if (users.Count > 0 && !confirm($"{instrument.Tag} {instrument.Name} is used by {string.Join(", ", users)}. Delete it anyway? Those groups will show a problem until you fix them."))
                    return;
                Draft.Instruments.Remove(instrument);
                break;
            case GroupDraft group:
                Draft.Groups.Remove(group);
                break;
        }
        SelectedItem = Draft.Items.TryFirst().Match(i => (DraftNode?)i, () => null);
    });

    private bool HasSelectedItem() => SelectedItem is not null;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save() => Guard(() =>
    {
        Result<Profile, InstrumentsError> created = ProfileFactory.Create(Draft.ToDto());
        if (created.IsFailure)
        {
            Status = StatusLine.Warn(created.Error.FullText);
            return;
        }
        Profile profile = created.Value;
        library.Save(profile, loadedName).Match(
            saved =>
            {
                loadedName = profile.Name;
                IsDirty = false;
                IsRenaming = false;
                ReloadEntries();
                Status = saved.Warning.Match(
                    warning => StatusLine.Warn(warning),
                    () => StatusLine.Ok($"Saved '{profile.Name}'. The place panel has it now."));
            },
            e => Status = StatusLine.Warn(e.FullText));
    });

    [RelayCommand(CanExecute = nameof(IsDirty))]
    private void Revert() => Guard(() =>
    {
        string question = loadedName.HasValue
            ? $"Revert '{Draft.Name}' to the saved file?"
            : $"Discard the new profile '{Draft.Name}'?"; // there is no saved file to go back to
        if (!confirm(question)) return;
        loadedName.Match(
            name => library.Load(name).Match(p => Load(ProfileDraft.From(p, Catalog), name, dirty: false), e => Status = StatusLine.Warn(e.FullText)),
            OpenFirstOrNew);
    });

    private void Guard(Action work) => EntryGuard.Run(work, s => Status = s);

    private Task GuardAsync(Func<Task> work) => EntryGuard.RunAsync(work, s => Status = s);

    private bool IsCurrent(EditorProfileEntry entry) =>
        entry.File.HasValue && loadedName.HasValue && entry.File.Value.SameAs(loadedName.Value);

    private void Open(EditorProfileEntry entry)
    {
        if (entry.File.HasNoValue)
            return;
        library.Load(entry.File.Value).Match(
            profile => Load(ProfileDraft.From(profile, Catalog), profile.Name, dirty: false),
            error =>
            {
                Status = StatusLine.Warn($"'{entry.Name}' can't be opened in the editor until its file is fixed:{Environment.NewLine}{error.FullText}");
                RestoreSelection(CurrentEntry().Match(e => (EditorProfileEntry?)e, () => null));
            });
    }

    private void OpenFirstOrNew() =>
        Entries.TryFirst(e => !e.IsBroken).Match(Open, () => StartNew(UniqueProfileName(NewProfileName)));

    private void StartNew(string name)
    {
        Load(NewDraft(name), Maybe<ProfileName>.None, dirty: true);
        IsRenaming = true;
        Status = StatusLine.Info($"New profile '{name}'. Name it, add instruments, then Save.");
    }

    private ProfileDraft NewDraft(string name) => new(name, Catalog);

    private void Load(ProfileDraft draft, Maybe<ProfileName> name, bool dirty)
    {
        Draft.Changed -= OnDraftEdited;
        Draft.Faulted -= OnDraftFaulted;
        Draft = draft;
        loadedName = name;
        Draft.Changed += OnDraftEdited;
        Draft.Faulted += OnDraftFaulted;
        SelectedItem = Draft.Items.TryFirst().Match(i => (DraftNode?)i, () => null);
        IsDirty = dirty;
        IsRenaming = false;
        Validate();
        ReloadEntries();
    }

    /// <summary>A draft command failed: shown like any other fault of the editor.</summary>
    private void OnDraftFaulted(object? sender, StatusLine status) => Status = status;

    /// <summary>
    /// A control of the window hit a problem in its own handler (a picker key, a sketch drag): the window forwards it
    /// here so it shows on the status line instead of reaching Revit.
    /// </summary>
    public void ReportProblem(string text) => Status = StatusLine.Warn(text);

    private void OnDraftEdited(object? sender, EventArgs e) => Guard(() =>
    {
        IsDirty = true;
        Validate();
        OnPropertyChanged(nameof(Title));
        UpdateMarkers();
    });

    private async Task RefreshModelAsync()
    {
        Result<ModelInventory, InstrumentsError> read = await model.ReadAsync(CountAll.Instance);
        readFailure = read.IsFailure ? read.Error : Maybe<InstrumentsError>.None;
        // A failed read (the model closed, Revit busy) must not leave the old model's types in the pickers.
        inventory = read.IsSuccess ? read.Value : ModelInventory.Empty;
        if (read.IsSuccess)
            Catalog.Load(inventory);
        else
            Catalog.Unload("The active model could not be read, so no family types are listed.");
        OnPropertyChanged(nameof(Catalog));
        foreach (PartDraft part in Draft.Instruments.SelectMany(i => i.Parts)) part.CatalogChanged();
        foreach (InstrumentDraft instrument in Draft.Instruments) instrument.CatalogChanged();
        Validate();
    }

    partial void OnSelectedItemChanged(DraftNode? value) => Guard(UpdateModelLine);

    private void UpdateModelLine()
    {
        if (readFailure.HasValue)
        {
            ModelLine = StatusLine.Warn(readFailure.Value.FullText);
            return;
        }
        if (!Catalog.IsLoaded)
        {
            ModelLine = StatusLine.Info("Reading the active model…");
            return;
        }
        List<string> pipeTypes = [.. InstrumentsInScope().Select(i => i.PipeType.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal)];
        List<string> familyTypes = [.. InstrumentsInScope().SelectMany(i => i.Parts).Select(p => FamilyTypeText(p.FamilyType))
            .Where(t => t.Length > 0).Distinct(StringComparer.Ordinal)];
        List<string> missing =
        [
            .. pipeTypes.Where(t => !Catalog.HasPipeType(t)).Select(t => $"pipe type {t}"),
            .. familyTypes.Where(t => Catalog.Find(t).HasNoValue),
        ];
        int used = pipeTypes.Count + familyTypes.Count;
        ModelLine = used == 0 ? StatusLine.Info("") // nothing to check yet: no line
            : missing.Count == 0
            ? StatusLine.Ok(used == 1 ? "✓ The 1 type is in the active model" : $"✓ All {used} types found in the active model")
            : StatusLine.Warn($"▲ {missing.Count} of {used} types not in the active model: {string.Join(", ", missing)}");
    }

    /// <summary>
    /// What the model line counts: the selected instrument; the selected group's member instruments; with nothing
    /// selected, every instrument of the profile.
    /// </summary>
    private IEnumerable<InstrumentDraft> InstrumentsInScope() => SelectedItem switch
    {
        InstrumentDraft instrument => [instrument],
        GroupDraft group => group.Members
            .Select(m => Draft.Instruments.TryFirst(i => i.Id == m.InstrumentId))
            .Where(i => i.HasValue).Select(i => i.Value).Distinct(),
        _ => Draft.Instruments,
    };

    /// <summary>A family type as the profile will store it ("A : B" is "A: B"); a half-typed name as typed.</summary>
    private static string FamilyTypeText(string typed) =>
        FamilyTypeName.Create(typed).Match(n => n.Value, _ => typed.Trim());

    /// <summary>Validation as you type (spec, editor): the file rules, then the model rules once the model is read.</summary>
    private void Validate()
    {
        Result<Profile, InstrumentsError> created = ProfileFactory.Create(Draft.ToDto());
        List<string> problems = created.IsFailure
            ? created.Error.Details.Count > 0 ? [.. created.Error.Details] : [created.Error.Message]
            : [];
        if (created.IsSuccess && Catalog.IsLoaded)
        {
            Profile profile = created.Value;
            foreach (Instrument instrument in profile.Instruments)
            {
                if (ModelCheck.Check(instrument, inventory) is NotReady notReady)
                    problems.AddRange(notReady.Problems.Select(p => $"{instrument.Tag} {instrument.Name}: {p}"));
            }
        }
        UpdateModelLine();

        Problems.Clear();
        foreach (string problem in problems) Problems.Add(problem);
        OnPropertyChanged(nameof(HasProblems));
        OnPropertyChanged(nameof(CanSave));
        SaveCommand.NotifyCanExecuteChanged();
    }

    private void ReloadEntries()
    {
        Result<IReadOnlyList<ProfileFile>, InstrumentsError> listed = library.List();
        var entries = new List<EditorProfileEntry>();
        if (listed.IsSuccess)
        {
            foreach (ProfileFile file in listed.Value)
            {
                entries.Add(file switch
                {
                    ValidProfileFile valid => new EditorProfileEntry(valid.Profile.Name.Value,
                        $"{valid.Profile.Instruments.Count} · {valid.Profile.Groups.Count}", "", valid.Profile.Name, valid.Path),
                    BrokenProfileFile broken => new EditorProfileEntry(broken.DisplayName, "", "▲",
                        ProfileName.Create(broken.DisplayName) is { IsSuccess: true } n ? n.Value : Maybe<ProfileName>.None, broken.Error.FullText),
                });
            }
        }
        else if (listed.Error.Kind != ErrorKind.NotFound)
        {
            Status = StatusLine.Warn(listed.Error.FullText);
        }
        if (loadedName.HasNoValue)
            entries.Add(new EditorProfileEntry(Draft.Name, Draft.Counts, "●", Maybe<ProfileName>.None, "Not saved yet"));

        switching = true;
        try
        {
            Entries.Clear();
            foreach (EditorProfileEntry entry in entries) Entries.Add(entry);
            UpdateMarkers();
        }
        finally
        {
            switching = false;
        }
    }

    /// <summary>The ● unsaved marker on the current profile, and the list selection on it.</summary>
    private void UpdateMarkers()
    {
        switching = true;
        try
        {
            for (int i = 0; i < Entries.Count; i++)
            {
                EditorProfileEntry entry = Entries[i];
                bool current = IsCurrent(entry) || (loadedName.HasNoValue && entry.File.HasNoValue);
                if (!current || entry.IsBroken) continue;
                string marker = IsDirty ? "●" : "";
                EditorProfileEntry updated = entry with
                {
                    Name = loadedName.HasNoValue ? Draft.Name : entry.Name,
                    Counts = Draft.Counts,
                    Marker = marker,
                };
                if (updated != entry) Entries[i] = updated;
            }
            SelectedEntry = CurrentEntry().Match(e => (EditorProfileEntry?)e, () => null);
        }
        finally
        {
            switching = false;
        }
    }

    private Maybe<EditorProfileEntry> CurrentEntry() =>
        Entries.TryFirst(e => IsCurrent(e) || (loadedName.HasNoValue && e.File.HasNoValue));

    /// <summary>Puts the list selection back after a refused switch (posted, as WPF ignores a change inside its own selection change).</summary>
    private void RestoreSelection(EditorProfileEntry? entry)
    {
        void Restore()
        {
            switching = true;
            SelectedEntry = entry;
            switching = false;
        }
        if (SynchronizationContext.Current is { } context)
            context.Post(_ => Restore(), null);
        else
            Restore();
    }

    private string UniqueProfileName(string wanted)
    {
        IEnumerable<string> taken = Entries.Select(e => e.Name);
        return UniqueName(wanted, taken);
    }

    /// <summary>"New instrument", "New instrument 2", … (names are unique per kind, case-insensitive).</summary>
    public static string UniqueName(string wanted, IEnumerable<string> taken)
    {
        HashSet<string> used = taken.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!used.Contains(wanted)) return wanted;
        for (int n = 2; ; n++)
        {
            string candidate = $"{wanted} {n}";
            if (!used.Contains(candidate)) return candidate;
        }
    }

    /// <summary>A lowercase slug id not in use yet (spec: 1–32 chars, unique across instruments and groups).</summary>
    public static string NewId(string from, IEnumerable<string> taken)
    {
        string slug = Regex.Replace(from.ToLowerInvariant(), "[^a-z0-9_-]+", "-").Trim('-', '_');
        if (slug.Length == 0) slug = "item";
        if (slug.Length > 28) slug = slug[..28];
        HashSet<string> used = taken.ToHashSet(StringComparer.Ordinal);
        if (!used.Contains(slug)) return slug;
        for (int n = 2; ; n++)
        {
            string candidate = $"{slug}-{n}";
            if (!used.Contains(candidate)) return candidate;
        }
    }
}
