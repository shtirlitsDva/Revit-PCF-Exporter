using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Shared;

namespace Norsyn.Instruments.App;

/// <summary>
/// Lifecycle (spec, architecture): OnShutdown closes the windows and frees the Revit edges, so a DevReload unload or a
/// Revit exit leaves nothing behind. Nothing is built at startup; the first click on the button builds the session.
/// </summary>
public sealed class InstrumentsApp : IExternalApplication
{
    public Result OnStartup(UIControlledApplication application) => Result.Succeeded;

    public Result OnShutdown(UIControlledApplication application)
    {
        // The one top-level guard of this entry point: a fault while freeing must not stop Revit's shutdown.
        try
        {
            InstrumentsController.Shutdown();
        }
        catch (Exception)
        {
            // Revit is closing or the add-in is unloading; there is nowhere left to report to.
        }
        return Result.Succeeded;
    }
}

/// <summary>The "Instruments" button on the Norsyn tab: opens the place panel, or brings it back.</summary>
[Transaction(TransactionMode.Manual)]
[DevReloadButton(Text = "Instruments", Tooltip = "Place instrument chains from profiles", Panel = "MEP", Group = "Instrumentation", Order = 119)]
public sealed class InstrumentsCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        // The one top-level guard of this entry point: anything unexpected becomes Revit's failure message.
        try
        {
            InstrumentsController.ShowOrActivate(commandData.Application);
            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            message = $"Instruments could not open: {ex.Message}";
            return Result.Failed;
        }
    }
}
