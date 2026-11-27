# MyConsole Terminal Emulator: Design

> **Status (2026-11-27):** this is the original design/plan; the core (PTY, VT parser, `TerminalControl`) still matches it. Since then the app gained profiles, settings, panes, a command palette, render effects (`MyConsole/Rendering`), the Lumen name and Avalonia 12. For current state see `docs/HANDOFF.md` and `docs/CHECKLIST.md`.

Date: 2026-11-26
Purpose: a learning project. Build a terminal emulator in C# (Avalonia UI, P/Invoke for native calls) to understand how PTYs, VT parsing and terminal rendering work.

## Goals and scope
- Run a real shell in a pseudoterminal and render it in an Avalonia window.
- Emulation level: **core VT**. `vim`, `less` and `htop` render correctly.
- Platforms: macOS/Unix first, Windows ConPTY second, both behind one `IPty` interface.
- Out of scope for v1: mouse reporting, selection/copy, wide-character (CJK) width, sixel, tabs/splits, config UI.

## Solution layout
```
MyConsole.slnx
MyConsole/                 Avalonia app (existing): window + TerminalControl
MyConsole.Pty/             IPty, UnixPty, WindowsConPty (P/Invoke)
MyConsole.Terminal/        VtParser, ScreenBuffer, KeyEncoder (no UI, no OS code)
MyConsole.Terminal.Tests/  unit tests for the parser and buffer
MyConsole.Pty.Tests/       smoke tests for the PTY
```
Dependencies: App -> Terminal, Pty. Terminal and Pty depend on nothing else. The app is the only place that connects them.

## 1. PTY layer (MyConsole.Pty)
```csharp
public interface IPty : IDisposable
{
    Stream Output { get; }      // bytes from the child
    Stream Input { get; }       // bytes to the child
    void Resize(int cols, int rows);
    event Action<int> Exited;   // exit code
    static IPty Start(PtyOptions o);   // chooses the platform implementation
}
public record PtyOptions(string Command, string[] Args, int Cols, int Rows,
    IReadOnlyDictionary<string,string>? Env = null, string? Cwd = null);
```
**UnixPty:**
- `posix_openpt` + `grantpt` + `unlockpt` + `ptsname` create the master/slave pair.
- The child is started with `posix_spawn` (`POSIX_SPAWN_SETSID`). The slave is opened in the child so it becomes the controlling terminal.
- Manual `fork` is avoided on purpose, because forking inside a managed runtime is unsafe.
- Risk: macOS `posix_spawn` has no hook for `chdir` or `TIOCSCTTY`. Prove the spawn approach early. If it can't work, fall back to a tiny native shim (about 30 lines of C) that does `forkpty` or `fork`+`exec` safely.
- The master fd is wrapped in a `SafeFileHandle` and a `FileStream`.
- `Resize` calls `ioctl(master, TIOCSWINSZ)`. The kernel sends `SIGWINCH` to the child.
- Exit is detected by `waitpid` on a background task.

**WindowsConPty (later):** follows the Microsoft doc. Two anonymous pipes, `CreatePseudoConsole`, `STARTUPINFOEX` with `PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE`, `CreateProcess`, `ResizePseudoConsole`. It can only be run on Windows.

**Errors:** failed native calls throw `PtyException` carrying errno or `GetLastError`. `Dispose` kills the child and closes every handle.

## 2. Terminal core (MyConsole.Terminal)
- `Cell { Rune Char; Color Fg, Bg; CellAttrs Attrs }`, where attrs are bold, italic, underline and inverse.
- `ScreenBuffer`: primary and alternate grids, cursor, cursor visibility, scroll region, scrollback ring, and a dirty-row set for rendering.
- `VtParser`:
  - A state machine after the Paul Williams VT500 model (Ground, Escape, CSI, OSC, DCS passthrough).
  - UTF-8 decoding keeps partial sequences between reads.
  - It emits actions through `ITerminalHandler`, which keeps parsing separate from effects.
- Supported:
  - C0 controls (`\n \r \b \t`, BEL ignored).
  - Cursor movement and save/restore: CUU/CUD/CUF/CUB, CUP/HVP, CHA, VPA, `ESC 7/8`, `CSI s/u`.
  - Erase and edit: ED, EL, ICH, DCH, IL, DL, ECH.
  - Scrolling: DECSTBM, SU/SD, reverse index.
  - SGR: 16, 256 and truecolor, plus bold, italic, underline, inverse.
  - Modes: DECTCEM, alternate screen (`?1049`), autowrap (`?7`), bracketed paste (`?2004`), application cursor keys (`?1`).
  - OSC 0/2 for the title.
  - Unknown sequences are ignored and never corrupt parser state.
- `KeyEncoder`: key events to bytes (UTF-8 text, arrows in normal or application mode, Ctrl codes, Home/End/PgUp/PgDn, F1-F12).

## 3. UI (MyConsole app)
- `TerminalControl` is a custom Avalonia control. It overrides `Render` and draws with `DrawingContext`.
  - A monospace font (Menlo on macOS, Consolas on Windows) is measured once to get the cell size.
  - Runs of cells with the same attributes are drawn together. Backgrounds are drawn as rectangles and text with `FormattedText`. Move to `GlyphRun` only if profiling shows it is needed.
  - The cursor is drawn as a block.
- Keyboard: `OnKeyDown` and `OnTextInput` go through `KeyEncoder` into `pty.Input`. Focus is required.
- Resize: on size change, compute `cols = width / cellW` and `rows = height / cellH`, then call `ScreenBuffer.Resize` and `pty.Resize`.
- Window title follows OSC 0/2.

## 4. Data flow and threading
```
keys -> KeyEncoder -> pty.Input -> shell
shell -> pty.Output -> [read loop, background] -> VtParser -> ScreenBuffer
                                                     |
                                    (lock, mark dirty, post Invalidate to UI thread)
UI thread: Render() reads ScreenBuffer under the same lock
```
- One background read loop owns the parser. The buffer is guarded by a single lock held briefly by the writer and by `Render`.
- Invalidations are coalesced to about 60 Hz, so a flood of output (for example `cat bigfile`) doesn't queue thousands of redraws.

## 5. Testing
- **Terminal.Tests** (the main effort, test-first): feed bytes in and assert on the grid and cursor, for example `"\e[2J\e[3;5Hhi"` puts "hi" at row 3, col 5. Cover split UTF-8 and split escape sequences, scroll regions, the alternate screen and SGR.
- **Pty.Tests:** spawn `/bin/zsh -c 'echo hi'` and assert "hi" arrives. Cover resize (`stty size` reports the new size), exit code, and `Dispose` killing the child.
- **Manual:** run `vim`, `less`, `htop` and `ls --color` in the app. Later, save captured PTY output as regression fixtures.

## Build order
1. `MyConsole.Pty` with `IPty` and `UnixPty`, proven by the smoke test. This includes the spawn-approach risk check.
2. `MyConsole.Terminal` (parser, buffer, key encoder), test-first.
3. `TerminalControl`: rendering, then keyboard.
4. Resize end to end.
5. `WindowsConPty`.

## Decisions made on the user's behalf
- Safe spawn (`posix_spawn`) over raw `fork`, with a native-shim fallback.
- `DrawingContext` and `FormattedText` for the first renderer.
- A single lock and a 60 Hz coalesced redraw.
- A block cursor only. No blink, selection or mouse in v1.
