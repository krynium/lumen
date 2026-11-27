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

    private string? UrlAt(TerminalEmulator emu, int line, int col)
    {
        string text;
        lock (emu.SyncRoot)
        {
            if (emu.LinkUrl(emu.Buffer.CellAtLine(line, col).Link) is { } explicitLink) return explicitLink;     // OSC 8 hyperlink
            text = LineText(emu.Buffer, line);
        }
        foreach (Match m in UrlPattern.Matches(text))
            if (col >= m.Index && col < m.Index + m.Length)
                return m.Value.TrimEnd('.', ',', ')', ']', ';', ':', '!', '?');
        return FileRefAt(emu, text, col);
    }

    private string? FileRefAt(TerminalEmulator emu, string text, int col)
    {
        var baseDir = emu.Cwd;
        if (string.IsNullOrEmpty(baseDir) || !Directory.Exists(baseDir)) baseDir = _profile.Cwd;
        return FileRefs.Resolve(text, col, baseDir);
    }

    /// <summary>Opens a web link, or a file (at its line when VS Code is installed).</summary>
    private static void OpenLink(string link)
    {
        if (link.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { OpenUrl(link); return; }
        try
        {
            string[] candidates =
            [
                "/usr/local/bin/code", "/opt/homebrew/bin/code",
                "/Applications/Visual Studio Code.app/Contents/Resources/app/bin/code",
            ];
            var code = candidates.FirstOrDefault(File.Exists);
            var hasLine = Regex.IsMatch(link, @":\d+(:\d+)?$");
            ProcessStartInfo psi;
            if (code is not null && (hasLine || !Directory.Exists(link)))
            {
                psi = new ProcessStartInfo(code) { UseShellExecute = false };
                psi.ArgumentList.Add("-g");
                psi.ArgumentList.Add(link);
            }
            else if (OperatingSystem.IsMacOS()) { psi = new ProcessStartInfo("open") { UseShellExecute = false }; psi.ArgumentList.Add(Regex.Replace(link, @":\d+(:\d+)?$", "")); }
            else if (OperatingSystem.IsWindows()) psi = new ProcessStartInfo(Regex.Replace(link, @":\d+(:\d+)?$", "")) { UseShellExecute = true };
            else { psi = new ProcessStartInfo("xdg-open") { UseShellExecute = false }; psi.ArgumentList.Add(Regex.Replace(link, @":\d+(:\d+)?$", "")); }
            Process.Start(psi);
        }
        catch (Exception) { /* nothing sensible to do */ }
    }

    private static void OpenUrl(string url)
    {
        // Only web links are opened, and never through a shell.
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return;
        try
        {
            ProcessStartInfo psi;
            if (OperatingSystem.IsMacOS()) { psi = new ProcessStartInfo("open") { UseShellExecute = false }; psi.ArgumentList.Add(uri.AbsoluteUri); }
            else if (OperatingSystem.IsWindows()) psi = new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true };
            else { psi = new ProcessStartInfo("xdg-open") { UseShellExecute = false }; psi.ArgumentList.Add(uri.AbsoluteUri); }
            Process.Start(psi);
        }
        catch (Exception) { /* no browser available: nothing sensible to do */ }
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
