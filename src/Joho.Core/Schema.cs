using System.Text.Json;
using System.Text.Json.Serialization;

namespace Joho;

/// <summary>3dm 안에 데이터를 둘 때 쓰는 키. 문서 사용자 텍스트, 레이어·개체 사용자 문자열.</summary>
public static class JohoKeys
{
    // 문서 사용자 텍스트 (section\entry)
    public const string DocSection = "JOHO";
    public const string Schema = "schema";
    public const string Standard = "standard";
    public const string Project = "project";
    public const string Settings = "settings";
    /// <summary>빈 도면(단면 없는 도면)들의 데이터(JSON 배열). 자르는 면이 없으므로 3D에 놓이는 개체도 없다.</summary>
    public const string Sheets = "sheets";
    /// <summary>마지막으로 내보낸 장마다의 지문(JSON 객체: 단면 id → 지문). 그 뒤로 내용이 달라진 장을 아는 데 쓴다.</summary>
    public const string Exports = "exports";
    /// <summary>도면을 마지막으로 만든 때의 지문(JSON 객체: 단면 id → 지문). 파일을 다시 연 뒤에도 모델이나 설정이 그 뒤로 바뀌었는지 안다.</summary>
    public const string Drawings = "drawings";
    /// <summary>대지 도구가 만든 대지들의 기록(JSON 배열). 모양은 SiteRecords.</summary>
    public const string Site = "site";
    /// <summary>해 도구가 한 일조 분석들의 기록(JSON 배열). 모양은 SunRecords.</summary>
    public const string Sun = "sun";

    // 모델 레이어의 사용자 문자열
    public const string LayerClass = "joho.class";
    public const string LayerNote = "joho.note";

    // 개체의 사용자 문자열
    /// <summary>JohoSection(클리핑 평면 개체)의 데이터(JSON).</summary>
    public const string Section = "joho.section";
    /// <summary>생성된 2D 개체가 속한 단면 id. 갱신 때 이 표식이 있는 것만 바꾼다.</summary>
    public const string Generated = "joho.gen";

    /// <summary>주기 요소(JOHO가 놓은 덧그린 것)에 붙는 표식: "단면 id:묶음 이름". 묶음은 통째로 바뀐다.</summary>
    public const string Annotation = "joho.anno";
    /// <summary>주기 개체가 나온 요청 항목: "<순번>:<JSON>". 묶음을 다시 읽어 고쳐 보낼 수 있게 한다.</summary>
    public const string AnnotationItem = "joho.anno.item";
    /// <summary>그 묶음을 놓을 때 준 around(JSON). 주지 않았으면 없다.</summary>
    public const string AnnotationAround = "joho.anno.around";
    /// <summary>shift로 자리를 정한 치수 숫자. 축선이 지나도 JOHO가 비키지 않는다.</summary>
    public const string AnnotationPinned = "joho.anno.pinned";

    /// <summary>생성된 개체 중 도곽(틀과 고정 글자)에 붙는 표식. CAD로 내보낼 때 블록 하나로 바꾼다.</summary>
    public const string Part = "joho.part";
    public const string PartTitle = "title";
    /// <summary>도곽의 것이지만 도면마다 달라 블록에 넣지 않는 것(REVISION의 빈 칸 표시). 그려진 그대로 내보낸다. 도면의 내용으로 세지 않는다.</summary>
    public const string PartTitleMark = "title-mark";
    /// <summary>생성된 개체 중 무늬 채움을 이루는 선에 붙는 표식. CAD로 내보낼 때 해치 하나로 바꾼다.</summary>
    public const string PartPattern = "pattern";

    // JOHO가 만드는 레이어
    public const string RootLayer = "JOHO";
    public const string SectionLayer = "단면";
    /// <summary>축선과 레벨(프로젝트의 기준)이 놓이는 레이어. JOHO 아래.</summary>
    public const string GridLayer = "축선";
    public const string LevelLayer = "레벨";
    /// <summary>기준 개체의 사용자 문자열: 값은 이름.</summary>
    public const string Grid = "joho.grid";
    public const string Level = "joho.level";
    public const string DrawingLayer = "도면";
}

/// <summary>파일(3dm)마다 저장하는 설정.</summary>
public sealed class JohoSettings
{
    /// <summary>선두께 프리셋 id.</summary>
    public string Preset { get; set; } = PenPreset.DefaultId;
    /// <summary>모델이 바뀌면 도면을 자동으로 다시 만든다.</summary>
    public bool AutoUpdate { get; set; } = true;
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public UnclassifiedMode Unclassified { get; set; } = UnclassifiedMode.Thin;
    /// <summary>사용자가 도면 위에 덧그린 것을 보인다.</summary>
    public bool ShowAdditions { get; set; } = true;

    public string ToJson() => JsonSerializer.Serialize(this, Standard.Json);
    public static JohoSettings Parse(string? json) =>
        string.IsNullOrWhiteSpace(json) ? new() : JsonSerializer.Deserialize<JohoSettings>(json, Standard.Json) ?? new();
}

/// <summary>표제란에서 모든 도면이 함께 쓰는 항목.</summary>
public sealed class ProjectInfo
{
    public string Project1 { get; set; } = "";
    public string Project2 { get; set; } = "";
    public string Project3 { get; set; } = "";
    /// <summary>
    /// 표제란 아래 회사 연락처(위에서 아래로 한 줄씩). null이면 이 파일에서 아직 정하지 않았다:
    /// 그 컴퓨터가 기억한 값이나 표준 기본값을 쓰고, 도면을 처음 만들 때 여기에 적어 둔다.
    /// </summary>
    public List<string>? Contact { get; set; }
    /// <summary>
    /// 북쪽의 방향: 모델의 +Y에서 시계 방향으로 잰 각도(도). 0이면 +Y가 북쪽, 90이면 +X가 북쪽이다.
    /// 대지의 방위는 설계의 사실이라 JOHO가 정하지 않는다. 정하지 않은 파일은 0이다.
    /// </summary>
    public double North { get; set; }

    /// <summary>북쪽을 가리키는 단위 벡터(모델의 평면 좌표).</summary>
    public (double X, double Y) NorthVector()
    {
        var radians = North * Math.PI / 180;
        return (Math.Sin(radians), Math.Cos(radians));
    }

    public string ToJson() => JsonSerializer.Serialize(this, Standard.Json);
    public static ProjectInfo Parse(string? json) =>
        string.IsNullOrWhiteSpace(json) ? new() : JsonSerializer.Deserialize<ProjectInfo>(json, Standard.Json) ?? new();
}

/// <summary>
/// JohoSection 하나의 데이터. 절단 평면·사각형·깊이는 클리핑 평면 개체가 가지고,
/// 여기에는 그 밖의 것만 둔다.
/// </summary>
/// <summary>축선·레벨(3D의 기준)을 도면 하나에 나타내는 방법.</summary>
public sealed class RefShow
{
    public bool Show { get; set; } = true;
    /// <summary>도면에서 세로로 서는 축선의 기호 자리: top, bottom, both.</summary>
    public string GridVertical { get; set; } = "top";
    /// <summary>도면에서 가로로 눕는 축선의 기호 자리: left, right, both.</summary>
    public string GridHorizontal { get; set; } = "left";
    /// <summary>레벨 표시의 자리: left, right.</summary>
    public string Level { get; set; } = "left";

    public static readonly string[] VerticalSides = { "top", "bottom", "both" };
    public static readonly string[] HorizontalSides = { "left", "right", "both" };
    public static readonly string[] LevelSides = { "left", "right" };
}

/// <summary>표제란 REVISION 칸의 한 줄.</summary>
public sealed class RevisionRow
{
    public string No { get; set; } = "";
    public string Note { get; set; } = "";
    public string Date { get; set; } = "";
    public string App { get; set; } = "";

    [System.Text.Json.Serialization.JsonIgnore] public bool IsEmpty => No.Length + Note.Length + Date.Length + App.Length == 0;

    public bool Same(RevisionRow other) => No == other.No && Note == other.Note && Date == other.Date && App == other.App;
}

/// <summary>개정 줄을 글로 적고 읽는다: 한 줄에 하나, "번호 | 내용 | 날짜 | 승인". 뒤의 칸은 비워도 된다.</summary>
public static class RevisionLines
{
    public static List<RevisionRow> Parse(string? text) =>
        (text ?? "").Split('\n').Select(line => line.Split('|').Select(c => c.Trim()).ToArray())
            .Select(c => new RevisionRow { No = c[0], Note = c.Length > 1 ? c[1] : "", Date = c.Length > 2 ? c[2] : "", App = c.Length > 3 ? string.Join(" ", c.Skip(3)).Trim() : "" })
            .Where(r => !r.IsEmpty).ToList();

    public static string Format(IEnumerable<RevisionRow> rows) =>
        string.Join("\n", rows.Select(r => string.Join(" | ", new[] { r.No, r.Note, r.Date, r.App }).TrimEnd(' ', '|')));

    /// <summary>표제란에 적을 줄: 칸의 수보다 많으면 뒤의 것만.</summary>
    public static List<RevisionRow> Shown(IReadOnlyList<RevisionRow> rows, int room) =>
        rows.Skip(Math.Max(0, rows.Count - Math.Max(0, room))).ToList();
}

public sealed class SectionData
{
    public string Id { get; set; } = "";
    /// <summary>도면명. 표제란의 DRAWING TITLE.</summary>
    public string Name { get; set; } = "";
    /// <summary>축척의 분모(100 = 1/100).</summary>
    public int Scale { get; set; } = 100;
    /// <summary>
    /// 빈 도면: 자르는 면이 없고 도곽과 표제란만 있다(표, 범례, 주기만 놓는 장). 모델에서 나오는 선이 없으므로
    /// 놓는 것의 자리는 모두 종이 위 mm다.
    /// </summary>
    public bool Blank { get; set; }
    /// <summary>
    /// 축척이 없는 장(빈 도면의 기본). 표제란의 SCALE 칸에 NONE을 적는다. 이때 Scale은 도곽이 모델 공간에서 놓이는 크기일 뿐이다(PaperFit.BlankScale).
    /// 빈 도면에 축척을 주면(축척대로 그린 것을 놓는 장: 면적산출표 등) 꺼지고 SCALE 칸에 그 축척을 적는다. 단면이 있는 도면에는 쓰이지 않는다.
    /// </summary>
    public bool NoScale { get; set; }
    /// <summary>표제란의 SCALE 칸과 목록에 적는 축척: "1/100" 또는 축척이 없으면 "NONE".</summary>
    [JsonIgnore]
    public string ScaleLabel => Blank && NoScale ? PaperFit.NoScaleText : PaperFit.ScaleText(Scale);
    /// <summary>절단면 반대편도 그린다(예: 평면에서 위쪽의 선).</summary>
    public bool Opposite { get; set; }
    /// <summary>반대편 깊이(mm).</summary>
    public double OppositeDepth { get; set; } = SectionDefaults.OppositeDepth;
    /// <summary>외곽선을 그린다: 배경이 아닌 것을 모두 합친 덩어리의 바깥선(입면에서 건물의 윤곽).</summary>
    public bool Outline { get; set; }
    /// <summary>
    /// 잘린 계단을 채운다: 분류에 <see cref="ClassDef.FillAs"/>가 있는 것(표준에서는 계단)의 잘린 면을 그 분류(구조체)의 절단선과 채움으로 그린다.
    /// 계단을 자르는 단면도에서 켠다. 평면도에서는 끈다(자르는 높이에 걸린 단이 벽처럼 채워진다).
    /// </summary>
    public bool StairFill { get; set; }
    /// <summary>도면 번호(DWG NO.).</summary>
    public string Number { get; set; } = "";
    /// <summary>파일 번호(DWG FILE NO.).</summary>
    public string FileNumber { get; set; } = "";
    /// <summary>날짜. 비어 있으면 도면을 만들 때의 날짜를 쓴다.</summary>
    public string Date { get; set; } = "";
    /// <summary>표제란 REVISION 칸의 줄(오래된 것부터). 칸보다 많으면 뒤의 것(새것)만 적는다.</summary>
    public List<RevisionRow> Revisions { get; set; } = new();
    /// <summary>모델 공간에서 이 도면의 도곽 왼쪽 아래 [x, y]. null이면 아직 도면을 만들지 않음.</summary>
    public double[]? Origin { get; set; }
    /// <summary>도면을 마지막으로 쓴 때의 축척. 축척이 바뀌면 덧그린 것을 함께 옮기는 데 쓴다.</summary>
    public int? SheetScale { get; set; }
    /// <summary>
    /// 도면을 마지막으로 쓴 때 모델 좌표가 놓인 자리: 도면의 x = [0]·x + [1]·y + [2]·z + [3], y = [4]·x + [5]·y + [6]·z + [7].
    /// 단면 사각형을 옮기거나 크기를 바꾸면 선이 종이에서 움직인다. 그만큼 덧그린 것을 옮기고 주기를 다시 놓는 데 쓴다.
    /// </summary>
    public double[]? Placed { get; set; }
    /// <summary>
    /// 종이에서 도면을 옮긴 거리 [dx, dy] (종이 mm, +는 오른쪽·위). 없으면 단면 사각형이 내용 칸의 가운데에 놓인다.
    /// 종이의 어디에 둘지는 판단이다(개요 표나 범례의 자리를 비울 때 등).
    /// </summary>
    public double[]? SheetOffset { get; set; }
    [JsonIgnore]
    public double OffsetX => SheetOffset is { Length: 2 } o ? o[0] : 0;
    [JsonIgnore]
    public double OffsetY => SheetOffset is { Length: 2 } o ? o[1] : 0;
    /// <summary>이 도면의 레이아웃(종이) id. 없으면 아직 만들지 않음.</summary>
    public string? Layout { get; set; }
    /// <summary>축선·레벨을 이 도면에 나타내는 방법. null이면 기본(보임, 기호는 위·왼쪽, 레벨은 왼쪽).</summary>
    public RefShow? Refs { get; set; }

    public string ToJson() => JsonSerializer.Serialize(this, Standard.Json);
    public static SectionData? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<SectionData>(json, Standard.Json); }
        catch (JsonException) { return null; }
    }

    public static string NewId() => Guid.NewGuid().ToString("N")[..8];

    /// <summary>빈 도면들의 목록을 글(JSON 배열)로. 없으면 null.</summary>
    public static string? FormatList(IReadOnlyCollection<SectionData> sheets) =>
        sheets.Count == 0 ? null : JsonSerializer.Serialize(sheets, Standard.Json);

    /// <summary>FormatList의 반대. 읽지 못하면 빈 목록(빈 도면이 없는 것과 같다).</summary>
    public static List<SectionData> ParseList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new List<SectionData>();
        try { return (JsonSerializer.Deserialize<List<SectionData>>(json, Standard.Json) ?? new()).Where(d => d is { Id.Length: > 0 }).ToList(); }
        catch (JsonException) { return new List<SectionData>(); }
    }

    /// <summary>표제란 날짜. 비어 있으면 주어진 날의 "yyyy.MM".</summary>
    public string DateText(DateTime today) =>
        string.IsNullOrWhiteSpace(Date) ? today.ToString("yyyy.MM", System.Globalization.CultureInfo.InvariantCulture) : Date;
}
