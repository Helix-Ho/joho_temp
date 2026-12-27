using System.Runtime.InteropServices;

namespace Joho.Sun;

/// <summary>
/// 계산하는 동안 macOS가 Rhino를 재우지 않게 한다. 창이 가려지거나 뒤에 있으면 macOS(App Nap)가 앱의 모든 스레드를 낮은 순위로 돌려
/// 같은 계산이 열 배 넘게 걸린다(docs/SUN.md의 '속도와 한계'). 사용자가 시작한 일이 있다고 알릴 뿐이고 시스템 설정은 바꾸지 않으며, 컴퓨터가 잠드는 것도 막지 않는다.
/// 알리지 못하면 느릴 뿐이다.
/// </summary>
internal sealed class AwakeScope : IDisposable
{
    private const string ObjC = "/usr/lib/libobjc.dylib";
    // NSActivityUserInitiatedAllowingIdleSystemSleep
    private const ulong UserInitiated = 0x00FFFFFF & ~(1UL << 20);

    private IntPtr activity;

    public AwakeScope(string reason)
    {
        if (!OperatingSystem.IsMacOS()) return;
        try
        {
            var pool = objc_autoreleasePoolPush();
            try
            {
                var text = Send(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), reason);
                activity = Send(Process(), sel_registerName("beginActivityWithOptions:reason:"), UserInitiated, text);
                if (activity != IntPtr.Zero) Send(activity, sel_registerName("retain"));
            }
            finally { objc_autoreleasePoolPop(pool); }
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { activity = IntPtr.Zero; }
    }

    public void Dispose()
    {
        var held = Interlocked.Exchange(ref activity, IntPtr.Zero);
        if (held == IntPtr.Zero) return;
        var pool = objc_autoreleasePoolPush();
        try
        {
            Send(Process(), sel_registerName("endActivity:"), held);
            Send(held, sel_registerName("release"));
        }
        finally { objc_autoreleasePoolPop(pool); }
    }

    private static IntPtr Process() => Send(objc_getClass("NSProcessInfo"), sel_registerName("processInfo"));

    [DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
    [DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
    [DllImport(ObjC)] private static extern IntPtr objc_autoreleasePoolPush();
    [DllImport(ObjC)] private static extern void objc_autoreleasePoolPop(IntPtr pool);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr target, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr target, IntPtr selector, IntPtr value);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr target, IntPtr selector, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr target, IntPtr selector, ulong options, IntPtr reason);
}
