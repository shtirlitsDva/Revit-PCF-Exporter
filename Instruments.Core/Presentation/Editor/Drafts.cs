using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Persistence;

namespace Norsyn.Instruments.Presentation.Editor;

// The editor's working copy (spec, editor). Drafts hold exactly what the user typed, as text, so a half-typed value is
// never lost; ToDto turns them into the unvalidated ProfileDto and ProfileFactory reports every problem, the same rules
// a file on disk gets. A draft raises Changed on any edit, so the editor re-validates as you type.

/// <summary>
/// A draft object that reports every edit of itself or its children through <see cref="Changed"/>. Its commands are
/// entry points (WPF runs them), so each runs in <see cref="Guard"/>; a fault bubbles up through <see cref="Faulted"/>
/// to the editor, which shows it on its status line.
/// </summary>
public abstract class DraftNode : ObservableObject
{
    public event EventHandler? Changed;

    public event EventHandler<StatusLine>? Faulted;

    protected void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    protected void RaiseFaulted(StatusLine status) => Faulted?.Invoke(this, status);

    /// <summary>The top-level guard of a draft command.</summary>
    protected void Guard(Action work) => EntryGuard.Run(work, RaiseFaulted);

    /// <summary>Properties that only steer the view (selection, search text) and are not edits.</summary>
    protected virtual bool IsViewState(string? propertyName) => false;

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (!IsViewState(e.PropertyName))
            RaiseChanged();
    }
}

/// <summary>A list of drafts that reports adds, removes, moves and every edit of an item.</summary>
public sealed class DraftList<T> : ObservableCollection<T> where T : DraftNode
{
    public DraftList()
    {
    }

    public DraftList(IEnumerable<T> items)
    {
        foreach (T item in items) Add(item);
    }

    public event EventHandler? Changed;

    /// <summary>A command of an item failed (see <see cref="DraftNode.Guard"/>).</summary>
    public event EventHandler<StatusLine>? Faulted;

    protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
    {
        foreach (T item in e.OldItems?.OfType<T>() ?? []) Detach(item);
        foreach (T item in e.NewItems?.OfType<T>() ?? []) Attach(item);
        base.OnCollectionChanged(e);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    protected override void ClearItems()
    {
        foreach (T item in this) Detach(item);
        base.ClearItems();
    }

    private void Attach(T item)
    {
        item.Changed += OnItemChanged;
        item.Faulted += OnItemFaulted;
    }

    private void Detach(T item)
    {
        item.Changed -= OnItemChanged;
        item.Faulted -= OnItemFaulted;
    }

    private void OnItemChanged(object? sender, EventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    private void OnItemFaulted(object? sender, StatusLine status) => Faulted?.Invoke(this, status);
}

/// <summary>Numbers as the user types them (current culture, e.g. "15,5"; "15.5" is accepted too).</summary>
public static class NumberText
{
    public static Maybe<double> Parse(string text)
    {
        string t = text.Trim();
        if (double.TryParse(t, NumberStyles.Float, CultureInfo.CurrentCulture, out double local) && double.IsFinite(local))
            return local;
        if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double invariant) && double.IsFinite(invariant))
            return invariant;
        return Maybe<double>.None;
    }

    /// <summary>The shortest text that reads back to the same number (so opening and saving never changes a value).</summary>
    public static string Format(double value) => value.ToString(CultureInfo.CurrentCulture);

    /// <summary>
    /// The DTO value of a typed number: nothing typed → left out (the factory says "is missing"); a number → a JSON number;
    /// anything else → the text, which the factory reports as "must be a number, not …".
    /// </summary>
    public static JsonElement? ToJson(string text) =>
        text.Trim().Length == 0 ? null
        : Parse(text).Match(v => (JsonElement?)JsonValues.Number(v), () => JsonSerializer.SerializeToElement(text.Trim()));
}

/// <summary>The value kinds of a parameter override (spec, parameter units).</summary>
public enum ParameterKind
{
    Length,
    Angle,
    Number,
    Text,
}

public sealed partial class ParameterDraft : DraftNode
{
    public static IReadOnlyList<ParameterKind> Kinds { get; } = [ParameterKind.Length, ParameterKind.Angle, ParameterKind.Number, ParameterKind.Text];

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial string Value { get; set; } = "";

    [ObservableProperty]
    public partial ParameterKind Kind { get; set; } = ParameterKind.Length;

    public static ParameterDraft From(ParameterOverride parameter) => parameter.Value switch
    {
        LengthMm v => new ParameterDraft { Name = parameter.Name.Value, Value = NumberText.Format(v.Value), Kind = ParameterKind.Length },
        AngleDeg v => new ParameterDraft { Name = parameter.Name.Value, Value = NumberText.Format(v.Value), Kind = ParameterKind.Angle },
        Number v => new ParameterDraft { Name = parameter.Name.Value, Value = NumberText.Format(v.Value), Kind = ParameterKind.Number },
        Text v => new ParameterDraft { Name = parameter.Name.Value, Value = v.Value, Kind = ParameterKind.Text },
    };

    public ParameterDto ToDto() => Kind switch
    {
        ParameterKind.Length => new ParameterDto { Name = Name, Value = NumberText.ToJson(Value), Unit = ParameterUnits.Millimetres },
        ParameterKind.Angle => new ParameterDto { Name = Name, Value = NumberText.ToJson(Value), Unit = ParameterUnits.Degrees },
        ParameterKind.Number => new ParameterDto { Name = Name, Value = NumberText.ToJson(Value) },
        ParameterKind.Text => new ParameterDto { Name = Name, Value = JsonSerializer.SerializeToElement(Value) },
        _ => throw new ArgumentOutOfRangeException(nameof(Kind), Kind, null),
    };

    public ParameterDraft Copy() => new() { Name = Name, Value = Value, Kind = Kind };
}

/// <summary>One part row of the parts table: Family : Type, Roll, parameters.</summary>
public sealed partial class PartDraft : DraftNode
{
    public PartDraft(FamilyCatalog catalog)
    {
        Catalog = catalog;
        Parameters.Changed += (_, _) => RaiseChanged();
        Parameters.Faulted += (_, s) => RaiseFaulted(s);
    }

    public FamilyCatalog Catalog { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMissing), nameof(Matches), nameof(ConnectorText), nameof(MatchesText))]
    public partial string FamilyType { get; set; } = "";

    [ObservableProperty]
    public partial string Roll { get; set; } = "0";

    /// <summary>1-based row number (row 0 is the takeoff).</summary>
    [ObservableProperty]
    public partial int Number { get; set; } = 1;

    [ObservableProperty]
    public partial bool ShowParameters { get; set; }

    public DraftList<ParameterDraft> Parameters { get; } = [];

    /// <summary>▲ in the row: the type is filled in but the active model does not have it (it stays in the row).</summary>
    public bool IsMissing => FamilyType.Trim().Length > 0 && Catalog.IsLoaded && Catalog.Find(FamilyType).HasNoValue;

    /// <summary>The family types matching what is typed, grouped by category in the picker.</summary>
    public IReadOnlyList<FamilyChoice> Matches => Catalog.Search(FamilyType);

    public string ConnectorText => Catalog.Find(FamilyType).Match(c => c.ConnectorText, () => "");

    /// <summary>The picker's footer: "3 of 214 family types with pipe connectors in this model".</summary>
    public string MatchesText => Catalog.IsLoaded
        ? $"{Matches.Count} of {Catalog.WithConnectorsCount} family types with pipe connectors in this model"
        : Catalog.Summary;

    public string ParametersText => Parameters.Count == 0 ? "+ Add" : $"{Parameters.Count} set";

    public static PartDraft From(Part part, FamilyCatalog catalog)
    {
        var draft = new PartDraft(catalog) { FamilyType = part.FamilyType.Value, Roll = NumberText.Format(part.Roll.Degrees) };
        foreach (ParameterOverride p in part.Parameters) draft.Parameters.Add(ParameterDraft.From(p));
        return draft;
    }

    public PartDto ToDto() => new()
    {
        FamilyType = FamilyType,
        RollDeg = NumberText.ToJson(Roll),
        Parameters = Parameters.Count == 0 ? null : [.. Parameters.Select(p => (ParameterDto?)p.ToDto())],
    };

    public PartDraft Copy()
    {
        var copy = new PartDraft(Catalog) { FamilyType = FamilyType, Roll = Roll };
        foreach (ParameterDraft p in Parameters) copy.Parameters.Add(p.Copy());
        return copy;
    }

    /// <summary>The catalog was (re)loaded: the ▲ marks and matches change without an edit.</summary>
    public void CatalogChanged()
    {
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(IsMissing)));
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Matches)));
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(ConnectorText)));
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(MatchesText)));
    }

    protected override bool IsViewState(string? propertyName) =>
        propertyName is nameof(Number) or nameof(ShowParameters) or nameof(IsMissing) or nameof(Matches) or nameof(ConnectorText)
            or nameof(MatchesText) or nameof(ParametersText);

    [RelayCommand]
    private void ToggleParameters() => Guard(() => ShowParameters = !ShowParameters);

    [RelayCommand]
    private void AddParameter() => Guard(() =>
    {
        Parameters.Add(new ParameterDraft());
        ShowParameters = true;
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(ParametersText)));
    });

    [RelayCommand]
    private void RemoveParameter(ParameterDraft parameter) => Guard(() =>
    {
        Parameters.Remove(parameter);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(ParametersText)));
    });
}

/// <summary>Inclination choice in the editor (spec: 90° | 45° | Custom).</summary>
public enum InclinationChoice
{
    Normal,
    FortyFive,
    Custom,
}

/// <summary>An instrument being edited: Name, Tag, Inclination, Takeoff and the parts table.</summary>
public sealed partial class InstrumentDraft : DraftNode
{
    public InstrumentDraft(string id, FamilyCatalog catalog)
    {
        Id = id;
        Catalog = catalog;
        Parts.Changed += (_, _) =>
        {
            Renumber();
            RaiseChanged();
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(HasMissingTypes)));
        };
        Parts.Faulted += (_, st) => RaiseFaulted(st);
    }

    /// <summary>Stable key that groups use; made once from the tag and never shown.</summary>
    public string Id { get; }

    public FamilyCatalog Catalog { get; }

    public string Section => "Instruments";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Display))]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Display))]
    public partial string Tag { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomInclination), nameof(InclinationText))]
    public partial InclinationChoice Inclination { get; set; } = InclinationChoice.Normal;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InclinationText))]
    public partial string CustomInclination { get; set; } = "60";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TakeoffText), nameof(IsPipeTypeMissing), nameof(HasMissingTypes))]
    public partial string PipeType { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TakeoffText))]
    public partial string Size { get; set; } = "15";

    public DraftList<PartDraft> Parts { get; } = [];

    public bool IsCustomInclination => Inclination == InclinationChoice.Custom;

    public bool IsNormal
    {
        get => Inclination == InclinationChoice.Normal;
        set { if (value) Inclination = InclinationChoice.Normal; }
    }

    public bool IsFortyFive
    {
        get => Inclination == InclinationChoice.FortyFive;
        set { if (value) Inclination = InclinationChoice.FortyFive; }
    }

    public bool IsCustom
    {
        get => Inclination == InclinationChoice.Custom;
        set { if (value) Inclination = InclinationChoice.Custom; }
    }

    /// <summary>"90°", "45°" or the custom value, for the hedgehog members table.</summary>
    public string InclinationText => Inclination switch
    {
        InclinationChoice.Normal => "90°",
        InclinationChoice.FortyFive => "45°",
        InclinationChoice.Custom => $"{CustomInclination}°",
        _ => throw new ArgumentOutOfRangeException(nameof(Inclination), Inclination, null),
    };

    /// <summary>Row 0 of the parts table.</summary>
    public string TakeoffText => $"Takeoff · {(PipeType.Length > 0 ? PipeType : "(pipe type)")} · DN{Size}";

    /// <summary>▲ next to the pipe type: filled in, but the active model has no pipe type of that name.</summary>
    public bool IsPipeTypeMissing => PipeType.Trim().Length > 0 && Catalog.IsLoaded && !Catalog.HasPipeType(PipeType);

    /// <summary>▲ in the middle list: the pipe type or a part's family type is not in the active model.</summary>
    public bool HasMissingTypes => IsPipeTypeMissing || Parts.Any(p => p.IsMissing);

    /// <summary>"TT · Temp. transmitter", for the group member pickers.</summary>
    public string Display => $"{Tag} · {Name}";

    public static InstrumentDraft From(Instrument instrument, FamilyCatalog catalog)
    {
        var draft = new InstrumentDraft(instrument.Id.Value, catalog)
        {
            Name = instrument.Name.Value,
            Tag = instrument.Tag.Value,
            PipeType = instrument.Takeoff.PipeType.Value,
            Size = NumberText.Format(instrument.Takeoff.Size.Value),
        };
        draft.SetInclination(instrument.Inclination.Degrees);
        foreach (Part part in instrument.Parts) draft.Parts.Add(PartDraft.From(part, catalog));
        return draft;
    }

    public InstrumentDto ToDto() => new()
    {
        Id = Id,
        Tag = Tag,
        Name = Name,
        InclinationDeg = Inclination switch
        {
            InclinationChoice.Normal => JsonValues.Number(90),
            InclinationChoice.FortyFive => JsonValues.Number(45),
            InclinationChoice.Custom => NumberText.ToJson(CustomInclination),
            _ => throw new ArgumentOutOfRangeException(nameof(Inclination), Inclination, null),
        },
        Takeoff = new TakeoffDto { PipeType = PipeType, SizeMm = NumberText.ToJson(Size) },
        Parts = [.. Parts.Select(p => (PartDto?)p.ToDto())],
    };

    public InstrumentDraft Copy(string id, string name)
    {
        var copy = new InstrumentDraft(id, Catalog)
        {
            Name = name, Tag = Tag, Inclination = Inclination, CustomInclination = CustomInclination, PipeType = PipeType, Size = Size,
        };
        foreach (PartDraft part in Parts) copy.Parts.Add(part.Copy());
        return copy;
    }

    /// <summary>The catalog was (re)loaded: the pipe type's ▲ changes without an edit.</summary>
    public void CatalogChanged()
    {
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Catalog))); // re-reads Catalog.PipeTypes and Catalog.Summary
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(IsPipeTypeMissing)));
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(HasMissingTypes)));
    }

    protected override bool IsViewState(string? propertyName) =>
        propertyName is nameof(Display) or nameof(InclinationText) or nameof(TakeoffText) or nameof(IsCustomInclination)
            or nameof(IsNormal) or nameof(IsFortyFive) or nameof(IsCustom) or nameof(IsPipeTypeMissing) or nameof(HasMissingTypes)
            or nameof(Catalog);

    partial void OnInclinationChanged(InclinationChoice value)
    {
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(IsNormal)));
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(IsFortyFive)));
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(IsCustom)));
    }

    /// <summary>+ Add next: appends a part row.</summary>
    [RelayCommand]
    private void AddPart() => Guard(() => Parts.Add(new PartDraft(Catalog)));

    [RelayCommand]
    private void RemovePart(PartDraft part) => Guard(() => Parts.Remove(part));

    [RelayCommand]
    private void MoveUp(PartDraft part) => Guard(() =>
    {
        int i = Parts.IndexOf(part);
        if (i > 0) Parts.Move(i, i - 1);
    });

    [RelayCommand]
    private void MoveDown(PartDraft part) => Guard(() =>
    {
        int i = Parts.IndexOf(part);
        if (i >= 0 && i < Parts.Count - 1) Parts.Move(i, i + 1);
    });

    private void SetInclination(double degrees)
    {
        if (degrees == 90) Inclination = InclinationChoice.Normal;
        else if (degrees == 45) Inclination = InclinationChoice.FortyFive;
        else
        {
            Inclination = InclinationChoice.Custom;
            CustomInclination = NumberText.Format(degrees);
        }
    }

    private void Renumber()
    {
        for (int i = 0; i < Parts.Count; i++) Parts[i].Number = i + 1;
    }
}

/// <summary>One member row of a group: the instrument, and its spacing (row followers) and angle.</summary>
public sealed partial class MemberDraft : DraftNode
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PickedInstrumentId))]
    public partial string InstrumentId { get; set; } = "";

    /// <summary>
    /// WPF edge for the member ComboBox's SelectedValue. When the referenced instrument is not in the choices (it was
    /// deleted, or the choices list is being replaced) the ComboBox writes null; that is not a pick, so it is ignored and
    /// the id stays, reported as a problem by the profile rules.
    /// </summary>
    public string? PickedInstrumentId
    {
        get => InstrumentId;
        set
        {
            if (value is not null) InstrumentId = value;
        }
    }

    /// <summary>Row followers: centre-to-centre distance from the previous takeoff, mm.</summary>
    [ObservableProperty]
    public partial string Spacing { get; set; } = "150";

    /// <summary>Row: angle offset; hedgehog: angle around the pipe.</summary>
    [ObservableProperty]
    public partial string Angle { get; set; } = "0";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFollower), nameof(ShowSpacing), nameof(ShowFirstNote))]
    public partial int Number { get; set; } = 1;

    /// <summary>Set by the group: the row's columns depend on the layout.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InHedgehog), nameof(ShowSpacing), nameof(ShowFirstNote))]
    public partial bool InRow { get; set; } = true;

    /// <summary>Not the first row member: it takes a spacing. The first is "first, at the pick".</summary>
    public bool IsFollower => Number > 1;

    public bool InHedgehog => !InRow;

    public bool ShowSpacing => InRow && IsFollower;

    public bool ShowFirstNote => InRow && !IsFollower;

    public MemberDraft Copy() => new() { InstrumentId = InstrumentId, Spacing = Spacing, Angle = Angle };

    protected override bool IsViewState(string? propertyName) =>
        propertyName is nameof(Number) or nameof(IsFollower) or nameof(InRow) or nameof(InHedgehog) or nameof(ShowSpacing)
            or nameof(ShowFirstNote) or nameof(PickedInstrumentId);
}

/// <summary>Group layout choice in the editor (spec: Row along pipe | Hedgehog).</summary>
public enum LayoutChoice
{
    Row,
    Hedgehog,
}

/// <summary>A point of a group sketch: the member's tag, its takeoff offset along the pipe (row), angle and inclination.</summary>
public sealed record SketchMember(string Tag, double OffsetMm, double AngleDeg, double InclinationDeg);

/// <summary>A spoke dragged on the hedgehog end-view sketch: member index and the new angle (snapped to 5° by the sketch).</summary>
public readonly record struct SpokeDrag(int Index, double AngleDeg);

/// <summary>A group being edited: Name, Tag, Layout and the members table, with the data its sketches draw.</summary>
public sealed partial class GroupDraft : DraftNode
{
    public const double SketchSnapDeg = 5;

    private readonly Func<string, Maybe<InstrumentDraft>> findInstrument;

    public GroupDraft(string id, Func<string, Maybe<InstrumentDraft>> findInstrument)
    {
        Id = id;
        this.findInstrument = findInstrument;
        Members.Changed += (_, _) =>
        {
            Renumber();
            RaiseChanged();
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Sketch)));
        };
        Members.Faulted += (_, st) => RaiseFaulted(st);
    }

    public string Id { get; }

    public string Section => "Groups";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Display))]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Display))]
    public partial string Tag { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRow), nameof(IsHedgehog), nameof(Sketch))]
    public partial LayoutChoice Layout { get; set; } = LayoutChoice.Row;

    public DraftList<MemberDraft> Members { get; } = [];

    public bool IsRow
    {
        get => Layout == LayoutChoice.Row;
        set { if (value) Layout = LayoutChoice.Row; }
    }

    public bool IsHedgehog
    {
        get => Layout == LayoutChoice.Hedgehog;
        set { if (value) Layout = LayoutChoice.Hedgehog; }
    }

    public string Display => $"{Tag} · {Name}";

    /// <summary>What the sketches draw, from the values typed so far (an unreadable value draws as 0).</summary>
    public IReadOnlyList<SketchMember> Sketch
    {
        get
        {
            var result = new List<SketchMember>();
            double offset = 0;
            for (int i = 0; i < Members.Count; i++)
            {
                MemberDraft m = Members[i];
                if (i > 0 && Layout == LayoutChoice.Row) offset += NumberText.Parse(m.Spacing).GetValueOrDefault(0);
                Maybe<InstrumentDraft> instrument = findInstrument(m.InstrumentId);
                double inclination = instrument.Match(d => d.Inclination switch
                {
                    InclinationChoice.Normal => 90,
                    InclinationChoice.FortyFive => 45,
                    _ => NumberText.Parse(d.CustomInclination).GetValueOrDefault(90),
                }, () => 90);
                result.Add(new SketchMember(instrument.Match(d => d.Tag, () => "?"),
                    offset, NumberText.Parse(m.Angle).GetValueOrDefault(0), inclination));
            }
            return result;
        }
    }

    public static GroupDraft From(InstrumentGroup group, Func<string, Maybe<InstrumentDraft>> find)
    {
        var draft = new GroupDraft(group.Id.Value, find) { Name = group.Name.Value, Tag = group.Tag.Value };
        switch (group.Layout)
        {
            case RowLayout row:
                draft.Layout = LayoutChoice.Row;
                draft.Members.Add(new MemberDraft { InstrumentId = row.Lead.Instrument.Value, Spacing = "", Angle = NumberText.Format(row.Lead.AngleOffset.Degrees) });
                foreach (RowFollower f in row.Followers)
                    draft.Members.Add(new MemberDraft { InstrumentId = f.Instrument.Value, Spacing = NumberText.Format(f.Spacing.Value), Angle = NumberText.Format(f.AngleOffset.Degrees) });
                break;
            case HedgehogLayout hedgehog:
                draft.Layout = LayoutChoice.Hedgehog;
                foreach (HedgehogMember m in hedgehog.Members)
                    draft.Members.Add(new MemberDraft { InstrumentId = m.Instrument.Value, Spacing = "", Angle = NumberText.Format(m.Angle.Degrees) });
                break;
        }
        return draft;
    }

    public GroupDto ToDto() => new()
    {
        Id = Id,
        Tag = Tag,
        Name = Name,
        Layout = new LayoutDto { Kind = Layout == LayoutChoice.Row ? ProfileFactory.RowKind : ProfileFactory.HedgehogKind },
        Members = [.. Members.Select((m, i) => (MemberDto?)new MemberDto
        {
            Instrument = m.InstrumentId,
            AngleDeg = NumberText.ToJson(m.Angle),
            // Only row followers carry a spacing; the first row member and hedgehog members never do.
            SpacingMm = Layout == LayoutChoice.Row && i > 0 ? NumberText.ToJson(m.Spacing) : null,
        })],
    };

    public GroupDraft Copy(string id, string name)
    {
        var copy = new GroupDraft(id, findInstrument) { Name = name, Tag = Tag, Layout = Layout };
        foreach (MemberDraft m in Members) copy.Members.Add(m.Copy());
        return copy;
    }

    /// <summary>An instrument's tag or inclination changed: the sketch labels follow.</summary>
    public void InstrumentsChanged() => OnPropertyChanged(new PropertyChangedEventArgs(nameof(Sketch)));

    protected override bool IsViewState(string? propertyName) =>
        propertyName is nameof(Display) or nameof(Sketch) or nameof(IsRow) or nameof(IsHedgehog);

    partial void OnLayoutChanged(LayoutChoice value)
    {
        Renumber();
        if (value == LayoutChoice.Hedgehog && Members.All(m => NumberText.Parse(m.Angle).GetValueOrDefault(0) == 0))
        {
            // Switching to hedgehog: spread the members at the default angles (decision 5) instead of all at 0°.
            for (int i = 0; i < Members.Count && i < HedgehogLayout.DefaultAngles.Count; i++)
                Members[i].Angle = NumberText.Format(HedgehogLayout.DefaultAngles[i].Degrees);
        }
    }

    [RelayCommand]
    private void AddMember() => Guard(() => Members.Add(new MemberDraft
    {
        InstrumentId = Members.Count > 0 ? Members[^1].InstrumentId : "",
        Spacing = "150",
        Angle = Layout == LayoutChoice.Hedgehog && Members.Count < HedgehogLayout.DefaultAngles.Count
            ? NumberText.Format(HedgehogLayout.DefaultAngles[Members.Count].Degrees)
            : "0",
    }));

    [RelayCommand]
    private void RemoveMember(MemberDraft member) => Guard(() => Members.Remove(member));

    /// <summary>A spoke dragged on the end-view sketch.</summary>
    [RelayCommand]
    private void DragSpoke(SpokeDrag drag) => Guard(() =>
    {
        if (drag.Index < 0 || drag.Index >= Members.Count) return;
        double snapped = Math.Round(drag.AngleDeg / SketchSnapDeg, MidpointRounding.AwayFromZero) * SketchSnapDeg % 360;
        Members[drag.Index].Angle = NumberText.Format(snapped < 0 ? snapped + 360 : snapped);
    });

    private void Renumber()
    {
        for (int i = 0; i < Members.Count; i++)
        {
            Members[i].Number = i + 1;
            Members[i].InRow = Layout == LayoutChoice.Row;
        }
    }
}
