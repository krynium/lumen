# MyConsole handoff (2026-11-27)

A learn-by-building terminal emulator in C#: Avalonia 12.2.0 + P/Invoke (app name Lumen), .NET 11, macOS first (Windows ConPTY sits behind `IPty` but has never been run). Goal: an indispensable terminal for people working with AI agents.

Open the solution `MyConsole.slnx`. The full to-do list is `docs/CHECKLIST.md`. There is no git repository in this folder, so nothing is committed.

## How the user likes to work
- Just build it; don't ask small questions. Pick the better design yourself.
- Keep `docs/CHECKLIST.md` updated.
- Design UI in HTML first (`docs/prototype/settings.html`), then port to Avalonia once the user approves.
- Never `pkill` the app: it may close the user's own running window.

## Layout
| Project | Purpose |
|---|---|
| `MyConsole.Terminal` | VT parser, emulator, screen buffer, key encoder, prompt marks, inline images |
| `MyConsole.Pty` | PTY layer (Unix; Windows ConPTY untested) |
| `MyConsole.Profiles` | profiles.json, shell detection, shell integration (zsh/bash/pwsh) |
| `MyConsole.Media` | background video |
| `MyConsole` | the Avalonia app (`Rendering/` = effects): `TerminalControl` (partial class split by concern: `.cs` core/render, `.Layers`, `.Commands`, `.Find`, `.Links`, `.Selection`, `.Mouse`, `.Keyboard`), `PaneContainer`, `MainWindow`, `SettingsView`, `CommandPalette`, `Library`, `Themes`, `AppSettings`, `NotificationText`, `FileRefs`, `PaletteFilter` |
| `*.Tests` | xUnit, 141 tests (Terminal 72, Pty 7, Profiles 27, App 35) |
| `tools/Shots` | offscreen screenshots of the settings page (not in the solution) |

Config lives in `~/.config/myconsole/`: profiles.json, settings.json, window.json, snippets.json, workspaces.json, session.json, logs/.

Commands:
- Build and test: `dotnet build MyConsole.slnx && dotnet test MyConsole.slnx`
- Screenshots: `cd tools/Shots && dotnet run -- /tmp/shots 700`, then read `/tmp/shots/*.png`. Add `--picker` for the color picker. Use `Thread.Sleep` plus `Dispatcher.UIThread.RunJobs()` there; top-level `await` hangs the tool.
- Settings prototype: `cd docs/prototype && python3 -m http.server 8765`, open `/settings.html`.

## Done this session
- Tabbed settings page (top tabs; vertical profile list that scrolls on its own; Shell / Appearance / Background sub-tabs; preview pinned on the right, up to 600 px wide). Form cards capped at 760 px.
- Command palette fixes: cross-platform "open file", workspace commands wait for the first prompt (2.5 s fallback), zoom shortcuts shown, title matches rank first.
- New project `MyConsole.App.Tests`: palette filter, file paths, workspaces/snippets, notification text.
- Split-pane fix: `TerminalControl.OnDetachedFromVisualTree` now ends the shell only if the control is still detached after the current dispatcher job, because splitting re-parents live panes. **User confirmed splits work.**
- Terminal text padding (8 px sides, 6 px top/bottom by default), configurable in Settings → General → Terminal → Text padding (`AppSettings.TerminalPadding`, 0 to 40).
- Color picker fixed: `App.axaml` now includes the ColorPicker theme (the flyout was blank). Richer picker (spectrum, sliders, hex).
- Notifications now include the last lines of output (`NotificationText.Tail`); the orange tab's tooltip shows the same text. Setting: General → Attention → Show the last lines of output (`AppSettings.NotificationPreview`).
- Windows drive-letter path support added to `FileRefs` (untested on Windows).

## Not verified in the real app
- The color picker after the `App.axaml` fix (verified only offscreen).
- Notification preview: the orange tab hover text, and the desktop notification when the app is in the background. The user saw the orange tab but not the new hover text yet.
- Padding setting live-change in an open window; palette items "Save Workspace…" and "Save Snippet from Clipboard…".
- The wider hex box in the picker test render looked oversized (probably only the test host).

## Known behaviour and gaps
- Notifications are timing-based: a tab quiet for 2.5 s after at least the configured seconds of work (default 8) counts as "finished", or "waiting" if the last 8 lines match `NeedsAnswer`. An agent that thinks silently for longer than 2.5 s is reported as finished too early. When the app is in front, only the tab badge shows (no desktop notification).
- The 16 ANSI colors cannot be edited per profile; they come from the chosen theme. Offered a theme/ANSI editor; the user has not answered.
- Windows backend never run. No kitty graphics or sixel. Key bindings not configurable.
- Spec and plan docs under `docs/superpowers/` are out of date (they describe the early design).
- Build prints one harmless warning: unused `_hoverUrl` field.

## Suggested next steps
1. Rendering-speed profiling: add a hidden frame-time counter (rolling average and worst case of `TerminalControl.Render`, toggled from the palette), test with flood output (`seq 1 200000`, `yes`, htop/vim), then dotTrace (timeline snapshot) if the numbers are bad.
2. Prompt history across tabs (searchable, from the palette).
3. Better "agent finished" detection for long silent thinking (use shell-integration command end where available).
4. Optional ANSI/theme editor; configurable key bindings.
5. Housekeeping: refresh spec/plan docs.
6. Opt-in "explain this error" (off by default, own API key); kitty graphics / sixel.
7. Windows run-through when a Windows machine is available.

## Update (settings docked)
Settings is no longer a tab: it is a panel docked on the right of the window (`SettingsDock` in `MainWindow.axaml`, 440 px, drag the left edge to resize, Esc/✕/⌘, close it). It follows the active tab's profile (`SettingsView.SelectProfile`). The profile list is a dropdown and the "Live preview" card is gone, since open terminals update live from the debounced save. Not yet checked in the real app. The command-status-bar switch mentioned above was removed.

## Update (render effects)
`TerminalControl.Render` now builds a `RenderFrame` (positioned `StyledRun`s) and runs `IRenderEffect`s around the text: `RenderStage.BehindText` (before glyphs) and `AboveText`. Effects are chosen per profile in `RenderEffects.For` (one place to register new ones). First effect: `GlowEffect` (text drawn into small offscreen bitmaps and stretched back up, so no GPU blur API is needed; Avalonia 11.3.4 has no public `PushEffect`). Profile field `glow` (0..1, null = theme default), `TerminalTheme.Glow`, slider in Settings → Appearance, theme "Neon Nights". Preview: `cd tools/Shots && dotnet run -- /tmp/shots 700 --glow`. Not yet profiled for speed (glow costs two small bitmap renders per frame); not yet seen in the real app.

Update: `GlowEffect` now blurs with Skia (`SkiaBlurOperation`, `SKImageFilter.CreateBlur` via `ISkiaSharpApiLeaseFeature`); the text layer is still drawn with Avalonia into a half-size bitmap so glyphs match exactly. Non-Skia renderers fall back to smooth stretching. Cost: a half-size pixel copy per frame per layer; profile under flood output.

Update (neon): `NeonEffect` (themes with `Neon = true`, i.e. Neon Nights) is a real tube look: white-hot glyph core via `ITextRecolor`, fully saturated additive (`SKBlendMode.Plus`) light in three blur layers. Plain `GlowEffect` stays for other themes. Both build on `BlurLayer`, the reusable "blurred recolored copy of the text" block; new effects should reuse it.

## Update (effects architecture)

The current effect projects, plugin SDK and installation instructions are in [the effect plugin guide](../effects/README.md). The notes below record the earlier implementation.
Effects are independent of themes. Profile fields `effect` (id, `"none"`, or null = follow the theme) and `effectStrength` (0..1, null = theme/effect default). A theme can only *suggest* one (`TerminalTheme.Effect`/`EffectStrength`; Neon Nights suggests `neon`). Catalog and resolution rule: `MyConsole/Rendering/RenderEffects.cs` (`All`, `Resolve`, `For`). **To add an effect** (fire, rain, scanlines...): implement `IRenderEffect` (`Stage` BehindText/AboveText, `Draw(ctx, RenderFrame)`), optionally `ITextRecolor` (change the real text color) and `IAnimatedEffect` (`FrameInterval`; the control repaints on a timer only while shown and attached, and `RenderFrame.Time` gives seconds since start, so effects stay stateless), then add one line to `RenderEffects.All`. Settings (Appearance → Effect card), saving and animation pick it up automatically. Use `BlurLayer` for "blurred recolored copy of the text". Built in: `glow`, `neon`, `neon-flicker` (irregular dips, deterministic from `Time`). Not yet seen in the real app.

Added `rain` (`Rendering/RainEffect.cs`, animated, behind the text): the whole effect is that one file plus one line in `RenderEffects.All`. Drops are pure functions of index and `RenderFrame.Time`; splashes along the bottom edge.
Rain rewritten for realism: three depth layers (far/mid/near), fading streaks, gust-swayed slant, landing band in perspective, ripples + spray droplets, bottom mist. Still one class + one registry line.

## Update (layered rendering)
`TerminalControl` now paints in three stacked layers so animation never re-lays-out the text: the control itself = background color + picture/video + `BehindText` effects; child `_text` = cell colors, text, images, cursor, scrollbar, overlays; child `_above` = `AboveText` effects. The screen is turned into a shared `PreparedFrame` (runs + cell fills, `Version`) once per content change (`EnsureFrame`); `Repaint()` = content changed (repaints text, plus effect layers whose effects return `DependsOnText`), `RepaintAll()` = colors/font/size. Animation ticks invalidate only the effect layers; video frames only the background layer. `BlurLayer` caches its offscreen render + pixel copy per `frame.Version`, so a flicker or any alpha animation costs just a Skia blur of a small cached image. `ITextRecolor` must be steady (no time dependence) because it lives on the text layer. Animation slows 3x when the window is inactive and stops on hidden tabs. Not done: render-thread composition visual (animation off the UI thread), flood-time throttling, frame-time counter. Not yet checked in the real app (hit-testing/focus after the split are the first things to try).
Added grass effect (Rendering/GrassEffect.cs): 2D layered blades + wildflowers swaying with a rolling wind; one file + one registry line.
Grass photo-real mode: put transparent PNGs in `~/.config/myconsole/grass/` (Windows `%APPDATA%\myconsole\grass`; env `MYCONSOLE_GRASS_DIR` overrides, used by tools/Shots tests). `flower*.png` = flowers, any other PNG = grass clump; base at the bottom centre of each image. `GrassEffect` plants, flips, scales and wind-shears them in three rows; with no images it uses the drawn meadow (now with root-to-tip shading). Restart the app after adding images (loaded once per effect instance). No assets are bundled yet: the asset sites were not reachable from here, so a human needs to pick CC0 art (check the license).

## Update (naming and icon)
App name is **Lumen** (placeholder until the user picks; one constant `AppInfo.Name`, plus `Title`/`Icon` in MainWindow.axaml, `Name` in App.axaml, csproj metadata, `tools/package-macos.sh`). The config folder stays `~/.config/myconsole` on purpose so existing data carries over. Icon: `tools/icon/make_icon.py` generates `MyConsole/Assets/icon.png/.ico/.icns` (neon prompt). `MacDockIcon` sets the Dock icon when running unbundled. `tools/package-macos.sh` builds `dist/Lumen.app` (real bundle: Dock/Cmd-Tab name and icon); built and plist-validated but not launched. Removed the unused `_hoverUrl` field.
About dialog: MyConsole/AboutDialog.cs, opened from the app menu item 'About <name>' (first item). If macOS also shows its own default About item, remove it or check Avalonia's NativeMenu defaults.

About fix: Avalonia installs its own default app menu ("About Avalonia") at startup. `BuildNativeMenus` now empties and reuses that existing `NativeMenu` instance instead of replacing it, so only "About Lumen" remains. Not verified in the real window; if "About Avalonia" still shows, send a screenshot of the menu.
Verified by the user in the real app: only "About Lumen" shows in the app menu.

Update (cleanup): `TerminalControl` split into partial files by concern (pure move, no behaviour change; 141 tests pass). Backup of the pre-split file: /tmp/TerminalControl.pre-split.cs.

Update (frame timing): `Rendering/FrameStats.cs` + palette command "Toggle Frame Timing" shows a yellow overlay (top right of every pane): avg and worst UI-thread draw time over the last 240 render callbacks and callbacks/second. Measures command recording, not GPU raster. Next: run `seq 1 200000`, `yes`, htop/vim with it on, with and without effects; throttle effects during floods if numbers are bad. Not yet seen in the real app.

Update (profiling result, measured by the user): seq 1 200000 took 3 s in Lumen with and without an effect, and longer in macOS Terminal.app; overlay showed draw avg 2.48 ms, worst 12.4 ms. No optimisation needed now. Ideas if it ever matters: coalesce Changed notifications to one per frame, shorten the emulator lock hold time (parser alone takes ~0.4 s for this flood; see MyConsole.Terminal.Tests/ThroughputProbe.cs).
