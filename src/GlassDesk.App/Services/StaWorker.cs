using System.Collections.Concurrent;
using GlassDesk.Core;

namespace GlassDesk.App.Services;

/// <summary>Ein einzelner Hintergrund-Thread im STA-Modus (nötig für Explorer-Symbole),
/// damit das Laden von Icons nie die Oberfläche blockiert.</summary>
public sealed class StaWorker : IDisposable
{
    private readonly BlockingCollection<Action> _queue = new();

    public StaWorker(string name)
    {
        var thread = new Thread(() =>
        {
            foreach (var action in _queue.GetConsumingEnumerable())
            {
                try { action(); }
                catch (Exception ex) { Log.Error($"{name}: Hintergrundaufgabe fehlgeschlagen", ex); }
            }
        })
        { IsBackground = true, Name = name, Priority = ThreadPriority.BelowNormal };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    public Task<T> Run<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(() =>
        {
            try { tcs.SetResult(work()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task;
    }

    public void Dispose() => _queue.CompleteAdding();
}

/// <summary>
/// Mehrere STA-Threads für Datei-Symbole und Vorschaubilder. Neueste Aufträge zuerst:
/// Was gerade sichtbar ist, wurde zuletzt angefragt und kommt sofort dran – nicht erst nach allem, was man schon weggescrollt hat.
/// </summary>
public sealed class StaPool
{
    private readonly ConcurrentStack<Action> _stack = new();
    private readonly SemaphoreSlim _signal = new(0);

    public StaPool(string name, int threads)
    {
        for (int i = 0; i < threads; i++)
        {
            var thread = new Thread(() =>
            {
                while (true)
                {
                    _signal.Wait();
                    if (!_stack.TryPop(out var action)) continue;
                    try { action(); }
                    catch (Exception ex) { Log.Error($"{name}: Hintergrundaufgabe fehlgeschlagen", ex); }
                }
            })
            { IsBackground = true, Name = $"{name} {i + 1}", Priority = ThreadPriority.BelowNormal };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
    }

    public Task<T> Run<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _stack.Push(() =>
        {
            try { tcs.SetResult(work()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        _signal.Release();
        return tcs.Task;
    }
}
