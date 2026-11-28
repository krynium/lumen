namespace MyConsole.Terminal;

/// <summary>
/// One shell command as reported by shell integration (OSC 133): where its prompt, its output and its end are.
/// Lines are absolute (counted from the start of the session) so they stay valid while the screen scrolls.
/// </summary>
public sealed class PromptMark
{
    public long PromptLine { get; set; }
    public long? OutputStartLine { get; set; }
    public long? EndLine { get; set; }              // exclusive
    public int? ExitCode { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string? Command { get; set; }

    public string? WorkingDirectory { get; set; }

    public bool IsFinished => FinishedAt is not null;
    public TimeSpan? Duration => FinishedAt - StartedAt;
}
