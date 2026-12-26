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
        ["label"] = new() { Height = 1.6, Layer = "J-ANNO-TEXT1", Use = "일반 문자(부위 이름, 설명)" },
        ["room"] = new() { Height = 2.2, Layer = "J-ANNO-TEXT1", Use = "실명" },
        ["note"] = new() { Height = 1.6, Layer = "J-ANNO-NOTE", Use = "주기" },
        ["title"] = new() { Height = 2.6, Layer = "J-ANNO-TITL", Use = "도면 안의 제목" },
    };
    public DimensionDef Dimension { get; set; } = new();
    public GridDef Grid { get; set; } = new();
    public LevelDef Level { get; set; } = new();
    public LeaderDef Leader { get; set; } = new();
    public SectionMarkDef SectionMark { get; set; } = new();
    public ArrowDef Arrow { get; set; } = new();
    public BreakDef Break { get; set; } = new();
    public NorthDef North { get; set; } = new();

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
        yield return ("주기 축선 기호", Grid.BubbleLayer);
        yield return ("주기 축선", Grid.LineLayer);
        yield return ("주기 레벨", Level.Layer);
        yield return ("주기 지시선", Leader.Layer);
        yield return ("주기 단면 표시", SectionMark.Layer);
        yield return ("주기 방향 화살표", Arrow.Layer);
        yield return ("주기 파단선", Break.Layer);
        yield return ("주기 방위", North.Layer);
    }
}

public sealed class TextStyleDef
{
    /// <summary>글자 높이(대문자 높이).</summary>
    public double Height { get; set; } = 1.6;
    public string Layer { get; set; } = "J-ANNO-TEXT1";
    public string Use { get; set; } = "";
}

public sealed class DimensionDef
{
    public string Layer { get; set; } = "J-ANNO-DIM";
    public double TextHeight { get; set; } = 1.6;
    /// <summary>치수선 끝의 점 지름.</summary>
    public double Dot { get; set; } = 0.8;
    /// <summary>치수 보조선이 잰 점에서 떨어지는 거리.</summary>
    public double ExtensionOffset { get; set; } = 1.0;
    /// <summary>치수 보조선이 치수선을 넘어가는 길이.</summary>
    public double ExtensionBeyond { get; set; } = 1.0;
    /// <summary>치수 보조선의 기본 방식. short: 치수선 곁에 ExtensionLength만큼만 긋는다. long: 잰 점에서 치수선까지 긋는다.</summary>
    public string Extension { get; set; } = "short";
    /// <summary>short일 때 보조선의 길이(치수선에서 잰 점 쪽으로).</summary>
    public double ExtensionLength { get; set; } = 3.0;
    /// <summary>글자와 치수선 사이.</summary>
    public double TextGap { get; set; } = 0.6;
    /// <summary>도면 내용의 끝에서 첫째 단까지.</summary>
    public double FirstOffset { get; set; } = 8;
    /// <summary>단과 단 사이.</summary>
    public double TierSpacing { get; set; } = 8;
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
    public string BubbleLayer { get; set; } = "J-ST-AXIS-BUB";
    public string LineLayer { get; set; } = "J-ST-AXIS-CEN";
    /// <summary>기호(원)의 지름.</summary>
    public double Bubble { get; set; } = 6;
    public double TextHeight { get; set; } = 1.4;
    /// <summary>도면 내용의 끝에서 기호의 가운데까지. 치수 세 단의 바깥이다.</summary>
    public double Offset { get; set; } = 32;
    /// <summary>기호가 없는 쪽에서 축선이 도면 내용을 넘어가는 길이.</summary>
    public double Overshoot { get; set; } = 4;
}

public sealed class LevelDef
{
    public string Layer { get; set; } = "J-ANNO-LEVEL";
    public double TextHeight { get; set; } = 1.6;
    /// <summary>삼각형의 폭과 높이.</summary>
    public double SymbolWidth { get; set; } = 2.9;
    public double SymbolHeight { get; set; } = 1.4;
    /// <summary>기준선의 길이.</summary>
    public double Length { get; set; } = 20;
    /// <summary>도면 내용의 끝에서 기준선의 안쪽 끝까지. 치수 두 단의 바깥이다.</summary>
    public double Offset { get; set; } = 16;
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
    public double TextHeight { get; set; } = 1.6;
    /// <summary>화살촉의 길이.</summary>
    public double Arrow { get; set; } = 1.8;
    /// <summary>끝을 점으로 할 때의 지름.</summary>
    public double Dot { get; set; } = 0.8;
    /// <summary>글자 쪽 끝의 수평 꼬리 길이.</summary>
    public double Landing { get; set; } = 2.0;
}

public sealed class SectionMarkDef
{
    public string Layer { get; set; } = "J-ANNO-MARK";
    /// <summary>기호(원)의 지름.</summary>
    public double Bubble { get; set; } = 6;
    public double TextHeight { get; set; } = 2.2;
    /// <summary>자르는 자리를 나타내는 굵은 선의 길이.</summary>
    public double Tail { get; set; } = 6;
    /// <summary>도면 내용의 끝에서 굵은 선의 안쪽 끝까지.</summary>
    public double Offset { get; set; } = 28;
}

public sealed class ArrowDef
{
    public string Layer { get; set; } = "J-STAIR-ETC";
    public double TextHeight { get; set; } = 1.6;
    /// <summary>화살촉의 길이와 폭.</summary>
    public double Head { get; set; } = 2.0;
    public double HeadWidth { get; set; } = 1.2;
    /// <summary>시작점의 원 지름.</summary>
    public double Dot { get; set; } = 0.8;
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
    /// <summary>원의 지름.</summary>
    public double Size { get; set; } = 10;
    public double TextHeight { get; set; } = 2.2;
}
