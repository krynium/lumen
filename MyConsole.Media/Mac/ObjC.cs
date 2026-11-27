using System.Runtime.InteropServices;

namespace MyConsole.Media.Mac;

/// <summary>Minimal Objective-C runtime and CoreMedia/CoreVideo bindings for reading video frames with AVFoundation.</summary>
internal static unsafe class ObjC
{
    private const string LibObjC = "/usr/lib/libobjc.A.dylib";
    private const string CoreMedia = "/System/Library/Frameworks/CoreMedia.framework/CoreMedia";
    private const string CoreVideo = "/System/Library/Frameworks/CoreVideo.framework/CoreVideo";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string AvFoundation = "/System/Library/Frameworks/AVFoundation.framework/AVFoundation";

    [StructLayout(LayoutKind.Sequential)] public struct CGSize { public double Width, Height; }
    [StructLayout(LayoutKind.Sequential)] public struct CMTime { public long Value; public int Timescale; public uint Flags; public long Epoch; }

    public static void LoadFrameworks() => NativeLibrary.Load(AvFoundation);

    [DllImport(LibObjC)] public static extern IntPtr objc_getClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(LibObjC)] public static extern IntPtr sel_registerName([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(LibObjC)] public static extern IntPtr objc_autoreleasePoolPush();
    [DllImport(LibObjC)] public static extern void objc_autoreleasePoolPop(IntPtr pool);

    [DllImport(LibObjC, EntryPoint = "objc_msgSend")] public static extern IntPtr Msg(IntPtr self, IntPtr sel);
    [DllImport(LibObjC, EntryPoint = "objc_msgSend")] public static extern IntPtr Msg(IntPtr self, IntPtr sel, IntPtr a);
    [DllImport(LibObjC, EntryPoint = "objc_msgSend")] public static extern IntPtr Msg(IntPtr self, IntPtr sel, IntPtr a, IntPtr b);
    [DllImport(LibObjC, EntryPoint = "objc_msgSend")] public static extern IntPtr MsgInt(IntPtr self, IntPtr sel, int a);
    [DllImport(LibObjC, EntryPoint = "objc_msgSend")] public static extern IntPtr MsgIndex(IntPtr self, IntPtr sel, nuint index);
    [DllImport(LibObjC, EntryPoint = "objc_msgSend")] public static extern byte MsgBool(IntPtr self, IntPtr sel);
    [DllImport(LibObjC, EntryPoint = "objc_msgSend")] public static extern nint MsgInteger(IntPtr self, IntPtr sel);
    [DllImport(LibObjC, EntryPoint = "objc_msgSend")] public static extern nuint MsgCount(IntPtr self, IntPtr sel);
    [DllImport(LibObjC, EntryPoint = "objc_msgSend")] public static extern CGSize MsgSize(IntPtr self, IntPtr sel);
    [DllImport(LibObjC, EntryPoint = "objc_msgSend")] public static extern IntPtr MsgDict(IntPtr self, IntPtr sel, IntPtr* objects, IntPtr* keys, nuint count);

    [DllImport(CoreMedia)] public static extern IntPtr CMSampleBufferGetImageBuffer(IntPtr sampleBuffer);
    [DllImport(CoreMedia)] public static extern CMTime CMSampleBufferGetPresentationTimeStamp(IntPtr sampleBuffer);
    [DllImport(CoreVideo)] public static extern int CVPixelBufferLockBaseAddress(IntPtr buffer, ulong flags);
    [DllImport(CoreVideo)] public static extern int CVPixelBufferUnlockBaseAddress(IntPtr buffer, ulong flags);
    [DllImport(CoreVideo)] public static extern IntPtr CVPixelBufferGetBaseAddress(IntPtr buffer);
    [DllImport(CoreVideo)] public static extern nuint CVPixelBufferGetBytesPerRow(IntPtr buffer);
    [DllImport(CoreVideo)] public static extern nuint CVPixelBufferGetWidth(IntPtr buffer);
    [DllImport(CoreVideo)] public static extern nuint CVPixelBufferGetHeight(IntPtr buffer);
    [DllImport(CoreFoundation)] public static extern void CFRelease(IntPtr obj);

    public static IntPtr Class(string name) => objc_getClass(name);
    public static IntPtr Sel(string name) => sel_registerName(name);

    /// <summary>An autoreleased NSString.</summary>
    public static IntPtr NSString(string value)
    {
        var utf8 = Marshal.StringToCoTaskMemUTF8(value);
        try { return Msg(Class("NSString"), Sel("stringWithUTF8String:"), utf8); }
        finally { Marshal.FreeCoTaskMem(utf8); }
    }

    public static IntPtr NSNumber(int value) => MsgInt(Class("NSNumber"), Sel("numberWithInt:"), value);

    public static IntPtr NSDictionary(params (string Key, int Value)[] entries)
    {
        var keys = stackalloc IntPtr[entries.Length];
        var objects = stackalloc IntPtr[entries.Length];
        for (var i = 0; i < entries.Length; i++)
        {
            keys[i] = NSString(entries[i].Key);
            objects[i] = NSNumber(entries[i].Value);
        }
        return MsgDict(Class("NSDictionary"), Sel("dictionaryWithObjects:forKeys:count:"), objects, keys, (nuint)entries.Length);
    }
}
