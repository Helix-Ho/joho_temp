namespace Joho.Sun;

/// <summary>모델 좌표의 점이나 방향. Rhino 없이 계산하는 부분에서만 쓴다.</summary>
public readonly record struct V3(double X, double Y, double Z)
{
    public static V3 operator +(V3 a, V3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static V3 operator -(V3 a, V3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static V3 operator *(V3 a, double k) => new(a.X * k, a.Y * k, a.Z * k);
    public static double Dot(V3 a, V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    public static V3 Cross(V3 a, V3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    public double Length => Math.Sqrt(Dot(this, this));
}

/// <summary>칸 하나: 모서리 넷(세모이면 D = C), 가운데 점, 넓이. Face는 이 칸이 나온 메시 면, Item은 대상 개체의 번호.</summary>
public readonly record struct SunCell(V3 A, V3 B, V3 C, V3 D, V3 Centre, double Area, int Face, int Item)
{
    public bool IsTriangle => C == D;
}

/// <summary>격자가 너무 잘아 칸이 한계를 넘었다.</summary>
public sealed class TooManyCellsException : Exception { }

/// <summary>
/// 분석할 면의 칸들. 메시의 면을 그대로 칸으로 쓰고, 모서리가 격자보다 긴 것만 나눈다: 네모는 두 방향으로 똑같이, 세모는 가장 긴 모서리의 가운데에서.
/// 같은 메시 면에서 나온 칸들은 Face가 같다(점이 놓인 바로 그 면은 그 점을 가리지 않는다).
/// </summary>
public sealed class SunCells
{
    /// <summary>한 번에 다루는 칸의 수. 이만큼이면 색 메시까지 2~3 GB를 쓴다(docs/SUN.md의 '속도와 한계').</summary>
    public const int Limit = 1_000_000;

    private readonly double grid;
    private readonly int limit;
    private int faces;

    public SunCells(double grid, int limit = Limit) => (this.grid, this.limit) = (grid, limit);

    public List<SunCell> All { get; } = new();

    /// <summary>메시 하나를 더한다. 그 메시의 세모들(그늘 계산에 쓴다)도 함께 준다. 면은 넷씩이고 세모이면 넷째가 셋째와 같다.</summary>
    public void Add(IReadOnlyList<V3> points, IReadOnlyList<int> quads, int item, SunTriangles shade)
    {
        for (var i = 0; i + 3 < quads.Count; i += 4)
        {
            V3 a = points[quads[i]], b = points[quads[i + 1]], c = points[quads[i + 2]], d = points[quads[i + 3]];
            var face = faces++;
            shade.Add(a, b, c, face);
            if (c == d) SplitTriangle(a, b, c, face, item);
            else { shade.Add(a, c, d, face); SplitQuad(a, b, c, d, face, item); }
        }
    }

    private void SplitQuad(V3 a, V3 b, V3 c, V3 d, int face, int item)
    {
        int across = Parts(Math.Max((b - a).Length, (c - d).Length)), along = Parts(Math.Max((d - a).Length, (c - b).Length));
        V3 At(int i, int j)
        {
            double u = (double)i / across, v = (double)j / along;
            return a * ((1 - u) * (1 - v)) + b * (u * (1 - v)) + c * (u * v) + d * ((1 - u) * v);
        }
        for (var j = 0; j < along; j++)
            for (var i = 0; i < across; i++)
                Keep(At(i, j), At(i + 1, j), At(i + 1, j + 1), At(i, j + 1), face, item);
    }

    private int Parts(double length)
    {
        var parts = Math.Max(1, Math.Ceiling(length / grid - 1e-6));
        return parts <= limit ? (int)parts : throw new TooManyCellsException();
    }

    private void SplitTriangle(V3 a, V3 b, V3 c, int face, int item)
    {
        // 넓이가 없는 면은 칸이 아니다.
        if (!(V3.Cross(b - a, c - a).Length > 0)) return;
        var rest = new Stack<(V3 A, V3 B, V3 C)>();
        rest.Push((a, b, c));
        while (rest.TryPop(out var t))
        {
            double ab = (t.B - t.A).Length, bc = (t.C - t.B).Length, ca = (t.A - t.C).Length;
            var longest = Math.Max(ab, Math.Max(bc, ca));
            if (!(longest > grid * (1 + 1e-6))) { Keep(t.A, t.B, t.C, t.C, face, item); continue; }
            // 가장 긴 모서리가 A–B가 되게 돌린다.
            var (p, q, r) = longest == ab ? (t.A, t.B, t.C) : longest == bc ? (t.B, t.C, t.A) : (t.C, t.A, t.B);
            var middle = (p + q) * .5;
            rest.Push((p, middle, r));
            rest.Push((middle, q, r));
        }
    }

    private void Keep(V3 a, V3 b, V3 c, V3 d, int face, int item)
    {
        // 네모의 가운데는 두 세모의 무게중심을 넓이로 더한 것.
        double first = V3.Cross(b - a, c - a).Length / 2, second = c == d ? 0 : V3.Cross(c - a, d - a).Length / 2, area = first + second;
        if (!(area > 0) || !double.IsFinite(area)) return;
        if (All.Count >= limit) throw new TooManyCellsException();
        var centre = (a + b + c) * (first / area / 3) + (a + c + d) * (second / area / 3);
        All.Add(new(a, b, c, d, centre, area, face, item));
    }

    /// <summary>이 넓이를 한계 안에서 나눌 수 있는 격자. 세모로 된 면은 네모보다 여덟 배쯤까지 잘게 나뉘므로 그만큼 넉넉히 잡고, 두 자리로 올린다.</summary>
    public static double CoarserGrid(double area, int limit = Limit)
    {
        var grid = Math.Sqrt(8 * area / limit);
        var unit = Math.Pow(10, Math.Floor(Math.Log10(grid)) - 1);
        return Math.Round(Math.Ceiling(grid / unit - 1e-9) * unit, 6);
    }
}
