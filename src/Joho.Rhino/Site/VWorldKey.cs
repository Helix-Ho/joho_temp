namespace Joho.Site;

/// <summary>
/// 사용자의 VWorld 키. 운영체제의 보안 저장소(Mac은 키체인)에만 둔다: 3dm, 플러그인 설정, 로그에는 적지 않는다.
/// 패널과 JohoSiteKey 명령이 함께 쓴다. MCP에는 있는지 없는지만 알린다.
/// </summary>
public static class VWorldKey
{
    private const string Service = "JOHO.VWorld";
    private const string Account = "api-key";
    private const string NotYet = "이 운영체제에서는 아직 VWorld 키를 저장할 수 없습니다(지금은 Mac만).";

    // Read가 macOS의 허락 창을 기다리는 동안에는 이 프로세스의 다른 키체인 호출도 함께 멈춘다.
    // 그 사이에 UI 스레드가 키체인을 부르면 Rhino가 멈추므로 부르지 않는다.
    private static volatile bool waiting;
    private static readonly object Reading = new();

    /// <summary>JOHO에서 키를 넣거나 지웠다. 터미널에서 바꾼 것은 알 수 없다.</summary>
    public static event Action? Changed;

    public static bool Supported => OperatingSystem.IsMacOS();

    /// <summary>키가 있는가. 알 수 없으면(지원하지 않는 운영체제, 키체인 오류) null.</summary>
    public static bool? Stored()
    {
        if (!OperatingSystem.IsMacOS()) return null;
        if (waiting) return true;
        try { return Keychain.Contains(Service, Account); }
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>
    /// 네트워크 코드가 VWorld를 부를 때만 읽는다. 없으면 null. 값을 MCP 결과, 오류 글, 로그에 넣지 않는다.
    /// 터미널에서 넣은 키는 macOS가 허락 창을 띄울 수 있으므로 UI 스레드에서 부르지 않는다.
    /// </summary>
    internal static string? Read()
    {
        if (!OperatingSystem.IsMacOS()) throw new NotSupportedException(NotYet);
        lock (Reading)
        {
            if (!Keychain.Contains(Service, Account)) return null;
            waiting = true;
            try { return Keychain.Read(Service, Account); }
            finally { waiting = false; }
        }
    }

    /// <summary>키를 넣는다. 있던 키는 바뀐다.</summary>
    public static void Save(string key)
    {
        key = key.Trim();
        if (key.Length == 0) throw new ArgumentException("저장할 키를 입력하세요.");
        if (!OperatingSystem.IsMacOS()) throw new NotSupportedException(NotYet);
        NotWhileWaiting();
        try { Keychain.Write(Service, Account, key); }
        finally { Changed?.Invoke(); }
    }

    public static void Delete()
    {
        if (!OperatingSystem.IsMacOS()) throw new NotSupportedException(NotYet);
        NotWhileWaiting();
        Keychain.Delete(Service, Account);
        Changed?.Invoke();
    }

    private static void NotWhileWaiting()
    {
        if (waiting) throw new InvalidOperationException("macOS의 키체인 허락 창이 답을 기다리고 있습니다. 먼저 그 창에 답하세요.");
    }

    /// <summary>사람에게 보여 줄 상태 한 줄. 키 자체는 보여 주지 않는다.</summary>
    public static string StatusText() => !Supported ? NotYet : Stored() switch
    {
        true => "키 있음",
        false => "키 없음",
        null => "키가 있는지 알 수 없습니다(키체인을 보지 못했습니다).",
    };
}
