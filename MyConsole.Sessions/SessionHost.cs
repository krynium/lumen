using MyConsole.Profiles;

namespace MyConsole.Sessions;

/// <summary>Owns live shells. Closing a view releases its attachment or explicitly terminates its shell.</summary>
public sealed class SessionHost : IDisposable
{
    private sealed class Entry(TerminalSession session)
    {
        public TerminalSession Session { get; } = session;
        public DateTime? Finished { get; set; }
        public SessionAttachment? Owner { get; set; }
    }

    private readonly object _gate = new();
    private readonly Dictionary<Guid, Entry> _entries = [];
    private bool _disposed;
    public CommandJournal History { get; }
    private readonly BrokerClient? _broker;
    public Task<IReadOnlyList<CommandRecord>> ReadCommandHistoryAsync() =>
        _broker is null ? Task.FromResult(History.Recent) :
        Task.Run<IReadOnlyList<CommandRecord>>(() => _broker.History());
    private readonly bool _retainDetachedExits;
    public SessionHost(string? historyDirectory = null, bool retainDetachedExits = false) =>
        (History, _retainDetachedExits) = (new(historyDirectory), retainDetachedExits);

    public SessionHost(BrokerClient broker) : this()
    {
        _broker = broker;
        foreach (var info in broker.List())
        {
            if (broker.Open(BrokerFrame.Json(BrokerOp.Attach, info.Id)) is not { } link) continue;
            var session = new TerminalSession(link);
            lock (_gate) _entries.Add(session.Id, new Entry(session));
            session.StartReading();
            _ = OnExit(session);
        }
    }

    public void ApplyHistorySettings(ProfileSet profiles)
    {
        _broker?.Retention(profiles);
        ApplyRetention(profiles.Profiles.Where(p => p.RetainCommandHistory).Select(p => p.Id).ToHashSet());
    }

    internal void ApplyRetention(HashSet<Guid> enabled)
    {
        History.ApplyRetention(enabled);
        lock (_gate)
            foreach (var entry in _entries.Values)
                entry.Session.Profile = entry.Session.Profile with { RetainCommandHistory = enabled.Contains(entry.Session.Profile.Id) };
    }

    public event Action? Changed;
    public event Action<string, Profile>? ProfileRenamed;

    public void RenameProfile(string oldName, Profile profile)
    {
        lock (_gate)
            foreach (var entry in _entries.Values)
                if (entry.Session.Profile.Id == profile.Id)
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

    public SessionAttachment Create(Profile profile, int cols, int rows, Action<TerminalSession>? beforeReading = null, PaneTask? task = null)
    {
        SessionAttachment owner;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var session = _broker is null ? new TerminalSession(cols, rows, profile, task) :
                new TerminalSession(_broker.Open(BrokerFrame.Json(BrokerOp.Create, new Launch(profile, cols, rows, task)))
                    ?? throw new IOException("Could not create session."));
            if (_broker is null) session.Emulator.CommandFinished += mark => History.Record(session.Id, session.Profile, mark, session.Emulator.LastCompletedCommand?.Output);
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
            if (!_entries.TryGetValue(id, out var entry) || entry.Owner is not null || (entry.Session.Completion.IsCompleted && entry.Finished is null && !entry.Session.RecoveredExit))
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
        if (terminate)
        {
            if (owner.Session.Completion.IsCompleted) _broker?.Forget(owner.Session.Id);
            owner.Session.Stop();
        }
        Changed?.Invoke();
    }

    private async Task OnExit(TerminalSession session)
    {
        await session.Completion.ConfigureAwait(false);
        Entry? entry;
        bool keep;
        lock (_gate)
        {
            if (!_entries.TryGetValue(session.Id, out entry)) return;
            keep = _retainDetachedExits || _broker is not null &&
                (session.RecoveredExit || session.Task is not null || entry.Owner is null);
            if (keep)
            {
                entry.Finished = DateTime.UtcNow;
                if (entry.Owner is null) session.RecoveredExit = true;
            }
            else _entries.Remove(session.Id);
        }
        if (!keep)
        {
            entry.Owner?.Invalidate();
            if (_broker is not null) _broker.Forget(session.Id);
        }
        session.Stop();
        Changed?.Invoke();
    }

    internal void ForgetCompleted(Guid id)
    {
        TerminalSession? finished = null;
        lock (_gate)
            if (_entries.TryGetValue(id, out var entry) && entry.Session.Completion.IsCompleted)
            {
                _entries.Remove(id);
                finished = entry.Session;
            }
        finished?.Stop();
    }

    internal void PruneCompleted()
    {
        lock (_gate)
        {
            var cutoff = DateTime.UtcNow.AddMinutes(-30);
            var finished = _entries.Values.Where(e => e.Owner is null && e.Finished.HasValue)
                .OrderByDescending(e => e.Finished).ToArray();
            for (int i = 0; i < finished.Length; i++)
                if (i >= 8 || finished[i].Finished < cutoff) _entries.Remove(finished[i].Session.Id);
        }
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
            if (_broker is null) entry.Session.Stop(); else entry.Session.Disconnect();
        }
        History.Dispose();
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

    public void SetCellPixels(int width, int height) { lock (_gate) { if (!_released) Session.SetCellPixels(width, height); } }
    public void ClearScrollback() { lock (_gate) { if (!_released) Session.ClearScrollback(); } }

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
