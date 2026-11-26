using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Domain;

namespace Norsyn.Instruments.Presentation.Editor;

/// <summary>One family type in the picker: "Family: Type", its category (the picker groups by it) and connector count.</summary>
public sealed record FamilyChoice(string Name, string Category, string ConnectorText);

/// <summary>
/// The editor's family picker source (spec, editor → family picker): the active model's family types WITH pipe
/// connectors, grouped by category, filtered as you type, with their connector count. Also answers whether a type in a
/// profile is in the model at all (▲ when not).
/// </summary>
public sealed class FamilyCatalog
{
    private const string Reading = "Reading the family types of the active model…";

    private ModelInventory inventory = ModelInventory.Empty;
    private IReadOnlyList<FamilyChoice> withConnectors = [];
    private string notLoaded = Reading;

    /// <summary>False until the model has been read, and after a read failed: nothing is marked ▲ then.</summary>
    public bool IsLoaded { get; private set; }

    public IReadOnlyList<string> PipeTypes => inventory.PipeTypes;

    public int WithConnectorsCount => withConnectors.Count;

    /// <summary>"214 family types with pipe connectors in this model".</summary>
    public string Summary => IsLoaded
        ? $"{withConnectors.Count} family types with pipe connectors in {inventory.ModelTitle}"
        : notLoaded;

    /// <summary>The model could not be read (none open, Revit busy): the old model's types are not offered any more.</summary>
    public void Unload(string why)
    {
        inventory = ModelInventory.Empty;
        withConnectors = [];
        notLoaded = why;
        IsLoaded = false;
    }

    public void Load(ModelInventory model)
    {
        inventory = model;
        withConnectors =
        [
            .. model.FamilyTypes
                .Where(f => f.PipeConnectors.HasValue && f.PipeConnectors.Value > 0)
                .Select(f => new FamilyChoice(f.Name.Value, f.Category, ConnectorText(f.PipeConnectors.Value))),
        ];
        IsLoaded = true;
    }

    /// <summary>Family types with pipe connectors whose name holds every typed word (any case), by category then name.</summary>
    public IReadOnlyList<FamilyChoice> Search(string text)
    {
        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // A complete name already chosen lists everything, so the dropdown still offers the alternatives.
        if (words.Length == 0 || withConnectors.Any(c => c.Name.Equals(text.Trim(), StringComparison.Ordinal)))
            return withConnectors;
        return [.. withConnectors.Where(c => words.All(w => c.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase)))];
    }

    /// <summary>
    /// The type if the model has it (with or without connectors). The name is read as the profile stores it
    /// (<see cref="FamilyTypeName"/>: "A : B" is "A: B"), so the editor's ▲ agrees with the panel's family check.
    /// </summary>
    public Maybe<FamilyChoice> Find(string name) =>
        FamilyTypeName.Create(name).Match(inventory.Find, _ => Maybe<FamilyTypeInfo>.None)
            .Map(f => new FamilyChoice(f.Name.Value, f.Category, f.PipeConnectors.Match(ConnectorText, () => "connectors not counted")));

    /// <summary>Whether the model has this pipe type, read as the profile stores it (trimmed).</summary>
    public bool HasPipeType(string name) =>
        PipeTypeName.Create(name).Match(inventory.HasPipeType, _ => false);

    private static string ConnectorText(int count) => count == 1 ? "1 connector" : $"{count} connectors";
}
