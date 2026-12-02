using System;
using System.ComponentModel;
using System.Windows;
using Norsyn.Instruments.Presentation;
using Norsyn.Instruments.UI.Controls;
using Shared.Theme;

namespace Norsyn.Instruments.UI.Views;

/// <summary>The place panel window. View only: everything it shows and does is in <see cref="PlacePanelViewModel"/>.</summary>
public partial class PlacePanelWindow : Window
{
    private readonly PlacePanelViewModel viewModel;
    private readonly Func<bool> closeEditor;
    private bool closeWithoutAsking;

    /// <param name="closeEditor">Closes the profile editor first (it may ask about unsaved changes); false keeps the panel open.</param>
    public PlacePanelWindow(PlacePanelViewModel viewModel, Func<bool> closeEditor)
    {
        this.viewModel = viewModel;
        this.closeEditor = closeEditor;
        ThemeManager.Apply(this); // before InitializeComponent, so StaticResource finds the theme
        InitializeComponent();
        DataContext = viewModel;
        UiProblem.ReportTo(this, viewModel.ReportProblem); // a fault in the dial's handler
        Loaded += (_, _) => _ = viewModel.InitializeAsync(); // guarded inside: failures land on the status line
    }

    /// <summary>Closes without any question (Revit is shutting down or the add-in is unloading).</summary>
    public void CloseWithoutAsking()
    {
        closeWithoutAsking = true;
        Close();
    }

    /// <summary>
    /// An entry point (WPF calls it), so it has its guard. On a fault the panel stays open, so a run is never cut off,
    /// and the fault is shown.
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (closeWithoutAsking) return;
        bool close = false;
        EntryGuard.Run(() => close = viewModel.ConfirmClose() && closeEditor(), s => viewModel.ReportProblem(s.Text));
        if (!close)
            e.Cancel = true;
    }
}
