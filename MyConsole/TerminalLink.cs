using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace MyConsole;

public abstract class TerminalLink
{
    private TerminalLink() { }
    public abstract ProcessStartInfo? StartInfo();

    public static TerminalLink? Web(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0
            ? new WebLink(uri) : null;

    private sealed class WebLink(Uri uri) : TerminalLink
    {
        public override ProcessStartInfo StartInfo() => new(uri.AbsoluteUri) { UseShellExecute = true };
    }

    public static TerminalLink? LocalReference(string text, int column, string? cwd)
    {
        var reference = FileRefs.Resolve(text, column, cwd);
        if (reference is null) return null;
        var position = Regex.Match(reference, @":\d+(?::\d+)?$");
        var path = position.Success ? reference[..position.Index] : reference;
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || path.StartsWith("//")) return null;
        return new LocalLink(path, position.Value);
    }

    private sealed class LocalLink(string path, string position) : TerminalLink
    {
        public override ProcessStartInfo? StartInfo()
        {
            if (Directory.Exists(path))
            {
                if (OperatingSystem.IsMacOS()) return Run("/usr/bin/open", "-R", path);
                if (OperatingSystem.IsWindows()) return Run(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), path);
                return null;
            }
            if (!File.Exists(path)) return null;

            string[] editors = OperatingSystem.IsWindows()
                ? [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Microsoft VS Code", "Code.exe"),
                   Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft VS Code", "Code.exe")]
                : ["/Applications/Visual Studio Code.app/Contents/Resources/app/bin/code", "/opt/homebrew/bin/code", "/usr/local/bin/code"];
            if (editors.FirstOrDefault(File.Exists) is { } code) return Run(code, "-g", path + position);
            if (OperatingSystem.IsWindows()) return Run(Path.Combine(Environment.SystemDirectory, "notepad.exe"), path);
            if (OperatingSystem.IsMacOS()) return Run("/usr/bin/open", "-a", "TextEdit", path);
            return null;
        }
    }

    private static ProcessStartInfo Run(string executable, params string[] arguments)
    {
        var info = new ProcessStartInfo(executable) { UseShellExecute = false };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        return info;
    }
}
