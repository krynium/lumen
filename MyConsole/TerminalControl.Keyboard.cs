using Avalonia.Input.Platform;
using MyConsole.Rendering;
using Avalonia.VisualTree;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using MyConsole.Profiles;
using MyConsole.Terminal;

namespace MyConsole;

public sealed partial class TerminalControl
{
    // ---- keyboard ----

    private static KeyMods ModsOf(KeyModifiers m) =>
        (m.HasFlag(KeyModifiers.Shift) ? KeyMods.Shift : 0) |
        (m.HasFlag(KeyModifiers.Alt) ? KeyMods.Alt : 0) |
        (m.HasFlag(KeyModifiers.Control) ? KeyMods.Ctrl : 0);

    private static TermKey? Map(Key key) => key switch
    {
        Key.Up => TermKey.Up, Key.Down => TermKey.Down, Key.Left => TermKey.Left, Key.Right => TermKey.Right,
        Key.Home => TermKey.Home, Key.End => TermKey.End,
        Key.PageUp => TermKey.PageUp, Key.PageDown => TermKey.PageDown,
        Key.Insert => TermKey.Insert, Key.Delete => TermKey.Delete,
        Key.Enter => TermKey.Enter, Key.Tab => TermKey.Tab, Key.Back => TermKey.Backspace, Key.Escape => TermKey.Escape,
        >= Key.F1 and <= Key.F12 => TermKey.F1 + (key - Key.F1),
        _ => null,
    };

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var session = _session;
        if (session is null) return;
        var mods = ModsOf(e.KeyModifiers);

        // Copy: Cmd+C (macOS) or Ctrl+Shift+C. Plain Ctrl+C still goes to the shell as an interrupt.
        if (((e.KeyModifiers.HasFlag(KeyModifiers.Meta) && e.Key == Key.C) || (mods == (KeyMods.Ctrl | KeyMods.Shift) && e.Key == Key.C)) && HasSelection)
        {
            _ = CopyAsync();
            e.Handled = true;
            return;
        }
        // Select all (history and screen): Cmd+A or Ctrl+Shift+A.
        if ((e.KeyModifiers.HasFlag(KeyModifiers.Meta) && e.Key == Key.A) || (mods == (KeyMods.Ctrl | KeyMods.Shift) && e.Key == Key.A))
        {
            lock (session.Emulator.SyncRoot)
            {
                var b = session.Emulator.Buffer;
                _selStart = (0, 0);
                _selEnd = (b.ScrollbackCount + b.Rows - 1, b.Cols - 1);
            }
            Repaint();
            e.Handled = true;
            return;
        }
        // Shift+PageUp / Shift+PageDown scroll through history; Shift+Home / Shift+End jump to its ends.
        if (mods == KeyMods.Shift && e.Key is Key.PageUp or Key.PageDown or Key.Home or Key.End)
        {
            var page = Math.Max(1, _rows - 1);
            ScrollView(session.Emulator, e.Key switch { Key.PageUp => page, Key.PageDown => -page, Key.Home => int.MaxValue / 2, _ => -int.MaxValue / 2 });
            e.Handled = true;
            return;
        }
        // Cmd+V (macOS) or Ctrl+Shift+V: paste.
        if ((e.KeyModifiers.HasFlag(KeyModifiers.Meta) && e.Key == Key.V) ||
            (mods == (KeyMods.Ctrl | KeyMods.Shift) && e.Key == Key.V))
        {
            _ = PasteAsync();
            e.Handled = true;
            return;
        }
        // Jump between commands: Cmd+Up / Cmd+Down (Ctrl+Shift+Up / Down elsewhere).
        if (e.Key is Key.Up or Key.Down &&
            (e.KeyModifiers == KeyModifiers.Meta || mods == (KeyMods.Ctrl | KeyMods.Shift)) &&
            JumpToPrompt(forward: e.Key == Key.Down))
        {
            e.Handled = true;
            return;
        }
        if (e.KeyModifiers.HasFlag(KeyModifiers.Meta)) return;      // leave other Cmd shortcuts to the OS

        if (Map(e.Key) is { } termKey)
        {
            ResetView();
            Input(KeyEncoder.Encode(termKey, mods, session.Emulator.AppCursorKeys, session.Emulator.KittyFlags));
            e.Handled = true;
            return;
        }

        // Ctrl+letter / Alt+letter don't reliably produce text input, so encode them from the key itself.
        if (e.Key is >= Key.A and <= Key.Z && (mods.HasFlag(KeyMods.Ctrl) || mods.HasFlag(KeyMods.Alt)))
        {
            var ch = (char)('a' + (e.Key - Key.A));
            if (mods.HasFlag(KeyMods.Shift) && !mods.HasFlag(KeyMods.Ctrl)) ch = char.ToUpperInvariant(ch);
            ResetView();
            Input(KeyEncoder.EncodeText(ch.ToString(), mods & (KeyMods.Ctrl | KeyMods.Alt), session.Emulator.KittyFlags));
            e.Handled = true;
        }
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (_session is null || string.IsNullOrEmpty(e.Text)) return;
        foreach (var ch in e.Text)
            if (ch < 0x20 || ch == 0x7F) return;                    // control keys are handled in OnKeyDown
        ResetView();
        Input(KeyEncoder.EncodeText(e.Text, KeyMods.None));
        e.Handled = true;
    }

    /// <summary>Set by the window: asks whether to paste multi-line text into a shell that cannot tell it is a paste.</summary>
    public static Func<string, System.Threading.Tasks.Task<bool>>? ConfirmMultilinePaste { get; set; }

    /// <summary>Types text into the shell as if pasted (bracketed when the program asked for it); optionally presses Enter.</summary>
    public void SendText(string text, bool enter = false)
    {
        var session = _session;
        if (session is null || text.Length == 0 && !enter) return;
        text = text.Replace("\r\n", "\r").Replace('\n', '\r');
        ResetView();
        if (session.Emulator.BracketedPaste && text.Length > 0) text = "\e[200~" + text + "\e[201~";
        if (enter) text += "\r";
        session.Send(System.Text.Encoding.UTF8.GetBytes(text));
    }

    private async System.Threading.Tasks.Task PasteAsync()
    {
        var session = _session;
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (session is null || clipboard is null) return;
        var text = await clipboard.TryGetTextAsync();
        if (string.IsNullOrEmpty(text))
        {
            // Nothing textual: if a picture is on the clipboard, let a full-screen AI tool fetch it itself (it listens for Ctrl+V).
            var formats = await clipboard.GetDataFormatsAsync();
            var hasImage = formats.Any(f => f.Identifier.Contains("png", StringComparison.OrdinalIgnoreCase) || f.Identifier.Contains("image", StringComparison.OrdinalIgnoreCase) || f.Identifier.Contains("tiff", StringComparison.OrdinalIgnoreCase));
            bool tui;
            lock (session.Emulator.SyncRoot) tui = session.Emulator.KittyFlags != 0 || session.Emulator.Buffer.IsAlternate;
            if (hasImage && tui) session.Send([0x16]);
            return;
        }
        text = text.Replace("\r\n", "\r").Replace('\n', '\r');
        if (!session.Emulator.BracketedPaste && text.Contains('\r') && text.TrimEnd('\r').Contains('\r') && ConfirmMultilinePaste is { } confirm
            && !await confirm(text.Replace('\r', '\n')))
            return;
        ResetView();
        if (session.Emulator.BracketedPaste) text = "\e[200~" + text + "\e[201~";
        Input(System.Text.Encoding.UTF8.GetBytes(text));
    }

    // ---- broadcast ----

    private static readonly List<WeakReference<TerminalControl>> Live = [];

    /// <summary>When on, what you type or paste in one pane is sent to every pane (handy for running the same thing on several servers).</summary>
    public static bool BroadcastInput { get; set; }

    /// <summary>Sends keyboard input to this pane's shell, and to all the others while broadcasting.</summary>
    private void Input(byte[] data)
    {
        _session?.Send(data);
        if (!BroadcastInput) return;
        lock (Live)
            foreach (var weak in Live)
                if (weak.TryGetTarget(out var other) && other != this && other._session is { } s) s.Send(data);
    }
}
