using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using MyConsole.Terminal;

namespace MyConsole.Rendering;

/// <summary>UI-thread cache of shaped text for one pane, shared by the text and effect layers.</summary>
internal sealed class TerminalTextCache
{
    private readonly record struct Key(string Text, Typeface Face, IBrush Brush, CellAttrs Decorations);
    internal sealed class ShapedText(TextLayout layout) : IDisposable
    {
        public TextLayout Layout { get; } = layout;
        internal bool GridChecked;
        internal GlyphRun? Grid;
        public void Dispose() { Grid?.Dispose(); Layout.Dispose(); }
    }
    private readonly record struct Entry(Key Key, ShapedText Text);
    private readonly record struct CellGlyph(GlyphTypeface Face, ushort Index, Vector Offset, double Baseline);
    private readonly Dictionary<Typeface, CellGlyph?[]> _ascii = new();
    private readonly Dictionary<Key, LinkedListNode<Entry>> _entries = new();
    private readonly LinkedList<Entry> _recent = new();
    private const int Capacity = 512;
    private double _size;
    private double _cellWidth;

    public void Reset(double size, double cellWidth)
    {
        Clear();
        _size = size;
        _cellWidth = cellWidth;
    }

    public ShapedText Get(string text, Typeface face, IBrush brush, CellAttrs attrs)
    {
        var key = new Key(text, face, brush, attrs & (CellAttrs.Underline | CellAttrs.Strikethrough));
        if (_entries.TryGetValue(key, out var node))
        {
            if (node != _recent.First)
            {
                _recent.Remove(node);
                _recent.AddFirst(node);
            }
            return node.Value.Text;
        }

        var decorations = key.Decorations switch
        {
            CellAttrs.Underline => _underline,
            CellAttrs.Strikethrough => _strikethrough,
            CellAttrs.None => null,
            _ => _bothDecorations,
        };
        var shaped = new ShapedText(LayoutText(text, face, brush, decorations));
        if (_entries.Count == Capacity)
        {
            var oldest = _recent.Last!;
            _entries.Remove(oldest.Value.Key);
            _recent.RemoveLast();
            oldest.Value.Text.Dispose();
        }
        _entries.Add(key, _recent.AddFirst(new Entry(key, shaped)));
        return shaped;
    }

    private TextLayout LayoutText(string text, Typeface face, IBrush brush, TextDecorationCollection? decorations)
    {
        // Preserve the invariant shaping culture used by the terminal's FormattedText path.
        var properties = new GenericTextRunProperties(face, _size, decorations, brush,
            cultureInfo: System.Globalization.CultureInfo.InvariantCulture);
        return new TextLayout(text, face, _size, brush, textDecorations: decorations,
            textStyleOverrides: [new Avalonia.Utilities.ValueSpan<TextRunProperties>(0, text.Length, properties)]);
    }

    private readonly TextDecorationCollection _underline = [new() { Location = TextDecorationLocation.Underline }];
    private readonly TextDecorationCollection _strikethrough = [new() { Location = TextDecorationLocation.Strikethrough }];
    private readonly TextDecorationCollection _bothDecorations;
    public TerminalTextCache() => _bothDecorations = [.. _underline, .. _strikethrough];

    // The per-cell drawing path intentionally shapes each character in isolation. Batch those same
    // glyphs with fixed advances when their typeface and baseline agree. Fallback fonts, complex
    // clusters and decorated cells can continue to use the regular text layout.
    public GlyphRun? GetGrid(ShapedText shaped, string text, Typeface face)
    {
        if (shaped.GridChecked) return shaped.Grid;
        shaped.GridChecked = true;
        if (text.Length == 0 || text.AsSpan().IndexOfAnyExceptInRange(' ', '~') >= 0) return null;

        if (!_ascii.TryGetValue(face, out var alphabet)) _ascii.Add(face, alphabet = new CellGlyph?[128]);
        var infos = new GlyphInfo[text.Length];
        if ((alphabet[text[0]] ??= ShapeCell(text[0], face)) is not { } first) return null;
        for (int i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if ((alphabet[ch] ??= ShapeCell(ch, face)) is not { } glyph) return null;
            if (glyph.Face != first.Face || glyph.Baseline != first.Baseline) return null;
            infos[i] = new GlyphInfo(glyph.Index, i, _cellWidth, glyph.Offset);
        }
        return shaped.Grid = new GlyphRun(first.Face, _size, text.AsMemory(), infos, new Point(0, first.Baseline));
    }

    private CellGlyph? ShapeCell(char ch, Typeface face)
    {
        using var layout = LayoutText(ch.ToString(), face, Brushes.White, null);
        var line = layout.TextLines[0];
        if (line.TextRuns.Count == 0 || line.TextRuns[0] is not ShapedTextRun run || run.GlyphRun.GlyphInfos.Count != 1)
            return null;
        var glyph = run.GlyphRun.GlyphInfos[0];
        return new CellGlyph(run.GlyphRun.GlyphTypeface, glyph.GlyphIndex, glyph.GlyphOffset,
            run.GlyphRun.BaselineOrigin.Y + line.Baseline - run.Baseline);
    }

    public void Clear()
    {
        foreach (var entry in _recent) entry.Text.Dispose();
        _ascii.Clear();
        _recent.Clear();
        _entries.Clear();
    }
}
