using System;
using System.Collections.Generic;
using System.Linq;

namespace MyConsole;

/// <summary>Palette search: every word typed must appear in the title or the hint (any order, any case). Title matches rank first.</summary>
public static class PaletteFilter
{
    public static List<PaletteItem> Apply(IEnumerable<PaletteItem> items, string? query)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return items
            .Where(i => words.All(w => i.Title.Contains(w, StringComparison.OrdinalIgnoreCase) || i.Hint.Contains(w, StringComparison.OrdinalIgnoreCase) || i.SearchText?.Contains(w, StringComparison.OrdinalIgnoreCase) == true))
            .OrderBy(i => words.Length > 0 && words.All(w => i.Title.Contains(w, StringComparison.OrdinalIgnoreCase)) ? 0 : 1)
            .ToList();
    }
}
