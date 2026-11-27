using MyConsole.Profiles;

namespace MyConsole.Sessions;

/// <summary>Owns live shells. Closing a view releases its attachment or explicitly terminates its shell.</summary>
public sealed class SessionHost : IDisposable
{
    private sealed class Entry(TerminalSession session)
    {
        public TerminalSession Session { get; } = session;
        public SessionAttachment? Owner { get; set; }
    }

    private readonly object _gate = new();
    private readonly Dictionary<Guid, Entry> _entries = [];
    private bool _disposed;

    public event Action? Changed;
    public event Action<string, Profile>? ProfileRenamed;

    public void RenameProfile(string oldName, Profile profile)
    {
        lock (_gate)
            foreach (var entry in _entries.Values)
                if (string.Equals(entry.Session.Profile.Name, oldName, StringComparison.OrdinalIgnoreCase))
                    entry.Session.Profile = profile;
        ProfileRenamed?.Invoke(oldName, profile);
    }
    public int Count { get { lock (_gate) return _entries.Count; } }

    /// <summary>Snapshot for observers such as command-history consumers. Reading it does not claim a session.</summary>
    public IReadOnlyList<TerminalSession> Sessions
    {
        get { lock (_gate) return _entries.Values.Select(e => e.Session).ToArray(); }
    }

    public IReadOnlyList<TerminalSession> Detached
    {
        get { lock (_gate) return _entries.Values.Where(e => e.Owner is null).Select(e => e.Session).ToArray(); }
    }

    public SessionAttachment Create(Profile profile, int cols, int rows, Action<TerminalSession>? beforeReading = null)
    {
        SessionAttachment owner;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var session = new TerminalSession(cols, rows, profile);
            var entry = new Entry(session);
            entry.Owner = owner = new SessionAttachment(this, session);
            _entries.Add(session.Id, entry);
        }
        // Subscribe before the first byte, including for commands that immediately print and exit.
        try { beforeReading?.Invoke(owner.Session); }
        catch
        {
            owner.Session.StartReading();
            owner.Terminate();
            throw;
        }
        owner.Session.StartReading();
        _ = OnExit(owner.Session);
        Changed?.Invoke();
        return owner;
    }

    public SessionAttachment? TryAttach(Guid id)
    {
        SessionAttachment owner;
        lock (_gate)
        {
            if (!_entries.TryGetValue(id, out var entry) || entry.Owner is not null || entry.Session.Completion.IsCompleted)
                return null;
            entry.Owner = owner = new SessionAttachment(this, entry.Session);
        }
        Changed?.Invoke();
        return owner;
    }

    internal void Release(SessionAttachment owner, bool terminate)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(owner.Session.Id, out var entry) || entry.Owner != owner) return;
            entry.Owner = null;
            if (terminate) _entries.Remove(owner.Session.Id);
        }
        if (terminate) owner.Session.Stop();
        Changed?.Invoke();
    }

    private async Task OnExit(TerminalSession session)
    {
        await session.Completion.ConfigureAwait(false);
        Entry? entry;
        lock (_gate)
        {
            if (!_entries.Remove(session.Id, out entry)) return;
        }
        entry.Owner?.Invalidate();
        session.Stop();
        Changed?.Invoke();
    }

    public void Dispose()
    {
        Entry[] entries;
        lock (_gate)
        {
            _disposed = true;
            entries = _entries.Values.ToArray();
            _entries.Clear();
        }
        foreach (var entry in entries)
        {
            entry.Owner?.Invalidate();
            entry.Session.Stop();
        }
    }
}

/// <summary>The exclusive right to send input and resize a session. Disposing it leaves the shell running.</summary>
public sealed class SessionAttachment : IDisposable
{
    private readonly object _gate = new();
    private bool _released;
    private readonly SessionHost _host;
    internal SessionAttachment(SessionHost host, TerminalSession session) => (_host, Session) = (host, session);
    public TerminalSession Session { get; }
    public Terminal.TerminalEmulator Emulator => Session.Emulator;

    public void Send(byte[] bytes) { lock (_gate) { if (!_released) Session.Send(bytes); } }
    public void Resize(int cols, int rows, (int Line, int Col)[]? anchors = null) { lock (_gate) { if (!_released) Session.Resize(cols, rows, anchors); } }

    internal void Invalidate() { lock (_gate) _released = true; }
    public void Dispose() => Release(terminate: false);
    public void Terminate() => Release(terminate: true);

    private void Release(bool terminate)
    {
        lock (_gate)
        {
            if (_released) return;
            _released = true;
        }
        _host.Release(this, terminate);
    }
}
