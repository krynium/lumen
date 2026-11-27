using System;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia.Platform;

namespace MyConsole;

/// <summary>
/// Sets the Dock icon when the app runs outside a .app bundle (for example from Rider or <c>dotnet run</c>), where
/// macOS would otherwise show a generic icon. Inside a bundle the Info.plist icon already applies; this is harmless there.
/// </summary>
internal static class MacDockIcon
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    [DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
    [DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr arg);

    public static void Apply()
    {
        if (!OperatingSystem.IsMacOS()) return;
        try
        {
            var file = Path.Combine(Path.GetTempPath(), "lumen-dock-icon.png");
            using (var src = AssetLoader.Open(new Uri("avares://MyConsole/Assets/icon.png")))
            using (var dst = File.Create(file))
                src.CopyTo(dst);

            var utf8 = Marshal.StringToHGlobalAnsi(file);
            try
            {
                var path = Send(Send(objc_getClass("NSString"), sel_registerName("alloc")), sel_registerName("initWithUTF8String:"), utf8);
                var image = Send(Send(objc_getClass("NSImage"), sel_registerName("alloc")), sel_registerName("initWithContentsOfFile:"), path);
                if (image == IntPtr.Zero) return;
                var app = Send(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));
                Send(app, sel_registerName("setApplicationIconImage:"), image);
            }
            finally { Marshal.FreeHGlobal(utf8); }
        }
        catch (Exception) { /* the Dock icon is cosmetic: never let it stop the app from starting */ }
    }
}
