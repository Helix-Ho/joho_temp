using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Joho.Site;

/// <summary>macOS 로그인 키체인의 암호 항목 하나를 다룬다(Security 프레임워크의 SecItem 함수들).</summary>
[SupportedOSPlatform("macos")]
internal static class Keychain
{
    private const string Cf = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string Sec = "/System/Library/Frameworks/Security.framework/Security";
    private const int NotFound = -25300;
    private const int NotOwner = -25244;

    /// <summary>항목이 있는가. 값은 읽지 않으므로 허락 창이 뜨지 않는다.</summary>
    public static bool Contains(string service, string account)
    {
        using var query = new Query(service, account);
        var status = SecItemCopyMatching(query.Handle, IntPtr.Zero);
        return status != NotFound && Check(status, "키체인을 보지 못했습니다");
    }

    /// <summary>값을 읽는다. 없으면 null. Rhino가 만들지 않은 항목이면 macOS가 허락 창을 띄우고 답을 기다린다.</summary>
    public static string? Read(string service, string account)
    {
        using var query = new Query(service, account);
        query.Set("kSecReturnData", Symbol(Cf, "kCFBooleanTrue"));
        var status = SecItemCopyMatching(query.Handle, out var data);
        if (status == NotFound) return null;
        Check(status, "키체인이 값을 내주지 않았습니다");
        try
        {
            var bytes = new byte[CFDataGetLength(data)];
            Marshal.Copy(CFDataGetBytePtr(data), bytes, 0, bytes.Length);
            return Encoding.UTF8.GetString(bytes);
        }
        finally { CFRelease(data); }
    }

    /// <summary>
    /// 값을 넣는다. 있던 항목은 지우고 새로 만든다: Rhino가 만든 항목은 허락 창 없이 읽히지만,
    /// 터미널에서 넣은 항목은 Rhino가 읽을 때 창이 뜬다.
    /// </summary>
    public static void Write(string service, string account, string value)
    {
        Delete(service, account);
        using var item = new Query(service, account);
        item.SetString("kSecAttrLabel", service);
        var bytes = Encoding.UTF8.GetBytes(value);
        var data = CFDataCreate(IntPtr.Zero, bytes, bytes.Length);
        try
        {
            item.Set("kSecValueData", data);
            Check(SecItemAdd(item.Handle, IntPtr.Zero), "키체인에 넣지 못했습니다");
        }
        finally { CFRelease(data); }
    }

    public static void Delete(string service, string account)
    {
        using var query = new Query(service, account);
        var status = SecItemDelete(query.Handle);
        if (status == NotOwner)
            throw new InvalidOperationException("Rhino 밖에서 넣은 키라 JOHO가 바꾸거나 지울 수 없습니다. 터미널에서 지운 뒤 다시 하세요: " +
                $"security delete-generic-password -s {service} -a {account}");
        if (status != NotFound) Check(status, "키체인에서 지우지 못했습니다");
    }

    private static bool Check(int status, string what) =>
        status == 0 ? true : throw new InvalidOperationException($"{what}(macOS 오류 {status}).");

    /// <summary>항목을 가리키는 CFDictionary: 일반 암호, 서비스, 계정.</summary>
    private sealed class Query : IDisposable
    {
        public IntPtr Handle { get; } = CFDictionaryCreateMutable(IntPtr.Zero, 0,
            NativeLibrary.GetExport(Library(Cf), "kCFTypeDictionaryKeyCallBacks"), NativeLibrary.GetExport(Library(Cf), "kCFTypeDictionaryValueCallBacks"));

        public Query(string service, string account)
        {
            Set("kSecClass", Symbol(Sec, "kSecClassGenericPassword"));
            SetString("kSecAttrService", service);
            SetString("kSecAttrAccount", account);
        }

        public void Set(string key, IntPtr value) => CFDictionarySetValue(Handle, Symbol(Sec, key), value);

        public void SetString(string key, string value)
        {
            var text = CFStringCreateWithCharacters(IntPtr.Zero, value, value.Length);
            Set(key, text);
            CFRelease(text); // 사전이 쥐고 있다.
        }

        public void Dispose() => CFRelease(Handle);
    }

    private static IntPtr Library(string path) => NativeLibrary.Load(path);

    /// <summary>프레임워크가 내놓는 상수(CFStringRef, CFBooleanRef)의 값.</summary>
    private static IntPtr Symbol(string library, string name) => Marshal.ReadIntPtr(NativeLibrary.GetExport(Library(library), name));

    [DllImport(Sec)] private static extern int SecItemCopyMatching(IntPtr query, out IntPtr result);
    [DllImport(Sec)] private static extern int SecItemCopyMatching(IntPtr query, IntPtr noResult);
    [DllImport(Sec)] private static extern int SecItemAdd(IntPtr attributes, IntPtr noResult);
    [DllImport(Sec)] private static extern int SecItemDelete(IntPtr query);
    [DllImport(Cf)] private static extern IntPtr CFDictionaryCreateMutable(IntPtr allocator, nint capacity, IntPtr keyCallBacks, IntPtr valueCallBacks);
    [DllImport(Cf)] private static extern void CFDictionarySetValue(IntPtr dictionary, IntPtr key, IntPtr value);
    [DllImport(Cf, CharSet = CharSet.Unicode)] private static extern IntPtr CFStringCreateWithCharacters(IntPtr allocator, string characters, nint length);
    [DllImport(Cf)] private static extern IntPtr CFDataCreate(IntPtr allocator, byte[] bytes, nint length);
    [DllImport(Cf)] private static extern nint CFDataGetLength(IntPtr data);
    [DllImport(Cf)] private static extern IntPtr CFDataGetBytePtr(IntPtr data);
    [DllImport(Cf)] private static extern void CFRelease(IntPtr value);
}
