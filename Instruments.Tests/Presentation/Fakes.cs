using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;
using Norsyn.Instruments.Persistence;

namespace Norsyn.Instruments.Tests.Presentation;

internal sealed class InMemoryStore : IProfileStore
{
    public Dictionary<string, Profile> Profiles { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string Folder => @"X:\Test\Instrument Profiles";

    public Result<IReadOnlyList<ProfileFile>, InstrumentsError> List() =>
        Result.Success<IReadOnlyList<ProfileFile>, InstrumentsError>(
            [.. Profiles.Values.OrderBy(p => p.Name.Value).Select(p => (ProfileFile)new ValidProfileFile(p.Name.Value, p))]);

    public Result<Profile, InstrumentsError> Load(ProfileName name) =>
        Profiles.TryGetValue(name.Value, out Profile? p) ? p : InstrumentsError.NotFound("x", "missing");

    /// <summary>Same rule as the file store: never overwrite another profile (spec, saving).</summary>
    public Result<Saved, InstrumentsError> Save(Profile profile, Maybe<ProfileName> previousName)
    {
        bool same = previousName.HasValue && previousName.Value.SameAs(profile.Name);
        if (!same && Profiles.ContainsKey(profile.Name.Value))
            return InstrumentsError.Validation("profile.exists", $"A profile named '{profile.Name}' already exists.");
        previousName.Tap(n => Profiles.Remove(n.Value));
        Profiles[profile.Name.Value] = profile;
        return Saved.Clean;
    }

    public UnitResult<InstrumentsError> Delete(ProfileName name)
    {
        Profiles.Remove(name.Value);
        return UnitResult.Success<InstrumentsError>();
    }

    public bool Exists(ProfileName name) => Profiles.ContainsKey(name.Value);
}

internal sealed class FakeModel(ModelInventory inventory) : IModelSource
{
    public ModelInventory Inventory { get; set; } = inventory;

    public bool Open { get; set; } = true;

    public event EventHandler? ModelChanged;

    public List<ConnectorCounting> Reads { get; } = [];

    public Task<Result<ModelInventory, InstrumentsError>> ReadAsync(ConnectorCounting counting)
    {
        Reads.Add(counting);
        return Task.FromResult(Open
            ? Result.Success<ModelInventory, InstrumentsError>(Inventory)
            : InstrumentsError.NotFound("model.none", "No model is open."));
    }

    public void RaiseChanged() => ModelChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>A model holding every family type and pipe type the profile needs, minus the exceptions.</summary>
    public static ModelInventory With(Profile profile, params string[] except) => new(
        "Test model",
        profile.Instruments.SelectMany(i => i.Parts).Select(p => p.FamilyType).DistinctBy(f => f.Value)
            .Where(f => !except.Contains(f.Value))
            .Select(f => new FamilyTypeInfo(f, "Pipe Accessories", 2)),
        profile.Instruments.Select(i => i.Takeoff.PipeType.Value).Distinct());
}

/// <summary>Plays a scripted placement: one pick on the given pipe, optional cursor moves, then commits N times.</summary>
internal sealed class FakePlacement : IPlacementService
{
    public List<PlacementRequest> Requests { get; } = [];

    public PipeFrame Pipe { get; set; } = TestHelpers.Pipe(Vec3.UnitX);

    public int Commits { get; set; } = 1;

    public Action<IJigChannel> DuringPick { get; set; } = _ => { };

    /// <summary>When set, the run waits on it before the first pipe pick (Revit waiting in PickObject).</summary>
    public Maybe<TaskCompletionSource<bool>> FirstPick { get; set; } = Maybe<TaskCompletionSource<bool>>.None;

    /// <summary>The run fails with an unexpected exception (a disposed ExternalEvent, say) after the first pick.</summary>
    public bool Throws { get; set; }

    public async Task<Result<PlacementOutcome, InstrumentsError>> PlaceAsync(PlacementRequest request, IJigChannel jig)
    {
        Requests.Add(request);
        if (FirstPick.HasValue)
            await FirstPick.Value.Task;
        for (int i = 0; i < Commits; i++)
        {
            jig.Begin(request.Plan, Pipe, CommitBy.ViewClick);
            if (Throws)
                throw new InvalidOperationException("The external event was disposed.");
            DuringPick(jig);
            jig.Committed(Pipe, jig.Pose);
        }
        return Result.Success<PlacementOutcome, InstrumentsError>(new PlacementOutcome(Commits));
    }
}

internal sealed class MemorySettings : ISettingsStore
{
    public PanelSettings Current { get; set; } = PanelSettings.Default;

    /// <summary>Set to make every save fail (a read-only settings file).</summary>
    public Maybe<InstrumentsError> Failure { get; set; }

    public PanelSettings Load() => Current;

    public UnitResult<InstrumentsError> Save(PanelSettings settings)
    {
        if (Failure.HasValue) return Failure.Value;
        Current = settings;
        return UnitResult.Success<InstrumentsError>();
    }
}
