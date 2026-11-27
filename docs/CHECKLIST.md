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
- [x] Session restore (tabs + folders in session.json; window size already saved; setting to turn off)
- [ ] Windows backend run-through (needs a Windows machine; cannot verify here)
- [~] Windows drive-letter paths: pattern added in FileRefs, untested on Windows

## Daily comfort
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
- [ ] Prompt history across tabs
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
