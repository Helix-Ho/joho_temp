namespace Joho.Sun;

/// <summary>이 컴퓨터의 Rhino가 기억하는 해 패널의 옵션(플러그인 설정. 원본은 같은 자리에 XML로 두었다). 문서에는 적지 않는다.</summary>
internal static class SunSettings
{
    private const string OptionsKey = "SunOptions";
    private static string? saved;

    public static MotionOptions? Options
    {
        get
        {
            var settings = JohoPlugin.Instance?.Settings;
            return settings is not null && settings.TryGetString(OptionsKey, out var text) ? SunText.Deserialize(text) : null;
        }
    }

    /// <summary>바뀔 때마다 부른다. 파일에 적는 것은 Flush나 Rhino가 한다.</summary>
    public static void Remember(MotionOptions options)
    {
        if (JohoPlugin.Instance is not { } plugin) return;
        var text = SunText.Serialize(options);
        if (text == saved) return;
        plugin.Settings.SetString(OptionsKey, text);
        saved = text;
        dirty = true;
    }

    private static bool dirty;

    /// <summary>Rhino가 비정상 종료해도 남도록 파일에 적는다.</summary>
    public static void Flush()
    {
        if (!dirty) return;
        dirty = false;
        JohoPlugin.Instance?.SaveSettings();
    }
}
