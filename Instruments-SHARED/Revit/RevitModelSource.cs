using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Domain;

namespace Norsyn.Instruments.Revit;

/// <summary>
/// The active model for the family check and the editor's pickers (spec, place panel and editor). Reads names cheaply;
/// counts a family type's pipe connectors by placing one instance in a transaction that is rolled back, only for the
/// types asked for, and caches the counts per model; a change drops only the counts of the types it touched.
/// Raises <see cref="ModelChanged"/> when another model becomes active or family/pipe types are added, removed, renamed
/// or reloaded.
/// </summary>
internal sealed class RevitModelSource : IModelSource, IDisposable
{
    /// <summary>Categories whose families can carry pipe connectors: the editor picker's candidates.</summary>
    private static readonly BuiltInCategory[] PipeCategories =
    [
        BuiltInCategory.OST_PipeAccessory, BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_MechanicalEquipment,
        BuiltInCategory.OST_PlumbingFixtures, BuiltInCategory.OST_GenericModel, BuiltInCategory.OST_SpecialityEquipment,
        BuiltInCategory.OST_Sprinklers, BuiltInCategory.OST_MechanicalControlDevices, BuiltInCategory.OST_PlumbingEquipment,
    ];

    private readonly IRevitDispatcher dispatcher;
    private readonly UIApplication app;
    private readonly Action<string> report;
    private readonly Dictionary<ElementId, Maybe<int>> counted = [];
    /// <summary>The family and pipe types of the last read: a deleted id is matched against them (it can't be looked up any more).</summary>
    private readonly HashSet<ElementId> knownTypes = [];
    private Maybe<Document> countedIn = Maybe<Document>.None;
    private Maybe<Document> lastActive = Maybe<Document>.None;
    /// <summary>The session ended: the handlers do nothing, also if Revit never ran the job that unsubscribes them.</summary>
    private bool retired;

    /// <summary>Subscribes to Revit's events; must be created in API context (the command).</summary>
    public RevitModelSource(IRevitDispatcher dispatcher, UIApplication app, Action<string> report)
    {
        this.dispatcher = dispatcher;
        this.app = app;
        this.report = report;
        // The windows read this model when they open; only a view of ANOTHER model makes them read again.
        lastActive = app.ActiveUIDocument is { } active ? Maybe.From(active.Document) : Maybe<Document>.None;
        app.ViewActivated += OnViewActivated;
        app.Application.DocumentChanged += OnDocumentChanged;
    }

    public event EventHandler? ModelChanged;

    public Task<Result<ModelInventory, InstrumentsError>> ReadAsync(ConnectorCounting counting) =>
        dispatcher.InvokeAsync(uiapp => Read(uiapp, counting));

    /// <summary>
    /// The session ended. Called at once, outside API context; unsubscribing (<see cref="Dispose"/>) needs API context
    /// and follows as the session's last job, which Revit may refuse.
    /// </summary>
    public void Retire() => retired = true;

    /// <summary>In API context only.</summary>
    public void Dispose()
    {
        retired = true;
        app.ViewActivated -= OnViewActivated;
        app.Application.DocumentChanged -= OnDocumentChanged;
    }

    private Result<ModelInventory, InstrumentsError> Read(UIApplication uiapp, ConnectorCounting counting)
    {
        if (uiapp.ActiveUIDocument?.Document is not { IsFamilyDocument: false } doc)
            return InstrumentsError.NotFound("model.none", "No project is open, so the families can't be checked.");
        if (!IsCountedIn(doc))
        {
            counted.Clear();
            countedIn = doc;
        }

        List<FamilySymbol> symbols = [.. new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()];
        List<PipeType> pipeTypeElements = [.. new FilteredElementCollector(doc).OfClass(typeof(PipeType)).Cast<PipeType>()];
        knownTypes.Clear();
        knownTypes.UnionWith(symbols.Select(s => s.Id).Concat(pipeTypeElements.Select(t => t.Id)));
        HashSet<string> wanted = counting switch
        {
            CountListed listed => listed.Types.Select(t => t.Value).ToHashSet(StringComparer.Ordinal),
            CountAll => [.. symbols.Where(IsCandidate).Select(NameOf)],
        };
        CountConnectors(doc, [.. symbols.Where(s => wanted.Contains(NameOf(s)) && !counted.ContainsKey(s.Id))]);

        IEnumerable<FamilyTypeInfo> types = symbols
            .Select(s => (Symbol: s, Name: FamilyTypeName.Create(NameOf(s))))
            .Where(x => x.Name.IsSuccess)
            .Select(x => new FamilyTypeInfo(x.Name.Value, x.Symbol.Category?.Name ?? "", counted.TryFind(x.Symbol.Id).Bind(c => c)));
        return new ModelInventory(doc.Title, types, pipeTypeElements.Select(t => t.Name));
    }

    /// <summary>
    /// Places one instance of each type at the origin in a transaction that is rolled back, and counts its pipe
    /// connectors. A type Revit refuses to place this way (face-based, needs a host) stays unknown.
    /// </summary>
    private void CountConnectors(Document doc, IReadOnlyList<FamilySymbol> symbols)
    {
        // A read-only model, or one with a transaction already open, can't host the temporary instances: counts stay unknown.
        if (symbols.Count == 0 || doc.IsReadOnly || doc.IsModifiable)
            return;
        Result<Level, InstrumentsError> level = RevitModel.LevelFor(doc, 0);
        using var transaction = new Transaction(doc, "Instruments: count connectors");
        try
        {
            if (transaction.Start() != TransactionStatus.Started)
                return;
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return;
        }
        try
        {
            foreach (FamilySymbol symbol in symbols)
                counted[symbol.Id] = level.IsSuccess ? CountOne(doc, symbol, level.Value) : Maybe<int>.None;
        }
        finally
        {
            transaction.RollBack();
        }
    }

    private static Maybe<int> CountOne(Document doc, FamilySymbol symbol, Level level)
    {
        try
        {
            if (!symbol.IsActive)
                symbol.Activate();
            FamilyInstance instance = doc.Create.NewFamilyInstance(XYZ.Zero, symbol, level, StructuralType.NonStructural);
            return RevitModel.PipeConnectors(instance).Count;
        }
        catch (Autodesk.Revit.Exceptions.ArgumentException)
        {
            return Maybe<int>.None;
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return Maybe<int>.None;
        }
    }

    private static bool IsCandidate(FamilySymbol symbol) =>
        symbol.Category is { } category && PipeCategories.Any(c => category.BuiltInCategory == c);

    private static string NameOf(FamilySymbol symbol) => $"{symbol.FamilyName}: {symbol.Name}";

    /// <summary>A Revit event is an entry point; its guard keeps a fault in our handler away from Revit.</summary>
    private void OnViewActivated(object? sender, ViewActivatedEventArgs e) => Guarded(() =>
    {
        if (retired) return;
        Document doc = e.Document;
        if (lastActive.HasValue && lastActive.Value.IsValidObject && lastActive.Value.Equals(doc))
            return; // a closed model is never "the same": the next view is another model
        lastActive = doc;
        ModelChanged?.Invoke(this, EventArgs.Empty);
    });

    /// <summary>
    /// Only changes to family or pipe types of the model that was read count: a deleted or edited pipe does not make the
    /// panel read the model again (a placement does once, when it activates a type for the first time). A type that was
    /// deleted, renamed or reloaded loses its connector count (a reload may change the connectors); every other count stays.
    /// </summary>
    private void OnDocumentChanged(object? sender, DocumentChangedEventArgs e) => Guarded(() =>
    {
        // Counting connectors and capturing the preview activate family types in a transaction and roll it back: a
        // rolled-back transaction changes nothing for good, and treating it as a change would re-read, re-count and roll
        // back again, without end. A rolled-back GROUP may undo transactions it committed, so it is a real change.
        if (retired || e.Operation == UndoOperation.TransactionRolledBack)
            return;
        Document doc = e.GetDocument();
        if (!IsCountedIn(doc))
            return; // a model that was not read: the view switch to it (ViewActivated) reads it
        List<ElementId> touched =
        [
            .. e.GetDeletedElementIds().Where(knownTypes.Contains),
            .. e.GetModifiedElementIds(TypeFilter).Where(knownTypes.Contains),
        ];
        bool added = e.GetAddedElementIds(TypeFilter).Count > 0;
        if (touched.Count == 0 && !added)
            return;
        foreach (ElementId id in touched)
            counted.Remove(id);
        ModelChanged?.Invoke(this, EventArgs.Empty);
    });

    /// <summary>Family types and pipe types: what the family check and the pickers list.</summary>
    private static ElementFilter TypeFilter =>
        new LogicalOrFilter(new ElementClassFilter(typeof(FamilySymbol)), new ElementClassFilter(typeof(PipeType)));

    /// <summary>The counts belong to this model. A closed model is not the active one any more.</summary>
    private bool IsCountedIn(Document doc) =>
        countedIn.HasValue && countedIn.Value.IsValidObject && countedIn.Value.Equals(doc);

    private void Guarded(Action work)
    {
        try
        {
            work();
        }
        catch (Exception ex)
        {
            report($"The family check could not follow a model change ({ex.GetType().Name}: {ex.Message}). Pick the profile again to re-check.");
        }
    }
}
