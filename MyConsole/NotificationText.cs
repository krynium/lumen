using System;
using System.Collections.Generic;
using System.Linq;

namespace MyConsole;

/// <summary>Turns the bottom of a terminal screen into a short preview for a desktop notification.</summary>
public static class NotificationText
{
    private const int MaxLineLength = 90;

    /// <summary>The last <paramref name="max"/> meaningful lines, joined with " · ". Prompts and pure decoration are skipped.</summary>
    public static string Tail(string screenText, int max = 3)
    {
        var kept = new List<string>();
        foreach (var raw in screenText.Split('\n').Reverse())
        {
            var line = raw.Trim();
            if (line.Length == 0 || IsDecoration(line) || IsPrompt(line)) continue;
            kept.Add(line.Length > MaxLineLength ? line[..(MaxLineLength - 1)] + "…" : line);
            if (kept.Count == max) break;
        }
        kept.Reverse();
        return string.Join(" · ", kept);
    }

    // a line made only of box-drawing, rules and spacing (borders around agent UIs)
    private static bool IsDecoration(string line) =>
        line.All(c => char.IsWhiteSpace(c) || "─━│┃┌┐└┘├┤┬┴┼╭╮╰╯═║╔╗╚╝-_=*+|".Contains(c) || (c >= '─' && c <= '▟'));

    // a bare shell prompt such as "max@mac:~/proj$" or "❯": short and ending in a prompt character
    private static bool IsPrompt(string line) =>
        line.Length <= 80 && (line.EndsWith('$') || line.EndsWith('%') || line.EndsWith('#') || line.EndsWith('❯') || line.EndsWith('➜'))
        && !line.Contains("  ");
}
