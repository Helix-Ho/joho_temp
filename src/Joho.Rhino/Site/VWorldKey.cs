namespace Joho.Site;

/// <summary>
/// 사용자의 VWorld 키. 이 컴퓨터의 Rhino 플러그인 설정에만 둔다(운영체제를 가리지 않는다. 설정 파일에는 평문으로 적힌다):
/// 소스, 3dm, 로그, 명령 기록에는 적지 않는다. 패널과 JohoSiteKey 명령이 함께 쓴다. MCP에는 있는지 없는지만 알린다.
/// </summary>
public static class VWorldKey
{
    private const string SettingName = "VWorldKey";

    /// <summary>이 저장소와 그 상태(등록·검증). 키 구역(KeySection)과 대지 패널이 이것을 받는다.</summary>
    internal static readonly KeyAccess Keys = new(Read, Write, Remove);

    /// <summary>키가 있는가.</summary>
    public static bool Stored() => Read() is not null;

    /// <summary>네트워크 코드가 VWorld를 부를 때와 키 구역이 사람에게 보일 때만 읽는다. 없으면 null. 값을 MCP 결과, 오류 글, 로그에 넣지 않는다.</summary>
    internal static string? Read() =>
        JohoPlugin.Instance?.Settings is { } settings && settings.TryGetString(SettingName, out var key) && !string.IsNullOrWhiteSpace(key) ? key : null;

    /// <summary>키를 넣는다. 있던 키는 바뀐다.</summary>
    public static void Save(string key) => Keys.Save(key);

    public static void Delete() => Keys.Delete();

    private static void Write(string key)
    {
        var plugin = Plugin();
        plugin.Settings.SetString(SettingName, key);
        // Rhino가 비정상 종료해도 남도록 바로 저장한다.
        plugin.SaveSettings();
    }

    private static void Remove()
    {
        var plugin = Plugin();
        plugin.Settings.DeleteItem(SettingName);
        plugin.SaveSettings();
    }

    private static JohoPlugin Plugin() => JohoPlugin.Instance ?? throw new InvalidOperationException("JOHO 플러그인이 올라와 있지 않습니다.");

    /// <summary>명령줄에 적을 상태 한 줄. 키 자체는 적지 않는다.</summary>
    public static string StatusText() => Stored() ? "키 있음" : "키 없음";
}
