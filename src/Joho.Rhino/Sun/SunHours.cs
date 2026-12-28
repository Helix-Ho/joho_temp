using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Joho.Data;
using Joho.Mcp;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace Joho.Sun;

/// <summary>일조 시간 분석의 부탁. 패널과 MCP가 함께 쓴다.</summary>
/// <param name="GridMetres">격자 크기(m). 칸의 모서리가 이보다 길지 않다.</param>
public sealed record SunHoursRequest(SunPick Targets, double GridMetres)
{
    /// <summary>비우면 문서의 해 설정의 날짜.</summary>
    public DateTime? Date { get; init; }
    public string StartTime { get; init; } = SunHoursTime.WholeDayStart;
    public string EndTime { get; init; } = SunHoursTime.WholeDayEnd;
    public int StepMinutes { get; init; } = 10;
    /// <summary>색을 가장 긴 연속 시간으로 칠한다. 아니면 총 시간.</summary>
    public bool ColorByLongest { get; init; }
    /// <summary>가리는 것. 비우면 보이는 모든 개체. 고르면 그것과 분석할 면의 개체.</summary>
    public SunPick Occluders { get; init; } = SunPick.None;

    public SunHoursTime Time(DateTime sunDate) => SunHoursTime.Build(Date ?? sunDate, StartTime, EndTime, StepMinutes);

    /// <summary>잘못 준 값이면 ArgumentException.</summary>
    public void Validate()
    {
        if (!(GridMetres > 0) || !double.IsFinite(GridMetres)) throw new ArgumentException("격자 크기(grid_m)는 0보다 큰 미터 값입니다.");
        Time(DateTime.Today);
    }
}

/// <summary>개체 하나의 요약.</summary>
public sealed record SunHoursItem(Guid Id, string Name, string Layer, int Cells, double Area, SunFigures? Total, SunFigures? Longest);

/// <summary>분석 하나의 결과. 넓이는 제곱미터, 칸의 점은 모델 좌표에서 Origin을 뺀 것이다.</summary>
public sealed record SunHoursResult(SunHoursTime Time, SunSite Site, double SunUpHours, IReadOnlyList<SunCell> Cells, SunTally[] Hours, V3 Origin,
    double Area, SunFigures Total, SunFigures Longest, IReadOnlyList<SunHoursItem> Items, int Occluders, int Triangles, int LeftResults, int LeftWithoutFaces, int LeftFailed)
{
    public string LayerName { get; init; } = "";
    public Guid LayerId { get; init; }
    public string RecordId { get; init; } = "";
    public double Seconds { get; init; }
}

/// <summary>status: ok, no_location, no_target, no_sun, too_fine, busy, cancelled, failed. ok가 아니면 문서에 아무것도 만들지 않았다.</summary>
public sealed record SunHoursAnswer(string Status, SunHoursResult? Result, string? Notice);

/// <summary>하고 있는 분석.</summary>
public sealed class SunHoursRun
{
    internal readonly CancellationTokenSource Stop = new();
    private volatile string stage = "모델을 읽고 있습니다…";
    private double part;

    internal SunHoursRun(uint document) => Document = document;

    public uint Document { get; }
    public string Stage { get => stage; internal set { stage = value; Part = 0; } }
    /// <summary>지금 단계에서 끝난 비율(0~1).</summary>
    public double Part { get => Volatile.Read(ref part); internal set => Volatile.Write(ref part, value); }

    public void Cancel() { try { Stop.Cancel(); } catch (ObjectDisposedException) { } }
}

/// <summary>
/// 일조 시간 분석: 고른 면 위의 점마다, 그 날 그 시간대에 해가 보인 시간. 패널과 MCP가 함께 쓴다.
/// 모델을 UI 스레드에서 한 번 읽고, 뒤에서 계산하고, UI 스레드에서 한 번에 만든다. 해 설정, 조명, 표시는 건드리지 않는다. 한 번에 하나만 한다.
/// </summary>
public static class SunHours
{
    /// <summary>광선이 시작하는 거리(m). 점에서 해 쪽으로 이만큼 안에 있는 것은 가리지 않는다(바로 겹쳐 놓인 면).</summary>
    private const double RayStart = 0.001;
    /// <summary>색 메시를 띄우는 거리(격자 크기에 대한 비). 칸은 평평해서 가운데가 곡면 안으로 들어간다: 이만큼이면 반지름이 격자의 여섯 배 남짓인 곡면까지 원래 면이 비치지 않는다.</summary>
    private const double Lift = 0.04;

    private static SunHoursRun? current;

    /// <summary>시험에서만 쓴다: 개체를 만든 뒤, 기록을 적기 전에 부른다(만들다가 실패한 때를 본다).</summary>
    internal static Action? BeforeRecordForTest;

    /// <summary>하고 있는 분석. 없으면 null.</summary>
    public static SunHoursRun? Current => Volatile.Read(ref current);

    /// <summary>아무 스레드에서나 부른다. 잘못 준 값이면 ArgumentException이고, 그 밖의 것은 모두 상태와 알림이다.</summary>
    public static async Task<SunHoursAnswer> RunAsync(RhinoDoc doc, SunHoursRequest request, CancellationToken cancel = default)
    {
        request.Validate();
        var run = new SunHoursRun(doc.RuntimeSerialNumber);
        if (Interlocked.CompareExchange(ref current, run, null) is not null) return new("busy", null, "다른 일조 분석을 하는 중입니다. 끝난 뒤에 다시 하세요.");
        try
        {
            using var link = cancel.Register(run.Cancel);
            using var awake = new AwakeScope("JOHO 일조 시간 분석");
            var stop = run.Stop.Token;
            var watch = Stopwatch.StartNew();
            var (input, refused) = await RhinoDispatch.InvokeAsync(() => Read(doc, request)).ConfigureAwait(false);
            if (input is null) return refused!;
            var (output, none) = await Task.Run(() => Compute(input, run, stop), stop).ConfigureAwait(false);
            if (output is null) return none!;
            using (output)
                while (true)
                {
                    var made = await RhinoDispatch.InvokeAsync(() =>
                    {
                        stop.ThrowIfCancellationRequested();
                        if (RhinoDoc.FromRuntimeSerialNumber(run.Document) is not { } open) return new SunHoursAnswer("failed", null, "계산하는 동안 문서가 닫혔습니다.");
                        if (open.ModelUnitSystem != input.Units) return new SunHoursAnswer("failed", null, "계산하는 동안 문서의 단위가 바뀌었습니다. 다시 하세요.");
                        // 명령이 도는 중이거나 그림·영상을 만드는 중이면 문서를 고치지 않고 기다린다.
                        if (open.InCommand(false) > 0 || SunService.Busy) return null;
                        run.Stage = "문서에 만들고 있습니다…";
                        return new SunHoursAnswer("ok", Create(open, output, request, watch), output.Notice);
                    }).ConfigureAwait(false);
                    if (made is not null) return made;
                    run.Stage = "진행 중인 Rhino 명령이나 영상이 끝나면 만듭니다…";
                    await Task.Delay(500, stop).ConfigureAwait(false);
                }
        }
        catch (OperationCanceledException) { return new("cancelled", null, "일조 분석을 취소했습니다. 문서에 만든 것은 없습니다."); }
        catch (OutOfMemoryException) { return new("too_fine", null, "메모리가 모자랍니다. 격자를 키우거나 면을 나누어 하세요."); }
        catch (Exception error) { return new("failed", null, "일조 분석을 마치지 못했습니다. " + error.Message); }
        finally
        {
            Volatile.Write(ref current, null);
            run.Stop.Dispose();
        }
    }

    /// <summary>고른 면의 개체 수와 넓이(제곱미터). 패널이 칸의 수를 어림하는 데 쓴다. UI 스레드에서 부르고, 넓이는 뒤에서 잰다.</summary>
    public static async Task<(int Objects, double Area)> MeasureAsync(RhinoDoc doc, SunPick targets)
    {
        var model = new SunModel(doc);
        var pieces = model.Find(targets, new()).Select(model.Pieces).Where(p => p.Count > 0).ToList();
        var metres = RhinoMath.MetersPerUnit(doc.ModelUnitSystem);
        using var meshing = doc.GetMeshingParameters(doc.MeshingParameterStyle);
        return (pieces.Count, await Task.Run(() => pieces.SelectMany(p => p).Sum(p => SunMeshes.Of(p, meshing, Transform.Identity).Sum(SunMeshes.Area)) * metres * metres));
    }

    // ── 읽기(UI 스레드) ─────────────────────────────────────────────

    private sealed record Target(Guid Id, string Name, string Layer, List<SunPiece> Pieces);

    private sealed record Input(SunHoursRequest Request, SunHoursTime Time, SunSite Site, UnitSystem Units, double Metres, MeshingParameters Meshing,
        List<Target> Targets, List<List<SunPiece>> Occluders, V3 Origin, int LeftResults, int LeftWithoutFaces, List<string> Notices);

    private static (Input?, SunHoursAnswer?) Read(RhinoDoc doc, SunHoursRequest request)
    {
        if (SunService.LocationProblem(doc) is { } nowhere) return (null, new("no_location", null, nowhere));
        if (doc.ModelUnitSystem is UnitSystem.None or UnitSystem.Unset or UnitSystem.CustomUnits) return (null, new("failed", null, "문서의 길이 단위를 정한 뒤에 하세요."));
        if (request.Targets.IsEmpty) return (null, new("no_target", null, "분석할 면을 고르지 않았습니다. 개체나 레이어를 주세요."));
        var model = new SunModel(doc);
        var missing = new List<string>();
        var chosen = model.Find(request.Targets, missing);
        var targets = chosen.Select(o => new Target(o.Id, o.Attributes.Name ?? "", doc.Layers[o.Attributes.LayerIndex].FullPath, model.Pieces(o))).ToList();
        var faceless = targets.RemoveAll(t => t.Pieces.Count == 0);
        var ids = targets.Select(t => t.Id).ToHashSet();
        var others = request.Occluders.IsEmpty ? model.All : model.Find(request.Occluders, missing);
        var notices = new List<string>();
        if (missing.Count > 0) notices.Add($"찾지 못했거나 보이지 않는 것 {missing.Count}개: {string.Join(", ", missing.Take(5))}{(missing.Count > 5 ? " …" : "")}.");
        if (faceless > 0) notices.Add($"고른 것 가운데 면이 없는 개체 {faceless}개는 분석하지 않았습니다.");
        if (targets.Count == 0) return (null, new("no_target", null, string.Join(" ", notices.Prepend("분석할 면이 없습니다. 보이는 개체 가운데 면이 있는 것을 고르세요."))));
        var occluders = others.Where(o => !ids.Contains(o.Id)).Select(model.Pieces).ToList();
        var without = occluders.RemoveAll(p => p.Count == 0);
        var box = BoundingBox.Empty;
        foreach (var piece in targets.SelectMany(t => t.Pieces))
        {
            var own = piece.Geometry.GetBoundingBox(false);
            box.Union(new BoundingBox(own.GetCorners(), piece.Place));
        }
        var clock = doc.RenderSettings.Sun.GetDateTime(DateTimeKind.Local);
        return (new(request, request.Time(clock.Date), SunSite.Read(doc), doc.ModelUnitSystem, RhinoMath.MetersPerUnit(doc.ModelUnitSystem),
            doc.GetMeshingParameters(doc.MeshingParameterStyle), targets, occluders, new(box.Center.X, box.Center.Y, box.Center.Z), model.Results, without, notices), null);
    }

    // ── 계산(뒤에서) ────────────────────────────────────────────────

    private sealed record Output(SunHoursResult Result, List<(Mesh Mesh, string Name)> Colored, string? Notice) : IDisposable
    {
        public void Dispose() { foreach (var (mesh, _) in Colored) mesh.Dispose(); }
    }

    private static (Output?, SunHoursAnswer?) Compute(Input input, SunHoursRun run, CancellationToken cancel)
    {
        var (request, time) = (input.Request, input.Time);
        var suns = SunPosition.At(input.Site, time.Slots.Select(s => s.Middle));
        var moments = suns.Zip(time.Slots, (sun, slot) => new SunHoursCount.Moment(slot.Minutes, sun.IsUp ? new V3(-sun.Direction.X, -sun.Direction.Y, -sun.Direction.Z) : null)).ToArray();
        var up = moments.Where(m => m.ToSun is not null).Sum(m => m.Minutes) / 60.0;
        if (up == 0) return (null, new("no_sun", null, $"{time.DateText} {time.StartText}부터 {time.EndText}까지 해가 지평선 위에 있는 때가 없습니다. 만든 것은 없습니다."));

        var move = Transform.Translation(-input.Origin.X, -input.Origin.Y, -input.Origin.Z);
        var grid = request.GridMetres / input.Metres;
        var square = input.Metres * input.Metres;
        var notices = new List<string>(input.Notices);

        run.Stage = "분석할 면을 칸으로 나누고 있습니다…";
        var areas = new Dictionary<SunPiece, double>(ReferenceEqualityComparer.Instance);
        foreach (var piece in input.Targets.SelectMany(t => t.Pieces))
        {
            cancel.ThrowIfCancellationRequested();
            areas[piece] = SunMeshes.Of(piece, input.Meshing, move).Sum(SunMeshes.Area);
        }
        var rough = areas.Values.Sum();
        var triangles = new SunTriangles();
        var cells = new SunCells(grid);
        SunHoursAnswer TooFine() => new("too_fine", null, FormattableString.Invariant($"격자 {request.GridMetres} m로는 칸이 한 번에 다룰 수 있는 {SunCells.Limit:N0}개를 넘습니다(면의 넓이 {rough * square:N0} m²). ") +
            FormattableString.Invariant($"격자를 {Math.Max(SunCells.CoarserGrid(rough * square), request.GridMetres * 1.5):0.######} m로 키우면 됩니다. 아니면 면을 나누어 하세요."));
        if (rough / (grid * grid) > SunCells.Limit) return (null, TooFine());
        var failedTargets = 0;
        for (var i = 0; i < input.Targets.Count; i++)
        {
            var before = cells.All.Count;
            foreach (var piece in input.Targets[i].Pieces)
            {
                cancel.ThrowIfCancellationRequested();
                using var parameters = SunMeshes.Grid(grid, areas[piece]);
                try { foreach (var (points, faces) in SunMeshes.Of(piece, parameters, move)) cells.Add(points, faces, i, triangles); }
                catch (TooManyCellsException) { return (null, TooFine()); }
            }
            if (cells.All.Count == before) failedTargets++;
            run.Part = (i + 1.0) / input.Targets.Count;
        }
        if (failedTargets > 0) notices.Add($"메시를 만들지 못한 개체 {failedTargets}개는 분석하지 않았습니다.");
        if (cells.All.Count == 0) return (null, new("no_target", null, string.Join(" ", notices.Prepend("분석할 칸을 만들지 못했습니다."))));

        run.Stage = "가리는 것을 메시로 바꾸고 있습니다…";
        var (occluders, failed) = (input.Targets.Count - failedTargets, 0);
        for (var i = 0; i < input.Occluders.Count; i++)
        {
            var before = triangles.Count;
            foreach (var piece in input.Occluders[i])
            {
                cancel.ThrowIfCancellationRequested();
                foreach (var (points, faces) in SunMeshes.Of(piece, input.Meshing, move)) triangles.Add(points, faces);
            }
            if (triangles.Count == before) failed++; else occluders++;
            run.Part = (i + 1.0) / input.Occluders.Count;
        }
        if (failed > 0) notices.Add($"메시를 만들지 못한 개체 {failed}개는 가리는 것에서 빠졌습니다.");
        var shade = new SunShade(triangles, cancel);

        run.Stage = FormattableString.Invariant($"{cells.All.Count:N0}칸 × {moments.Count(m => m.ToSun is not null)}시각을 계산하고 있습니다…");
        var hours = SunHoursCount.Run(cells.All, shade, moments, RayStart / input.Metres, part => run.Part = part, cancel);

        run.Stage = "결과를 정리하고 있습니다…";
        SunFigures Figures(IEnumerable<int> which, bool longest) => SunFigures.Of(which.Select(i => (longest ? hours[i].LongestHours : hours[i].TotalHours, cells.All[i].Area * square)), up);
        var everything = Enumerable.Range(0, hours.Length).ToArray();
        // 칸은 개체의 차례대로 이어져 있다.
        var byItem = everything.GroupBy(i => cells.All[i].Item).ToDictionary(g => g.Key, g => g.ToArray());
        var items = input.Targets.Select((t, i) => byItem.TryGetValue(i, out var own)
            ? new SunHoursItem(t.Id, t.Name, t.Layer, own.Length, own.Sum(c => cells.All[c].Area) * square, Figures(own, false), Figures(own, true))
            : new SunHoursItem(t.Id, t.Name, t.Layer, 0, 0, null, null)).ToArray();
        var result = new SunHoursResult(time, input.Site, up, cells.All, hours, input.Origin, items.Sum(i => i.Area), Figures(everything, false), Figures(everything, true), items,
            occluders, triangles.Count, input.LeftResults, input.LeftWithoutFaces, failed);
        var colored = new List<(Mesh, string)>();
        foreach (var (item, own) in byItem.OrderBy(p => p.Key))
        {
            cancel.ThrowIfCancellationRequested();
            colored.Add((Colored(result, own, request.ColorByLongest, grid * Lift), input.Targets[item].Name));
        }
        return (new(result, colored, notices.Count > 0 ? string.Join(" ", notices) : null), null);
    }

    /// <summary>
    /// 칸마다 한 색인 메시. 면의 앞뒤를 짐작하지 않으므로 면의 양쪽에 한 장씩 띄운다(뒤집힌 면도, 아래에서 보아도 색이 보인다).
    /// </summary>
    private static Mesh Colored(SunHoursResult result, int[] own, bool longest, double lift)
    {
        var points = new List<Point3d>(own.Length * 8);
        var faces = new List<MeshFace>(own.Length * 2);
        var colors = new List<System.Drawing.Color>(own.Length * 8);
        var origin = result.Origin;
        foreach (var i in own)
        {
            var cell = result.Cells[i];
            var (r, g, b) = SunColors.At((longest ? result.Hours[i].LongestHours : result.Hours[i].TotalHours) / result.SunUpHours);
            var color = System.Drawing.Color.FromArgb(r, g, b);
            var normal = cell.IsTriangle ? V3.Cross(cell.B - cell.A, cell.C - cell.A) : V3.Cross(cell.C - cell.A, cell.D - cell.B);
            normal *= lift / Math.Max(normal.Length, double.Epsilon);
            foreach (var side in new[] { 1, -1 })
            {
                var at = points.Count;
                var up = origin + normal * side;
                foreach (var p in cell.IsTriangle ? new[] { cell.A, cell.B, cell.C } : new[] { cell.A, cell.B, cell.C, cell.D })
                {
                    points.Add(new(p.X + up.X, p.Y + up.Y, p.Z + up.Z));
                    colors.Add(color);
                }
                faces.Add((cell.IsTriangle, side > 0) switch
                {
                    (true, true) => new(at, at + 1, at + 2), (true, false) => new(at + 2, at + 1, at),
                    (false, true) => new(at, at + 1, at + 2, at + 3), (false, false) => new(at + 3, at + 2, at + 1, at),
                });
            }
        }
        var mesh = new Mesh();
        // 원점에서 먼 모델에서도 칸의 모양과 띄운 거리가 남게 한다.
        mesh.Vertices.UseDoublePrecisionVertices = true;
        mesh.Vertices.AddVertices(points);
        mesh.Faces.AddFaces(faces);
        mesh.VertexColors.SetColors(colors.ToArray());
        mesh.Normals.ComputeNormals();
        return mesh;
    }

    // ── 만들기(UI 스레드, 되돌리기 한 번) ──────────────────────────────

    private static SunHoursResult Create(RhinoDoc doc, Output output, SunHoursRequest request, Stopwatch watch)
    {
        // 패널의 미리보기가 빌린 표시를 먼저 돌려놓는다. 빌린 동안의 변경은 되돌리기에 들지 않는다.
        SunService.StopPreview();
        SunService.ReleaseStyle();
        var result = output.Result;
        var name = FreeName(doc, "일조 분석 " + result.Time.DateText);
        var added = new List<Guid>();
        var index = -1;
        var undo = doc.BeginUndoRecord("JOHO 일조 분석");
        try
        {
            // 글자의 색은 레이어의 색이다. 어두운 뷰와 흰 뷰(Rendered) 양쪽에서 읽히는 회색.
            using (var layer = new Layer { Name = name, Color = System.Drawing.Color.FromArgb(118, 118, 118) }) index = doc.Layers.Add(layer);
            if (index < 0) throw new InvalidOperationException("레이어를 만들 수 없습니다.");
            void Keep(Guid id) { if (id == Guid.Empty) throw new InvalidOperationException("개체를 만들 수 없습니다."); added.Add(id); }
            using var shown = SunLegend.ColorMode();
            foreach (var (mesh, title) in output.Colored)
            {
                using var attributes = new ObjectAttributes { LayerIndex = index, Name = title };
                attributes.SetDisplayModeOverride(shown);
                Keep(doc.Objects.AddMesh(mesh, attributes));
            }
            foreach (var id in SunLegend.Add(doc, result, request, index)) Keep(id);
            var id8 = doc.Layers[index].Id;
            var record = SunRecords.Create(name, id8, SunRecords.Conditions(result.Time, request.GridMetres, request.ColorByLongest), SunTools.Location(result.Site), result.SunUpHours,
                result.Items.Count(i => i.Cells > 0), result.Cells.Count, result.Area, result.Total, result.Longest, DateTimeOffset.Now);
            var key = SunRecords.Text(record, "id")!;
            BeforeRecordForTest?.Invoke();
            JohoDoc.SetSunHours(doc, key, record);
            return result with { LayerName = name, LayerId = id8, RecordId = key, Seconds = watch.Elapsed.TotalSeconds };
        }
        catch
        {
            foreach (var id in added) doc.Objects.Delete(id, true);
            if (index >= 0) doc.Layers.Delete(index, true);
            throw;
        }
        finally
        {
            if (undo != 0) doc.EndUndoRecord(undo);
            doc.Views.Redraw();
        }
    }

    /// <summary>같은 이름의 레이어가 있으면 번호를 붙인다: "일조 분석 2026-12-22", "일조 분석 2026-12-22 (2)", ….</summary>
    private static string FreeName(RhinoDoc doc, string name)
    {
        var taken = doc.Layers.Where(l => !l.IsDeleted && l.ParentLayerId == Guid.Empty).Select(l => l.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains(name)) return name;
        for (var number = 2; ; number++)
            if (!taken.Contains($"{name} ({number})")) return $"{name} ({number})";
    }
}

/// <summary>
/// 범례와 제목: 색 막대 메시와 글자. 분석한 면의 상자 오른쪽(+X)에 평면으로 놓는다. 높이는 가장 낮은 높이에서 글자 높이의 반만큼 위다:
/// 그 높이에 바닥이 이어져 있으면 같은 높이의 범례가 바닥과 겹쳐 깨져 보인다(시험 루프 T1).
/// </summary>
internal static class SunLegend
{
    /// <summary>
    /// 색 메시가 보이는 방식: 뷰의 표시 모드와 상관없이 Rendered로 그린다(이 개체들의 속성일 뿐이고, 뷰와 표시 모드의 설정은 그대로다).
    /// 그러지 않으면 Wireframe에서는 색이 없고, Shaded에서는 칸마다의 메시 선이 색을 덮는다.
    /// </summary>
    public static Rhino.Display.DisplayModeDescription ColorMode() => Rhino.Display.DisplayModeDescription.GetDisplayMode(Rhino.Display.DisplayModeDescription.RenderedId);

    public static IEnumerable<Guid> Add(RhinoDoc doc, SunHoursResult result, SunHoursRequest request, int layer)
    {
        var (min, max) = (new V3(double.MaxValue, double.MaxValue, double.MaxValue), new V3(double.MinValue, double.MinValue, double.MinValue));
        foreach (var cell in result.Cells)
            foreach (var p in new[] { cell.A, cell.B, cell.C, cell.D })
            {
                min = new(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
                max = new(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
            }
        (min, max) = (min + result.Origin, max + result.Origin);
        var size = Math.Max(max.X - min.X, Math.Max(max.Y - min.Y, max.Z - min.Z));
        double tall = size * .5, wide = tall * .08, text = tall / 22;
        double x = max.X + size * .06, y = min.Y, z = min.Z + text * .5;
        var top = result.SunUpHours;

        using var bar = new Mesh();
        bar.Vertices.UseDoublePrecisionVertices = true;
        const int parts = 48;
        var colors = new List<System.Drawing.Color>();
        for (var i = 0; i <= parts; i++)
        {
            var (r, g, b) = SunColors.At((double)i / parts);
            foreach (var side in new[] { x, x + wide }) { bar.Vertices.Add(side, y + tall * i / parts, z); colors.Add(System.Drawing.Color.FromArgb(r, g, b)); }
            if (i > 0) bar.Faces.AddFace(2 * i - 2, 2 * i - 1, 2 * i + 1, 2 * i);
        }
        bar.VertexColors.SetColors(colors.ToArray());
        bar.Normals.ComputeNormals();
        using var attributes = new ObjectAttributes { LayerIndex = layer, Name = "범례" };
        using (var shown = ColorMode())
        using (var colored = attributes.Duplicate())
        {
            colored.SetDisplayModeOverride(shown);
            yield return doc.Objects.AddMesh(bar, colored);
        }

        foreach (var hours in SunColors.Ticks(top))
            yield return Write(doc, SunColors.Number(hours), new(x + wide * 1.5, y + tall * hours / top, z), text, TextJustification.MiddleLeft, attributes);
        yield return Write(doc, Title(result, request), new(x, y + tall + text * 2, z), text, TextJustification.BottomLeft, attributes);
    }

    private static string Title(SunHoursResult result, SunHoursRequest request)
    {
        var (time, site) = (result.Time, result.Site);
        return string.Join("\n",
            request.ColorByLongest ? "가장 긴 연속 일조 시간 (시간)" : "총 일조 시간 (시간)",
            $"{time.DateText}  {time.StartText}–{(time.EndsNextDay ? "다음 날 " : "")}{time.EndText}",
            string.Create(CultureInfo.InvariantCulture, $"간격 {time.StepMinutes}분 · 격자 {request.GridMetres:0.######} m"),
            string.Create(CultureInfo.InvariantCulture, $"위도 {site.Latitude:0.####}° · 경도 {site.Longitude:0.####}° · UTC{site.UtcOffset:+0.##;-0.##;+0} · 북쪽 {SunText.NorthClockwise(site.North):0.##}°"));
    }

    private static Guid Write(RhinoDoc doc, string text, Point3d at, double height, TextJustification justification, ObjectAttributes attributes)
    {
        using var entity = TextEntity.Create(text, new Plane(at, Vector3d.ZAxis), doc.DimStyles.Current, false, 0, 0);
        entity.Font = Rhino.DocObjects.Font.FromQuartetProperties(OperatingSystem.IsMacOS() ? "Apple SD Gothic Neo" : "Malgun Gothic", false, false);
        entity.DimensionScale = 1;
        entity.TextHeight = height;
        entity.Justification = justification;
        return doc.Objects.AddText(entity, attributes);
    }
}
