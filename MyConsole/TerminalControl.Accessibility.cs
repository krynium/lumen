using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Threading;
using MyConsole.Terminal;

namespace MyConsole;

public sealed partial class TerminalControl
{
    private TerminalPeer? _accessibility;
    protected override AutomationPeer OnCreateAutomationPeer() => _accessibility ??= new TerminalPeer(this);

    private sealed record AccessibleLine(long First, long Last, string Text);
    private sealed record Transcript(List<AccessibleLine> Lines, string Value);

    private Transcript ReadTranscript()
    {
        var emulator = _session?.Emulator ?? _preview;
        if (emulator is null) return new([], "");
        ScreenBuffer.SnapshotRow[] rows;
        long first;
        int cursor;
        lock (emulator.SyncRoot)
        {
            var buffer = emulator.Buffer;
            rows = buffer.SnapshotRows();
            first = buffer.Trimmed;
            cursor = buffer.ScrollbackCount + buffer.CursorRow;
        }
        var lines = new List<AccessibleLine>();
        var text = new StringBuilder();
        int start = 0;
        for (int r = 0; r < rows.Length; r++)
        {
            foreach (var cell in rows[r].TextCells)
            {
                if ((cell.Attrs & CellAttrs.Continuation) != 0) continue;
                if (cell.Grapheme is null && cell.Char.IsBmp) text.Append((char)cell.Char.Value);
                else text.Append(cell.Text);
            }
            if (rows[r].WrapLength >= 0 && r + 1 < rows.Length) continue;
            var line = new AccessibleLine(first + start, first + r, text.ToString());
            lines.Add(line);
            start = r + 1;
            text.Clear();
        }
        while (lines.Count > 0 && lines[^1].First > first + cursor && lines[^1].Text.Length == 0) lines.RemoveAt(lines.Count - 1);
        return new(lines, string.Join("\n", lines.Select(line => line.Text)));
    }

    private sealed class TerminalPeer(TerminalControl pane) : ControlAutomationPeer(pane), IValueProvider
    {
        private Dictionary<long, LinePeer> _lines = [];
        private Transcript? _document;
        private bool _observed, _pending;
        private string _lastStatus = "";
        private ((int, int)? Start, (int, int)? End) _selection;
        private Transcript Document { get { _observed = true; return _document ??= pane.ReadTranscript(); } }

        protected override string GetNameCore() => $"{pane.Profile.Name} terminal";
        protected override string GetClassNameCore() => nameof(TerminalControl);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Document;
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
        protected override string GetHelpTextCore() => "Review terminal output by line.";
        protected override string GetItemStatusCore()
        {
            _observed = true;
            if ((pane._session?.Emulator ?? pane._preview) is not { } emu) return "";
            string caret;
            lock (emu.SyncRoot)
            {
                var b = emu.Buffer;
                caret = $"Caret at row {b.CursorRow + 1}, column {b.CursorCol + 1}. {b.ReadCursorLine()}";
            }
            var selected = pane.SelectedText();
            return selected.Length == 0 ? caret : $"{caret}. Selected text: {selected}";
        }

        public bool IsReadOnly => true;
        public string Value => Document.Value;
        public void SetValue(string? value) => throw new InvalidOperationException("Terminal output is read-only.");

        internal void SelectionChanged()
        {
            var next = (pane._selStart, pane._selEnd);
            if (_selection == next) return;
            _selection = next;
            Changed();
        }

        internal void Changed()
        {
            _document = null;
            if (!_observed || _pending || pane.IsClosed) return;
            _pending = true;
            DispatcherTimer.RunOnce(() =>
            {
                _pending = false;
                if (pane.IsClosed) return;
                InvalidateChildren();
                if (!pane.IsKeyboardFocusWithin) return;
                var status = GetItemStatusCore();
                if (_lastStatus == status) return;
                RaisePropertyChangedEvent(AutomationElementIdentifiers.ItemStatusProperty, _lastStatus, status);
                _lastStatus = status;
            }, TimeSpan.FromMilliseconds(160));
        }

        protected override IReadOnlyList<AutomationPeer> GetChildrenCore()
        {
            var children = new List<AutomationPeer>();
            var retained = new Dictionary<long, LinePeer>();
            foreach (var line in Document.Lines)
            {
                if (!_lines.TryGetValue(line.First, out var child)) child = new LinePeer(pane, this, line);
                child.Update(line);
                retained.Add(line.First, child);
                children.Add(child);
            }
            _lines = retained;
            return children;
        }
    }

    private sealed class LinePeer(TerminalControl pane, TerminalPeer parent, AccessibleLine line)
        : ControlAutomationPeer(pane), IInvokeProvider
    {
        private AccessibleLine Line { get; set; } = line;
        public void Update(AccessibleLine next)
        {
            var previous = Line;
            Line = next;
            if (previous.Text != next.Text)
                RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, previous.Text, next.Text);
        }
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
        protected override string GetClassNameCore() => "TerminalLine";
        protected override string GetNameCore() => Line.Text.Length == 0 ? "Blank line" : Line.Text;
        protected override string GetAutomationIdCore() => $"line-{Line.First}";
        protected override AutomationPeer GetParentCore() => parent;
        protected override IReadOnlyList<AutomationPeer> GetChildrenCore() => [];
        protected override bool HasKeyboardFocusCore() => false;
        protected override bool IsKeyboardFocusableCore() => false;
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
        protected override Rect GetBoundingRectangleCore()
        {
            if (pane._session?.Emulator is not { } emu) return default;
            long firstVisible;
            int rows;
            lock (emu.SyncRoot) { firstVisible = emu.Buffer.PushedTotal - pane._viewOffset; rows = emu.Buffer.Rows; }
            var start = Math.Max(Line.First, firstVisible);
            var end = Math.Min(Line.Last, firstVisible + rows - 1);
            if (end < start) return default;
            var bounds = base.GetBoundingRectangleCore();
            return new Rect(bounds.X + pane.PadX, bounds.Y + pane.PadY + (start - firstVisible) * pane._cellH,
                Math.Max(0, bounds.Width - 2 * pane.PadX), (end - start + 1) * pane._cellH);
        }
        protected override bool IsOffscreenCore() => !pane.IsEffectivelyVisible || GetBoundingRectangleCore().Height <= 0;
        protected override void BringIntoViewCore() => ScrollIntoView();
        public void Invoke() => ScrollIntoView();
        private void ScrollIntoView()
        {
            if (pane._session?.Emulator is not { } emu) return;
            int line;
            lock (emu.SyncRoot) line = emu.Buffer.HistoryLine(Line.First);
            if (line >= 0) pane.RevealLine(emu, line);
            pane.Repaint();
        }
    }
}
