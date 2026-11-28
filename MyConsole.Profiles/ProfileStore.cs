namespace MyConsole.Profiles;

/// <summary>
/// Owns the profiles file: creates it on first run, loads it, and reloads it when it changes on disk.
/// A broken edit never replaces the last good list; the problem is reported through <see cref="Messages"/>.
/// </summary>
public sealed class ProfileStore : IDisposable
{
    private readonly string _path;
    private readonly FileSystemWatcher? _watcher;
    private readonly Timer _debounce;
    private readonly object _gate = new();
    private string? _lastWritten;     // what we last wrote ourselves, so the watcher can ignore our own save
    private bool _disposed;

    public static string DefaultPath => System.Environment.GetEnvironmentVariable("LUMEN_CONFIG_DIR") is { Length: > 0 } directory
        ? Path.Combine(Path.GetFullPath(directory), "profiles.json") : Path.Combine(
        OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config"),
        "myconsole", "profiles.json");

    public string FilePath => _path;
    public ProfileSet Current { get; private set; }

    /// <summary>Problems found in the last load (empty when the file was fine).</summary>
    public IReadOnlyList<string> Messages { get; private set; } = [];

    /// <summary>Raised on a background thread after every reload attempt, successful or not.</summary>
    public event Action? Changed;

    public ProfileStore(string path, Func<ProfileSet> detect)
    {
        _path = path;
        _debounce = new Timer(_ => Reload(), null, Timeout.Infinite, Timeout.Infinite);

        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);

        if (!File.Exists(path))
        {
            Current = detect();
            TryWrite(Current);
        }
        else
        {
            var result = ReadFile();
            Current = result.Set ?? detect();
            Messages = result.Set is null ? [.. result.Messages, "Using detected shells until the file is fixed."] : result.Messages;
        }

        _watcher = new FileSystemWatcher(dir, Path.GetFileName(path))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime,
        };
        _watcher.Changed += (_, _) => Schedule();
        _watcher.Created += (_, _) => Schedule();
        _watcher.Renamed += (_, _) => Schedule();
        _watcher.EnableRaisingEvents = true;
    }

    private void Schedule()
    {
        if (!_disposed) _debounce.Change(250, Timeout.Infinite);   // editors write in bursts; wait for them to settle
    }

    /// <summary>Re-reads the file now (it is also re-read automatically when it changes).</summary>
    public void ReloadNow() => Reload();

    private void Reload()
    {
        if (_disposed) return;
        lock (_gate)
        {
            string? text = null;
            try { text = File.ReadAllText(_path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (text is not null && text == _lastWritten) return;     // our own save echoing back

            var result = ReadFile();
            if (result.Set is not null) Current = result.Set;
            Messages = result.Set is null ? [.. result.Messages, "Keeping the previous profiles."] : result.Messages;
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Replaces the profiles (as the settings page does): updates <see cref="Current"/> immediately, writes the
    /// file, and raises <see cref="Changed"/>. The file watcher ignores this write.
    /// </summary>
    public void Save(ProfileSet set)
    {
        lock (_gate)
        {
            var text = ProfileFile.Serialize(set);
            try
            {
                var temp = _path + ".tmp";
                File.WriteAllText(temp, text);
                File.Move(temp, _path, overwrite: true);          // atomic: editors never see a half-written file
                _lastWritten = text;
                Messages = [];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Messages = [$"Could not save {_path}: {e.Message}"];
            }
            Current = set;
        }
        Changed?.Invoke();
    }

    private ParseResult ReadFile()
    {
        // The editor that just saved the file may still hold it for a moment.
        for (var attempt = 0; ; attempt++)
        {
            try { return ProfileFile.Parse(File.ReadAllText(_path)); }
            catch (IOException) when (attempt < 4) { Thread.Sleep(100); }
            catch (IOException e) { return new ParseResult(null, [$"Could not read the file: {e.Message}"]); }
            catch (UnauthorizedAccessException e) { return new ParseResult(null, [$"Could not read the file: {e.Message}"]); }
        }
    }

    private void TryWrite(ProfileSet set)
    {
        try { File.WriteAllText(_path, ProfileFile.Serialize(set)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Messages = [$"Could not create {_path}: {e.Message}"];
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _watcher?.Dispose();
        _debounce.Dispose();
    }
}
