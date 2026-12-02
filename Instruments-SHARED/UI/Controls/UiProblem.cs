using System;
using System.Windows;
using System.Windows.Threading;

namespace Norsyn.Instruments.UI.Controls;

public delegate void UiProblemHandler(object sender, UiProblemEventArgs e);

/// <summary>An unexpected exception in a control's own handler, on its way to the window's status line.</summary>
public sealed class UiProblemEventArgs(RoutedEvent routedEvent, string text) : RoutedEventArgs(routedEvent)
{
    public string Text { get; } = text;
}

/// <summary>
/// The top-level guard of a control's own event handlers (a key in a picker, a drag on a sketch, a click on the dial).
/// WPF calls them directly, so an exception there would reach Revit's message loop and take Revit down. Instead it
/// becomes a bubbling <see cref="Event"/>; each window handles it and shows the text on its view model's status line.
/// </summary>
public static class UiProblem
{
    public static readonly RoutedEvent Event = EventManager.RegisterRoutedEvent(
        "UiProblem", RoutingStrategy.Bubble, typeof(UiProblemHandler), typeof(UiProblem));

    /// <param name="afterRender">For OnRender: the report waits until the render pass is over (it changes bindings).</param>
    public static void Guard(UIElement source, Action work, bool afterRender = false)
    {
        try
        {
            work();
        }
        catch (Exception ex)
        {
            var problem = new UiProblemEventArgs(Event, $"Unexpected error ({ex.GetType().Name}): {ex.Message}");
            if (afterRender)
                source.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => source.RaiseEvent(problem));
            else
                source.RaiseEvent(problem);
        }
    }

    /// <summary>Called by a window: the problems of its controls go to <paramref name="report"/>.</summary>
    public static void ReportTo(UIElement window, Action<string> report) =>
        window.AddHandler(Event, new UiProblemHandler((_, e) =>
        {
            report(e.Text);
            e.Handled = true;
        }));
}
