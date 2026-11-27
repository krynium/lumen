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

The host and windows share a process. Live state survives closing windows while a detached shell runs. After the process exits, the saved layout and launch descriptions can be restored. Shell memory, terminal contents and process state live only in that host.
