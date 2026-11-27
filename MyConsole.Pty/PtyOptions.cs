namespace MyConsole.Pty;

public sealed record PtyOptions(
    string Command,
    string[] Args,
    int Cols,
    int Rows,
    IReadOnlyDictionary<string, string>? Env = null,
    string? Cwd = null);
