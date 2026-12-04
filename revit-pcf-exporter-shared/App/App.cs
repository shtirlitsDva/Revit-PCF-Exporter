#nullable enable
using System;
using System.Linq;
using System.Reflection;
using System.Windows.Media.Imaging;

using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

using Shared;

namespace PcfExporter.App
{
    /// <summary>
    /// Lifecycle hooks — the Revit analog of AutoCAD's Initialize/Terminate.
    /// DevReload runs OnShutdown before every unload/reload, so everything a
    /// generation of this addin holds (the modeless window, its ExternalEvent
    /// executor, any future event subscriptions) must be released here; the
    /// next generation then starts clean instead of leaving a stale window
    /// running old code.
    /// </summary>
    public class App : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication application)
        {
            Assembly assembly = typeof(App).Assembly;
            // DevReload loads from a stream and supplies its own ribbon buttons.
            if (string.IsNullOrEmpty(assembly.Location))
                return Result.Succeeded;

            const string panelName = "PCF Tools";
            RibbonPanel panel = application.GetRibbonPanels().FirstOrDefault(existing => existing.Name == panelName)
                ?? application.CreateRibbonPanel(panelName);
            AddButton(panel, assembly, "PCFExporter", typeof(PcfExporterCommand));
            AddButton(panel, assembly, "TAPConnection", typeof(TapsCommand));
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            PcfWindowController.Shutdown();
            return Result.Succeeded;
        }

        private static void AddButton(RibbonPanel panel, Assembly assembly, string name, Type command)
        {
            if (panel.GetItems().Any(item => item.Name == name))
                return;

            var definition = command.GetCustomAttribute<DevReloadButtonAttribute>()
                ?? throw new InvalidOperationException($"Ribbon metadata is missing for {command.Name}.");
            panel.AddItem(new PushButtonData(name, definition.Text ?? command.Name, assembly.Location, command.FullName)
            {
                ToolTip = definition.Tooltip,
                Image = LoadIcon(assembly, definition.Icon16),
                LargeImage = LoadIcon(assembly, definition.Icon32)
            });
        }

        private static BitmapSource? LoadIcon(Assembly assembly, string? name)
        {
            using var stream = assembly.GetManifestResourceStream($"PCF_Exporter.{name}");
            return stream == null ? null : BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }
    }

    /// <summary>Opens (or activates) the modeless PCF exporter window.</summary>
    [Transaction(TransactionMode.Manual)]
    [DevReloadButton(Text = "PCF",
        Tooltip = "Export piping data to PCF",
        Icon16 = "ImgPcfExport16.png", Icon32 = "ImgPcfExport32.png",
        Panel = "PCFE", Order = 0)]
    public class PcfExporterCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                PcfWindowController.ShowOrActivate(commandData.Application);
                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return Result.Cancelled;
            }
        }
    }

    /// <summary>Interactive command: define a tap connection between two elements.</summary>
    [Transaction(TransactionMode.Manual)]
    [DevReloadButton(Text = "Taps",
        Tooltip = "Define a tap connection",
        Icon16 = "ImgTapCon16.png", Icon32 = "ImgTapCon32.png",
        Panel = "PCFE", Order = 1)]
    public class TapsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            return new DefineTapConnection().Execute(commandData, ref message);
        }
    }
}
