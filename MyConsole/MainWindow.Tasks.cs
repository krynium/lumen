using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using MyConsole.Sessions;

namespace MyConsole;

public partial class MainWindow
{
    private void EditTask(bool editing)
    {
        if (_active?.Panes is not { } panes) return;
        var current = editing ? panes.Active.WorkspaceTask : null;
        if (editing && current is null) { ShowNotice("Select a task pane to edit it.", false); return; }
        var dialog = new Window { Title = editing ? "Edit pane task" : "Add task pane", Width = 450, Height = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var fields = new StackPanel { Margin = new Thickness(18), Spacing = 6 };
        TextBox Field(string label, string? value, bool multiline = false)
        {
            fields.Children.Add(new TextBlock { Text = label });
            var box = new TextBox { Text = value, AcceptsReturn = multiline, MinHeight = multiline ? 72 : 0 };
            AutomationProperties.SetName(box, label);
            fields.Children.Add(box);
            return box;
        }
        var name = Field("Task name", current?.Name);
        var executable = Field("Executable", current?.Executable);
        var args = Field("Arguments (one per line)", current is null ? null : string.Join("\n", current.Args), true);
        var folder = Field("Working directory", current?.Cwd ?? panes.Active.WorkingDirectory ?? panes.Active.Profile.Cwd);
        var run = new Button { Content = editing ? "Save and restart task" : "Start in a new pane" };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        void Validate() => run.IsEnabled = !string.IsNullOrWhiteSpace(name.Text) && !string.IsNullOrWhiteSpace(executable.Text);
        name.TextChanged += (_, _) => Validate();
        executable.TextChanged += (_, _) => Validate();
        Validate();
        run.Click += (_, _) =>
        {
            var argv = string.IsNullOrEmpty(args.Text) ? [] : args.Text.ReplaceLineEndings("\n").Split('\n');
            var task = new PaneTask(name.Text!.Trim(), executable.Text!.Trim(), argv, string.IsNullOrWhiteSpace(folder.Text) ? null : folder.Text.Trim());
            dialog.Close();
            if (editing) panes.RestartTask(task); else panes.Split(true, panes.Active.Profile, task);
        };
        cancel.Click += (_, _) => dialog.Close();
        fields.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            Margin = new Thickness(0, 8, 0, 0), Children = { run, cancel } });
        dialog.Content = new ScrollViewer { Content = fields };
        dialog.Opened += (_, _) => name.Focus();
        _ = dialog.ShowDialog(this);
    }
}
