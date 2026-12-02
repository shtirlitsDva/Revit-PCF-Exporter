using Norsyn.Instruments.Application;

namespace Norsyn.Instruments.Presentation;

/// <summary>
/// The one top-level guard of each window entry point (a command, an event handler). Expected failures travel as
/// Result values and never reach it; it only stops an unexpected exception (a defect) from escaping into Revit's message
/// loop, where it would take Revit down, and shows it in the status line instead.
/// </summary>
public static class EntryGuard
{
    public static void Run(Action work, Action<StatusLine> report)
    {
        try
        {
            work();
        }
        catch (Exception ex)
        {
            report(Unexpected(ex));
        }
    }

    public static async Task RunAsync(Func<Task> work, Action<StatusLine> report)
    {
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            report(Unexpected(ex));
        }
    }

    /// <summary>For event handlers, which cannot be awaited.</summary>
    public static async void Fire(Func<Task> work, Action<StatusLine> report) => await RunAsync(work, report);

    private static StatusLine Unexpected(Exception ex) =>
        StatusLine.Warn($"Unexpected error ({ex.GetType().Name}): {ex.Message}");
}
