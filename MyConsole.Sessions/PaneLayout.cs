using System.Text.Json.Serialization;

namespace MyConsole.Sessions;

/// <summary>A workspace is a tree of shell launch descriptions and weighted splits.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(ShellPane), "shell")]
[JsonDerivedType(typeof(SplitPane), "split")]
public abstract record PaneLayout;

public sealed record PaneTask(string Name, string Executable, string[] Args, string? Cwd = null);

public sealed record ShellPane(string Profile, string? Cwd = null, Guid? SessionId = null,
    bool KeepRunning = false, bool Active = false, Guid? ProfileId = null, PaneTask? Task = null) : PaneLayout;

public sealed record SplitPane(bool SideBySide, double FirstShare, PaneLayout First, PaneLayout Second) : PaneLayout;
