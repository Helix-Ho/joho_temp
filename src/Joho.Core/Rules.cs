namespace Joho;

/// <summary>도면에 그려지는 선의 종류.</summary>
public enum LineKind
{
    /// <summary>절단면에서 잘린 윤곽.</summary>
    Cut,
    /// <summary>보이는 선. 분류마다 하나의 레이어로 간다.</summary>
    Seen,
    /// <summary>외곽선: 배경이 아닌 것을 모두 합친 덩어리의 바깥선. 도면에서 켰을 때만 그린다.</summary>
    Outline,
    /// <summary>절단면 반대편의 선.</summary>
    Opposite,
}

/// <summary>분류가 연결되지 않은 레이어를 다루는 방법.</summary>
public enum UnclassifiedMode
{
    /// <summary>가는 중립선으로 그린다.</summary>
    Thin,
    /// <summary>도면에서 뺀다.</summary>
    Exclude,
    /// <summary>한 가지 강조색으로 그린다.</summary>
    Highlight,
}

/// <summary>분류 × 선 종류 → J 레이어. 추정은 하지 않는다. 표에 있는 대로만 정한다.</summary>
public static class DrawingRules
{
    /// <summary>선이 갈 J 레이어 이름. null이면 그리지 않는다.</summary>
    public static string? LayerFor(Standard std, ClassDef? cls, LineKind kind, UnclassifiedMode mode)
    {
        if (cls is null) return mode == UnclassifiedMode.Exclude ? null : std.Rules.Unclassified;
        if (cls.Exclude) return null;
        return kind switch
        {
            LineKind.Cut => cls.Cut,
            LineKind.Opposite => std.Rules.Opposite,
            LineKind.Outline => std.Rules.Outline,
            _ => cls.Seen,
        };
    }

    /// <summary>절단면 채움. null이면 채우지 않는다.</summary>
    public static FillDef? FillFor(ClassDef? cls) => cls is { Exclude: false } ? cls.Fill : null;

    /// <summary>
    /// 잘린 면을 그리는 분류. 도면에서 '계단 채움'을 켰고 분류가 다른 분류를 가리키면(<see cref="ClassDef.FillAs"/>) 그 분류, 아니면 자기 분류다.
    /// 가리킨 분류가 표준에 없거나 그리지 않는 분류이면 자기 분류 그대로다.
    /// </summary>
    public static ClassDef? CutClass(Standard std, ClassDef? cls, bool stairFill)
    {
        if (!stairFill || cls is null || cls.Exclude || string.IsNullOrEmpty(cls.FillAs)) return cls;
        return std.FindClass(cls.FillAs) is { Exclude: false } other ? other : cls;
    }

    /// <summary>
    /// J 레이어의 화면 색(ACI). 미분류 강조 모드에서는 미분류 레이어만 강조색이 된다.
    /// </summary>
    public static int DisplayAci(Standard std, LayerDef layer, UnclassifiedMode mode) =>
        mode == UnclassifiedMode.Highlight && layer.Name.Equals(std.Rules.Unclassified, StringComparison.OrdinalIgnoreCase)
            ? std.Rules.HighlightAci
            : layer.Aci;
}

/// <summary>Rhino 레이어 하나에 적용되는 분류.</summary>
/// <param name="ClassId">분류 id. 연결이 없으면 null.</param>
/// <param name="Inherited">상위 레이어에서 물려받았으면 true.</param>
public readonly record struct LayerLink(string? ClassId, bool Inherited)
{
    public static readonly LayerLink None = new(null, false);
}

public static class ClassLinks
{
    /// <summary>
    /// 레이어의 분류를 정한다. 자기에게 연결이 있으면 그것, 없으면 가장 가까운 상위 레이어의 것.
    /// </summary>
    /// <param name="ownClass">레이어에 직접 적힌 분류 id(없으면 null 또는 빈 글).</param>
    /// <param name="parentOf">상위 레이어. 없으면 <see cref="Guid.Empty"/>.</param>
    public static LayerLink Resolve(Guid layerId, Func<Guid, string?> ownClass, Func<Guid, Guid> parentOf)
    {
        var current = layerId;
        for (var depth = 0; current != Guid.Empty && depth < 64; depth++)
        {
            var id = ownClass(current);
            if (!string.IsNullOrWhiteSpace(id)) return new LayerLink(id.Trim(), current != layerId);
            current = parentOf(current);
        }
        return LayerLink.None;
    }
}

/// <summary>새 단면의 기본값(mm). 단면의 방향에 따라 달라지는 기본값은 없다.</summary>
public static class SectionDefaults
{
    /// <summary>반대편을 켰을 때의 기본 거리. 평면도라면 절단 높이 1200 + 1800 = 층고 3000: 위층 슬래브 아랫면까지.</summary>
    public const double OppositeDepth = 1800;
}

/// <summary>
/// 이어진 치수의 숫자가 놓이는 자리. 규칙은 둘이다:
/// 숫자는 제 구간의 가운데에 놓는다(구간보다 넓어도). 이웃한 숫자와 닿으면 닿지 않을 만큼만 치수선을 따라 서로 밀어 낸다(Place).
/// 그 자리를 축선이 지나면 축선의 가까운 쪽 옆으로 비킨다(Clear).
/// </summary>
public static class NumberSpread
{
    /// <param name="centers">구간의 가운데(치수선을 따라 잰 자리, 작은 것부터).</param>
    /// <param name="widths">숫자의 폭.</param>
    /// <param name="gap">이웃한 숫자 사이에 남길 간격.</param>
    /// <returns>숫자의 가운데가 놓일 자리. 닿지 않는 숫자는 제 구간의 가운데 그대로다.</returns>
    public static double[] Place(IReadOnlyList<double> centers, IReadOnlyList<double> widths, double gap)
    {
        var n = centers.Count;
        var result = new double[n];
        if (n == 0) return result;
        // 이웃 사이에 있어야 하는 거리를 미리 빼면 '순서만 지키면 되는' 문제가 된다.
        // 옮긴 거리(의 제곱합)가 가장 작은 답은 순서가 어긋난 이웃끼리 묶어 평균에 놓는 것이다.
        var offset = new double[n];
        for (var i = 1; i < n; i++) offset[i] = offset[i - 1] + (widths[i - 1] + widths[i]) / 2 + gap;
        var blocks = new List<(double Sum, int Count)>();
        for (var i = 0; i < n; i++)
        {
            blocks.Add((centers[i] - offset[i], 1));
            while (blocks.Count > 1 && blocks[^2].Sum / blocks[^2].Count > blocks[^1].Sum / blocks[^1].Count)
            {
                var merged = (blocks[^2].Sum + blocks[^1].Sum, blocks[^2].Count + blocks[^1].Count);
                blocks.RemoveRange(blocks.Count - 2, 2);
                blocks.Add(merged);
            }
        }
        var index = 0;
        foreach (var (sum, count) in blocks)
        {
            for (var k = 0; k < count; k++, index++)
                result[index] = count == 1 ? centers[index] : sum / count + offset[index];
        }
        return result;
    }

    /// <summary>
    /// 축선이 지나는 숫자를 비킨다: 축선에서 gap만큼 떨어질 때까지, 덜 움직이는 쪽으로(같으면 +쪽).
    /// 비킨 숫자가 이웃 숫자에 닿으면 그 이웃도 같은 쪽으로 닿지 않을 만큼만 밀린다. 축선이 지나지 않고 밀리지도 않은 숫자는 그대로다.
    /// </summary>
    /// <param name="centers">한 치수선 위의 숫자들의 가운데(작은 것부터).</param>
    /// <param name="pinned">손으로 자리를 정한 숫자. 비키지도 밀리지도 않는다.</param>
    /// <param name="lines">축선이 숫자의 높이를 지나는 구간(치수선을 따라 잰 자리. 치수선에 직각인 축선이면 From = To).</param>
    public static double[] Clear(IReadOnlyList<double> centers, IReadOnlyList<double> widths, IReadOnlyList<bool> pinned,
        IReadOnlyList<(double From, double To)> lines, double gap)
    {
        const double tolerance = 1e-6;
        var result = centers.ToArray();
        // 이 자리의 숫자를 지나는 축선들을 way 쪽으로 다 벗어난 자리. 지나는 축선이 없으면 그 자리 그대로다.
        double Beyond(double at, int index, int way)
        {
            var half = widths[index] / 2;
            for (var i = 0; i < lines.Count; i++)
            {
                foreach (var (from, to) in lines)
                    if (from < at + half - tolerance && to > at - half + tolerance) at = way > 0 ? to + half + gap : from - half - gap;
            }
            return at;
        }
        for (var i = 0; i < result.Length; i++)
        {
            if (pinned[i]) continue;
            double right = Beyond(result[i], i, 1), left = Beyond(result[i], i, -1);
            if (right == left) continue;
            var way = right - result[i] <= result[i] - left + tolerance ? 1 : -1;
            result[i] = way > 0 ? right : left;
            for (var k = i + way; k >= 0 && k < result.Length && !pinned[k]; k += way)
            {
                var room = result[k - way] + way * ((widths[k - way] + widths[k]) / 2 + gap);
                if (way * (result[k] - room) >= -tolerance) break;
                result[k] = Beyond(room, k, way);
            }
        }
        return result;
    }
}

/// <summary>축척과 종이.</summary>
public static class PaperFit
{
    /// <summary>
    /// 축척 없는 빈 도면이 모델 공간에서 놓이는 크기의 축척. 표준도의 시트는 1/100 A3이다: 다른 도면과 같은 크기로 나란히 놓인다.
    /// 종이에 찍히는 것(글자 높이, 표의 치수)은 축척과 상관없이 종이 mm 그대로다.
    /// </summary>
    public const int BlankScale = 100;

    /// <summary>
    /// 축척이 없는 장의 SCALE 칸에 적는 글. 표준도의 도면 목록표가 표지, 도면목록표, 건축개요, 재료마감표 같은 장의 축척을 이렇게 적는다.
    /// </summary>
    public const string NoScaleText = "NONE";

    /// <summary>1:scale에서 종이의 도면 칸이 담을 수 있는 실제 크기(모델 단위 mm).</summary>
    public static (double Width, double Height) ModelSize(PaperDef paper, int scale) =>
        (paper.AreaWidth * scale, paper.AreaHeight * scale);

    /// <summary>폭×높이(mm)의 도면 범위가 1:scale로 종이의 도면 칸에 들어가는가.</summary>
    public static bool Fits(PaperDef paper, int scale, double width, double height, double tolerance = 1e-6)
    {
        var (w, h) = ModelSize(paper, scale);
        return width <= w + tolerance && height <= h + tolerance;
    }

    /// <summary>
    /// 1:scale에서 점 하나로 만드는 단면 사각형의 크기(모델 단위 mm). 도면 칸에서 축선·치수의 띠와 여백을 뺀 크기다.
    /// </summary>
    public static (double Width, double Height) FitSize(PaperDef paper, int scale) =>
        (paper.FitWidth * scale, paper.FitHeight * scale);

    /// <summary>새 단면의 기본 축척(분모).</summary>
    public const int DefaultScale = 200;

    /// <summary>
    /// 그려진 내용이 종이의 도면 칸 밖으로 나간 길이(모델 mm, 가로·세로). 둘 다 0이면 들어간다.
    /// 도면은 단면 사각형의 중심을 내용이 놓이는 칸(도면 칸에서 띠와 여백을 뺀 것)의 중심에 두고 놓으므로,
    /// 사각형이 칸보다 커도 내용이 도면 칸 안에 있으면 괜찮다.
    /// </summary>
    /// <param name="width">단면 사각형의 폭.</param>
    /// <param name="height">단면 사각형의 높이.</param>
    /// <param name="content">그려진 내용의 범위 [x0, y0, x1, y1] (도면 좌표: 원점 = 사각형 왼쪽 아래). null이면 내용이 없다.</param>
    /// <param name="offsetX">종이에서 도면을 옮긴 거리(종이 mm, +는 오른쪽).</param>
    /// <param name="offsetY">종이에서 도면을 옮긴 거리(종이 mm, +는 위).</param>
    public static (double X, double Y) Overflow(PaperDef paper, int scale, double width, double height, double[]? content, double tolerance = 0.01,
        double offsetX = 0, double offsetY = 0)
    {
        if (content is not { Length: 4 }) return (0, 0);
        double[] area = paper.DrawingArea, inner = paper.ContentArea;
        // 사각형의 중심에서 도면 칸의 양 끝까지(모델 mm).
        double Over(double min, double max, double size, double before, double after)
        {
            var low = size / 2 - before * scale;
            var high = size / 2 + after * scale;
            var over = Math.Max(0, low - min) + Math.Max(0, max - high);
            return over <= tolerance ? 0 : over;
        }
        double cx = (inner[0] + inner[2]) / 2, cy = (inner[1] + inner[3]) / 2;
        double dx = offsetX * scale, dy = offsetY * scale;
        return (Over(content[0] + dx, content[2] + dx, width, cx - area[0], area[2] - cx), Over(content[1] + dy, content[3] + dy, height, cy - area[1], area[3] - cy));
    }

    /// <summary>내용이 도면 칸에 들어가는 가장 큰 상용 축척. 없으면 가장 작은 축척.</summary>
    public static int SuggestScaleForContent(PaperDef paper, double width, double height, double[]? content, double offsetX = 0, double offsetY = 0)
    {
        foreach (var s in CommonScales)
            if (Overflow(paper, s, width, height, content, offsetX: offsetX, offsetY: offsetY) is (0, 0)) return s;
        return CommonScales[^1];
    }

    /// <summary>자주 쓰는 축척(분모).</summary>
    public static readonly int[] CommonScales = { 20, 30, 50, 60, 100, 150, 200, 300, 500, 600, 1000, 1200 };

    /// <summary>도면 범위가 들어가는 가장 큰(분모가 가장 작은) 상용 축척. 없으면 가장 작은 축척.</summary>
    public static int SuggestScale(PaperDef paper, double width, double height)
    {
        foreach (var s in CommonScales)
            if (Fits(paper, s, width, height)) return s;
        return CommonScales[^1];
    }

    public static string ScaleText(int scale) => "1/" + scale.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
