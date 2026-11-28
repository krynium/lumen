# Composing sessions and workspaces

Lumen runs one session host per user instance. Its core lives in `MyConsole.Sessions` and can run without Avalonia. A session owns the PTY, parser and emulator from launch until exit. Its GUID identifies that running shell across view changes. The host continues draining output and answering terminal queries while every window is closed.

## Using a session

```csharp
using var host = new SessionHost();
var writer = host.Create(profile, 80, 24);
var shell = writer.Session;
writer.Dispose();                       // detach the view

using var next = host.TryAttach(shell.Id);
next?.Send(Encoding.UTF8.GetBytes("pwd\r"));
```

A host grants one interactive attachment per session. The attachment can write, resize, detach or terminate. Consumers can enumerate `host.Sessions`, observe `shell.Emulator.CommandFinished` and await `shell.Completion` without taking the attachment. Completion includes the final PTY output. Use the optional `beforeReading` callback on creation to subscribe from the first byte. Emulator events run on the feeding thread. Copy the data needed by an observer and queue expensive work elsewhere.

## Using a layout

```csharp
var workspace = new SplitPane(true, 0.65,
    new ShellPane("dev", projectDirectory, KeepRunning: true, Active: true),
    new SplitPane(false, 0.5, new ShellPane("tests"), new ShellPane("logs")));
```

A shell leaf specifies a profile and directory. Each split divides its available space between two child layouts. Named workspaces apply these descriptions to new shells. Window restore also records live session IDs and reconnects each available shell. Missing IDs launch new shells. Existing flat workspace files still load.

In the command palette, **Detach Session** releases the active pane immediately. **Toggle Keep Session Running After Window Closes** keeps the pane in the saved layout and detaches it when closing the window. **Attach Session** lists available shells. Explicitly closing a pane or tab ends its attached shells.

The desktop starts a separate session host for the current configuration. A private, current-user pipe connects each terminal view to its shell. Reopening a window restores the terminal grid, scrollback, alternate screen and parser state before live output resumes. **Close Window and Keep Sessions** detaches every pane in that window. An abrupt desktop exit also releases its attachments. Live shells last until they exit or the session host stops. If a process finishes while the desktop is away, the host holds up to eight unclaimed final transcripts for 30 minutes.

## Workspace tasks

Choose **Add Task Pane…** in the command palette. Enter a name, executable, one argument per line, and working directory. The pane runs that executable directly and keeps its final output and exit code visible. **Edit and Restart Pane Task…** changes the launch settings. **Restart Pane Task** runs the current definition again in the same position and leaves the other panes running.

**Save Workspace…** records the tasks alongside the split layout. Opening a named workspace again focuses its open tabs. Existing tab-level `Command` entries still run in their interactive shells when a workspace is initially opened.

## Command history

Use **Search Command History…** in the palette to search command names, output, folders and status across sessions. Select a result to read its output, copy it as Markdown or jump to a live pane. Capture uses the shell's command markers. The journal keeps up to 256 commands and the final 32 Ki characters of each output. **Settings → Profiles → Shell → Keep history after restart** enables local disk retention for that profile. By default records live in the session host's memory.
