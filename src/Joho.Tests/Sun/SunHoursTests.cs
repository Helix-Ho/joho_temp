using System.Text.Json.Nodes;
using Joho.Sun;
using Xunit;

namespace Joho.Tests;

/// <summary>일조 시간 분석에서 Rhino 없는 부분: 시간 칸, 세기, 분포, 색띠, 칸 나누기, 그늘.</summary>
public class SunHoursTests
{
    private static readonly DateTime Day = new(2026, 12, 22);

    [Theory]
    [InlineData("00:00", "24:00", 10, 144, 24)]
    [InlineData("00:00", "00:00", 10, 144, 24)]
    [InlineData("09:00", "15:00", 10, 36, 6)]
    [InlineData("09:00", "10:00", 25, 3, 1)]
    [InlineData("09:00", "10:00", 90, 1, 1)]
    [InlineData("22:00", "02:00", 60, 4, 4)]
    [InlineData("8", "9", 1, 60, 1)]
    public void 칸의_합은_범위의_길이(string start, string end, int step, int slots, double hours)
    {
        var time = SunHoursTime.Build(Day, start, end, step);
        Assert.Equal(slots, time.Slots.Count);
        Assert.Equal(hours, time.Slots.Sum(s => s.Minutes) / 60.0);
        Assert.Equal(hours, time.Hours);
        Assert.All(time.Slots, s => Assert.True(s.Middle > time.Start && s.Middle < time.End));
    }

    [Fact]
    public void 칸은_가운데_시각을_보고_끝은_24시로_적는다()
    {
        var time = SunHoursTime.Build(Day, "09:00", "10:00", 25);
        Assert.Equal(new[] { Day.AddHours(9).AddMinutes(12.5), Day.AddHours(9).AddMinutes(37.5), Day.AddHours(9).AddMinutes(55) }, time.Slots.Select(s => s.Middle));
        Assert.Equal(new[] { 25, 25, 10 }, time.Slots.Select(s => s.Minutes));
        Assert.Equal(("2026-12-22", "00:00", "24:00", false), (SunHoursTime.Build(Day, "00:00", "24:00", 10) is var whole) ? (whole.DateText, whole.StartText, whole.EndText, whole.EndsNextDay) : default);
        Assert.Equal(("02:00", true), (SunHoursTime.Build(Day, "22:00", "02:00", 10) is var night) ? (night.EndText, night.EndsNextDay) : default);
    }

    [Theory]
    [InlineData("24:00", "10:00", 10)]
    [InlineData("09:00", "25:00", 10)]
    [InlineData("09:00", "10:00", 0)]
    [InlineData("09:00", "10:00", 1441)]
    [InlineData("아침", "10:00", 10)]
    public void 틀린_시간은_거절(string start, string end, int step) => Assert.Throws<ArgumentException>(() => SunHoursTime.Build(Day, start, end, step));

    [Theory]
    [InlineData("", 0, 0)]
    [InlineData("000", 0, 0)]
    [InlineData("111", 3, 3)]
    [InlineData("110111011", 7, 3)]
    [InlineData("011100", 3, 3)]
    [InlineData("10101", 3, 1)]
    public void 모두_더한_시간과_가장_길게_이어진_시간(string lit, double total, double longest)
    {
        var tally = new SunTally();
        foreach (var c in lit) tally.Add(60, c == '1');
        Assert.Equal((total, longest), (tally.TotalHours, tally.LongestHours));
    }

    [Fact]
    public void 분포와_평균은_넓이로_잰다()
    {
        var figures = SunFigures.Of(new[] { (0.0, 1.0), (0.5, 3), (1.0, 2), (9.5, 4) }, 9.5);
        Assert.Equal(10, figures.Areas.Length);
        Assert.Equal((4.0, 2.0, 0.0, 4.0), (figures.Areas[0], figures.Areas[1], figures.Areas[2], figures.Areas[9]));
        Assert.Equal((0, 9.5, (1.5 + 2 + 38) / 10, 1), (figures.Min, figures.Max, figures.Mean, figures.ZeroArea));
        // 가장 큰 값이 딱 떨어지면 마지막 칸은 그 값의 칸이다.
        Assert.Equal(new double[] { 0, 0, 7 }, SunFigures.Of(new[] { (2.0, 7.0) }, 2).Areas);
        var rows = SunRecords.Areas(figures);
        Assert.Equal((0, 1, 4.0, 40.0), ((int)rows[0]!["from"]!, (int)rows[0]!["to"]!, (double)rows[0]!["area_m2"]!, (double)rows[0]!["percent"]!));
    }

    [Fact]
    public void 색띠는_파랑에서_노랑을_지나_빨강()
    {
        var (cold, middle, hot) = (SunColors.At(0), SunColors.At(.5), SunColors.At(1));
        Assert.True(cold.B > cold.R && middle.R > 200 && middle.G > 200 && middle.B < 120 && hot.R > 180 && hot.G < 80);
        Assert.Equal(cold, SunColors.At(-1));
        Assert.Equal(hot, SunColors.At(2));
        Assert.Equal(cold, SunColors.At(double.NaN));
    }

    [Theory]
    [InlineData(6, "0 1 2 3 4 5 6")]
    [InlineData(9.5, "0 2 4 6 8 9.5")]
    [InlineData(14.67, "0 2 4 6 8 10 12 14.67")]
    [InlineData(0.5, "0 0.1 0.2 0.3 0.4 0.5")]
    [InlineData(24, "0 3 6 9 12 15 18 21 24")]
    public void 범례의_눈금은_끝이_가능한_최대(double top, string expected) => Assert.Equal(expected, string.Join(" ", SunColors.Ticks(top).Select(SunColors.Number)));

    // ── 칸 ─────────────────────────────────────────────────────

    private static readonly int[] Quad = { 0, 1, 2, 3 }, Triangle = { 0, 1, 2, 2 };
    private static V3[] Rectangle(double width, double depth, double z = 0) => new V3[] { new(0, 0, z), new(width, 0, z), new(width, depth, z), new(0, depth, z) };

    private static SunCells Cells(V3[] points, int[] faces, double grid, int limit = SunCells.Limit)
    {
        var cells = new SunCells(grid, limit);
        cells.Add(points, faces, 0, new SunTriangles());
        return cells;
    }

    [Fact]
    public void 모서리가_격자보다_길_때만_나눈다()
    {
        Assert.Equal(12, Cells(Rectangle(4, 3), Quad, 1).All.Count);
        Assert.Single(Cells(Rectangle(4, 3), Quad, 4).All);
        Assert.Equal(6, Cells(Rectangle(2.5, 2), Quad, 1).All.Count);
        var triangles = Cells(new V3[] { new(0, 0, 0), new(10, 0, 0), new(3, 9, 2) }, Triangle, 1).All;
        Assert.All(triangles, c => Assert.True((c.B - c.A).Length <= 1.000001 && (c.C - c.B).Length <= 1.000001 && (c.A - c.C).Length <= 1.000001 && c.IsTriangle));
        Assert.Equal(V3.Cross(new(10, 0, 0), new(3, 9, 2)).Length / 2, triangles.Sum(c => c.Area), 6);
    }

    [Fact]
    public void 네모_칸의_가운데와_넓이()
    {
        var cell = Cells(new V3[] { new(0, 0, 0), new(4, 0, 0), new(2, 2, 0), new(0, 2, 0) }, Quad, 10).All.Single();
        Assert.Equal(6, cell.Area, 9);
        Assert.Equal(14.0 / 9, cell.Centre.X, 9); // 사다리꼴의 무게중심
        Assert.Equal(8.0 / 9, cell.Centre.Y, 9);
        Assert.Empty(Cells(new V3[] { new(0, 0, 0), new(1e9, 0, 0), new(2e9, 0, 0) }, Triangle, 1e-3).All);
    }

    [Fact]
    public void 한계를_넘으면_알리고_커진_격자는_한계_안이다()
    {
        Assert.Throws<TooManyCellsException>(() => Cells(Rectangle(100, 100), Quad, 1, 9999));
        Assert.Throws<TooManyCellsException>(() => Cells(Rectangle(1e12, 1), Quad, 1e-3, 100));
        var grid = SunCells.CoarserGrid(10000, 9999);
        Assert.Equal(2.9, grid);
        Assert.True(Cells(new V3[] { new(0, 0, 0), new(200, 0, 0), new(0, 100, 0) }, Triangle, grid, 9999).All.Count > 1000);
    }

    // ── 그늘: 계산으로 아는 답 ────────────────────────────────────

    private static readonly int[] BoxFaces = { 0, 1, 2, 3, 4, 5, 6, 7, 0, 1, 5, 4, 1, 2, 6, 5, 2, 3, 7, 6, 3, 0, 4, 7 };
    private static V3[] Box(double x0, double x1, double y0, double y1, double z0, double z1) => new V3[]
        { new(x0, y0, z0), new(x1, y0, z0), new(x1, y1, z0), new(x0, y1, z0), new(x0, y0, z1), new(x1, y0, z1), new(x1, y1, z1), new(x0, y1, z1) };

    private static V3 ToSun(double altitude, double azimuth)
    {
        double a = altitude * Math.PI / 180, z = azimuth * Math.PI / 180;
        return new(Math.Sin(z) * Math.Cos(a), Math.Cos(z) * Math.Cos(a), Math.Sin(a));
    }

    [Fact]
    public void 상자_나무로_찾은_것은_하나씩_본_것과_같다()
    {
        var random = new Random(7);
        V3 Any(double size) => new((random.NextDouble() - .5) * size, (random.NextDouble() - .5) * size, (random.NextDouble() - .5) * size);
        var all = new SunTriangles();
        var singles = new List<SunShade>();
        for (var i = 0; i < 400; i++)
        {
            V3 at = Any(100), b = at + Any(12), c = at + Any(12);
            all.Add(at, b, c, i % 7);
            var one = new SunTriangles();
            one.Add(at, b, c, i % 7);
            singles.Add(new(one));
        }
        var shade = new SunShade(all);
        var hits = 0;
        for (var i = 0; i < 3000; i++)
        {
            V3 from = Any(120), to = Any(1);
            to *= 1 / to.Length;
            var expected = singles.Any(s => { var none = -1; return s.Blocks(from, to, .001, i % 9, ref none); });
            var last = i % 400;
            Assert.Equal(expected, shade.Blocks(from, to, .001, i % 9, ref last));
            if (expected) hits++;
        }
        Assert.InRange(hits, 100, 2900);
    }

    [Fact]
    public void 자기_면은_가리지_않고_닫힌_입체의_등진_면은_그늘이다()
    {
        var south = ToSun(29, 200);
        foreach (var flat in new[] { new[] { 0, 1, 2, 3 }, new[] { 3, 2, 1, 0 } })
        {
            var triangles = new SunTriangles();
            var floor = new SunCells(1);
            floor.Add(Rectangle(10, 10), flat, 0, triangles);
            Assert.All(SunHoursCount.Run(floor.All, new(triangles), new SunHoursCount.Moment[] { new(60, south), new(60, null), new(60, south) }, .001), t => Assert.Equal((2.0, 1.0), (t.TotalHours, t.LongestHours)));
        }
        var shadow = new SunTriangles();
        var box = new SunCells(1);
        box.Add(Box(-5, 5, -5, 5, 0, 10), BoxFaces, 0, shadow);
        var hours = SunHoursCount.Run(box.All, new(shadow), new SunHoursCount.Moment[] { new(60, south) }, .001);
        for (var i = 0; i < hours.Length; i++)
        {
            var c = box.All[i].Centre;
            Assert.Equal(c.Y < -4.999 || c.X < -4.999 || c.Z > 9.999 ? 1.0 : 0, hours[i].TotalHours);
        }
    }

    /// <summary>평지 위 상자의 그림자는 밑면과, 밑면을 그림자의 길이만큼 옮긴 것을 함께 감싼 볼록한 도형이다. 점이 그 안인지는 광선 없이 안다.</summary>
    [Fact]
    public void 상자의_그림자를_따로_계산한_것과_같다()
    {
        var triangles = new SunTriangles();
        var floor = new SunCells(1);
        floor.Add(new V3[] { new(-30, -30, 0), new(30, -30, 0), new(30, 30, 0), new(-30, 30, 0) }, Quad, 0, triangles);
        const double x0 = -3.1, x1 = 4.3, y0 = -2.2, y1 = 5.7, height = 12;
        triangles.Add(Box(x0, x1, y0, y1, 0, height), BoxFaces);
        var moments = Enumerable.Range(0, 60).Select(i => ToSun(8 + 40 * Math.Sin(Math.PI * i / 59), 115 + 130.0 * i / 59)).ToArray();
        var hours = SunHoursCount.Run(floor.All, new(triangles), moments.Select(m => new SunHoursCount.Moment(10, m)).ToArray(), .001);
        for (var i = 0; i < hours.Length; i++)
        {
            var p = floor.All[i].Centre;
            var tally = new SunTally();
            foreach (var sun in moments) tally.Add(10, !InShadow(p, sun));
            Assert.Equal((tally.TotalHours, tally.LongestHours), (hours[i].TotalHours, hours[i].LongestHours));
        }

        // 점에서 해 쪽으로 거슬러 간 선분(높이까지)이 상자의 밑면과 겹치는가. 길이로 자른 띠 둘의 겹침이다.
        static bool InShadow(V3 p, V3 sun)
        {
            var reach = height / sun.Z;
            var (from, to) = (0.0, reach);
            foreach (var (at, step, low, high) in new[] { (p.X, sun.X, x0, x1), (p.Y, sun.Y, y0, y1) })
            {
                double a = (low - at) / step, b = (high - at) / step;
                from = Math.Max(from, Math.Min(a, b));
                to = Math.Min(to, Math.Max(a, b));
            }
            return from < to;
        }
    }

    [Fact]
    public void 취소하면_멈춘다()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => SunHoursCount.Run(Cells(Rectangle(9, 9), Quad, 1).All, new(new()), new SunHoursCount.Moment[] { new(1, new(0, 0, 1)) }, 0, null, stop.Token));
    }

    [Fact]
    public void 기록은_적었다_읽어도_같다()
    {
        var figures = SunFigures.Of(new[] { (1.5, 2.0) }, 9);
        var record = SunRecords.Create("일조 분석 2026-12-22", Guid.Empty, SunRecords.Conditions(SunHoursTime.Build(Day, "09:00", "15:00", 10), .5, true), new JsonObject { ["latitude"] = 37.5 }, 6, 1, 8, 2, figures, figures, DateTimeOffset.Now);
        var again = SunRecords.Parse(SunRecords.Format(new[] { record })).Single();
        Assert.Equal(record.ToJsonString(), again.ToJsonString());
        Assert.Equal(("longest", 1.5), (SunRecords.Text(again, "color_by"), (double)again["total"]!["mean"]!));
        Assert.Empty(SunRecords.Parse("{"));
        Assert.Null(SunRecords.Format(Array.Empty<JsonObject>()));
    }

    [Fact]
    public void 패널의_표는_요약과_한_시간_단위의_넓이_비율이다()
    {
        var total = SunFigures.Of(new[] { (0.0, 1.0), (1.5, 3.0) }, 2);
        var rows = SunHoursText.Rows(4, total, total).ToArray();
        Assert.Equal(new[] { "평균", "1.13", "1.13" }, rows[1]);
        Assert.Equal(new[] { "0–1시간", "25.0%", "25.0%" }, rows[4]);
        Assert.Equal(new[] { "1–2시간", "75.0%", "75.0%" }, rows[5]);
    }
}
