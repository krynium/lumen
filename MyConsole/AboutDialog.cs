using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace MyConsole;

/// <summary>The app's own About window: icon, name, version and a one-line description.</summary>
public sealed class AboutDialog : Window
{
    public AboutDialog()
    {
        Title = $"About {AppInfo.Name}";
        Width = 360;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#1E1E1E"));
        ShowInTaskbar = false;

        var stack = new StackPanel { Spacing = 6, Margin = new Thickness(28, 28, 28, 24), HorizontalAlignment = HorizontalAlignment.Center };
        try
        {
            using var s = AssetLoader.Open(new Uri("avares://MyConsole/Assets/icon.png"));
            stack.Children.Add(new Image { Source = new Bitmap(s), Width = 96, Height = 96, Margin = new Thickness(0, 0, 0, 6) });
        }
        catch (Exception) { /* the icon is decoration only */ }

        stack.Children.Add(new TextBlock { Text = AppInfo.Name, FontSize = 24, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
        stack.Children.Add(new TextBlock { Text = $"Version {AppInfo.Version}", FontSize = 12, Foreground = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Center });
        stack.Children.Add(new TextBlock
        {
            Text = AppInfo.Tagline, FontSize = 13, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 10, 0, 0),
        });
        stack.Children.Add(new TextBlock { Text = "Built with Avalonia and .NET", FontSize = 11, Foreground = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) });

        var close = new Button { Content = "Close", HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0), IsDefault = true, IsCancel = true };
        close.Click += (_, _) => Close();
        stack.Children.Add(close);
        Content = stack;
    }
}
