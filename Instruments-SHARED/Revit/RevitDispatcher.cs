using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using Autodesk.Revit.UI;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Domain;

namespace Norsyn.Instruments.Revit;

/// <summary>The ONE door from the windows into the Revit API (spec, architecture): queues work and hands back a Task.</summary>
public interface IRevitDispatcher
{
    /// <summary>Runs <paramref name="work"/> when Revit is idle, in API context.</summary>
    Task<Result<T, InstrumentsError>> InvokeAsync<T>(Func<UIApplication, Result<T, InstrumentsError>> work);
}

/// <summary>
/// The <see cref="IRevitDispatcher"/> on an ExternalEvent: queues work on it and hands back a Task. Revit runs the work
/// when it is idle, in API context. Its handler is the top-level guard of that entry point: an unexpected exception
/// becomes a <see cref="ErrorKind.Revit"/> error instead of reaching Revit.
/// </summary>
public sealed class RevitDispatcher : IRevitDispatcher, IExternalEventHandler, IDisposable
{
    private readonly ConcurrentQueue<Job> queue = new();
    private readonly ExternalEvent externalEvent;

    /// <summary>Must be created in Revit API context (a command or OnStartup).</summary>
    public RevitDispatcher() => externalEvent = ExternalEvent.Create(this);

    public Task<Result<T, InstrumentsError>> InvokeAsync<T>(Func<UIApplication, Result<T, InstrumentsError>> work)
    {
        var done = new TaskCompletionSource<Result<T, InstrumentsError>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = new Job(app =>
        {
            try
            {
                done.TrySetResult(work(app));
            }
            catch (Exception ex)
            {
                done.TrySetResult(InstrumentsError.Revit(DispatcherErrors.Unexpected, $"Unexpected error in Revit ({ex.GetType().Name}): {ex.Message}"));
            }
        });
        queue.Enqueue(job);
        ExternalEventRequest request = externalEvent.Raise();
        if (request is ExternalEventRequest.Denied or ExternalEventRequest.TimedOut)
        {
            job.Cancel(); // reported as failed, so it must not run later with the next accepted request
            done.TrySetResult(InstrumentsError.Revit(DispatcherErrors.Busy, $"Revit refused the request ({request}). Try again when Revit is idle."));
        }
        return done.Task;
    }

    public void Execute(UIApplication app)
    {
        while (queue.TryDequeue(out Job? job))
            job.Run(app);
    }

    public string GetName() => "Norsyn Instruments";

    public void Dispose() => externalEvent.Dispose();

    private sealed class Job(Action<UIApplication> work)
    {
        private volatile bool cancelled;

        public void Cancel() => cancelled = true;

        public void Run(UIApplication app)
        {
            if (!cancelled) work(app);
        }
    }
}
