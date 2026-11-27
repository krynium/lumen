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
    // ---- mouse ----

    private (int Row, int Col) CellFromPoint(Point p) =>
        (Math.Clamp((int)Math.Floor((p.Y - PadY) / _cellH), 0, Math.Max(0, _rows - 1)),
         Math.Clamp((int)Math.Floor((p.X - PadX) / _cellW), 0, Math.Max(0, _cols - 1)));

    private int LineOfRow(TerminalEmulator emu, int row)
    {
        lock (emu.SyncRoot) return emu.Buffer.ScrollbackCount - _viewOffset + row;
    }

    private void ScrollView(TerminalEmulator emu, int lines)
    {
        int sb;
        lock (emu.SyncRoot) sb = emu.Buffer.IsAlternate ? 0 : emu.Buffer.ScrollbackCount;
        var next = Math.Clamp(_viewOffset + lines, 0, sb);
        if (next == _viewOffset) return;
        _viewOffset = next;
        Repaint();
    }

    private void SendMouse(int button, int col, int row, bool press, bool motion, KeyModifiers mods)
    {
        var session = _session;
        if (session is null) return;
        var b = button;
        if (motion) b += 32;
        if (mods.HasFlag(KeyModifiers.Shift)) b += 4;
        if (mods.HasFlag(KeyModifiers.Alt)) b += 8;
        if (mods.HasFlag(KeyModifiers.Control)) b += 16;
        if (session.Emulator.MouseSgr)
        {
            session.Send(System.Text.Encoding.ASCII.GetBytes($"\e[<{b};{col + 1};{row + 1}{(press ? 'M' : 'm')}"));
            return;
        }
        // Legacy encoding: one byte per value, so it cannot address cells past 223.
        if (col > 222 || row > 222) return;
        var code = press ? b : (button >= 64 ? b : 3 + (b - button));
        session.Send([0x1B, (byte)'[', (byte)'M', (byte)(32 + code), (byte)(33 + col), (byte)(33 + row)]);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var emu = _session?.Emulator;
        if (emu is null) return;
        Focus();
        var pt = e.GetCurrentPoint(this);
        var (row, col) = CellFromPoint(pt.Position);

        if (pt.Properties.IsLeftButtonPressed && pt.Position.X >= Bounds.Width - ScrollbarHit && ScrollbarVisible(emu))
        {
            _draggingScrollbar = true;
            e.Pointer.Capture(this);
            ScrollToY(emu, pt.Position.Y);
            e.Handled = true;
            return;
        }

        var linkMod = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (pt.Properties.IsLeftButtonPressed && e.KeyModifiers.HasFlag(linkMod) && UrlAt(emu, LineOfRow(emu, row), col) is { } url)
        {
            OpenLink(url);
            e.Handled = true;
            return;
        }

        if (emu.MouseMode > 0 && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))      // the program wants the mouse (hold Shift to select anyway)
        {
            var b = pt.Properties.IsLeftButtonPressed ? 0 : pt.Properties.IsMiddleButtonPressed ? 1 : pt.Properties.IsRightButtonPressed ? 2 : -1;
            if (b < 0) return;
            _mouseButtonDown = b;
            _lastMouseCell = (row, col);
            SendMouse(b, col, row, press: true, motion: false, e.KeyModifiers);
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        if (pt.Properties.IsRightButtonPressed)
        {
            // Like Windows Terminal: right-click copies a selection, or pastes when nothing is selected.
            if (HasSelection) { _ = CopyAsync(); _selStart = _selEnd = null; Repaint(); }
            else _ = PasteAsync();
            e.Handled = true;
            return;
        }
        if (!pt.Properties.IsLeftButtonPressed) return;

        var line = LineOfRow(emu, row);
        if (e.ClickCount == 2) SelectWordAt(emu, line, col);
        else if (e.ClickCount >= 3) { _selStart = (line, 0); _selEnd = (line, Math.Max(0, _cols - 1)); }
        else { _selStart = _selEnd = null; _dragAnchor = (line, col); _selecting = true; }
        e.Pointer.Capture(this);
        Repaint();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var emu = _session?.Emulator;
        if (emu is null) return;
        var pos = e.GetPosition(this);
        var (row, col) = CellFromPoint(pos);

        if (_draggingScrollbar) { ScrollToY(emu, pos.Y); return; }
        var overBar = pos.X >= Bounds.Width - ScrollbarHit && ScrollbarVisible(emu);
        if (overBar != _overScrollbar) { _overScrollbar = overBar; Cursor = overBar ? Cursor.Parse("Arrow") : null; Repaint(); }

        var hoverMod = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        var onLink = e.KeyModifiers.HasFlag(hoverMod) && UrlAt(emu, LineOfRow(emu, row), col) is not null;
        Cursor = onLink ? new Cursor(StandardCursorType.Hand) : new Cursor(StandardCursorType.Ibeam);

        if (_mouseButtonDown >= 0)
        {
            if (emu.MouseMode >= 1002 && (row, col) != _lastMouseCell)
            {
                _lastMouseCell = (row, col);
                SendMouse(_mouseButtonDown, col, row, press: true, motion: true, e.KeyModifiers);
            }
            return;
        }
        if (emu.MouseMode == 1003 && !e.KeyModifiers.HasFlag(KeyModifiers.Shift) && (row, col) != _lastMouseCell)
        {
            _lastMouseCell = (row, col);
            SendMouse(3, col, row, press: true, motion: true, e.KeyModifiers);
            return;
        }
        if (!_selecting || _dragAnchor is not { } anchor) return;

        // Dragging past the top or bottom edge scrolls the history.
        if (pos.Y < 0) ScrollView(emu, 1);
        else if (pos.Y > Bounds.Height) ScrollView(emu, -1);
        var end = (LineOfRow(emu, row), col);
        if (end == anchor && _selStart is null) return;
        _selStart = anchor;
        _selEnd = end;
        Repaint();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var emu = _session?.Emulator;
        if (_draggingScrollbar) { _draggingScrollbar = false; e.Pointer.Capture(null); return; }
        if (_mouseButtonDown >= 0 && emu is not null)
        {
            var (row, col) = CellFromPoint(e.GetPosition(this));
            SendMouse(_mouseButtonDown, col, row, press: false, motion: false, e.KeyModifiers);
            _mouseButtonDown = -1;
        }
        _selecting = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var emu = _session?.Emulator;
        if (emu is null) return;
        var zoomMod = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (e.KeyModifiers.HasFlag(zoomMod))        // Cmd/Ctrl + wheel zooms the text
        {
            Zoom(e.Delta.Y > 0 ? 1 : -1);
            e.Handled = true;
            return;
        }
        _wheelAcc += e.Delta.Y * 3;
        var steps = (int)_wheelAcc;
        if (steps == 0) return;
        _wheelAcc -= steps;
        var up = steps > 0;
        var (row, col) = CellFromPoint(e.GetPosition(this));

        bool alt;
        lock (emu.SyncRoot) alt = emu.Buffer.IsAlternate;
        if (emu.MouseMode > 0 && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            for (var i = 0; i < Math.Abs(steps); i++) SendMouse(up ? 64 : 65, col, row, press: true, motion: false, e.KeyModifiers);
        }
        else if (alt)
        {
            // Full-screen programs without mouse support (less, man) get arrow keys, like most terminals do.
            for (var i = 0; i < Math.Abs(steps); i++)
                _session!.Send(KeyEncoder.Encode(up ? TermKey.Up : TermKey.Down, KeyMods.None, emu.AppCursorKeys));
        }
        else ScrollView(emu, steps);
        e.Handled = true;
    }
}
