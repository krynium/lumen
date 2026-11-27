using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MyConsole;

/// <summary>A second launch asks the resident user instance to show its window.</summary>
internal sealed class InstanceActivation : IDisposable
{
    private readonly string _name;
    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _stop = new();
    private Task? _listener;
    private InstanceActivation(string name, Mutex mutex) => (_name, _mutex) = (name, mutex);

    public static InstanceActivation? Acquire(string userConfigPath)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(userConfigPath)));
        var name = "lumen-" + hash[..24];
        var mutex = new Mutex(false, name);
        var elapsed = Stopwatch.StartNew();
        try
        {
            while (elapsed.Elapsed < TimeSpan.FromSeconds(15))
            {
                try { if (mutex.WaitOne(0)) return new InstanceActivation(name, mutex); }
                catch (AbandonedMutexException) { return new InstanceActivation(name, mutex); }

                using var client = new NamedPipeClientStream(".", name, PipeDirection.In,
                    PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                try
                {
                    client.Connect(300);
                    var reply = new byte[1];
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    if (client.ReadAsync(reply, timeout.Token).AsTask().GetAwaiter().GetResult() == 1 && reply[0] == 1)
                    {
                        mutex.Dispose();
                        return null;
                    }
                }
                catch (TimeoutException) { }
                catch (IOException) { }
                catch (OperationCanceledException) { }
            }
            throw new TimeoutException("The running Lumen instance did not respond.");
        }
        catch { mutex.Dispose(); throw; }
    }

    public void Listen(Func<Task> activate) => _listener = ListenAsync(activate, _stop.Token);

    private async Task ListenAsync(Func<Task> activate, CancellationToken cancellation)
    {
        while (!cancellation.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(_name, PipeDirection.Out, 1,
                    PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                await pipe.WaitForConnectionAsync(cancellation).ConfigureAwait(false);
                await activate().WaitAsync(cancellation).ConfigureAwait(false);
                await pipe.WriteAsync(new byte[] { 1 }, cancellation).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { break; }
            catch (IOException) { await Task.Delay(50, cancellation).ConfigureAwait(false); }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _listener?.GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { }
        finally { _stop.Dispose(); _mutex.ReleaseMutex(); _mutex.Dispose(); }
    }
}
