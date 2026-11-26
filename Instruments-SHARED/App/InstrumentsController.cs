using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using Autodesk.Revit.UI;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Persistence;
using Norsyn.Instruments.Presentation;
using Norsyn.Instruments.Presentation.Editor;
using Norsyn.Instruments.Revit;
using Norsyn.Instruments.Revit.Preview;
using Norsyn.Instruments.UI.Views;

namespace Norsyn.Instruments.App;

/// <summary>
/// The composition root (spec, architecture: DI by hand, one root in the command). The first click on the Instruments
/// button builds a <see cref="Session"/>: the Revit edges, the stores, both view models and the place panel. Later clicks
/// bring the panel back. Built lazily because ExternalEvent.Create needs an API context and because in release builds
/// NorsynApps loads only the commands (no OnStartup).
/// </summary>
internal static class InstrumentsController
{
    /// <summary>Owner decision 2: one fixed shared folder for everyone.</summary>
    public const string ProfilesFolder = @"X:\AutoCAD DRI - Revit\Instrument Profiles\";

    /// <summary>
    /// How a placement is committed. Owner answer N3 (2026-11-26): no Revit call outside the dispatcher, so the dial and
    /// arrows turn the preview and the panel's Place here commits (<see cref="CommitBy.PanelButton"/>). The live cursor
    /// jig (<see cref="CommitBy.ViewClick"/>) needs direct calls while Revit waits in PickPoint; it stays dormant.
    /// </summary>
    public const CommitBy DefaultCommit = CommitBy.PanelButton;

    private static Maybe<Session> session = Maybe<Session>.None;

    public static void ShowOrActivate(UIApplication app)
    {
        if (session.HasNoValue)
        {
            var created = new Session(app);
            created.Ended += (_, _) => session = Maybe<Session>.None;
            session = created;
        }
        session.Value.ShowPanel();
    }

    /// <summary>
    /// OnShutdown (Revit closing, DevReload unload): closes both windows without questions and frees the edges right
    /// here, since OnShutdown runs in API context.
    /// </summary>
    public static void Shutdown() => session.Tap(s => s.End());

    /// <summary>One run of the add-in, from the first click until the panel closes.</summary>
    private sealed class Session
    {
        private readonly UIApplication app;
        private readonly RevitDispatcher dispatcher;
        private readonly PreviewServer preview;
        private readonly RevitModelSource model;
        private readonly ProfileLibrary library;
        private readonly PlacePanelViewModel panel;
        private readonly PlacePanelWindow panelWindow;
        private Maybe<(ProfileEditorWindow Window, ProfileEditorViewModel ViewModel)> editor = Maybe<(ProfileEditorWindow, ProfileEditorViewModel)>.None;
        private Action<string> report = _ => { };
        private bool ended;
        /// <summary>Set by <see cref="End"/> (OnShutdown, API context): free the Revit side directly, not through an event.</summary>
        private bool inApiContext;

        public Session(UIApplication app)
        {
            this.app = app;
            // What is taken from Revit, undone in reverse if the session can't be built.
            var undo = new Stack<Action>();
            bool built = false;
            try
            {
                dispatcher = new RevitDispatcher();
                undo.Push(dispatcher.Dispose);
                preview = new PreviewServer(text => report(text));
                undo.Push(() => PreviewServer.Unregister(preview)); // before Register: it removes only this server, if added
                PreviewServer.Register(preview);
                model = new RevitModelSource(dispatcher, app, text => report(text));
                undo.Push(model.Dispose);
                library = new ProfileLibrary(new FileProfileStore(ProfilesFolder));
                // The loop is Core's (owner answer N6); the Revit edge supplies its steps, each one dispatcher job.
                var placement = new PlacementRun(new RevitPlacementSteps(dispatcher, preview, app.MainWindowHandle), DefaultCommit);
                panel = new PlacePanelViewModel(library, model, placement, new FileSettingsStore(FileSettingsStore.DefaultPath), OpenEditor);
                report = panel.ReportProblem;
                panelWindow = new PlacePanelWindow(panel, CloseEditor);
                OwnByRevit(panelWindow);
                panelWindow.Closed += OnPanelClosed;
                built = true;
            }
            finally
            {
                // A failure part-way (reported by the command's guard) must not leave the server or the events behind.
                // This runs inside the command, so in API context.
                while (!built && undo.Count > 0)
                    undo.Pop()();
            }
        }

        public event EventHandler? Ended;

        public void ShowPanel()
        {
            if (!panelWindow.IsVisible) panelWindow.Show();
            if (panelWindow.WindowState == WindowState.Minimized) panelWindow.WindowState = WindowState.Normal;
            panelWindow.Activate();
        }

        public void End()
        {
            inApiContext = true;
            editor.Tap(e => e.Window.CloseWithoutAsking());
            panelWindow.CloseWithoutAsking(); // Closed → Release
            Release(); // also when the window was already closed
        }

        /// <summary>Edit… on the panel: opens the editor on the panel's profile, or brings the open editor to it.</summary>
        private void OpenEditor(Maybe<ProfileName> profile)
        {
            if (editor.HasValue)
            {
                ProfileEditorWindow open = editor.Value.Window;
                if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
                open.Activate();
                editor.Value.ViewModel.Show(profile);
                return;
            }
            // The editor asks only while its window is open, so the question box is owned by that window.
            var viewModel = new ProfileEditorViewModel(library, model,
                question => editor.Match(e => ConfirmWindow.Ask(e.Window, question), () => false));
            var window = new ProfileEditorWindow(viewModel, profile);
            OwnByRevit(window);
            window.Closed += (_, _) => EntryGuard.Run(() =>
            {
                viewModel.Dispose();
                editor = Maybe<(ProfileEditorWindow, ProfileEditorViewModel)>.None;
            }, s => panel.ReportProblem(s.Text));
            editor = (window, viewModel);
            window.Show();
        }

        /// <summary>The panel is closing: the editor closes too (it may ask about unsaved changes). False = keep both open.</summary>
        private bool CloseEditor()
        {
            if (editor.HasNoValue) return true;
            ProfileEditorWindow window = editor.Value.Window;
            window.Close();
            return !window.IsVisible;
        }

        /// <summary>Owned by Revit's main window: on top of Revit, not of other programs; minimises with it.</summary>
        private void OwnByRevit(Window window) => _ = new WindowInteropHelper(window) { Owner = app.MainWindowHandle };

        /// <summary>A WPF event, so an entry point with its own guard; nothing is left to report to once the panel is gone.</summary>
        private void OnPanelClosed(object? sender, EventArgs e) => EntryGuard.Run(Release, _ => { });

        /// <summary>
        /// The session ends whatever happens next: it is forgotten first, so the next click builds a new one. The Revit
        /// side (events, preview server, external event) is freed in API context: directly from OnShutdown, otherwise as
        /// one last dispatcher job.
        /// </summary>
        private void Release()
        {
            if (ended) return;
            ended = true;
            Ended?.Invoke(this, EventArgs.Empty);
            editor.Tap(e => e.Window.CloseWithoutAsking());
            // Quiet at once, without the API: if Revit refuses the last job, the events stay subscribed but do nothing,
            // and the preview server stays registered but draws nothing.
            model.Retire();
            preview.Hide();
            if (inApiContext)
                FreeRevitSide();
            else
                EntryGuard.Fire(FreeRevitSideAsync, _ => { });
        }

        private async Task FreeRevitSideAsync()
        {
            try
            {
                await dispatcher.InvokeAsync(_ =>
                {
                    model.Dispose();
                    PreviewServer.Unregister(preview);
                    return CSharpFunctionalExtensions.Result.Success<int, InstrumentsError>(0);
                });
            }
            finally
            {
                dispatcher.Dispose(); // last: the job above ran on it (or Revit refused it, and nothing more will run)
            }
        }

        /// <summary>In API context only (the command, OnShutdown).</summary>
        private void FreeRevitSide()
        {
            try
            {
                model.Dispose();
                PreviewServer.Unregister(preview);
            }
            finally
            {
                dispatcher.Dispose();
            }
        }
    }
}
