using System.Globalization;

namespace Joho;

/// <summary>
/// 주기(치수, 축선 기호, 레벨, 문자, 지시선, 기호)의 모양. 길이는 모두 종이 위 mm다.
/// 모양은 여기서 정하고, 어디에 무엇을 놓을지는 사람이나 AI가 정한다.
/// 표준에 이 블록이 없으면(옛 사본) 아래 기본값을 쓴다.
/// </summary>
public sealed class AnnotationDef
{
    /// <summary>문자 스타일. 이름 → 글자 높이와 레이어.</summary>
    public Dictionary<string, TextStyleDef> Text { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["label"] = new() { Height = 1.5, Layer = "J-ANNO-TEXT1", Use = "일반 문자(부위 이름, 설명)" },
        ["room"] = new() { Height = 2.0, Layer = "J-ANNO-TEXT1", Use = "실명" },
        ["note"] = new() { Height = 1.5, Layer = "J-ANNO-NOTE", Use = "주기" },
        ["title"] = new() { Height = 3.0, Layer = "J-ANNO-TITL", Use = "도면 안의 제목" },
    };
    public DimensionDef Dimension { get; set; } = new();
    public GridDef Grid { get; set; } = new();
    public LevelDef Level { get; set; } = new();
    public LeaderDef Leader { get; set; } = new();
    public SectionMarkDef SectionMark { get; set; } = new();
    public ArrowDef Arrow { get; set; } = new();
    public BreakDef Break { get; set; } = new();
    public NorthDef North { get; set; } = new();
    public DetailMarkDef DetailMark { get; set; } = new();
    public RevisionDef Revision { get; set; } = new();
    public TableDef Table { get; set; } = new();
    /// <summary>
    /// 기호 모음. 이름 → 기호. 표준 사본에 없는 기호는 내장 표준의 것을 쓴다(<see cref="FindSymbol"/>).
    /// </summary>
    public Dictionary<string, SymbolDef> Symbols { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Lazy<Dictionary<string, SymbolDef>> BuiltInSymbols = new(() => Standard.LoadBuiltIn().Annotation.Symbols);

    /// <summary>이 표준의 기호와 내장 표준의 기호를 합친 이름들(이 표준의 것이 먼저).</summary>
    public IEnumerable<string> SymbolNames() =>
        Symbols.Keys.Concat(BuiltInSymbols.Value.Keys).Distinct(StringComparer.OrdinalIgnoreCase);

    public SymbolDef FindSymbol(string? name)
    {
        var wanted = (name ?? "").Trim();
        foreach (var (key, symbol) in Symbols)
            if (key.Equals(wanted, StringComparison.OrdinalIgnoreCase)) return symbol;
        foreach (var (key, symbol) in BuiltInSymbols.Value)
            if (key.Equals(wanted, StringComparison.OrdinalIgnoreCase)) return symbol;
        throw new ArgumentException($"없는 기호 '{name}'. 쓸 수 있는 것: {string.Join(", ", SymbolNames())}");
    }

    /// <summary>기호 모음의 문제. 없으면 빈 목록.</summary>
    public IEnumerable<string> SymbolProblems()
    {
        foreach (var (name, symbol) in Symbols)
        {
            if (symbol.Parts.Count == 0) yield return $"기호 '{name}': 부분이 없음";
            for (var i = 0; i < symbol.Parts.Count; i++)
            {
                var part = symbol.Parts[i];
                if (part.Problem() is { } problem) yield return $"기호 '{name}'의 부분 {i + 1}: {problem}";
                var slots = symbol.Slots().ToHashSet();
                foreach (var slot in (part.Frame is null ? Array.Empty<string>() : new[] { part.Frame }).Concat(part.Under ?? Array.Empty<string>()))
                    if (!slots.Contains(slot)) yield return $"기호 '{name}'의 부분 {i + 1}: 없는 글자 칸 '{slot}'";
            }
        }
        foreach (var (where, name) in new[] { ("축선", Grid.Symbol), ("레벨", Level.Symbol), ("레벨(위)", Level.SymbolAbove), ("레벨(아래)", Level.SymbolBelow), ("레벨 표시", Level.MarkSymbol), ("단면 표시", SectionMark.Symbol), ("단면 표시의 끝", SectionMark.EndSymbol), ("방위", North.Symbol), ("상세 표시", DetailMark.Symbol) })
        {
            string? missing = null;
            try { FindSymbol(name); } catch (ArgumentException) { missing = name; }
            if (missing is not null) yield return $"주기 {where}: 없는 기호 '{missing}'";
        }
    }

    public TextStyleDef FindText(string? name)
    {
        var wanted = string.IsNullOrWhiteSpace(name) ? "label" : name.Trim();
        // 파일에서 읽은 사전은 대소문자를 가린다. 이름으로 직접 찾는다.
        foreach (var (key, style) in Text)
            if (key.Equals(wanted, StringComparison.OrdinalIgnoreCase)) return style;
        throw new ArgumentException($"없는 문자 스타일 '{name}'. 쓸 수 있는 것: {string.Join(", ", Text.Keys)}");
    }

    /// <summary>쓰는 레이어 이름 전부(표준 검사용).</summary>
    public IEnumerable<(string Where, string Layer)> Layers()
    {
        foreach (var (name, style) in Text) yield return ($"주기 문자 '{name}'", style.Layer);
        yield return ("주기 치수", Dimension.Layer);
        yield return ("주기 축선 치수", Dimension.BandLayer);
        yield return ("주기 축선", Grid.LineLayer);
        yield return ("주기 레벨", Level.Layer);
        yield return ("주기 지시선", Leader.Layer);
        yield return ("주기 단면 표시", SectionMark.Layer);
        yield return ("주기 방향 화살표", Arrow.Layer);
        yield return ("주기 파단선", Break.Layer);
        yield return ("주기 방위", North.Layer);
        yield return ("주기 상세 표시", DetailMark.Layer);
        yield return ("주기 변경 구름", Revision.Layer);
        foreach (var (name, symbol) in Symbols)
        {
            yield return ($"기호 '{name}'", symbol.Layer);
            foreach (var part in symbol.Parts)
                if (part.Layer is not null) yield return ($"기호 '{name}'의 부분", part.Layer);
        }
    }
}

public sealed class TextStyleDef
{
    /// <summary>글자 높이(대문자 높이).</summary>
    public double Height { get; set; } = 1.5;
    public string Layer { get; set; } = "J-ANNO-TEXT1";
    public string Use { get; set; } = "";
}

public sealed class DimensionDef
{
    public string Layer { get; set; } = "J-ANNO-DIM";
    public double TextHeight { get; set; } = 1.5;
    /// <summary>종이의 띠에 놓는 치수(축선 치수)의 레이어와 글자 높이.</summary>
    public string BandLayer { get; set; } = "J-ST-AXIS-DIM";
    public double BandTextHeight { get; set; } = 2.0;
    /// <summary>치수선 끝의 점 지름.</summary>
    public double Dot { get; set; } = 0.8;
    /// <summary>치수 보조선이 잰 점에서 떨어지는 거리.</summary>
    public double ExtensionOffset { get; set; } = 1.0;
    /// <summary>치수 보조선이 치수선을 넘어가는 길이.</summary>
    public double ExtensionBeyond { get; set; } = 1.0;
    /// <summary>치수 보조선의 기본 방식. short: 치수선 곁에 ExtensionLength만큼만 긋는다. long: 잰 점에서 치수선까지 긋는다.</summary>
    public string Extension { get; set; } = "short";
    /// <summary>short일 때 보조선의 길이(치수선에서 잰 점 쪽으로).</summary>
    public double ExtensionLength { get; set; } = 4.0;
    /// <summary>글자와 치수선 사이.</summary>
    public double TextGap { get; set; } = 0.6;
    /// <summary>이웃한 구간의 숫자끼리 닿을 때 서로 밀어 내고 남기는 간격.</summary>
    public double NumberGap { get; set; } = 1.0;
    /// <summary>종이의 띠가 없는 쪽이나 around로 상자를 준 묶음에서: 그 상자의 끝에서 첫째 단까지.</summary>
    public double FirstOffset { get; set; } = 8;
    /// <summary>단과 단 사이.</summary>
    public double TierSpacing { get; set; } = 4;
    /// <summary>띠 밖에서 쓰는 바깥 치수의 단 수(띠의 단 수는 종이의 band.dims).</summary>
    public int Tiers { get; set; } = 3;
    /// <summary>1,000 단위에 쉼표를 넣는다(6,630).</summary>
    public bool Thousands { get; set; } = true;

    /// <summary>치수 글자. 길이는 mm, 반올림해서 정수로 적는다.</summary>
    public string Format(double length)
    {
        var value = Math.Round(length, MidpointRounding.AwayFromZero);
        return value.ToString(Thousands ? "#,##0" : "0", CultureInfo.InvariantCulture);
    }
}

public sealed class GridDef
{
    /// <summary>축선 끝의 기호(기호 모음의 이름). 원점이 축선의 끝, +X가 바깥쪽이다.</summary>
    public string Symbol { get; set; } = "grid";
    public string LineLayer { get; set; } = "J-ST-AXIS-CEN";
    /// <summary>around로 상자를 준 묶음에서: 그 상자의 끝에서 축선의 끝(기호가 시작하는 곳)까지. 종이에서는 band.grid가 정한다.</summary>
    public double Offset { get; set; } = 20;
    /// <summary>기호가 없는 쪽에서 축선이 도면 내용을 넘어가는 길이.</summary>
    public double Overshoot { get; set; } = 4;
}

public sealed class LevelDef
{
    public string Layer { get; set; } = "J-ANNO-LEVEL";
    /// <summary>층 레벨의 기호(기호 모음의 이름). 원점이 기호 선의 왼쪽 끝이고 글자는 언제나 오른쪽으로 읽는다. 이름이 선 위, 높이가 선 아래.</summary>
    public string Symbol { get; set; } = "level";
    /// <summary>바로 아래에 다른 레벨이 가까이 있을 때: 이름과 높이를 모두 선 위에.</summary>
    public string SymbolAbove { get; set; } = "level-above";
    /// <summary>바로 위에 다른 레벨이 가까이 있을 때: 기호와 글자를 모두 선 아래에.</summary>
    public string SymbolBelow { get; set; } = "level-below";
    /// <summary>특정한 선이나 면의 높이를 덧붙여 적는 기호(level_mark). 원점이 가리키는 점, +X가 글자가 뻗는 쪽.</summary>
    public string MarkSymbol { get; set; } = "level-mark";
    /// <summary>기호 선의 길이. 종이의 띠에서는 띠의 칸(level ~ grid)이 길이를 정한다.</summary>
    public double Length { get; set; } = 23;
    /// <summary>종이의 띠가 없는 쪽에서: 도면 내용의 끝에서 기호의 안쪽 끝까지. 치수 세 단의 바깥이다.</summary>
    public double Offset { get; set; } = 20;
    /// <summary>같은 쪽의 두 레벨이 이보다 가까우면 위의 것은 모두 선 위에, 아래 것은 모두 선 아래에 적는다(기호와 글자 두 줄이 차지하는 높이).</summary>
    public double Clearance { get; set; } = 6.5;
    /// <summary>높이의 기준 이름과 기준 높이(모델 Z, mm).</summary>
    public string Datum { get; set; } = "GL";
    public double DatumZ { get; set; }
    /// <summary>높이를 적는 단위: "m"(소수 둘째 자리) 또는 "mm"(정수, 쉼표).</summary>
    public string Unit { get; set; } = "m";

    /// <summary>기준에서 잰 높이 글자. 예: "GL + 4.00", "GL − 0.30", "GL ± 0.00".</summary>
    public string Format(double z)
    {
        var mm = Math.Round(z - DatumZ, 0, MidpointRounding.AwayFromZero);
        var sign = mm > 0 ? "+" : mm < 0 ? "−" : "±";
        var size = Math.Abs(mm);
        var number = Unit.Equals("mm", StringComparison.OrdinalIgnoreCase)
            ? size.ToString("#,##0", CultureInfo.InvariantCulture)
            : (size / 1000).ToString("0.00", CultureInfo.InvariantCulture);
        return $"{Datum} {sign} {number}";
    }
}

public sealed class LeaderDef
{
    public string Layer { get; set; } = "J-ANNO-LEAD";
    public double TextHeight { get; set; } = 1.5;
    /// <summary>화살촉의 길이.</summary>
    public double Arrow { get; set; } = 1.5;
    /// <summary>끝을 점으로 할 때의 지름.</summary>
    public double Dot { get; set; } = 0.4;
    /// <summary>글자 쪽 끝의 수평 꼬리 길이.</summary>
    public double Landing { get; set; } = 2.5;
    /// <summary>여러 줄 주기(notes): 줄마다 세운 선에서 글자 쪽으로 난 눈금의 길이.</summary>
    public double Tick { get; set; } = 2.5;
    /// <summary>여러 줄 주기: 줄 간격.</summary>
    public double LineSpacing { get; set; } = 2.5;
    /// <summary>여러 줄 주기: 눈금 끝에서 글자까지.</summary>
    public double TextGap { get; set; } = 1.0;
}

/// <summary>
/// 표. 표준도의 '도면 목록표'(JOHO 쪽 1/100 A3 시트)에서 읽은 모양이다. 길이는 종이 mm.
/// 가로선은 줄마다 표의 폭 전체에 긋고, 세로선은 칸 사이에만 긋는다(표의 양옆은 열려 있다).
/// 정해진 것은 모양뿐이다. 무엇을 적을지, 어디에 놓을지, 칸의 폭은 부르는 쪽이 정한다.
/// </summary>
public sealed class TableDef
{
    public string LineLayer { get; set; } = "J-ANNO-GRA1";
    public string TextLayer { get; set; } = "J-ANNO-TEXT1";
    /// <summary>머리줄 글자의 레이어.</summary>
    public string HeaderLayer { get; set; } = "J-ANNO-TEXT2";
    public double TextHeight { get; set; } = 2.0;
    public double RowHeight { get; set; } = 6.0;
    /// <summary>머리줄의 높이.</summary>
    public double HeaderHeight { get; set; } = 8.0;
    /// <summary>왼쪽으로 맞춘 글자: 칸의 왼쪽 선에서 글자까지.</summary>
    public double PadLeft { get; set; } = 5.0;
    /// <summary>오른쪽으로 맞춘 글자: 글자에서 칸의 오른쪽 선까지. 폭을 주지 않은 칸은 가장 긴 글자 + PadLeft + PadRight(올림)다.</summary>
    public double PadRight { get; set; } = 1.4;
    public string TitleLayer { get; set; } = "J-ANNO-TEXT1";
    public double TitleHeight { get; set; } = 3.0;
    /// <summary>표의 윗선에서 제목의 가운데까지.</summary>
    public double TitleRise { get; set; } = 4.6;
    /// <summary>표의 왼쪽 끝에서 제목 글자까지.</summary>
    public double TitleInset { get; set; } = 3.4;
    /// <summary>제목 앞의 채운 막대 [폭, 높이]. 표의 왼쪽 끝에 서고 제목과 가운데가 같다.</summary>
    public double[] TitleBar { get; set; } = { 1.4, 4.6 };

    /// <summary>폭을 주지 않은 칸의 폭: 가장 긴 글자의 폭(종이 mm)에 양쪽 여백을 더해 1mm 단위로 올린다.</summary>
    public double ColumnWidth(double widestText) => Math.Ceiling(widestText + PadLeft + PadRight - 1e-9);
}

/// <summary>상세 표시: 상세도로 그릴 곳을 두르는 둥근 사각형(이점쇄선)과 원(상세 이름 / 그 상세가 실린 도면 번호).</summary>
public sealed class DetailMarkDef
{
    public string Layer { get; set; } = "J-ANNO-MARK";
    /// <summary>상자의 변마다 가운데에 두는 이점쇄선 무늬: 틈, 점(짧은 선), 틈, 점, 틈. 선종류가 아니라 도형으로 그린다(CAD 파일에서 모든 개체가 ByLayer이도록).</summary>
    public double Gap { get; set; } = 1.5;
    public double Dot { get; set; } = 1.0;
    /// <summary>상자의 모서리 반지름.</summary>
    public double Radius { get; set; } = 5;
    /// <summary>원의 기호(기호 모음의 이름). 원점이 원의 가운데.</summary>
    public string Symbol { get; set; } = "detail-head";
    /// <summary>원의 지름.</summary>
    public double Bubble { get; set; } = 6;
}

/// <summary>변경 구름: 바뀐 곳을 두르는 호의 띠.</summary>
public sealed class RevisionDef
{
    public string Layer { get; set; } = "J-REV1";
    /// <summary>호 하나의 현 길이.</summary>
    public double Chord { get; set; } = 2.0;
    /// <summary>호의 솟음(현 길이에 대한 비).</summary>
    public double Rise { get; set; } = 0.25;
}

public sealed class SectionMarkDef
{
    public string Layer { get; set; } = "J-ANNO-ETC";
    /// <summary>머리 쪽 끝의 기호(기호 모음의 이름). 원점이 원의 가운데, +X가 보는 방향이다.</summary>
    public string Symbol { get; set; } = "section-head";
    /// <summary>반대쪽 끝의 기호. 원점이 선의 바깥 끝, +X가 보는 방향, +Y가 도면 쪽이다.</summary>
    public string EndSymbol { get; set; } = "section-end";
    /// <summary>기호의 원 지름(꼬리 선의 끝에서 원의 가운데까지를 정한다).</summary>
    public double Bubble { get; set; } = 6;
    /// <summary>자르는 자리를 나타내는 꼬리 선의 길이.</summary>
    public double Tail { get; set; } = 4.25;
    /// <summary>양 끝의 자리를 주지 않았을 때, 도면 내용의 끝에서 꼬리 선의 안쪽 끝까지(띠가 없는 쪽의 바깥 치수 세 단의 바깥). 내용 칸은 넘지 않는다.</summary>
    public double Offset { get; set; } = 20;
    /// <summary>
    /// 양 끝 사이를 이을 때(connect)의 일점쇄선: 긴 선이 Dash를 넘지 않게 틈, 점(짧은 선), 틈을 같은 간격으로 둔다. 선종류가 아니라 도형으로 그린다.
    /// 틈과 점은 표준도의 단면 기호에서 잰 값(꼬리 선 다음의 틈 1.0, 점 1.0). 긴 선은 축선의 선종류 STD_CENTER의 비(60:2:2:2)를 틈 1.0에 맞춘 값이다.
    /// </summary>
    public double Dash { get; set; } = 30;
    public double Gap { get; set; } = 1.0;
    public double Dot { get; set; } = 1.0;
}

public sealed class ArrowDef
{
    public string Layer { get; set; } = "J-STAIR-ETC";
    public double TextHeight { get; set; } = 1.5;
    /// <summary>화살촉의 길이와 폭.</summary>
    public double Head { get; set; } = 1.5;
    public double HeadWidth { get; set; } = 0.5;
    /// <summary>시작점의 원 지름.</summary>
    public double Dot { get; set; } = 0.4;
}

public sealed class BreakDef
{
    public string Layer { get; set; } = "J-STAIR-ETC";
    /// <summary>꺾인 부분의 크기.</summary>
    public double Size { get; set; } = 2.4;
    /// <summary>선이 주어진 두 점을 넘어가는 길이.</summary>
    public double Overshoot { get; set; } = 1.5;
}

public sealed class NorthDef
{
    public string Layer { get; set; } = "J-ANNO-ETC";
    /// <summary>방위 기호(기호 모음의 이름). 원점이 가운데, +Y가 북쪽이다.</summary>
    public string Symbol { get; set; } = "north";
    /// <summary>기호의 지름(자리를 정하지 않았을 때 도면 칸의 모서리에서 띄우는 데 쓴다).</summary>
    public double Size { get; set; } = 5.4;
}

/// <summary>
/// 기호 하나. 길이는 A3 종이 위 mm이고, 놓일 때 도면의 축척을 곱한다.
/// 원점은 놓는 점, +X는 기호가 향하는 쪽이다. 글자는 기호를 돌려도 돌지 않는다(자리만 따라간다).
/// </summary>
public sealed class SymbolDef
{
    public string Use { get; set; } = "";
    public string Layer { get; set; } = "J-ANNO-ETC";
    public List<SymbolPart> Parts { get; set; } = new();

    /// <summary>글자 칸의 이름들.</summary>
    public IEnumerable<string> Slots() => Parts.Where(p => p.Text is not null).Select(p => p.Text!).Distinct();
}

/// <summary>기호의 한 부분. line, circle, arc, fill, pie, text, frame, under 가운데 하나를 적는다.</summary>
public sealed class SymbolPart
{
    /// <summary>꺾은선 [[x, y], …].</summary>
    public double[][]? Line { get; set; }
    /// <summary>원 [cx, cy, r].</summary>
    public double[]? Circle { get; set; }
    /// <summary>호 [cx, cy, r, 시작 각, 끝 각] (도, 반시계).</summary>
    public double[]? Arc { get; set; }
    /// <summary>채운 다각형 [[x, y], …].</summary>
    public double[][]? Fill { get; set; }
    /// <summary>fill에서 빼는 원 [cx, cy, r].</summary>
    public double[]? Minus { get; set; }
    /// <summary>채운 부채꼴 [cx, cy, r, 시작 각, 끝 각].</summary>
    public double[]? Pie { get; set; }
    /// <summary>글자 칸의 이름. 놓을 때 이 이름으로 글자를 준다.</summary>
    public string? Text { get; set; }
    /// <summary>글자를 주지 않았을 때 적는 글자. {scale}은 축척의 분모, {paper}는 종이 이름으로 바뀐다. 없으면 그 칸은 비운다.</summary>
    public string? Value { get; set; }
    /// <summary>이 칸의 글자를 두르는 상자. at이 상자의 가운데, height가 높이, pad가 글자 양옆의 여백이다.</summary>
    public string? Frame { get; set; }
    /// <summary>at에서 이 칸들(왼쪽 맞춤)의 글자 끝 + pad까지 긋는 가로선.</summary>
    public string[]? Under { get; set; }
    public double[]? At { get; set; }
    public double? Height { get; set; }
    public double? Pad { get; set; }
    /// <summary>left, center(기본), right.</summary>
    public string? Align { get; set; }
    /// <summary>bottom, middle(기본), top. side는 선 옆의 글자: at에서 기호의 +Y가 도면에서 향하는 쪽으로 놓인다(align은 쓰지 않는다).</summary>
    public string? Anchor { get; set; }
    /// <summary>true면 기호를 돌려도 이 부분은 돌지 않는다(원점에서의 자리가 종이 기준).</summary>
    public bool? Fixed { get; set; }
    /// <summary>이 부분만 다른 레이어에 둘 때.</summary>
    public string? Layer { get; set; }

    public string Kind =>
        Line is not null ? "line" : Circle is not null ? "circle" : Arc is not null ? "arc" : Fill is not null ? "fill" : Pie is not null ? "pie"
        : Text is not null ? "text" : Frame is not null ? "frame" : Under is not null ? "under" : "";

    /// <summary>모양이 맞는지. 문제가 없으면 null.</summary>
    public string? Problem()
    {
        var kinds = new object?[] { Line, Circle, Arc, Fill, Pie, Text, Frame, Under }.Count(v => v is not null);
        if (kinds != 1) return "line, circle, arc, fill, pie, text, frame, under 가운데 하나만 적는다";
        static bool Pairs(double[][] points, int min) => points.Length >= min && points.All(p => p.Length == 2);
        return Kind switch
        {
            "line" when !Pairs(Line!, 2) => "line은 [[x, y], …] 점 둘 이상",
            "fill" when !Pairs(Fill!, 3) => "fill은 [[x, y], …] 점 셋 이상",
            "fill" when Minus is not null && Minus.Length != 3 => "minus는 [cx, cy, r]",
            "circle" when Circle!.Length != 3 || Circle[2] <= 0 => "circle은 [cx, cy, r]",
            "arc" when Arc!.Length != 5 || Arc[2] <= 0 => "arc는 [cx, cy, r, 시작 각, 끝 각]",
            "pie" when Pie!.Length != 5 || Pie[2] <= 0 => "pie는 [cx, cy, r, 시작 각, 끝 각]",
            "text" when At is not { Length: 2 } || Height is not > 0 => "text에는 at [x, y]와 height가 필요하다",
            "frame" when At is not { Length: 2 } || Height is not > 0 => "frame에는 at [x, y]와 height가 필요하다",
            "under" when At is not { Length: 2 } || Under!.Length == 0 => "under에는 at [x, y]와 칸 이름이 필요하다",
            _ => null,
        };
    }
}
