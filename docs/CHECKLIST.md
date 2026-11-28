# MyConsole improvement checklist

Updated as work proceeds. `[x]` = built, compiled and tests pass (UI items are not visually verified unless noted).

## Done
- [x] Tabs, profiles, settings page, media backgrounds, selection/copy, scrollback, mouse, wide chars
- [x] Attention/notifications, modern-TUI protocols, zsh shell integration, panes
- [x] Command palette, snippets, workspaces, broadcast input, multi-line paste confirm
- [x] Clickable file paths (:line:col), inline images (iTerm2 OSC 1337)
- [x] Command-mark bar removed (Starship already shows status); scrollbar ticks and prompt jumping stay

## Reliability
- [x] bash shell integration (login shells are started via --rcfile; tested with real bash)
- [x] PowerShell shell integration (tested with real pwsh 7)
- [x] Profile rendering speed: frame-time overlay (palette → Toggle Frame Timing); seq 1 200000 takes 3 s with and without effects, no slower than Terminal.app; draw avg 2.5 ms
- [x] Workspaces save nested splits, proportions, focus, profiles and folders. Named workspaces can run a separate executable and arguments in each pane. Opening an active workspace focuses it. Window restore reconnects to live sessions where available.
- [x] [Composable sessions and workspaces](sessions.md). Sessions have stable IDs and one interactive attachment. Use **Detach Session** or **Toggle Keep Session Running After Window Closes** in the palette. Open Lumen again and use **Attach Session** to find a detached shell. The desktop can exit independently while a separate local host continues running the shells.
- [x] Windows ConPTY contract tests cover input, output, size, exit, disposal and a parent with redirected standard handles.
- [x] Pane and tab closure explicitly end sessions. Nested splits and reparenting have a live-shell regression test.
- [x] HTTP(S) terminal hyperlinks and verified local editor references use separate launch paths.
- [x] Primary history reflows on resize. Command export uses shell-reported text when available and snapshots the most recent completed output.
- [x] Attention follows the originating pane. Quiet output, possible input prompts and confirmed completion have distinct messages.
- [~] Windows drive-letter paths: pattern added in FileRefs, untested on Windows

## Daily comfort
- [x] Windows terminal text defaults to Cascadia Mono at 12 pt with grayscale smoothing. The cell grid remeasures when the window moves between display scales.
- [x] Profiles can use One Half Dark and turn off bold for intense text, including PowerShell directory names.
- [x] Terminal repaints reuse unchanged text rows and shaped glyphs. Pixel comparisons cover fractional-scale glyph placement, prompt edits, search highlights and scrolling.
- [x] Rain runs on the compositor and batches its drops, ripples and spray from a shared texture. The software renderer can also draw the animation.
- [x] Find: regex, case toggle (Aa and .* buttons in the find bar)
- [x] Scrollbar with prompt-mark ticks (drag or click the right edge)
- [x] Pane zoom (Cmd+Shift+Enter; panes keep running)
- [x] Themes (23 built in, gallery in Settings, saved as profile "theme")
- [x] Settings redesign: side navigation, cards, switches, theme gallery, shortcuts and about pages
- [x] Settings docked beside the terminal (440 px, drag to resize, follows the active tab; real terminal is the preview). Prototype: docs/prototype/settings-docked.html
- [x] Render effects foundation (`MyConsole/Rendering`: `RenderFrame`, `IRenderEffect`, `RenderEffects.For`); effects are chosen per profile, independent of theme (Settings → Appearance → Effect); built in: soft glow, neon, neon flicker; animated effects supported
- [ ] Configurable key bindings

## AI workflow
- [x] Notifications include the last lines of output (setting: Show the last lines of output)
- [x] Search command history and captured output across tabs, with per-profile disk retention.
- [ ] Opt-in "explain this error" (off by default, own API key)
- [ ] Kitty graphics / sixel

## Housekeeping
- [x] Tests for palette filter, workspace save/load and file-path detection (MyConsole.App.Tests, 15)
- [x] Update spec and plan docs (status note pointing to HANDOFF)
- [x] Split TerminalControl.cs into focused files (partial classes)

## Tools
- `tools/Shots`: renders the settings pages offscreen (Avalonia.Headless + Skia) to PNGs so UI can be reviewed without a display.
  Run: `cd tools/Shots && dotnet run -- /tmp/shots [windowHeight]`, then open `/tmp/shots/*.png`.

- Handoff for the next session: docs/HANDOFF.md
