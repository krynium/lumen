using System;
using System.IO;
using System.Text.RegularExpressions;

namespace MyConsole;

/// <summary>Finds "path", "path:line[:col]" or "path(line[,col])" under a column of terminal text, and checks the path exists.</summary>
public static class FileRefs
{
    // optional Windows drive prefix, then the path, then an optional line/column
    private static readonly Regex Pattern = new(
        @"(?<![\w@])(?<path>(?:[A-Za-z]:[\\/])?(?:~|\.{0,2})?[\\/]?[\w.@+\-/\\]*[\w@+\-/\\][\w.@+\-/\\]*)(?::(?<line>\d+)(?::(?<col>\d+))?|\((?<line>\d+)(?:,(?<col>\d+))?\))?",
        RegexOptions.Compiled);

    /// <summary>The existing file or folder at <paramref name="col"/>, as "path" or "path:line:col"; relative paths resolve against <paramref name="baseDir"/>.</summary>
    public static string? Resolve(string text, int col, string? baseDir)
    {
        foreach (Match m in Pattern.Matches(text))
        {
            if (col < m.Index) break;
            if (col >= m.Index + m.Length) continue;
            var raw = m.Groups["path"].Value;
            if (!raw.Contains('/') && !raw.Contains('\\') && !raw.Contains('.')) return null;
            var path = raw.StartsWith("~/", StringComparison.Ordinal)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), raw[2..])
                : raw;
            if (!Path.IsPathRooted(path))
            {
                if (string.IsNullOrEmpty(baseDir) || !Directory.Exists(baseDir)) return null;
                path = Path.GetFullPath(Path.Combine(baseDir, path));
            }
            if (path.StartsWith(@"\\") || path.StartsWith("//")) return null;
            if (!File.Exists(path) && !Directory.Exists(path)) return null;
            var line = m.Groups["line"].Success ? ":" + m.Groups["line"].Value : "";
            var column = line.Length > 0 && m.Groups["col"].Success ? ":" + m.Groups["col"].Value : "";
            return path + line + column;
        }
        return null;
    }
}
