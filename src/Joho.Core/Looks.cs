using System.Globalization;

namespace Joho;

/// <summary>선 하나가 어떻게 그려지는가: J 레이어, 화면 색 번호, 선종류, 지금 CTB에서의 인쇄 두께와 색.</summary>
public sealed record LineLook(string Layer, int Aci, string Linetype, double Mm, int PrintRgb, bool Plot, string Use)
{
    public string ShortName => LayerDef.Short(Layer);
    public bool IsContinuous => string.IsNullOrEmpty(Linetype) || Linetype.Equals("Continuous", StringComparison.OrdinalIgnoreCase);

    /// <summary>"색 2 · 0.30" 같은 짧은 글.</summary>
    public string PenText => $"색 {Aci} · {Mm.ToString("0.00", CultureInfo.InvariantCulture)}";

    public static LineLook? Of(Standard std, PenPreset preset, string? layer, UnclassifiedMode mode = UnclassifiedMode.Thin)
    {
        var def = std.FindLayer(layer);
        if (def is null) return null;
        var aci = DrawingRules.DisplayAci(std, def, mode);
        var (rgb, mm) = preset.Resolve(aci);
        return new LineLook(def.Name, aci, def.IsContinuous ? "Continuous" : def.Linetype, mm, rgb, def.Plot, def.Use);
    }
}

/// <summary>
/// 분류 하나가 도면에서 쓰는 선을 모두 풀어 쓴 것. 기호, 미리보기, 정보란, MCP가 이것만 본다.
/// 엔진이 선을 보내는 규칙(<see cref="DrawingRules.LayerFor"/>)을 그대로 따른다.
/// </summary>
public sealed record ClassLook
{
    /// <summary>분류가 없는(미분류) 레이어이면 null.</summary>
    public ClassDef? Class { get; init; }
    /// <summary>도면에 그리지 않는다(제외 분류, 또는 미분류를 그리지 않는 설정).</summary>
    public bool Hidden { get; init; }
    public LineLook? Cut { get; init; }
    /// <summary>절단면 채움이 놓이는 레이어.</summary>
    public LineLook? FillLayer { get; init; }
    public FillDef? Fill { get; init; }
    /// <summary>보이는 선을 분류가 정하지 않고 선의 종류(윤곽 규칙)로 나눈다.</summary>
    public bool SeenByRule { get; init; }
    /// <summary>보이는 선. 규칙이면 개체 윤곽(가장 많이 쓰이는 선).</summary>
    public LineLook? Seen { get; init; }
    /// <summary>규칙일 때: 도면 전체의 바깥 윤곽. 지정이면 Seen과 같다.</summary>
    public LineLook? SceneOutline { get; init; }
    /// <summary>규칙일 때: 개체 안쪽 모서리. 지정이면 Seen과 같다.</summary>
    public LineLook? InnerEdge { get; init; }
    /// <summary>절단면 반대편의 선(모든 분류 공통).</summary>
    public LineLook? Opposite { get; init; }

    public static ClassLook Resolve(Standard std, ClassDef? cls, PenPreset preset, UnclassifiedMode mode = UnclassifiedMode.Thin)
    {
        LineLook? Line(LineKind kind) => LineLook.Of(std, preset, DrawingRules.LayerFor(std, cls, kind, mode), mode);
        var cut = Line(LineKind.Cut);
        var fill = DrawingRules.FillFor(cls);
        return new ClassLook
        {
            Class = cls,
            Hidden = cut is null,
            Cut = cut,
            Fill = fill,
            FillLayer = fill is null ? null : LineLook.Of(std, preset, fill.Layer, mode),
            SeenByRule = cls is { Exclude: false, Seen: null },
            Seen = Line(LineKind.ObjectOutline),
            SceneOutline = Line(LineKind.SceneOutline),
            InnerEdge = Line(LineKind.InnerEdge),
            Opposite = Line(LineKind.Opposite),
        };
    }
}

/// <summary>표현이 같은(색 번호와 선종류가 같은) J 레이어 묶음.</summary>
public sealed record LookGroup(int Aci, string Linetype, double Mm, int PrintRgb, IReadOnlyList<LayerDef> Layers)
{
    public bool IsContinuous => Linetype.Equals("Continuous", StringComparison.OrdinalIgnoreCase);
    public string Key => Aci.ToString(CultureInfo.InvariantCulture) + "|" + Linetype.ToUpperInvariant();

    public static string KeyOf(LayerDef layer) =>
        layer.Aci.ToString(CultureInfo.InvariantCulture) + "|" + (layer.IsContinuous ? "CONTINUOUS" : layer.Linetype.ToUpperInvariant());
}

public static class LayerLooks
{
    /// <summary>3D 모델에서 나올 수 있는 선의 레이어 묶음(이름의 둘째 마디).</summary>
    public static readonly string[] ModelGroups = { "WALL", "INS", "FIN", "SECT", "ST", "ELEV", "WIN", "DOOR", "STAIR", "FURN", "HIDDEN", "SUB" };

    /// <summary>채움·무늬 전용 레이어 묶음.</summary>
    public static readonly string[] FillGroups = { "HAT", "COL" };

    public static bool IsModel(LayerDef layer) => ModelGroups.Contains(layer.Group, StringComparer.OrdinalIgnoreCase);
    public static bool IsFill(LayerDef layer) => FillGroups.Contains(layer.Group, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 레이어를 표현별로 묶는다. 굵은 것부터, 같으면 실선 먼저, 색 번호 순. 묶음 안은 표준 표의 순서.
    /// </summary>
    public static List<LookGroup> Group(PenPreset preset, IEnumerable<LayerDef> layers) =>
        layers.GroupBy(LookGroup.KeyOf)
            .Select(g =>
            {
                var first = g.First();
                var (rgb, mm) = preset.Resolve(first.Aci);
                return new LookGroup(first.Aci, first.IsContinuous ? "Continuous" : first.Linetype, mm, rgb, g.ToList());
            })
            .OrderByDescending(g => g.Mm).ThenBy(g => g.IsContinuous ? 0 : 1).ThenBy(g => g.Aci).ThenBy(g => g.Linetype, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>"0.30 · 실선 · 색 2" 처럼 표현을 한 줄로.</summary>
    public static string Text(LookGroup group, Func<string, string> linetypeName) =>
        $"{group.Mm.ToString("0.00", CultureInfo.InvariantCulture)} · {linetypeName(group.Linetype)} · 색 {group.Aci}";

    /// <summary>선종류 이름을 한국어로. 모르는 이름은 그대로.</summary>
    public static string LinetypeName(string linetype) => linetype.ToUpperInvariant() switch
    {
        "" or "CONTINUOUS" => "실선",
        "STD_HIDDEN" => "파선",
        "STD_SHAFT" => "일점쇄선(짧은)",
        "STD_CENTER" => "일점쇄선",
        "STD_PROPERTY" => "이점쇄선",
        "DOT2" => "점선",
        _ => linetype,
    };
}

/// <summary>레이어 탭의 정렬 방식. 어느 것도 Rhino의 레이어 순서를 바꾸지 않는다.</summary>
public enum LayerSort
{
    /// <summary>Rhino의 레이어 순서와 위계 그대로.</summary>
    Tree,
    /// <summary>도면 분류별로 묶는다. 묶음 안은 Rhino 순서.</summary>
    Class,
    /// <summary>위계를 무시하고 레이어 이름순. 같은 이름은 Rhino 순서.</summary>
    Name,
}

public static class LayerOrder
{
    private static readonly StringComparer NameComparer = StringComparer.Create(CultureInfo.InvariantCulture, ignoreCase: true);

    /// <summary>이름순. 들어온 순서(Rhino 순서)가 둘째 기준이다.</summary>
    public static List<T> ByName<T>(IEnumerable<T> rows, Func<T, string> name) =>
        rows.OrderBy(name, NameComparer).ToList();

    /// <summary>
    /// 분류별 묶음. 표준의 분류 순서대로이고, 레이어가 없는 분류는 빠진다.
    /// 분류가 없거나 표준에 없는 분류에 연결된 레이어는 맨 끝의 미분류 묶음(ClassId = null)이다.
    /// 묶음 안은 들어온 순서(Rhino 순서) 그대로.
    /// </summary>
    public static List<(string? ClassId, List<T> Rows)> ByClass<T>(IEnumerable<T> rows, Func<T, string?> classId, IReadOnlyList<string> classOrder)
    {
        var known = new Dictionary<string, List<T>>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in classOrder) known[id] = new List<T>();
        var none = new List<T>();
        foreach (var row in rows)
        {
            var id = classId(row);
            if (id is not null && known.TryGetValue(id, out var list)) list.Add(row);
            else none.Add(row);
        }
        var result = new List<(string?, List<T>)>();
        foreach (var id in classOrder)
            if (known[id].Count > 0) result.Add((id, known[id]));
        if (none.Count > 0) result.Add((null, none));
        return result;
    }
}
