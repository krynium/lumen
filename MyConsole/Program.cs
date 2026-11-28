using Avalonia;
using Avalonia.Controls;
using MyConsole.Profiles;
using System;

namespace MyConsole;

class Program
{
    internal static InstanceActivation? Instance { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        if (args is ["--session-host"])
        {
            MyConsole.Sessions.BrokerServer.Run(ProfileStore.DefaultPath);
            return;
        }
        using var instance = InstanceActivation.Acquire(ProfileStore.DefaultPath);
        if (instance is null) return;
        Instance = instance;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}