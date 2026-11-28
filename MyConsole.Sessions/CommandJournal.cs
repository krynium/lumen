using System.Text.Json;
using MyConsole.Profiles;
using MyConsole.Terminal;

namespace MyConsole.Sessions;

public sealed record CommandRecord(Guid SessionId, Guid ProfileId, string ProfileName, string? Folder,
    string? Command, string Output, int? Exit, DateTime Started, DateTime Finished)
{
    public string Status => Exit switch { null => "unknown", 0 => "succeeded", _ => $"failed (exit {Exit})" };
    public string Markdown()
    {
        var longest = 0;
        var run = 0;
        foreach (var c in (Command ?? "") + "\n" + Output)
        {
            run = c == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }
        var fence = new string('`', Math.Max(3, longest + 1));
        return $"{fence}console\n{(Command is null ? "" : "$ " + Command + "\n")}{Output}\n{fence}\n{Status}";
    }
}

/// <summary>A bounded, cross-session journal. The file contains only profiles that enabled retention.</summary>
public sealed class CommandJournal : IDisposable
{
    private const int Capacity = 256, MaxOutput = 32 * 1024;
    private readonly List<CommandRecord> _records = [];
    private readonly HashSet<CommandRecord> _saved = [];
    private readonly object _gate = new(), _fileGate = new();
    private readonly string? _path;
    private readonly Timer _writer;
    private bool _dirty, _disposed;

    public CommandJournal(string? directory = null)
    {
        _path = directory is null ? null : Path.Combine(directory, "command-history.json");
        _writer = new(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
        if (_path is null || !File.Exists(_path)) return;
        try
        {
            foreach (var row in (JsonSerializer.Deserialize<List<CommandRecord>>(File.ReadAllText(_path)) ?? []).TakeLast(Capacity))
                if (row?.Output is not null) { _records.Add(row); _saved.Add(row); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
    }

    public IReadOnlyList<CommandRecord> Recent { get { lock (_gate) return _records.AsEnumerable().Reverse().ToArray(); } }

    public void Record(Guid session, Profile profile, PromptMark mark, string? output)
    {
        var text = output ?? "[Output no longer in scrollback]";
        if (text.Length > MaxOutput) text = "[Earlier output truncated]\n" + text[^MaxOutput..];
        var row = new CommandRecord(session, profile.Id, profile.Name, mark.WorkingDirectory ?? profile.Cwd, mark.Command,
            text, mark.ExitCode, mark.StartedAt, mark.FinishedAt ?? mark.StartedAt);
        lock (_gate)
        {
            if (_disposed) return;
            _records.Add(row);
            var changed = profile.RetainCommandHistory && _saved.Add(row);
            if (_records.Count > Capacity) { changed |= _saved.Remove(_records[0]); _records.RemoveAt(0); }
            if (changed) Schedule();
        }
    }

    public void ApplyRetention(ProfileSet profiles)
    {
        ApplyRetention(profiles.Profiles.Where(p => p.RetainCommandHistory).Select(p => p.Id).ToHashSet());
    }

    internal void ApplyRetention(HashSet<Guid> enabled)
    {
        lock (_gate)
            if (_saved.RemoveWhere(r => !enabled.Contains(r.ProfileId)) > 0) Schedule();
    }

    private void Schedule()
    {
        if (_path is null || _disposed) return;
        if (!_dirty) _writer.Change(150, Timeout.Infinite);
        _dirty = true;
    }

    private void Flush()
    {
        if (_path is null) return;
        lock (_fileGate)
        {
            CommandRecord[] snapshot;
            lock (_gate)
            {
                if (!_dirty) return;
                _dirty = false;
                snapshot = _records.Where(_saved.Contains).ToArray();
            }
            var temporary = _path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
                if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                using (var file = new FileStream(temporary, options))
                    JsonSerializer.Serialize(file, snapshot);
                File.Move(temporary, _path, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { lock (_gate) Schedule(); }
        }
    }

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        _writer.Dispose();
        Flush();
    }
}
