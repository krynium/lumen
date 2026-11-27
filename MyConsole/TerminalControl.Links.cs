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
    // ---- links and dropped files ----

    private TerminalLink? UrlAt(TerminalEmulator emu, int line, int col)
    {
        string text;
        lock (emu.SyncRoot)
        {
            if (emu.LinkUrl(emu.Buffer.CellAtLine(line, col).Link) is { } explicitLink) return TerminalLink.Web(explicitLink);
            var columns = new List<int>(emu.Buffer.Cols);
            text = LineText(emu.Buffer, line, columns);
            if (emu.Buffer.CellAtLine(line, col).Attrs.HasFlag(CellAttrs.Continuation)) col--;
            col = columns.IndexOf(col);
            if (col < 0) return null;
        }
        foreach (Match m in UrlPattern.Matches(text))
            if (col >= m.Index && col < m.Index + m.Length)
                return TerminalLink.Web(m.Value.TrimEnd('.', ',', ')', ']', ';', ':', '!', '?'));
        return FileRefAt(emu, text, col);
    }

    private TerminalLink? FileRefAt(TerminalEmulator emu, string text, int col)
    {
        var baseDir = emu.Cwd;
        if (string.IsNullOrEmpty(baseDir) || !Directory.Exists(baseDir)) baseDir = _profile.Cwd;
        return TerminalLink.LocalReference(text, col, baseDir);
    }

    private static void OpenLink(TerminalLink link)
    {
        try { if (link.StartInfo() is { } start) Process.Start(start); }
        catch (System.ComponentModel.Win32Exception) { }
        catch (IOException) { }
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        var session = _session;
        if (session is null) return;
        var files = e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).Where(p => p is not null).Cast<string>().ToList();
        if (files is null || files.Count == 0) return;
        var powershell = _profile.Command.Contains("pwsh", StringComparison.OrdinalIgnoreCase) || _profile.Command.Contains("powershell", StringComparison.OrdinalIgnoreCase);
        var text = string.Join(" ", files.Select(f => QuotePath(f, powershell))) + " ";
        ResetView();
        session.Send(System.Text.Encoding.UTF8.GetBytes(text));
        e.Handled = true;
    }

    private static string QuotePath(string path, bool powershell)
    {
        if (powershell) return "'" + path.Replace("'", "''") + "'";
        if (OperatingSystem.IsWindows() && !path.Contains(' ')) return path;
        if (OperatingSystem.IsWindows()) return "\"" + path + "\"";
        // POSIX shells: backslash-escape anything that is not safe, so the path pastes as one word.
        var sb = new System.Text.StringBuilder();
        foreach (var ch in path) { if (!(char.IsLetterOrDigit(ch) || "/._-+=:,@%~".Contains(ch))) sb.Append('\\'); sb.Append(ch); }
        return sb.ToString();
    }
}
