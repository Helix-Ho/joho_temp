namespace Joho.Data;

/// <summary>
/// 이 컴퓨터의 Rhino가 기억하는 값(플러그인 설정). 프로젝트 데이터가 아니다: 도면에 쓰인 값은 언제나 3dm에도 적힌다.
/// 여기에는 "다음 새 파일에서 기본으로 쓸 값"만 둔다.
/// </summary>
public static class MachineSettings
{
    private const string ContactKey = "TitleContact";
    private const string LayerSortKey = "LayerSort";

    /// <summary>레이어 탭의 정렬 방식(화면 취향). 도면에는 영향이 없다.</summary>
    public static LayerSort LayerSort
    {
        get
        {
            var settings = JohoPlugin.Instance?.Settings;
            return settings is not null && settings.TryGetString(LayerSortKey, out var text) && Enum.TryParse<LayerSort>(text, out var sort)
                ? sort
                : LayerSort.Tree;
        }
        set
        {
            var plugin = JohoPlugin.Instance;
            if (plugin is null) return;
            if (value == LayerSort.Tree) plugin.Settings.DeleteItem(LayerSortKey);
            else plugin.Settings.SetString(LayerSortKey, value.ToString());
            plugin.SaveSettings();
        }
    }

    /// <summary>사용자가 고친 회사 연락처(위에서 아래로). 고친 적이 없으면 null.</summary>
    public static string[]? Contact
    {
        get
        {
            var settings = JohoPlugin.Instance?.Settings;
            if (settings is null || !settings.TryGetString(ContactKey, out var text) || text is null) return null;
            return TitleLines.Parse(text);
        }
        set
        {
            var plugin = JohoPlugin.Instance;
            if (plugin is null) return;
            if (value is null) plugin.Settings.DeleteItem(ContactKey);
            else plugin.Settings.SetString(ContactKey, string.Join("\n", TitleLines.Clean(value)));
            // Rhino가 비정상 종료해도 남도록 바로 저장한다.
            plugin.SaveSettings();
        }
    }
}
