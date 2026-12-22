using System.Collections.Concurrent;

namespace Step7Mcp.Com;

/// <summary>
/// Executes COM calls on a dedicated Single-Threaded Apartment (STA) thread.
/// Required for reliable in-process interaction with 32-bit Siemens Simatic.Simatic.1 (S7ABATCX.DLL).
/// </summary>
public sealed class StaComRunner : IDisposable
{
    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _staThread;
    private bool _disposed;

    public StaComRunner()
    {
        _staThread = new Thread(RunLoop)
        {
            IsBackground = true,
            Name = "Step7Mcp.Com.STA",
        };
        _staThread.SetApartmentState(ApartmentState.STA);
        _staThread.Start();
    }

    private void RunLoop()
    {
        foreach (var work in _queue.GetConsumingEnumerable())
        {
            work();
        }
    }

    public T Run<T>(Func<T> func)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (Thread.CurrentThread == _staThread)
            return func();

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(() =>
        {
            try
            {
                tcs.SetResult(func());
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        return tcs.Task.GetAwaiter().GetResult();
    }

    public void Run(Action action)
    {
        Run(() =>
        {
            action();
            return true;
        });
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _queue.CompleteAdding();
        _staThread.Join(TimeSpan.FromSeconds(5));
        _queue.Dispose();
    }
}
