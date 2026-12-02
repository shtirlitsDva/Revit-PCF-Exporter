using System.ComponentModel;
using System.Windows;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Presentation;
using Norsyn.Instruments.Presentation.Editor;
using Norsyn.Instruments.UI.Controls;
using Shared.Theme;

namespace Norsyn.Instruments.UI.Views;

/// <summary>The profile editor window. View only: everything it shows and does is in <see cref="ProfileEditorViewModel"/>.</summary>
public partial class ProfileEditorWindow : Window
{
    private readonly ProfileEditorViewModel viewModel;
    private bool closeWithoutAsking;

    public ProfileEditorWindow(ProfileEditorViewModel viewModel, Maybe<ProfileName> open)
    {
        this.viewModel = viewModel;
        ThemeManager.Apply(this); // before InitializeComponent, so StaticResource finds the theme
        InitializeComponent();
        DataContext = viewModel;
        UiProblem.ReportTo(this, viewModel.ReportProblem); // a fault in a picker or sketch handler
        Loaded += (_, _) => _ = viewModel.InitializeAsync(open); // guarded inside: failures land on the status line
    }

    /// <summary>Closes without the unsaved-changes question (Revit is shutting down or the add-in is unloading).</summary>
    public void CloseWithoutAsking()
    {
        closeWithoutAsking = true;
        Close();
    }

    /// <summary>
    /// An entry point (WPF calls it), so it has its guard. On a fault the editor stays open, so unsaved edits are kept,
    /// and the fault is shown.
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (closeWithoutAsking) return;
        bool close = false;
        EntryGuard.Run(() => close = viewModel.ConfirmClose(), s => viewModel.ReportProblem(s.Text));
        if (!close)
            e.Cancel = true;
    }
}
