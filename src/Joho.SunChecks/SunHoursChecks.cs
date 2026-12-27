using System.Diagnostics;
using System.Text.Json.Nodes;
using Joho.Data;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;
using Rhino.Geometry.Intersect;

namespace Joho.Sun.Checks;

/// <summary>
/// 일조 시간 분석을 Rhino 안에서 시험한다: 따로 계산한 상자의 그림자와 견주기, 수렴, 벽과 뒤집힌 바닥, 앞선 분석, 되돌리기, 취소와 실패, 패널과 MCP, 속도.
/// 비어 있는 문서에서 돈다. 잰 숫자는 OUT/hours.txt에 적는다.
/// </summary>
internal static class SunHoursChecks
{
    private static Action<string, bool, object?> check = null!;
    private static string output = "";

    private static Task<T> Ui<T>(Func<T> action) => Mcp.RhinoDispatch.InvokeAsync(action);
    private static Task Ui(Action action) => Mcp.RhinoDispatch.InvokeAsync(() => { action(); return true; });
    private static void Check(string name, bool ok, object? detail = null) => check(name, ok, detail);
    private static void Note(string text) => File.AppendAllText(Path.Combine(output, "hours.txt"), text + "\n");

    private static readonly SunSite Seoul = new(37.5665, 126.9780, 90, 9);
    private static readonly DateTime Winter = new(2026, 12, 22);
    private const double Half = 24, X0 = -4, X1 = 3, Y0 = -2, Y1 = 4, Tall = 12;

    private static SunPick Pick(params Guid[] ids) => new(ids.Select(i => i.ToString()).ToArray(), Array.Empty<string>());

    public static async Task RunAsync(RhinoDoc doc, string folder, Action<string, bool, object?> report)
    {
        (check, output) = (report, folder);
        File.Delete(Path.Combine(folder, "hours.txt"));
        var units = await Ui(() => doc.ModelUnitSystem);
        try
        {
            await Ui(() => { Clear(doc); doc.AdjustModelUnitSystem(UnitSystem.Meters, false); SunLocation.Write(doc, Seoul); EndHostRecord(doc); });
            await Rays();
            await KnownShadow(doc);
            await Shapes(doc);
            await Choosing(doc);
            await Document(doc);
            await PanelRun(doc);
            await Speed(doc);
        }
        finally { await Ui(() => { SunHours.BeforeRecordForTest = null; Clear(doc); doc.AdjustModelUnitSystem(units, false); }); }
    }

    private static void EndHostRecord(RhinoDoc doc)
    {
        if (doc.UndoRecordingIsActive) doc.EndUndoRecord(doc.CurrentUndoRecordSerialNumber);
    }

    private static void Clear(RhinoDoc doc)
    {
        foreach (var record in JohoDoc.GetSunHours(doc))
        {
            if (SunModel.Layer(doc, record) is { } layer) doc.Layers.Purge(layer.Index, true);
            JohoDoc.SetSunHours(doc, SunRecords.Text(record, "id")!, null);
        }
        var all = new ObjectEnumeratorSettings { HiddenObjects = true, LockedObjects = true };
        foreach (var item in doc.Objects.GetObjectList(all).ToList()) doc.Objects.Delete(item, true, true);
    }

    private static Guid Floor(RhinoDoc doc, double half = Half, bool flip = false)
    {
        using var brep = new PlaneSurface(Plane.WorldXY, new Interval(-half, half), new Interval(-half, half)).ToBrep();
        if (flip) brep.Flip();
        return doc.Objects.AddBrep(brep);
    }

    private static Guid Box(RhinoDoc doc) => doc.Objects.AddBrep(new Box(Plane.WorldXY, new Interval(X0, X1), new Interval(Y0, Y1), new Interval(0, Tall)).ToBrep());

    private static async Task<SunHoursResult> Must(RhinoDoc doc, SunHoursRequest request)
    {
        var answer = await SunHours.RunAsync(doc, request);
        return answer.Result ?? throw new InvalidOperationException($"{answer.Status}: {answer.Notice}");
    }

    private static bool Same(SunHoursResult a, SunHoursResult b) =>
        a.Cells.Count == b.Cells.Count && a.Hours.Zip(b.Hours).All(p => p.First.TotalHours == p.Second.TotalHours && p.First.LongestHours == p.Second.LongestHours);

    // ── 광선: Rhino의 MeshRay와 견준다 ───────────────────────────────

    private static Task Rays() => Task.Run(() =>
    {
        // 자기 면을 빼는 일이 없도록 허공의 점에서 쏜다. 공, 원환, 상자가 섞인 메시 하나.
        using var mesh = new Mesh();
        for (var i = 0; i < 40; i++)
        {
            var at = new Point3d(i % 8 * 6, i / 8 * 6, i % 5 * 2);
            using var part = i % 3 == 0 ? Mesh.CreateFromSphere(new Sphere(at, 2), 40, 40) : i % 3 == 1 ? Mesh.CreateFromTorus(new Torus(new Plane(at, new Vector3d(1, i, 2)), 2, .6), 40, 30)
                : Mesh.CreateFromBox(new Box(new Plane(at, new Vector3d(i, 1, 3)), new Interval(-1, 1), new Interval(-2, 2), new Interval(-1, 2)), 10, 10, 10);
            mesh.Append(part);
        }
        mesh.Vertices.UseDoublePrecisionVertices = true;
        var triangles = new SunTriangles();
        triangles.Add(Array.ConvertAll(mesh.Vertices.ToPoint3dArray(), p => new V3(p.X, p.Y, p.Z)), mesh.Faces.ToIntArray(false));
        var shade = new SunShade(triangles);
        const int count = 200000;
        var random = new Random(3);
        var rays = Enumerable.Range(0, count).Select(_ =>
        {
            var to = new Vector3d(random.NextDouble() - .5, random.NextDouble() - .5, random.NextDouble() * .6 + .01);
            to.Unitize();
            return new Ray3d(new Point3d(random.NextDouble() * 60 - 9, random.NextDouble() * 48 - 9, random.NextDouble() * 14 - 4), to);
        }).ToArray();
        bool[] rhino = new bool[count], parallel = new bool[count], mine = new bool[count];
        Intersection.MeshRay(mesh, rays[0]);
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < count; i++) rhino[i] = Intersection.MeshRay(mesh, rays[i]) >= 0;
        var serial = watch.Elapsed.TotalSeconds;
        watch.Restart();
        Parallel.For(0, count, i => parallel[i] = Intersection.MeshRay(mesh, rays[i]) >= 0);
        var threaded = watch.Elapsed.TotalSeconds;
        watch.Restart();
        for (var i = 0; i < count; i++) { var last = -1; var d = rays[i].Direction; mine[i] = shade.Blocks(new(rays[i].Position.X, rays[i].Position.Y, rays[i].Position.Z), new(d.X, d.Y, d.Z), 0, -1, ref last); }
        var own = watch.Elapsed.TotalSeconds;
        var different = Enumerable.Range(0, count).Count(i => rhino[i] != mine[i]);
        Note(FormattableString.Invariant($"광선 {count}개, 세모 {triangles.Count}개: MeshRay 한 스레드 {serial * 1e6 / count:0.00} µs, 여러 스레드 {threaded * 1e6 / count:0.00} µs(한 스레드와 다른 답 {Enumerable.Range(0, count).Count(i => rhino[i] != parallel[i])}개), SunShade 한 스레드 {own * 1e6 / count:0.00} µs, 막힌 것 {rhino.Count(r => r)}개, 두 답이 다른 것 {different}개"));
        Check("광선: Rhino의 MeshRay와 같은 답(20만 개 가운데 0.01% 안)", different <= count / 10000 && rhino.Count(r => r) > count / 20, different);
    });

    // ── 알려진 답 ──────────────────────────────────────────────────

    /// <summary>상자 하나가 평지에 드리우는 그림자를 해의 고도와 방위에서 다각형으로 구한다: 밑면과, 그림자의 길이만큼 옮긴 밑면을 함께 감싼 볼록한 도형.</summary>
    private static List<Point2d> Shadow(double altitude, double azimuth, double north)
    {
        // north는 +Y에서 시계 방향으로 잰 진북. 그림자는 해의 반대쪽으로 높이 / tan(고도)만큼 간다.
        var angle = RhinoMath.ToRadians(azimuth + north + 180);
        var reach = Tall / Math.Tan(RhinoMath.ToRadians(altitude));
        var shift = new Vector2d(Math.Sin(angle) * reach, Math.Cos(angle) * reach);
        var corners = new[] { new Point2d(X0, Y0), new Point2d(X1, Y0), new Point2d(X1, Y1), new Point2d(X0, Y1) };
        return Hull(corners.Concat(corners.Select(p => p + shift)).ToList());
    }

    private static List<Point2d> Hull(List<Point2d> points)
    {
        points = points.OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        static double Turn(Point2d o, Point2d a, Point2d b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        List<Point2d> Side(IEnumerable<Point2d> row)
        {
            var side = new List<Point2d>();
            foreach (var p in row)
            {
                while (side.Count > 1 && Turn(side[^2], side[^1], p) <= 0) side.RemoveAt(side.Count - 1);
                side.Add(p);
            }
            side.RemoveAt(side.Count - 1);
            return side;
        }
        return Side(points).Concat(Side(points.AsEnumerable().Reverse())).ToList();
    }

    /// <summary>안이면 양수, 밖이면 음수. 크기는 가장 가까운 변(의 선)까지의 거리다. 밖에서는 실제 거리보다 작을 수 있다.</summary>
    private static double Inside(List<Point2d> hull, double x, double y)
    {
        var least = double.MaxValue;
        for (var i = 0; i < hull.Count; i++)
        {
            Point2d a = hull[i], b = hull[(i + 1) % hull.Count];
            least = Math.Min(least, ((b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X)) / a.DistanceTo(b));
        }
        return least;
    }

    private static async Task KnownShadow(RhinoDoc doc)
    {
        var (floor, _) = await Ui(() => (Floor(doc), Box(doc)));
        foreach (var (north, day, grid) in new[] { (0.0, Winter, 1.0), (40.0, Winter, 1.0), (0, new DateTime(2026, 6, 21), .5), (305, new DateTime(2026, 3, 20), .5) })
        {
            var site = Seoul with { North = SunText.RhinoNorth(north) };
            await Ui(() => SunLocation.Write(doc, site));
            var made = await Must(doc, new(Pick(floor), grid) { Date = day });
            var shadows = made.Time.Slots.Select(s => SunPosition.At(site, s.Middle)).Select(sun => sun.Altitude > 0 ? Shadow(sun.Altitude, sun.Azimuth, north) : null).ToArray();
            int compared = 0, near = 0, different = 0, differentNear = 0;
            double worst = 0, sumOwn = 0, sumTool = 0;
            for (var i = 0; i < made.Cells.Count; i++)
            {
                var p = made.Cells[i].Centre + made.Origin;
                var tally = new SunTally();
                var edge = double.MaxValue;
                for (var k = 0; k < shadows.Length; k++)
                {
                    var inside = shadows[k] is { } hull ? Inside(hull, p.X, p.Y) : 0;
                    if (shadows[k] is not null) edge = Math.Min(edge, Math.Abs(inside));
                    tally.Add(made.Time.Slots[k].Minutes, shadows[k] is not null && inside <= 0);
                }
                var off = tally.TotalHours != made.Hours[i].TotalHours || tally.LongestHours != made.Hours[i].LongestHours;
                sumOwn += tally.TotalHours; sumTool += made.Hours[i].TotalHours;
                worst = Math.Max(worst, Math.Abs(tally.TotalHours - made.Hours[i].TotalHours));
                if (edge < grid / 2) { near++; if (off) differentNear++; }
                else { compared++; if (off) different++; }
            }
            var name = $"{day:MM-dd} 북쪽 {north}° 격자 {grid} m";
            Note(FormattableString.Invariant($"상자의 그림자 {name}: 칸 {made.Cells.Count}, 가장자리에서 먼 칸 {compared}개 가운데 다른 것 {different}, 가까운 칸 {near}개 가운데 다른 것 {differentNear}, 총 시간의 가장 큰 차이 {worst:0.###}시간, 평균 {sumOwn / made.Cells.Count:0.######} / {sumTool / made.Cells.Count:0.######}"));
            Check($"상자의 그림자를 따로 계산한 총 시간·연속 시간과 같다: {name}", compared > 50 && different == 0 && differentNear <= near / 1000 + 1 && made.Cells.Count == 4 * Half * Half / grid / grid, (compared, different, near, differentNear, worst));
            Check($"칸의 넓이를 더하면 면의 넓이: {name}", Math.Abs(made.Area - 4 * Half * Half) < 1e-6, made.Area);
        }
        await Ui(() => SunLocation.Write(doc, Seoul));

        var means = new List<(double Grid, double Mean)>();
        foreach (var grid in new[] { 4, 2, 1, .5, .25, .125 }) means.Add((grid, (await Must(doc, new(Pick(floor), grid) { Date = Winter })).Total.Mean));
        Note("수렴(바닥의 평균 시간): " + string.Join(", ", means.Select(m => FormattableString.Invariant($"{m.Grid} m {m.Mean:0.#####}"))));
        var last = means[^1].Mean;
        Check("격자를 줄이면 평균이 수렴한다", Math.Abs(means[^2].Mean - last) < .003 && Math.Abs(means[^3].Mean - last) < .01 && Math.Abs(means[0].Mean - last) > Math.Abs(means[^2].Mean - last), string.Join(" ", means));
        await Ui(() => Clear(doc));
    }

    // ── 여러 모양 ──────────────────────────────────────────────────

    private static async Task Shapes(RhinoDoc doc)
    {
        var box = await Ui(() => Box(doc));
        var noon = await Must(doc, new(Pick(box), 1) { Date = Winter, StartTime = "11:30", EndTime = "12:30" });
        double[] Wall(SunHoursResult r, Func<Point3d, bool> on, bool longest = false) => Enumerable.Range(0, r.Cells.Count)
            .Where(i => { var c = r.Cells[i].Centre + r.Origin; return on(new(c.X, c.Y, c.Z)); }).Select(i => longest ? r.Hours[i].LongestHours : r.Hours[i].TotalHours).Distinct().ToArray();
        bool North(Point3d p) => Math.Abs(p.Y - Y1) < 1e-6; bool South(Point3d p) => Math.Abs(p.Y - Y0) < 1e-6;
        Check("동지 한낮: 닫힌 입체의 북쪽 벽은 0시간, 남쪽 벽과 지붕은 전부", Wall(noon, North) is [0] && Wall(noon, South) is [1] && Wall(noon, p => p.Z > Tall - 1e-6) is [1] && Wall(noon, p => p.Z < 1e-6) is [0], string.Join(",", Wall(noon, North)) + " / " + string.Join(",", Wall(noon, South)));
        foreach (var day in new[] { Winter, new DateTime(2026, 6, 21) })
        {
            var whole = await Must(doc, new(Pick(box), 1) { Date = day });
            var suns = SunPosition.At(Seoul, whole.Time.Slots.Select(s => s.Middle));
            var tally = new SunTally(); var back = new SunTally();
            foreach (var sun in suns) { tally.Add(10, sun.IsUp && -sun.Direction.Y < 0); back.Add(10, sun.IsUp && -sun.Direction.Y > 0); }
            Check($"가려지지 않은 남쪽 벽은 해가 그 앞에 있는 동안 전부, 북쪽 벽은 그 나머지: {day:MM-dd}", Wall(whole, South) is [var s] && s == tally.TotalHours && Wall(whole, South, true) is [var sl] && sl == tally.LongestHours
                && Wall(whole, North) is [var n] && n == back.TotalHours && Wall(whole, North, true) is [var nl] && nl == back.LongestHours, (tally.TotalHours, tally.LongestHours, back.TotalHours, back.LongestHours, string.Join(",", Wall(whole, South)), string.Join(",", Wall(whole, North))));
        }

        var (floor, flipped) = await Ui(() => (Floor(doc, 10), Guid.Empty));
        var up = await Must(doc, new(Pick(floor), 1) { Date = Winter });
        flipped = await Ui(() => { doc.Objects.Delete(floor, true); return Floor(doc, 10, flip: true); });
        var down = await Must(doc, new(Pick(flipped), 1) { Date = Winter });
        double Sum(SunHoursResult r) => r.Hours.Zip(r.Cells).Sum(p => p.First.TotalHours * p.Second.Area);
        Check("뒤집힌 한 장짜리 바닥도 같은 값", down.Total == up.Total with { Areas = down.Total.Areas } && up.Total.Areas.SequenceEqual(down.Total.Areas) && Sum(up) > 0, (up.Total, down.Total));

        // 공 하나: 남중 때 볕을 받는 넓이는 반구에 가깝다. 곡면이 자기 칸의 옆 칸에 가려 얼룩지지 않는다.
        await Ui(() => Clear(doc));
        var ball = await Ui(() => doc.Objects.AddSphere(new Sphere(new Point3d(0, 0, 10), 5)));
        var round = await Must(doc, new(Pick(ball), .25) { Date = Winter, StartTime = "11:55", EndTime = "12:05" });
        var toSun = -SunPosition.At(Seoul, Winter.AddHours(12)).Direction;
        var wrong = Enumerable.Range(0, round.Cells.Count).Count(i =>
        {
            var c = round.Cells[i].Centre; var facing = (c.X * toSun.X + c.Y * toSun.Y + c.Z * toSun.Z) / c.Length;
            return Math.Abs(facing) > .05 && facing > 0 != round.Hours[i].TotalHours > 0;
        });
        Check("공은 해를 향한 반쪽만 볕을 받는다", wrong == 0 && round.Cells.Count > 1000, (wrong, round.Cells.Count));

        // 같은 바닥을 메시, 서브디, 블록, 먼 자리, 밀리미터로.
        await Ui(() => Clear(doc));
        var (own, shape) = await Ui(() => (Floor(doc), Box(doc)));
        var plain = await Must(doc, new(Pick(own), 1) { Date = Winter });
        async Task Variant(string name, Func<Guid> make, double tolerance = 0)
        {
            var id = await Ui(make);
            var made = await Must(doc, new(Pick(id), 1) { Date = Winter });
            Check($"{name}: 같은 값", Math.Abs(made.Total.Mean - plain.Total.Mean) <= tolerance + 1e-9 && Math.Abs(made.Longest.Mean - plain.Longest.Mean) <= tolerance + 1e-9 && Math.Abs(made.Area - plain.Area) < 1e-3, (made.Total, plain.Total, made.Area, made.Cells.Count));
        }
        await Variant("메시 바닥(면 하나)", () => { doc.Objects.Delete(own, true); using var m = Mesh.CreateFromPlane(Plane.WorldXY, new Interval(-Half, Half), new Interval(-Half, Half), 1, 1); return own = doc.Objects.AddMesh(m); });
        await Variant("블록 안의 바닥과 상자", () =>
        {
            var parts = new[] { doc.Objects.FindId(own).DuplicateGeometry(), doc.Objects.FindId(shape).DuplicateGeometry() };
            foreach (var p in parts) p.Translate(new Vector3d(100, 50, 0));
            doc.Objects.Delete(own, true); doc.Objects.Delete(shape, true);
            var block = doc.InstanceDefinitions.Add("시험 바닥 " + Guid.NewGuid().ToString("N")[..6], "", Point3d.Origin, new[] { parts[0] });
            var blockBox = doc.InstanceDefinitions.Add("시험 상자 " + Guid.NewGuid().ToString("N")[..6], "", Point3d.Origin, new[] { parts[1] });
            shape = doc.Objects.AddInstanceObject(blockBox, Transform.Translation(-100, -50, 0));
            return own = doc.Objects.AddInstanceObject(block, Transform.Translation(-100, -50, 0));
        });
        await Variant("원점에서 2,000 km 떨어진 자리", () =>
        {
            var far = Transform.Translation(2e6, -1e6, 30);
            shape = doc.Objects.Transform(shape, far, true);
            return own = doc.Objects.Transform(own, far, true);
        }, .02);
        await Variant("밀리미터 문서", () =>
        {
            Clear(doc);
            (own, shape) = (Floor(doc), Box(doc));
            doc.AdjustModelUnitSystem(UnitSystem.Millimeters, true);
            return own;
        });
        await Ui(() => { Clear(doc); doc.AdjustModelUnitSystem(UnitSystem.Meters, false); });
    }

    // ── 고르기와 가리는 것 ──────────────────────────────────────────

    private static async Task Choosing(RhinoDoc doc)
    {
        var (floor, box) = await Ui(() => (Floor(doc, 10), Box(doc)));
        var request = new SunHoursRequest(Pick(floor), 1) { Date = Winter };
        var first = await Must(doc, request);
        var second = await Must(doc, request);
        Check("같은 입력을 두 번 하면 같은 숫자이고, 앞선 분석의 결과는 가리지 않는다", Same(first, second) && second.LeftResults > 0 && second.LayerName == "일조 분석 2026-12-22 (2)", (first.Total, second.Total, second.LeftResults, second.LayerName));
        var results = await SunHours.RunAsync(doc, new(new(Array.Empty<string>(), new[] { first.LayerName }), 1));
        Check("분석 결과는 분석할 면이 되지 않는다", results.Status == "no_target", results);
        var alone = await Must(doc, request with { Occluders = Pick(floor) });
        Check("가리는 것을 고르면 그것과 분석할 면만 가린다", alone.Total.Min == alone.SunUpHours && alone.Occluders == 1, (alone.Total, alone.SunUpHours));
        await Ui(() => doc.Objects.Hide(box, true));
        var hidden = await Must(doc, request);
        Check("숨긴 개체는 가리지 않는다", hidden.Total.Min == hidden.SunUpHours, hidden.Total);
        await Ui(() => doc.Objects.Show(box, true));
        var line = await Ui(() => doc.Objects.AddLine(new Point3d(0, 0, 0), new Point3d(1, 1, 1)));
        var mixed = await SunHours.RunAsync(doc, request with { Targets = new(new[] { floor.ToString(), line.ToString(), Guid.NewGuid().ToString(), "아무 글" }, new[] { "없는 레이어" }) });
        Check("찾지 못한 것과 면이 없는 것은 알리고 나머지를 분석한다", mixed.Status == "ok" && mixed.Notice is { } said && said.Contains("3개") && said.Contains("면이 없는 개체 1개") && mixed.Result!.Items.Count == 1, mixed.Notice);
        foreach (var (name, status, ask) in new (string, string, SunHoursRequest)[]
                 {
                     ("고르지 않음", "no_target", new(SunPick.None, 1)), ("곡선만", "no_target", new(Pick(line), 1)), ("없는 레이어", "no_target", new(new(Array.Empty<string>(), new[] { "없음" }), 1)),
                     ("밤", "no_sun", request with { StartTime = "20:00", EndTime = "23:00" }), ("너무 잔 격자", "too_fine", request with { GridMetres = .001 }),
                 })
        {
            var before = await Ui(() => Footprint(doc));
            var answer = await SunHours.RunAsync(doc, ask);
            Check($"{name}: {status}와 할 말, 문서는 그대로", answer.Status == status && answer.Result is null && answer.Notice is { Length: > 10 } && await Ui(() => Footprint(doc)) == before, answer);
            if (status == "too_fine") Note("너무 잔 격자의 답: " + answer.Notice);
        }
        await Ui(() => Clear(doc));
    }

    // ── 문서: 되돌리기, 취소, 실패 ─────────────────────────────────────

    /// <summary>분석이 바꿀 수 있는 문서의 모든 것. 해와 표시까지.</summary>
    private static string Footprint(RhinoDoc doc)
    {
        var layers = string.Join("|", doc.Layers.Where(l => !l.IsDeleted).Select(l => l.FullPath + l.Id));
        var objects = string.Join("|", doc.Objects.GetObjectList(new ObjectEnumeratorSettings { HiddenObjects = true, LockedObjects = true, IncludeLights = true }).Select(o => o.Id).OrderBy(i => i));
        var sun = doc.RenderSettings.Sun;
        var views = string.Join("|", doc.Views.Select(v => v.ActiveViewport.Name + v.ActiveViewport.DisplayMode.Id + v.ActiveViewport.CameraLocation));
        return string.Join("\n", layers, objects, doc.Layers.CurrentLayer.Name, doc.Strings.GetValue("JOHO", "sun"), SunSite.Read(doc), sun.Enabled, sun.GetDateTime(DateTimeKind.Local), sun.Altitude.ToString("F6"), doc.EarthAnchorPoint.EarthBasepointLatitude, views, doc.RenderSettings.Skylight.Enabled);
    }

    /// <summary>두 모습에서 다른 줄.</summary>
    private static string Changed(string before, string after) => string.Join("\n", before.Split('\n').Zip(after.Split('\n')).Where(p => p.First != p.Second).Select(p => $"전: {p.First}\n후: {p.Second}"));

    private static async Task Document(RhinoDoc doc)
    {
        var (floor, _) = await Ui(() => (Floor(doc), Box(doc)));
        await Ui(() => EndHostRecord(doc));
        var before = await Ui(() => Footprint(doc));
        var request = new SunHoursRequest(Pick(floor), 1) { Date = Winter };
        var made = await Must(doc, request);
        await Ui(() =>
        {
            var record = JohoDoc.GetSunHours(doc).Single();
            var layer = doc.Layers.FindId(made.LayerId);
            var objects = doc.Objects.FindByLayer(layer);
            Check("레이어 하나에 색 메시, 범례, 제목이 있다", layer.FullPath == "일조 분석 2026-12-22" && objects.Count(o => o.Geometry is Mesh) == 2 && objects.Count(o => o.Geometry is TextEntity) >= 4, objects.Length);
            Check("개체에 사용자 문자열이 없다", objects.All(o => o.Attributes.UserStringCount == 0 && o.Geometry.UserStringCount == 0) && layer.UserStringCount == 0);
            Check("기록은 결과와 같다", SunRecords.Text(record, "id") == made.RecordId && SunRecords.Text(record, "layer_id") == made.LayerId.ToString() && (double)record["total"]!["mean"]! == Math.Round(made.Total.Mean, 3) && (int)record["cells"]! == made.Cells.Count && (string?)record["end_time"] == "24:00", record.ToJsonString());
            var mesh = (Mesh)objects.First(o => o.Geometry is Mesh m && m.Faces.Count == 2 * made.Cells.Count).Geometry;
            var (r, g, b) = SunColors.At(made.Hours[0].TotalHours / made.SunUpHours);
            Check("색은 그 칸의 값이고 면의 양쪽에 있다", mesh.VertexColors[0] is var c && (c.R, c.G, c.B) == (r, g, b) && mesh.Vertices.Count == 8 * made.Cells.Count && Math.Abs(mesh.GetBoundingBox(true).Max.Z + mesh.GetBoundingBox(true).Min.Z) < 1e-9 && mesh.GetBoundingBox(true).Max.Z is > 0 and < .05, (c, r, g, b));
            foreach (var text in objects.Select(o => o.Geometry).OfType<TextEntity>()) if (text.PlainText.Contains('\n')) Check("제목에 날짜, 범위, 간격, 격자, 위치", new[] { "2026-12-22", "00:00–24:00", "10분", "1 m", "37.5665" }.All(text.PlainText.Contains), text.PlainText);
        });
        var after = await Ui(() => Footprint(doc));
        await Ui(() => { doc.Undo(); EndHostRecord(doc); });
        Check("되돌리기 한 번이면 레이어, 개체, 기록이 모두 사라지고 나머지는 그대로다", await Ui(() => Footprint(doc)) == before, await Ui(() => Footprint(doc)));
        await Ui(() => { doc.Redo(); EndHostRecord(doc); });
        Check("다시 하면 모두 돌아온다", await Ui(() => Footprint(doc)) == after, await Ui(() => Footprint(doc)));
        await Ui(() => { doc.Undo(); EndHostRecord(doc); });

        // 취소: 계산하는 동안, 그리고 만들기 직전.
        foreach (var wait in new[] { 0, 30, 150, 400 })
        {
            var task = SunHours.RunAsync(doc, request with { GridMetres = .05, StepMinutes = 1 });
            await Task.Delay(wait);
            SunHours.Current?.Cancel();
            var stopped = await task;
            Check($"취소하면({wait} ms 뒤) cancelled이고 문서는 그대로다", stopped.Status == "cancelled" && await Ui(() => Footprint(doc)) == before && SunHours.Current is null, stopped.Status);
        }
        using (var token = new CancellationTokenSource())
        {
            token.Cancel();
            Check("이미 끊긴 부탁도 cancelled", (await SunHours.RunAsync(doc, request, token.Token)).Status == "cancelled" && await Ui(() => Footprint(doc)) == before);
        }
        // 실패: 만들던 가운데.
        await Ui(() => SunHours.BeforeRecordForTest = () => throw new InvalidOperationException("시험"));
        var failed = await SunHours.RunAsync(doc, request);
        await Ui(() => SunHours.BeforeRecordForTest = null);
        Check("만들다가 실패하면 failed이고 문서는 그대로다", failed.Status == "failed" && failed.Notice!.Contains("시험") && await Ui(() => Footprint(doc)) == before, (failed, await Ui(() => Footprint(doc))));

        // 한 번에 하나.
        var slow = SunHours.RunAsync(doc, request with { GridMetres = .05, StepMinutes = 1 });
        await Task.Delay(50);
        var refused = await SunHours.RunAsync(doc, request);
        SunHours.Current?.Cancel();
        await slow;
        Check("하는 동안 다른 분석은 busy", refused.Status == "busy", refused);

        // 패널의 임시 적용을 켜 둔 채: 결과가 되돌리기에 들고, 표시는 돌아온다.
        var held = "";
        await Ui(() => SunService.HoldStyle(doc, SunService.Defaults(doc), Winter.AddHours(12)));
        await Must(doc, request);
        held = "만든 뒤\n" + Changed(before, await Ui(() => Footprint(doc)));
        Check("뷰에 임시 적용 중이면 풀고 만든다", !await Ui(() => SunService.StyleHeldBy(doc)));
        await Ui(() => { doc.Undo(); EndHostRecord(doc); });
        Check("그 뒤에도 되돌리기 한 번에 사라진다", await Ui(() => Footprint(doc)) == before, held + "\n되돌린 뒤\n" + Changed(before, await Ui(() => Footprint(doc))));

        await Ui(() => SunLocation.Write(doc, Seoul with { Latitude = 0, Longitude = 0 }));
        var nowhere = await SunHours.RunAsync(doc, request);
        Check("위치가 없으면 no_location", nowhere.Status == "no_location" && await Ui(() => JohoDoc.GetSunHours(doc).Count) == 0, nowhere);
        await Ui(() => { SunLocation.Write(doc, Seoul); Clear(doc); });
    }

    // ── 패널 ─────────────────────────────────────────────────────

    private static T Part<T>(object owner, string name) => (T)owner.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(owner)!;

    private static async Task PanelRun(RhinoDoc doc)
    {
        var (floor, box) = await Ui(() => (Floor(doc), Box(doc)));
        var (panel, form) = await Ui(() =>
        {
            var made = new SunPanel(doc.RuntimeSerialNumber, remember: false);
            var window = new Eto.Forms.Form { Title = "JOHO 해 시험", ClientSize = new(720, 900), Content = made };
            window.Show();
            return (made, window);
        });
        try
        {
            var section = await Ui(() => Part<HoursSection>(panel, "hours"));
            await Ui(() =>
            {
                var button = Part<Eto.Forms.Button>(section, "analyse");
                Check("격자와 면을 정하기 전에는 시작할 수 없다", !button.Enabled);
                section.SetTargets(Pick(floor));
                Part<Eto.Forms.TextBox>(section, "grid").Text = "0.5";
            });
            for (var i = 0; i < 100 && !await Ui(() => Part<Eto.Forms.Label>(section, "estimate").Text.Contains("약")); i++) await Task.Delay(50);
            Check("계산하기 전에 넓이와 칸 수를 어림해 보인다", await Ui(() => Part<Eto.Forms.Label>(section, "estimate").Text.Contains("2,304.0 m² · 약 9,216칸") && Part<Eto.Forms.Button>(section, "analyse").Enabled), await Ui(() => Part<Eto.Forms.Label>(section, "estimate").Text));
            Check("범위의 처음 값은 그 날 하루", await Ui(() => Part<Eto.Forms.Label>(section, "rangeText").Text == "00:00부터 24:00까지 24시간 · 144시각"), await Ui(() => Part<Eto.Forms.Label>(section, "rangeText").Text));

            // MCP로 한 것: 같은 값을 인자로. 날짜와 범위와 간격은 비운다.
            // 진짜 부름처럼 JSON 글을 거친 인자로.
            async Task<JsonObject> Mcp(JsonObject args) => (JsonObject)(await Joho.Mcp.McpHost.Registry.CallAsync("joho_sun_hours", (JsonObject)JsonNode.Parse(args.ToJsonString())!))!;
            var asked = await Mcp(new() { ["objects"] = new JsonArray(floor.ToString()), ["grid_m"] = .5, ["document_id"] = doc.RuntimeSerialNumber });
            var request = await Ui(section.Request);
            await (await Ui(section.AnalyseAsync));
            var record = await Ui(() => JohoDoc.GetSunHours(doc)[^1]);
            static string Plain(JsonNode? node, params string[] without) { var copy = (JsonObject)node!.DeepClone(); foreach (var key in without) copy.Remove(key); return copy.ToJsonString(); }
            var first = await Ui(() => JohoDoc.GetSunHours(doc)[0]);
            string[] own = { "id", "created_at", "layer", "layer_id" };
            Check("패널로 한 것과 MCP로 한 것의 기록이 같다", await Ui(() => JohoDoc.GetSunHours(doc).Count) == 2 && Plain(record, own) == Plain(first, own), (Plain(record, own), Plain(first, own)));
            Check("패널이 결과를 보인다", await Ui(() => Part<Eto.Forms.Label>(section, "status").Text.StartsWith("완료: 레이어 ‘일조 분석", StringComparison.Ordinal) && Part<Eto.Forms.Panel>(section, "figures") is { Visible: true } t && t.Children.OfType<Eto.Forms.Label>().Select(l => l.Text).ToArray() is var said && said.Contains("평균") && said.Contains(asked["total"]!["mean"]!.GetValue<double>().ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)) && !Part<Eto.Forms.Button>(section, "cancel").Enabled), await Ui(() => Part<Eto.Forms.Label>(section, "status").Text));
            var again = SunTools.Hours(request, await SunHours.RunAsync(doc, request));
            string[] mine = { "layer", "analysis_id", "seconds", "occluders" };
            Check("같은 부탁의 결과 전체가 같다", asked["status"]!.ToString() == "ok" && Plain(again, mine) == Plain(asked, mine), Plain(again, mine));

            // 패널에서 취소.
            var before = await Ui(() => Footprint(doc));
            await Ui(() => { Part<Eto.Forms.TextBox>(section, "grid").Text = "0.05"; Part<Eto.Forms.NumericStepper>(section, "step").Value = 1; });
            var running = await Ui(section.AnalyseAsync);
            await Task.Delay(100);
            await Ui(() =>
            {
                Check("하는 동안 진행이 보이고 취소할 수 있다", Part<Eto.Forms.Button>(section, "cancel").Enabled && Part<Eto.Forms.ProgressBar>(section, "progress").Visible && !Part<Eto.Forms.Button>(section, "analyse").Enabled, Part<Eto.Forms.Label>(section, "status").Text);
                SunHours.Current?.Cancel();
            });
            await running;
            Check("패널에서 취소하면 문서가 그대로다", await Ui(() => Footprint(doc)) == before && await Ui(() => Part<Eto.Forms.Label>(section, "status").Text.Contains("취소")), await Ui(() => Part<Eto.Forms.Label>(section, "status").Text));
        }
        finally { await Ui(() => { form.Close(); form.Dispose(); }); }
        await Ui(() => Clear(doc));
    }

    // ── 속도 ─────────────────────────────────────────────────────

    private static async Task Speed(RhinoDoc doc)
    {
        // 가리는 것이 많은 때: 상자 400개.
        var floor = await Ui(() =>
        {
            for (var i = 0; i < 400; i++) doc.Objects.AddBrep(new Box(Plane.WorldXY, new Interval(i % 20 * 5 - 50, i % 20 * 5 - 47), new Interval(i / 20 * 5 - 50, i / 20 * 5 - 47), new Interval(0, 3 + i % 7 * 3)).ToBrep());
            return Floor(doc, 50);
        });
        foreach (var (grid, step) in new[] { (1.0, 10), (.5, 10), (.25, 10), (.3, 10), (.1, 10), (1.0, 1) })
        {
            var peak = Process.GetCurrentProcess().WorkingSet64;
            var task = Task.Run(() => SunHours.RunAsync(doc, new(Pick(floor), grid) { Date = Winter, StepMinutes = step }));
            // 어느 단계에서 시간이 가는지 본다.
            var (watch, stages, seen) = (Stopwatch.StartNew(), new List<string>(), "");
            var from = 0.0;
            while (!task.IsCompleted)
            {
                var now = SunHours.Current?.Stage ?? "";
                if (now != seen && now != "") { if (seen != "") stages.Add(FormattableString.Invariant($"{seen} {watch.Elapsed.TotalSeconds - from:0.00}")); (seen, from) = (now, watch.Elapsed.TotalSeconds); }
                await Task.Delay(5);
            }
            stages.Add(FormattableString.Invariant($"{seen} {watch.Elapsed.TotalSeconds - from:0.00}"));
            var answer = await task;
            if (answer.Result is not { } made) { Note($"속도: 격자 {grid} m: {answer.Status} {answer.Notice}"); Check($"격자 {grid} m로 끝난다", false, answer); continue; }
            Note(FormattableString.Invariant($"속도: 상자 400개, {made.Cells.Count:N0}칸 × {made.Time.Slots.Count}시각(해가 뜬 {made.SunUpHours * 60 / step:0}): 모두 {made.Seconds:0.00}초, 메모리 {(Process.GetCurrentProcess().WorkingSet64 - peak) / 1048576.0:0} MB 늘어남 [{string.Join(" | ", stages)}]"));
            Check($"칸의 수는 넓이 ÷ 격자²: {grid} m", made.Cells.Count is var n && (100 / grid % 1 < 1e-6 ? n == Math.Round(1e4 / grid / grid) : n >= 1e4 / grid / grid && n < 1.02e4 / grid / grid), made.Cells.Count);
            if (grid == 1 && step == 10) Check("1만 칸 × 144시각이 10초 안", made.Cells.Count == 10000 && made.Seconds < 10, made.Seconds);
            await Ui(() => { foreach (var r in JohoDoc.GetSunHours(doc)) { if (SunModel.Layer(doc, r) is { } layer) doc.Layers.Purge(layer.Index, true); JohoDoc.SetSunHours(doc, SunRecords.Text(r, "id")!, null); } doc.ClearUndoRecords(true); });
            GC.Collect();
        }
        await Ui(() => Clear(doc));
    }
}
