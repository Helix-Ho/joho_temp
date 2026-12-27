using System.Text.Json;
using System.Text.Json.Serialization;

namespace Joho;

/// <summary>
/// 도면 표준: J 레이어 표, 선종류, 도면 분류, 규칙, 선두께 프리셋, 종이.
/// 플러그인에 내장된 것이 기본이고, 파일(3dm)마다 사본을 저장해 고칠 수 있다.
/// </summary>
public sealed class Standard
{
    public string Version { get; set; } = "";
    public string Source { get; set; } = "";
    public List<LayerDef> Layers { get; set; } = new();
    public List<LinetypeDef> Linetypes { get; set; } = new();
    public List<ClassDef> Classes { get; set; } = new();
    public RuleSet Rules { get; set; } = new();
    public List<PenPreset> Presets { get; set; } = new();
    public Dictionary<string, PaperDef> Paper { get; set; } = new();
    /// <summary>주기의 모양(글자 높이, 기호 크기, 레이어).</summary>
    public AnnotationDef Annotation { get; set; } = new();

    public LayerDef? FindLayer(string? name) =>
        name is null ? null : Layers.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));

    public ClassDef? FindClass(string? id) =>
        id is null ? null : Classes.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

    public LinetypeDef? FindLinetype(string? name) =>
        name is null ? null : Linetypes.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));

    public PenPreset? FindPreset(string? id) =>
        id is null ? null : Presets.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    public PenPreset DefaultPreset => FindPreset(PenPreset.DefaultId) ?? Presets.First();

    public PaperDef DefaultPaper => Paper[PaperDef.DefaultId];

    // ---- 읽기·쓰기

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static Standard Parse(string json)
    {
        var std = JsonSerializer.Deserialize<Standard>(json, Json) ?? throw new JsonException("표준이 비어 있음");
        std.Rules.Upgrade(std.Classes);
        return std;
    }

    public string ToJson(bool indented = false) =>
        JsonSerializer.Serialize(this, indented ? new JsonSerializerOptions(Json) { WriteIndented = true } : Json);

    public Standard Clone() => Parse(ToJson());

    /// <summary>플러그인에 내장된 사내 표준.</summary>
    public static Standard LoadBuiltIn()
    {
        var std = Parse(ReadResource("joho-standard.json"));
        std.Presets = JsonSerializer.Deserialize<List<PenPreset>>(ReadResource("presets.json"), Json) ?? new();
        return std;
    }

    private static string ReadResource(string name)
    {
        var asm = typeof(Standard).Assembly;
        using var stream = asm.GetManifestResourceStream("Joho.Standard." + name)
            ?? throw new InvalidOperationException("내장 표준 없음: " + name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>표준 안의 이름들이 서로 맞는지 검사한다. 문제가 없으면 빈 목록.</summary>
    public List<string> Validate()
    {
        var problems = new List<string>();
        void NeedLayer(string? name, string where)
        {
            if (string.IsNullOrEmpty(name)) problems.Add($"{where}: 레이어 이름이 비어 있음");
            else if (FindLayer(name) is null) problems.Add($"{where}: 표준에 없는 레이어 '{name}'");
        }

        foreach (var g in Layers.GroupBy(l => l.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            problems.Add($"레이어 이름 중복: {g.Key}");
        foreach (var l in Layers)
        {
            if (!l.Name.StartsWith("J-", StringComparison.Ordinal)) problems.Add($"레이어 '{l.Name}': J- 로 시작해야 함");
            if (!Aci.IsValid(l.Aci)) problems.Add($"레이어 '{l.Name}': ACI {l.Aci}");
            if (!l.IsContinuous && FindLinetype(l.Linetype) is null) problems.Add($"레이어 '{l.Name}': 없는 선종류 '{l.Linetype}'");
        }
        foreach (var g in Classes.GroupBy(c => c.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            problems.Add($"분류 id 중복: {g.Key}");
        foreach (var c in Classes)
        {
            if (string.IsNullOrWhiteSpace(c.Id) || string.IsNullOrWhiteSpace(c.Name)) problems.Add("분류의 id·이름이 비어 있음");
            if (c.Exclude) continue;
            NeedLayer(c.Cut, $"분류 '{c.Id}' 절단선");
            // 수직면 분류(대지경계선)는 잘린 선만 나온다.
            if (!c.Vertical || c.Seen is not null) NeedLayer(c.Seen, $"분류 '{c.Id}' 보이는 선");
            if (c.Fill is not null) NeedLayer(c.Fill.Layer, $"분류 '{c.Id}' 채움");
        }
        NeedLayer(Rules.Outline, "규칙 outline");
        NeedLayer(Rules.Opposite, "규칙 opposite");
        NeedLayer(Rules.Unclassified, "규칙 unclassified");
        NeedLayer(Rules.Frame, "규칙 frame");
        foreach (var (where, layer) in Annotation.Layers()) NeedLayer(layer, where);
        problems.AddRange(Annotation.SymbolProblems());
        if (!Aci.IsValid(Rules.HighlightAci)) problems.Add($"규칙 highlightAci {Rules.HighlightAci}");
        if (Presets.Count == 0) problems.Add("선두께 프리셋이 없음");
        foreach (var g in Presets.GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            problems.Add($"선두께표 id 중복: {g.Key}");
        foreach (var preset in Presets) problems.AddRange(preset.Validate());
        if (!Paper.ContainsKey(PaperDef.DefaultId)) problems.Add("종이 A3 정의가 없음");
        foreach (var (id, p) in Paper)
        {
            if (p.DrawingArea.Length != 4) problems.Add($"종이 {id}: drawingArea는 [x0,y0,x1,y1]");
            var band = p.Band;
            if (band.Sides.Any(side => side is not ("top" or "bottom" or "left" or "right"))) problems.Add($"종이 {id}: band.sides는 top, bottom, left, right");
            if (band.Dims.Length == 0 || band.Dims.Any(v => v <= band.Grid || v >= band.Inner) || band.Grid <= 0 || band.Margin < 0 || band.Level < 0 || band.LevelLength <= 0 || band.Deeper.Values.Any(v => v < 0))
                problems.Add($"종이 {id}: band는 0 < grid < dims의 값들 < inner, level ≥ 0, levelLength > 0, deeper의 값 ≥ 0 이어야 한다");
            NeedLayer(p.FieldLayer, $"종이 {id} 글자 레이어");
        }
        return problems;
    }
}

/// <summary>도면에 쓰는 J 레이어 하나.</summary>
public sealed class LayerDef
{
    public string Name { get; set; } = "";
    public int Aci { get; set; } = 7;
    public string Linetype { get; set; } = "Continuous";
    public string Use { get; set; } = "";
    /// <summary>false면 인쇄하지 않는다.</summary>
    public bool Plot { get; set; } = true;

    [JsonIgnore]
    public bool IsContinuous => string.IsNullOrEmpty(Linetype) || Linetype.Equals("Continuous", StringComparison.OrdinalIgnoreCase);

    /// <summary>모든 J 레이어 이름 앞에 붙는 글. 화면에서는 떼고 보여 준다.</summary>
    public const string Prefix = "J-";

    /// <summary>"J-"를 뗀 이름.</summary>
    [JsonIgnore]
    public string ShortName => Short(Name);

    /// <summary>이름의 둘째 마디(WALL, ELEV, ANNO …). 레이어를 묶어 보여 줄 때 쓴다.</summary>
    [JsonIgnore]
    public string Group => ShortName.Split('-')[0];

    public static string Short(string name) =>
        name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) ? name[Prefix.Length..] : name;
}

/// <summary>선종류. 무늬는 종이 위 mm: 양수는 선, 음수는 빈칸, 0은 점.</summary>
public sealed class LinetypeDef
{
    public string Name { get; set; } = "";
    public double[] Pattern { get; set; } = Array.Empty<double>();
}

/// <summary>도면 분류. Rhino 레이어가 여기에 연결된다(경량 IFC 역할).</summary>
public sealed class ClassDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>대응하는 IFC 분류(사람과 에이전트가 읽는 힌트).</summary>
    public string Ifc { get; set; } = "";
    public string Note { get; set; } = "";
    /// <summary>절단선이 가는 J 레이어.</summary>
    public string? Cut { get; set; }
    /// <summary>절단면 채움. 없으면 채우지 않는다.</summary>
    public FillDef? Fill { get; set; }
    /// <summary>보이는 선이 가는 J 레이어. 분류마다 하나다.</summary>
    public string? Seen { get; set; }
    /// <summary>
    /// 도면에서 '계단 채움'을 켰을 때 잘린 면을 이 분류(id)처럼 그린다: 그 분류의 절단선과 채움을 쓰고, 그 분류의 잘린 면과 한 덩어리로 합친다.
    /// 보이는 선은 바뀌지 않는다. 표준에서는 계단이 구조체를 가리킨다. 없거나 모르는 분류이면 옵션은 아무 일도 하지 않는다.
    /// </summary>
    public string? FillAs { get; set; }
    /// <summary>true면 이 분류의 개체는 도면에 그리지 않는다.</summary>
    public bool Exclude { get; set; }
    /// <summary>
    /// true면 배경(지형, 주변 건물, 대지경계선)이다. 외곽선을 이루는 덩어리(배경이 아닌 것 전부)에서 빠진다.
    /// </summary>
    public bool Backdrop { get; set; }
    /// <summary>
    /// true면 이 분류의 곡선을 수직으로 끝없이 선 면으로 본다(대지경계선). 도면에는 그 면이 잘린 선만 나온다:
    /// 평면에는 곡선 그대로(높이와 상관없이), 단면·입면에는 절단면이 곡선을 지나는 자리의 수직선. 곡선이 아닌 개체는 그리지 않는다.
    /// </summary>
    public bool Vertical { get; set; }
}

public sealed class FillDef
{
    public string Layer { get; set; } = "";
    /// <summary>"Solid" 또는 해치 패턴 이름.</summary>
    public string Pattern { get; set; } = "Solid";
    public double Scale { get; set; } = 1.0;
    public double Rotation { get; set; }

    [JsonIgnore]
    public bool IsSolid => Pattern.Equals("Solid", StringComparison.OrdinalIgnoreCase);
}

/// <summary>분류와 무관한 공통 규칙.</summary>
public sealed class RuleSet
{
    /// <summary>외곽선: 배경이 아닌 것을 모두 합친 덩어리의 바깥선. 도면마다 켜고 끈다.</summary>
    public string Outline { get; set; } = "";
    /// <summary>옛 표준(보이는 선을 전체 윤곽·개체 윤곽·안쪽 모서리로 나누던 것)의 값. 읽을 때만 받고 쓰지 않는다.</summary>
    [JsonPropertyName("sceneOutline"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OldSceneOutline { get; set; }
    [JsonPropertyName("objectOutline"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OldObjectOutline { get; set; }
    [JsonPropertyName("innerEdge"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OldInnerEdge { get; set; }

    /// <summary>
    /// 옛 표준 사본을 지금의 꼴로 옮긴다: 외곽선 = 옛 전체 윤곽, 보이는 선을 정하지 않았던 분류 = 옛 개체 윤곽.
    /// 지금의 꼴이면 아무것도 바꾸지 않는다.
    /// </summary>
    public void Upgrade(List<ClassDef> classes)
    {
        if (string.IsNullOrEmpty(Outline) && !string.IsNullOrEmpty(OldSceneOutline)) Outline = OldSceneOutline;
        if (!string.IsNullOrEmpty(OldObjectOutline))
            foreach (var c in classes)
                if (c is { Exclude: false, Vertical: false, Seen: null }) c.Seen = OldObjectOutline;
        OldSceneOutline = OldObjectOutline = OldInnerEdge = null;
    }
    /// <summary>절단면 반대편(예: 평면에서 위쪽)의 선.</summary>
    public string Opposite { get; set; } = "";
    /// <summary>분류가 연결되지 않은 레이어의 선.</summary>
    public string Unclassified { get; set; } = "";
    /// <summary>미분류 강조 모드에서 쓰는 색.</summary>
    public int HighlightAci { get; set; } = 30;
    /// <summary>도면 범위 틀(인쇄하지 않는 보조선).</summary>
    public string Frame { get; set; } = "";
}

/// <summary>선두께 프리셋. CTB 하나에서 만든 ACI → 펜 표.</summary>
public sealed class PenPreset
{
    public const string DefaultId = "standard";

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Source { get; set; } = "";
    public Pen Default { get; set; } = new();
    public Dictionary<string, Pen> Pens { get; set; } = new();

    public Pen PenFor(int aci) =>
        Pens.TryGetValue(aci.ToString(System.Globalization.CultureInfo.InvariantCulture), out var pen) ? pen : Default;

    public static bool Same(Pen a, Pen b) =>
        a.Mm == b.Mm && a.Screen == b.Screen && string.Equals(a.Color, b.Color, StringComparison.OrdinalIgnoreCase);

    /// <summary>색 번호 하나의 펜을 바꾼다. 기본값과 같아지면 따로 적지 않는다.</summary>
    public void Set(int aci, Pen pen)
    {
        if (!Aci.IsValid(aci)) throw new ArgumentOutOfRangeException(nameof(aci), $"색 번호 {aci} (1~255)");
        var key = aci.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (Same(pen, Default)) Pens.Remove(key);
        else Pens[key] = pen.Clone();
    }

    public PenPreset Clone() => new()
    {
        Id = Id, Name = Name, Source = Source, Default = Default.Clone(),
        Pens = Pens.ToDictionary(p => p.Key, p => p.Value.Clone()),
    };

    /// <summary>펜 255개([0]이 1번)로 표를 만든다. 가장 흔한 펜이 기본값이 된다.</summary>
    public static PenPreset FromPens(IReadOnlyList<Pen> pens, string id, string name, string source)
    {
        if (pens.Count != 255) throw new ArgumentException("펜은 255개여야 합니다.");
        var common = pens.GroupBy(p => (p.Mm, p.Color, p.Screen)).OrderByDescending(g => g.Count()).First().First();
        var preset = new PenPreset { Id = id, Name = name, Source = source, Default = common.Clone() };
        for (var aci = 1; aci <= 255; aci++) preset.Set(aci, pens[aci - 1]);
        return preset;
    }

    /// <summary>값이 맞는지. 문제가 없으면 빈 목록.</summary>
    public List<string> Validate()
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(Name)) problems.Add("선두께표의 id·이름이 비어 있음");
        void Check(string where, Pen pen)
        {
            if (pen.Mm is < 0 or > MaxMm) problems.Add($"선두께표 '{Name}' {where}: 선두께 {pen.Mm} (0~{MaxMm} mm)");
            if (pen.Screen is < 0 or > 100) problems.Add($"선두께표 '{Name}' {where}: 농도 {pen.Screen} (0~100)");
            if (pen.Color is not null && !System.Text.RegularExpressions.Regex.IsMatch(pen.Color, "^#[0-9a-fA-F]{6}$"))
                problems.Add($"선두께표 '{Name}' {where}: 색 '{pen.Color}' (#rrggbb)");
        }
        Check("기본값", Default);
        foreach (var (key, pen) in Pens)
        {
            if (!int.TryParse(key, out var aci) || !Aci.IsValid(aci)) problems.Add($"선두께표 '{Name}': 색 번호 '{key}' (1~255)");
            else Check($"색 {aci}", pen);
        }
        return problems;
    }

    /// <summary>선두께의 위 끝(mm). AutoCAD 선두께표의 가장 굵은 값이 2.11이다.</summary>
    public const double MaxMm = 5;

    /// <summary>ACI 색의 레이어를 이 프리셋으로 인쇄할 때의 색(0xRRGGBB)과 선두께(mm).</summary>
    public (int Rgb, double Mm) Resolve(int aci)
    {
        var pen = PenFor(aci);
        var rgb = pen.Color is null ? Aci.ToRgb(aci) : Aci.ParseHex(pen.Color);
        // ACI 7의 "개체 색"은 흰 종이에서 검정으로 찍힌다(255는 진짜 흰색이라 그대로 둔다).
        if (pen.Color is null && aci == 7) rgb = 0x000000;
        if (pen.Screen is > 0 and < 100)
        {
            var (r, g, b) = Aci.Split(rgb);
            int Fade(byte c) => (int)Math.Round(255 - (255 - c) * pen.Screen / 100.0);
            rgb = Aci.Join(Fade(r), Fade(g), Fade(b));
        }
        var mm = pen.Mm is null or <= 0 ? Pen.HairlineMm : pen.Mm.Value;
        return (rgb, mm);
    }
}

public sealed class Pen
{
    /// <summary>CTB의 0.00mm(가장 가는 선)를 Rhino 인쇄폭으로 옮길 때 쓰는 값.</summary>
    public const double HairlineMm = 0.02;

    /// <summary>선두께(mm). null이면 개체 선두께(= 가장 가는 선으로 취급).</summary>
    public double? Mm { get; set; }
    /// <summary>"#rrggbb". null이면 개체(레이어) 색.</summary>
    public string? Color { get; set; }
    /// <summary>농도 %. 100이면 그대로.</summary>
    public int Screen { get; set; } = 100;

    public Pen Clone() => new() { Mm = Mm, Color = Color, Screen = Screen };
}

/// <summary>종이와 도곽. 길이는 종이 위 mm, 원점은 도곽 왼쪽 아래.</summary>
public sealed class PaperDef
{
    public const string DefaultId = "A3";

    public double Width { get; set; }
    public double Height { get; set; }
    public string TitleBlock { get; set; } = "";
    public string Font { get; set; } = "";
    /// <summary>도면이 들어가는 칸 [x0, y0, x1, y1].</summary>
    public double[] DrawingArea { get; set; } = Array.Empty<double>();
    /// <summary>축선 기호와 축선 치수가 놓이는 띠. 도면 칸의 끝에서 잰 고정된 자리다.</summary>
    public BandDef Band { get; set; } = new();
    /// <summary>
    /// 점 하나로 단면을 만들 때의 사각형 크기 [폭, 높이](종이 위 mm). 없으면 도면 칸에서 띠와 여백을 뺀 크기(ContentArea)다.
    /// </summary>
    public double[]? FitArea { get; set; }
    public Dictionary<string, FieldDef> Fields { get; set; } = new();
    public string FieldLayer { get; set; } = "";
    /// <summary>표제란의 REVISION 칸. 없으면 개정 줄을 적지 않는다.</summary>
    public TitleRevisionDef? Revision { get; set; }

    [JsonIgnore] public double AreaWidth => DrawingArea[2] - DrawingArea[0];
    [JsonIgnore] public double AreaHeight => DrawingArea[3] - DrawingArea[1];
    /// <summary>도면 내용이 들어가는 칸 [x0, y0, x1, y1]: 도면 칸에서 띠가 있는 쪽은 띠를, 없는 쪽은 여백을 뺀다. 도면은 이 칸의 가운데에 놓인다.</summary>
    [JsonIgnore] public double[] ContentArea => new[]
    {
        DrawingArea[0] + Band.Depth("left"), DrawingArea[1] + Band.Depth("bottom"),
        DrawingArea[2] - Band.Depth("right"), DrawingArea[3] - Band.Depth("top"),
    };
    [JsonIgnore] public double FitWidth => FitArea is { Length: 2 } f && f[0] > 0 ? Math.Min(f[0], AreaWidth) : Math.Max(ContentArea[2] - ContentArea[0], AreaWidth / 2);
    [JsonIgnore] public double FitHeight => FitArea is { Length: 2 } f && f[1] > 0 ? Math.Min(f[1], AreaHeight) : Math.Max(ContentArea[3] - ContentArea[1], AreaHeight / 2);
}

/// <summary>
/// 종이 위의 띠(종이 mm, 도면 칸의 끝에서 안쪽으로 잰다). 표준도의 레이아웃 그대로:
/// 축선 기호(원 12~18, 꼬리 18~20) · 치수선 24, 28, 32 · 띠의 안쪽 끝 36. 축선은 안쪽 끝까지 끌어오고 치수 보조선은 거기서 시작한다.
/// 왼쪽 띠는 10 깊다(<see cref="Deeper"/>): 층 레벨 기호가 축선 기호처럼 도면틀에서 12 떨어져 놓이도록(12~30) 치수선이 34, 38, 42, 안쪽 끝이 46이다.
/// </summary>
public sealed class BandDef
{
    /// <summary>띠가 있는 쪽(top, bottom, left, right).</summary>
    public string[] Sides { get; set; } = { "top", "left" };
    /// <summary>축선 기호가 시작하는 곳(기호는 여기서 바깥으로 놓인다).</summary>
    public double Grid { get; set; } = 20;
    /// <summary>
    /// 층 레벨 기호의 바깥 끝. 기호는 여기서 안쪽으로 <see cref="LevelLength"/>만큼 놓인다(입면·단면에는 그 쪽에 축선 기호가 없다).
    /// 표준도의 레이아웃에는 레벨의 자리가 없어 정한 값이다: 축선 기호와 같이 도면틀에서 12.
    /// </summary>
    public double Level { get; set; } = 2;
    /// <summary>띠에 놓인 층 레벨 기호의 길이(▼와 두 줄의 글자가 들어가는 칸).</summary>
    public double LevelLength { get; set; } = 18;
    /// <summary>
    /// 그 쪽의 띠가 더 깊은 만큼(쪽 이름 → mm). 그 쪽의 치수선과 안쪽 끝이 이만큼 안으로 들어간다. 축선 기호와 레벨 기호의 자리는 그대로다.
    /// 왼쪽은 레벨 기호(길이 18)가 도면틀에서 12 떨어져 놓이도록 10 깊다.
    /// </summary>
    public Dictionary<string, double> Deeper { get; set; } = new();
    /// <summary>
    /// 치수선의 자리. 안쪽 단(1단)부터. 단마다 놓는 것이 정해져 있다(어느 도면이나 같은 단에 같은 치수가 오도록):
    /// 마지막 단은 전체 치수, <see cref="RefTier"/>단은 기준(축선, 레벨) 사이의 치수, 그 안쪽은 세부(개구부 등).
    /// </summary>
    public double[] Dims { get; set; } = { 32, 28, 24 };
    /// <summary>기준(축선, 레벨) 사이의 치수가 놓이는 단. 점을 모두 기준의 이름으로 준 치수는 단을 주지 않으면 여기에 놓인다.</summary>
    public int RefTier { get; set; } = 2;
    /// <summary>띠의 안쪽 끝. 내용은 이 안에 담는다.</summary>
    public double Inner { get; set; } = 36;
    /// <summary>띠가 없는 쪽에 비우는 여백. 그 쪽에 축선 기호를 두면 여기에 놓인다.</summary>
    public double Margin { get; set; } = 10;

    public bool Has(string side) => Array.IndexOf(Sides, side) >= 0;
    /// <summary>그 쪽의 띠가 더 깊은 만큼. 띠가 없는 쪽은 0.</summary>
    public double Extra(string side) => Has(side) && Deeper.TryGetValue(side, out var more) ? more : 0;
    /// <summary>그 쪽 띠의 안쪽 끝.</summary>
    public double InnerOf(string side) => Inner + Extra(side);
    /// <summary>그 쪽 tier단(1부터)의 치수선 자리. 단의 수를 넘으면 바깥으로 spacing씩 더 나간다.</summary>
    public double DimOf(string side, int tier, double spacing) =>
        (tier <= Dims.Length ? Dims[tier - 1] : Dims[^1] - (tier - Dims.Length) * spacing) + Extra(side);
    /// <summary>그 쪽에서 내용이 물러나는 깊이.</summary>
    public double Depth(string side) => Has(side) ? InnerOf(side) : Margin;
}

/// <summary>표제란의 글자 칸 하나.</summary>
/// <summary>
/// 표제란의 REVISION 칸(도곽 블록에서 잰 자리, 종이 mm). 칸마다 [왼쪽, 오른쪽]. 줄은 맨 위 칸이 첫 줄이고 아래로(머리줄 NO. NOTE DATE APP. 쪽으로) 채운다(사용자의 결정).
/// 도곽 블록은 DATE 칸마다 대각선을 긋는다: 빈 칸 표시다(사용자의 확인). 날짜가 적힌 칸에는 긋지 않는다.
/// </summary>
public sealed class TitleRevisionDef
{
    public double[] No { get; set; } = Array.Empty<double>();
    public double[] Note { get; set; } = Array.Empty<double>();
    public double[] Date { get; set; } = Array.Empty<double>();
    public double[] App { get; set; } = Array.Empty<double>();
    /// <summary>줄들의 아래 끝(y): 머리줄의 윗선.</summary>
    public double RowsFrom { get; set; }
    public double RowHeight { get; set; }
    public int Rows { get; set; }
    /// <summary>글자 높이.</summary>
    public double Height { get; set; }
    /// <summary>NOTE 칸의 글자가 칸의 왼쪽 선에서 떨어지는 거리. 나머지 칸은 가운데에 놓는다.</summary>
    public double Pad { get; set; }

    /// <summary>줄(0 = 첫 줄)의 가운데 높이.</summary>
    public double RowMiddle(int row) => RowsFrom + (Rows - 1 - row + 0.5) * RowHeight;

    /// <summary>점이 DATE 칸 안에 있으면 그 줄(0부터), 아니면 -1.</summary>
    public int DateRowAt(double x, double y)
    {
        if (Date.Length != 2 || RowHeight <= 0 || x <= Date[0] || x >= Date[1]) return -1;
        var fromBottom = (int)Math.Floor((y - RowsFrom) / RowHeight);
        return y > RowsFrom && fromBottom >= 0 && fromBottom < Rows ? Rows - 1 - fromBottom : -1;
    }
}

public sealed class FieldDef
{
    public string Label { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Height { get; set; }
    /// <summary>BottomLeft, BottomRight, MiddleRight, MiddleCenter …</summary>
    public string Justify { get; set; } = "BottomLeft";
    /// <summary>입력이 없을 때 쓰는 글. 여러 줄이면 줄바꿈으로 나눈다. 도곽 블록 안의 같은 글자는 이 칸이 대신한다.</summary>
    public string? Default { get; set; }
    /// <summary>true면 고칠 수 없다(언제나 Default).</summary>
    public bool Fixed { get; set; }
    /// <summary>여러 줄일 때 줄 간격(mm). (X, Y)는 마지막 줄의 자리이고 앞줄은 그 위로 쌓인다.</summary>
    public double LineSpacing { get; set; }

    [JsonIgnore]
    public string[] DefaultLines => TitleLines.Parse(Default);
}

/// <summary>표제란의 여러 줄 칸(회사 연락처)을 다룬다.</summary>
public static class TitleLines
{
    /// <summary>회사 이름 칸(고정)과 연락처 칸의 이름.</summary>
    public const string Company = "company";
    public const string Contact = "contact";
    public const int MaxLines = 5;

    /// <summary>글을 줄로 나눈다. 빈 줄과 앞뒤 빈칸은 버리고, 많으면 앞에서부터 MaxLines줄만 쓴다.</summary>
    public static string[] Parse(string? text) =>
        string.IsNullOrWhiteSpace(text) ? Array.Empty<string>() : Clean(text.Split('\n'));

    public static string[] Clean(IEnumerable<string?>? lines) =>
        lines is null ? Array.Empty<string>() : lines.Select(l => (l ?? "").Trim()).Where(l => l.Length > 0).Take(MaxLines).ToArray();

    /// <summary>쓸 값: 이 파일에 저장된 것 → 이 컴퓨터가 기억한 것 → 표준 기본값.</summary>
    public static string[] Resolve(IEnumerable<string>? file, IEnumerable<string>? machine, FieldDef? field)
    {
        if (file is not null) return Clean(file);
        if (machine is not null && Clean(machine) is { Length: > 0 } remembered) return remembered;
        return field?.DefaultLines ?? Array.Empty<string>();
    }

    /// <summary>도곽 블록의 글자와 칸의 기본 글을 견줄 때 쓰는 꼴(빈칸 차이는 무시).</summary>
    public static string Normalize(string? text) =>
        string.Join(" ", (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
