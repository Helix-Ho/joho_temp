namespace Joho.Sun;

/// <summary>그늘을 만드는 세모들. Owner는 그 세모가 대상의 어느 면인지(SunCell.Face), 대상이 아니면 -1.</summary>
public sealed class SunTriangles
{
    internal readonly List<V3> Points = new();
    internal readonly List<int> Owners = new();

    public int Count => Owners.Count;

    public void Add(V3 a, V3 b, V3 c, int owner = -1)
    {
        if (!double.IsFinite(a.X + a.Y + a.Z + b.X + b.Y + b.Z + c.X + c.Y + c.Z)) return;
        Points.Add(a); Points.Add(b); Points.Add(c);
        Owners.Add(owner);
    }

    /// <summary>면은 넷씩이고 세모이면 넷째가 셋째와 같다.</summary>
    public void Add(IReadOnlyList<V3> points, IReadOnlyList<int> quads)
    {
        for (var i = 0; i + 3 < quads.Count; i += 4)
        {
            V3 a = points[quads[i]], b = points[quads[i + 1]], c = points[quads[i + 2]], d = points[quads[i + 3]];
            Add(a, b, c);
            if (c != d) Add(a, c, d);
        }
    }
}

/// <summary>
/// 점에서 해 쪽으로 가는 광선이 무엇에든 막히는가. 세모들을 상자 나무(BVH)에 담아 두고 찾는다.
/// 만든 뒤에는 바뀌지 않으므로 여러 스레드에서 함께 부를 수 있다.
/// </summary>
public sealed class SunShade
{
    private const int LeafSize = 4, Deep = 48;
    // 두 세모가 맞닿은 모서리를 지나는 광선이 사이로 빠지지 않게 하는 여유(세모의 크기에 대한 비).
    private const double Edge = 1e-9;

    private struct Node
    {
        public double MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        public int First, Count; // Count가 0이면 가지: 두 자식은 First, First + 1
    }

    private readonly V3[] corner, side1, side2;
    private readonly int[] owner;
    private readonly List<Node> nodes = new();
    private readonly Node[] tree;

    public SunShade(SunTriangles triangles, CancellationToken cancel = default)
    {
        var count = triangles.Count;
        var points = triangles.Points;
        var order = new int[count];
        var centre = new V3[count];
        for (var i = 0; i < count; i++) { order[i] = i; centre[i] = (points[3 * i] + points[3 * i + 1] + points[3 * i + 2]) * (1 / 3.0); }
        if (count > 0) Build(points, order, centre, cancel);
        tree = nodes.ToArray();
        nodes.Clear();
        corner = new V3[count]; side1 = new V3[count]; side2 = new V3[count]; owner = new int[count];
        for (var i = 0; i < count; i++)
        {
            var from = 3 * order[i];
            corner[i] = points[from];
            side1[i] = points[from + 1] - points[from];
            side2[i] = points[from + 2] - points[from];
            owner[i] = triangles.Owners[order[i]];
        }
    }

    private void Build(List<V3> points, int[] order, V3[] centre, CancellationToken cancel)
    {
        var rest = new Stack<(int Node, int First, int Count, int Depth)>();
        nodes.Add(default);
        rest.Push((0, 0, order.Length, 0));
        while (rest.TryPop(out var part))
        {
            if ((rest.Count & 15) == 0) cancel.ThrowIfCancellationRequested();
            V3 min = new(double.MaxValue, double.MaxValue, double.MaxValue), max = min * -1, low = min, high = max;
            for (var i = part.First; i < part.First + part.Count; i++)
            {
                for (var k = 0; k < 3; k++) { var p = points[3 * order[i] + k]; min = Least(min, p); max = Most(max, p); }
                low = Least(low, centre[order[i]]); high = Most(high, centre[order[i]]);
            }
            var node = new Node { MinX = min.X, MinY = min.Y, MinZ = min.Z, MaxX = max.X, MaxY = max.Y, MaxZ = max.Z, First = part.First, Count = part.Count };
            if (part.Count > LeafSize)
            {
                var size = high - low;
                var axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
                var split = (On(low, axis) + On(high, axis)) / 2;
                var left = part.First;
                for (var i = part.First; i < part.First + part.Count; i++)
                    if (On(centre[order[i]], axis) < split) { (order[i], order[left]) = (order[left], order[i]); left++; }
                var take = left - part.First;
                // 한쪽으로 몰렸거나 너무 깊으면 수를 반으로 나눈다.
                if (take == 0 || take == part.Count || part.Depth > Deep)
                {
                    take = part.Count / 2;
                    Array.Sort(order, part.First, part.Count, Comparer<int>.Create((a, b) => On(centre[a], axis).CompareTo(On(centre[b], axis))));
                }
                node.First = nodes.Count; node.Count = 0;
                nodes.Add(default); nodes.Add(default);
                rest.Push((node.First, part.First, take, part.Depth + 1));
                rest.Push((node.First + 1, part.First + take, part.Count - take, part.Depth + 1));
            }
            nodes[part.Node] = node;
        }
    }

    private static V3 Least(V3 a, V3 b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
    private static V3 Most(V3 a, V3 b) => new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));
    private static double On(V3 p, int axis) => axis == 0 ? p.X : axis == 1 ? p.Y : p.Z;

    /// <summary>from에서 toSun(길이 1) 쪽으로 start보다 먼 곳에 막는 것이 있는가. face는 점이 놓인 면으로, 막는 것에서 뺀다.</summary>
    /// <param name="last">앞의 광선을 막은 세모. 다음 시각에도 같은 것이 막는 일이 많아 먼저 본다. 처음은 -1.</param>
    public bool Blocks(V3 from, V3 toSun, double start, int face, ref int last)
    {
        if (tree.Length == 0) return false;
        if (last >= 0 && Hits(last, from, toSun, start, face)) return true;
        double ix = Inverse(toSun.X), iy = Inverse(toSun.Y), iz = Inverse(toSun.Z);
        Span<int> stack = stackalloc int[128];
        var top = 0;
        stack[top++] = 0;
        while (top > 0)
        {
            ref readonly var node = ref tree[stack[--top]];
            double x1 = (node.MinX - from.X) * ix, x2 = (node.MaxX - from.X) * ix;
            double y1 = (node.MinY - from.Y) * iy, y2 = (node.MaxY - from.Y) * iy;
            double z1 = (node.MinZ - from.Z) * iz, z2 = (node.MaxZ - from.Z) * iz;
            var enter = Math.Max(Math.Max(Math.Min(x1, x2), Math.Min(y1, y2)), Math.Min(z1, z2));
            var leave = Math.Min(Math.Min(Math.Max(x1, x2), Math.Max(y1, y2)), Math.Max(z1, z2));
            // 두께가 없는 상자와 모서리를 스치는 광선을 놓치지 않게 아주 조금 넉넉히 본다.
            if (leave < 0 || enter > leave + Math.Abs(leave) * 1e-9) continue;
            if (node.Count == 0) { stack[top++] = node.First; stack[top++] = node.First + 1; continue; }
            for (var i = node.First; i < node.First + node.Count; i++)
                if (Hits(i, from, toSun, start, face)) { last = i; return true; }
        }
        return false;
    }

    private static double Inverse(double value) => 1 / (Math.Abs(value) < 1e-30 ? 1e-30 : value);

    private bool Hits(int i, V3 from, V3 toSun, double start, int face)
    {
        if (face >= 0 && owner[i] == face) return false;
        V3 e1 = side1[i], e2 = side2[i];
        var p = V3.Cross(toSun, e2);
        var det = V3.Dot(e1, p);
        if (det == 0) return false;
        var s = from - corner[i];
        var u = V3.Dot(s, p) / det;
        if (!(u >= -Edge && u <= 1 + Edge)) return false;
        var q = V3.Cross(s, e1);
        var v = V3.Dot(toSun, q) / det;
        return v >= -Edge && u + v <= 1 + Edge && V3.Dot(e2, q) / det > start;
    }
}

/// <summary>칸마다의 일조 시간을 센다.</summary>
public static class SunHoursCount
{
    /// <summary>한 시간 칸의 해: 해를 보는 방향(길이 1). 지평선 아래면 null.</summary>
    public readonly record struct Moment(int Minutes, V3? ToSun);

    /// <param name="start">광선이 시작하는 거리(모델 단위).</param>
    /// <param name="done">끝난 비율(0~1). 계산하는 스레드에서 온다.</param>
    public static SunTally[] Run(IReadOnlyList<SunCell> cells, SunShade shade, IReadOnlyList<Moment> moments, double start, Action<double>? done = null, CancellationToken cancel = default)
    {
        const int chunk = 256;
        var result = new SunTally[cells.Count];
        var chunks = (cells.Count + chunk - 1) / chunk;
        var finished = 0;
        // 화면이 멈추지 않게 하나는 남긴다.
        var options = new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };
        Parallel.For(0, chunks, options, part =>
        {
            for (var i = part * chunk; i < Math.Min(cells.Count, (part + 1) * chunk); i++)
            {
                if ((i & 15) == 0) cancel.ThrowIfCancellationRequested();
                var cell = cells[i];
                var last = -1;
                var tally = new SunTally();
                foreach (var moment in moments)
                    tally.Add(moment.Minutes, moment.ToSun is { } sun && !shade.Blocks(cell.Centre, sun, start, cell.Face, ref last));
                result[i] = tally;
            }
            done?.Invoke((double)Interlocked.Increment(ref finished) / chunks);
        });
        return result;
    }
}
