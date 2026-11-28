using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Controls.ApplicationLifetimes;
using MyConsole.Sessions;

namespace MyConsole;

public partial class MainWindow
{
    private async Task OpenWithHistory(List<PaletteItem> initial, string hint = "Type a command…")
    {
        _palette.Open(initial, hint);
        try
        {
            var records = await _sessions.ReadCommandHistoryAsync();
            _palette.Append(initial, records.Select(record =>
                new PaletteItem(record.Command ?? "(shell command)", record.Status + " · " + record.ProfileName,
                    () => ShowRecord(record), SearchText: record.Folder + "\n" + record.Output)));
        }
        catch (Exception error) when (error is IOException or TimeoutException)
        {
            if (!_closing) ShowNotice("Could not read command history. " + error.Message, true);
        }
    }

    private void ShowRecord(CommandRecord record)
    {
        var output = new TextBox { Text = record.Output, IsReadOnly = true, AcceptsReturn = true, FontFamily = new Avalonia.Media.FontFamily("Cascadia Mono, Menlo, monospace") };
        var copy = new Button { Content = "Copy as Markdown" };
        var jump = new Button { Content = "Go to session" };
        var dialog = new Window { Title = record.Command ?? "Command output", Width = 650, Height = 420, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new DockPanel { Margin = new Thickness(14) };
        var heading = new TextBlock { Text = $"{record.ProfileName} · {record.Folder}\n{record.Started.ToLocalTime():g} · {(record.Finished-record.Started).TotalSeconds:0.0}s · {record.Status}", TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        DockPanel.SetDock(heading, Dock.Top); panel.Children.Add(heading);
        var buttons = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0,8,0,0), Children = { copy, jump } };
        DockPanel.SetDock(buttons, Dock.Bottom); panel.Children.Add(buttons);
        panel.Children.Add(output); dialog.Content = panel;
        copy.Click += async (_, _) => { if (dialog.Clipboard is { } clipboard) await clipboard.SetTextAsync(record.Markdown()); };
        jump.IsEnabled = _sessions.Sessions.Any(s => s.Id == record.SessionId);
        jump.Click += (_, _) =>
        {
            dialog.Close();
            var windows = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Windows.OfType<MainWindow>() ?? [this];
            foreach (var window in windows)
                foreach (var tab in window._tabs)
                    if (tab.Panes?.Terminals.FirstOrDefault(t => t.SessionId == record.SessionId) is { } pane)
                    {
                        window.Activate(); window.Activate(tab); pane.Focus(); return;
                    }
            if (_sessions.Detached.FirstOrDefault(s => s.Id == record.SessionId) is { } session) OpenDetached(session);
        };
        _ = dialog.ShowDialog(this);
    }
}
