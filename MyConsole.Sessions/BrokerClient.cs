using System.IO.Pipes;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using MyConsole.Profiles;
using MyConsole.Terminal;

namespace MyConsole.Sessions;

public sealed class BrokerClient
{
    private readonly string _name;
    internal static string PipeName(string config) => "lumen-sessions-v1-" +
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(config))))[..24];

    private readonly Action _startHost;

    public BrokerClient(string config, Action startHost) => (_name, _startHost) = (PipeName(config), startHost);

    public static BrokerClient ForCurrentExecutable(string config, string managedEntryPoint) => new(config, () =>
    {
        var exe = Environment.ProcessPath ?? throw new IOException("Missing session host executable.");
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        if (string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(managedEntryPoint);
        start.ArgumentList.Add("--session-host");
        start.Environment["LUMEN_CONFIG_DIR"] = Path.GetDirectoryName(Path.GetFullPath(config));
        using var process = Process.Start(start) ?? throw new IOException("Could not start session host.");
    });

    private NamedPipeClientStream Connect()
    {
        try { return ConnectRaw(250); }
        catch (TimeoutException) { _startHost(); return ConnectRaw(10000); }
    }

    private NamedPipeClientStream ConnectRaw(int timeout)
    {
        var pipe = new NamedPipeClientStream(".", _name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try { pipe.Connect(timeout); return pipe; }
        catch { pipe.Dispose(); throw; }
    }

    private BrokerFrame Request(BrokerFrame request)
    {
        using var pipe = Connect();
        request.Write(pipe);
        var response = BrokerFrame.Read(pipe); response.Check(); return response;
    }

    internal void Forget(Guid id) => Request(BrokerFrame.Json(BrokerOp.Forget, id));

    internal SessionInfo[] List() => Request(new(BrokerOp.List, [])).Value<SessionInfo[]>();
    internal CommandRecord[] History() => Request(new(BrokerOp.History, [])).Value<CommandRecord[]>();
    internal void Retention(ProfileSet profiles) =>
        Request(BrokerFrame.Json(BrokerOp.Retention, profiles.Profiles.Where(p => p.RetainCommandHistory).Select(p => p.Id).ToArray()));

    internal BrokerLink? Open(BrokerFrame request)
    {
        var pipe = Connect();
        try
        {
            request.Write(pipe);
            var hello = BrokerFrame.Read(pipe);
            hello.Check();
            if (hello.Op == BrokerOp.End) { pipe.Dispose(); return null; }
            var info = hello.Value<SessionInfo>();
            var state = BrokerFrame.Read(pipe);
            if (state.Op != BrokerOp.Ready) throw new InvalidDataException("Missing terminal checkpoint.");
            return new BrokerLink(pipe, info, TerminalEmulator.FromCheckpoint(state.Payload));
        }
        catch { pipe.Dispose(); throw; }
    }
}
