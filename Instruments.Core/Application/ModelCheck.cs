using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;

namespace Norsyn.Instruments.Application;

/// <summary>
/// A family type in the active model. <see cref="PipeConnectors"/> is None until counted: counting places a temporary
/// instance, so the edge counts only the types asked for (<see cref="ConnectorCounting"/>).
/// </summary>
public sealed record FamilyTypeInfo(FamilyTypeName Name, string Category, Maybe<int> PipeConnectors);

/// <summary>
/// What the active model offers, read once per model by the Revit edge: family types with pipe connectors and pipe
/// type names. Names match exactly, as Revit's lookups in the old command did.
/// </summary>
public sealed class ModelInventory
{
    private readonly Dictionary<string, FamilyTypeInfo> familyTypes;
    private readonly HashSet<string> pipeTypes;

    public ModelInventory(string modelTitle, IEnumerable<FamilyTypeInfo> familyTypes, IEnumerable<string> pipeTypes)
    {
        ModelTitle = modelTitle;
        this.familyTypes = familyTypes.GroupBy(f => f.Name.Value, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        this.pipeTypes = pipeTypes.ToHashSet(StringComparer.Ordinal);
        FamilyTypes = [.. this.familyTypes.Values.OrderBy(f => f.Category, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(f => f.Name.Value, StringComparer.CurrentCultureIgnoreCase)];
        PipeTypes = [.. this.pipeTypes.Order(StringComparer.CurrentCultureIgnoreCase)];
    }

    public static ModelInventory Empty { get; } = new("(no model)", [], []);

    /// <summary>Every family type the instruments of a profile use: the types whose connectors the panel needs counted.</summary>
    public static IReadOnlyCollection<FamilyTypeName> TypesUsedBy(Profile profile) =>
        [.. profile.Instruments.SelectMany(i => i.Parts).Select(p => p.FamilyType).Distinct()];

    public string ModelTitle { get; }

    /// <summary>Sorted by category, then name.</summary>
    public IReadOnlyList<FamilyTypeInfo> FamilyTypes { get; }

    public IReadOnlyList<string> PipeTypes { get; }

    public Maybe<FamilyTypeInfo> Find(FamilyTypeName name) =>
        familyTypes.TryFind(name.Value);

    public bool HasPipeType(PipeTypeName name) => pipeTypes.Contains(name.Value);
}

/// <summary>Whether something can be placed in the active model.</summary>
public union Readiness(Ready, NotReady);

public sealed record Ready
{
    public static Ready Instance { get; } = new();
}

/// <summary>
/// <see cref="Missing"/>: exact names of family types and pipe types the model lacks (the panel tooltip lists them).
/// <see cref="Problems"/>: chain rules that need the model, e.g. a one-connector part that is not last.
/// </summary>
public sealed record NotReady(IReadOnlyList<string> Missing, IReadOnlyList<string> Problems)
{
    public string Text => string.Join(Environment.NewLine,
        Missing.Select(m => "Missing: " + m).Concat(Problems));
}

/// <summary>
/// The family check (spec, place panel) and the model-dependent editor rules. Kept out of the profile loader on
/// purpose: a profile must open in a model that lacks its families.
/// </summary>
public static class ModelCheck
{
    public static Readiness Check(Instrument instrument, ModelInventory model)
    {
        var missing = new List<string>();
        var problems = new List<string>();
        if (!model.HasPipeType(instrument.Takeoff.PipeType))
            missing.Add($"pipe type {instrument.Takeoff.PipeType}");
        for (int i = 0; i < instrument.Parts.Count; i++)
        {
            Part part = instrument.Parts[i];
            bool last = i == instrument.Parts.Count - 1;
            int at = i + 1;
            model.Find(part.FamilyType).Match(
                info => info.PipeConnectors.Tap(count =>
                {
                    if (count == 0)
                        problems.Add($"Part {at} {part.FamilyType} has no pipe connectors.");
                    else if (count == 1 && !last)
                        problems.Add($"Part {at} {part.FamilyType} has one connector, so it must be the last part.");
                }),
                () => missing.Add(part.FamilyType.Value));
        }
        return missing.Count == 0 && problems.Count == 0 ? Ready.Instance : new NotReady(missing, problems);
    }

    /// <summary>A group can be placed when every member instrument can (a broken instrument flags its groups too).</summary>
    public static Readiness Check(InstrumentGroup group, Profile profile, ModelInventory model)
    {
        var missing = new List<string>();
        var problems = new List<string>();
        foreach (Instrument instrument in group.MemberInstruments.Distinct().Select(profile.InstrumentOf))
        {
            switch (Check(instrument, model))
            {
                case Ready:
                    break;
                case NotReady notReady:
                    missing.AddRange(notReady.Missing);
                    problems.AddRange(notReady.Problems.Select(p => $"{instrument.Tag} {instrument.Name}: {p}"));
                    if (notReady.Problems.Count == 0)
                        problems.Add($"{instrument.Tag} {instrument.Name} can't be placed.");
                    break;
            }
        }
        return missing.Count == 0 && problems.Count == 0 ? Ready.Instance : new NotReady([.. missing.Distinct()], problems);
    }

    /// <summary>
    /// How many distinct family types and pipe types the profile needs that the model lacks, for the status line
    /// ("▲ 2 family types missing in this model").
    /// </summary>
    public static MissingCounts CountMissing(Profile profile, ModelInventory model) => new(
        profile.Instruments.SelectMany(i => i.Parts).Select(p => p.FamilyType).DistinctBy(f => f.Value)
            .Count(f => model.Find(f).HasNoValue),
        profile.Instruments.Select(i => i.Takeoff.PipeType).DistinctBy(t => t.Value)
            .Count(t => !model.HasPipeType(t)));
}

/// <summary>Distinct family types and pipe types a profile needs that the model lacks.</summary>
public sealed record MissingCounts(int FamilyTypes, int PipeTypes)
{
    public int Total => FamilyTypes + PipeTypes;
}
