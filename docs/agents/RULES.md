<repo-rules>
Rules for code written in this repository. They apply to NEW code and to code you touch. The older add-ins (PCF
exporter, MEPUtils, ModelessForms…) do not follow them yet; do not copy their style into new code.

The reference implementation is the Instruments add-in: `Instruments.Core` (pure C#, tested), `Instruments-SHARED`
(Revit edges + WPF views), `Instruments-2025`, `Instruments.Tests`. Its spec is `docs/instruments/SPEC.md`.
</repo-rules>

<flow-control>
Flow control is monadic, through CSharpFunctionalExtensions (CSFE). No null and no exception carries meaning in logic.
- A value that may be absent: `Maybe<T>`. Never `null`, `T?`, `TryX(out T)`, or `FirstOrDefault` + null check (use
  `TryFirst`, `TryFind`).
- An operation that can fail: `Result<T, E>` or `UnitResult<E>`, where `E` is the add-in's ONE error record (kind,
  code, message, details), e.g. `InstrumentsError`. Never a string error, a `bool` + `out`, or a throw for an expected
  outcome.
- Never write your own Option / Maybe / Result / Either.
- A collaborator that can be left out: a no-op object, never a null field. A feature that can be off: a `bool` switch.
- APIs that throw or return null (Revit, files, JSON, the OS, WPF) are wrapped in EDGES: small adapters that catch only
  the specific exceptions and return `Maybe` / `Result`. Only edges may speak null.
- One top-level guard per entry point (command `Execute`, event handler, callback, async void) catches the unexpected
  exception and reports it. Nothing else catches `Exception`.
- Throw only for a defect (an impossible state): `InvalidOperationException`, `ArgumentException`,
  `ArgumentOutOfRangeException`, `UnreachableException`.
</flow-control>

<types>
- Closed sets of cases are C# 15 unions (`public union Readiness(Ready, NotReady);`), handled with an exhaustive
  `switch`. Never `OfType<Case>()` on a sequence of unions: a boxed union is the union, not its case.
- `Nullable` enabled; warnings are errors; CS8509 (non-exhaustive switch) is an error.
- The SDK is pinned in `global.json` (.NET 11 SDK, `rollForward: latestFeature`) so unions compile for net8.0.
- Domain values are small validated types created through a factory that returns `Result` (e.g. `ProfileName.Create`).
</types>

<structure>
- Core (no Revit reference) holds the model, rules, geometry and view models; it is unit-tested (xUnit v3).
- Revit edges run on the API thread. Windows never call the Revit API directly: one dispatcher queues work on an
  ExternalEvent and returns a Task.
- DI by hand: one composition root per add-in (built lazily by its command), no container.
- Windows are MVVM (CommunityToolkit.Mvvm, partial properties) with compiled XAML.
</structure>

<wpf-theme>
- All styles live in `revit-shared-utilities-shared/02 Theme/Theme.xaml`, all colours in `Colors.xaml`. Views set
  layout only: no inline styles, no colours, no `<Window.Resources>` styles. Add a missing style to the theme.
- Call `ThemeManager.Apply(window)` before `InitializeComponent` (dark title bar + theme).
- Controls drawn in code take colours by theme key (`SetResourceReference`), never literal colours.
- Modeless windows are owned by Revit's main window (`WindowInteropHelper.Owner = MainWindowHandle`).
</wpf-theme>

<legacy-projects>
Shared projects that also compile for Revit 2022/2024 (net48, C# 7.3) cannot use C# 8+ features, `#nullable` included.
Keep new code that must build there in plain C# 7.3, or put it in a .NET 8-only project. `MEPUtils-2022`/`-2024`
currently fail on `#nullable enable` in `CategoryCommands.cs`, `RibbonButtons.cs` and `DevReloadButtonAttribute.cs`.
</legacy-projects>
