using Avalonia;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Threading;
using MyConsole.Sessions;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace MyConsole;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var broker = BrokerClient.ForCurrentExecutable(MyConsole.Profiles.ProfileStore.DefaultPath, typeof(Program).Assembly.Location);
            var host = new SessionHost(broker);
            var windows = new List<MainWindow>();
            MainWindow MakeWindow()
            {
                var window = new MainWindow(host, restore: windows.Count == 0);
                windows.Add(window);
                window.Closed += (_, _) =>
                {
                    windows.Remove(window);
                    if (desktop.MainWindow == window) desktop.MainWindow = windows.LastOrDefault();
                    if (windows.Count == 0 && System.OperatingSystem.IsMacOS())
                        NativeMenu.GetMenu(this)?.Items.Clear();
                    ScheduleIdleCheck();
                };
                return window;
            }

            void ScheduleIdleCheck() => Dispatcher.UIThread.Post(() =>
            {
                if (desktop.MainWindow is null && windows.Count == 0) desktop.Shutdown();
            });

            void ShowWindow(bool newWindow)
            {
                var window = windows.LastOrDefault(w => w.IsActive) ?? desktop.MainWindow;
                if (newWindow || window is null)
                {
                    window = MakeWindow();
                    desktop.MainWindow ??= window;
                    window.Show();
                }
                if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                window.Activate();
            }

            desktop.MainWindow = MakeWindow();
            host.Changed += ScheduleIdleCheck;
            desktop.Exit += (_, _) => { host.Changed -= ScheduleIdleCheck; host.Dispose(); };
            if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activation)
                activation.Activated += (_, e) => { if (e.Kind == ActivationKind.Reopen) ShowWindow(newWindow: false); };
            Program.Instance?.Listen(() => Dispatcher.UIThread.InvokeAsync(() => ShowWindow(newWindow: true)).GetTask());
        }

        MacDockIcon.Apply();
        base.OnFrameworkInitializationCompleted();
    }
}