using System.Diagnostics;
using Clipper2Lib;
using Joho.Data;
using Rhino;
using Rhino.Geometry;

namespace Joho.Site;

/// <summary>
/// 계산을 마친 대지. 문서에는 아직 아무것도 없다. 쓰지 않으면 Dispose로 버린다.
/// 만들기(SiteBuilder.Create)는 문서의 단위와 허용오차가 계산할 때와 같아야 한다.
/// </summary>
internal sealed class SitePlan : IDisposable
{
    private readonly IDisposable model;

    internal SitePlan(SiteInput input, ModelContext context, PreparedModel<ModelResult> model)
        : this(input, context, model, model.Objects, model.Details.AppliedSettings, model.Details.Warnings, (doc, also) => model.Commit(doc, also)) => Details = model.Details;

    internal SitePlan(SiteInput input, ModelContext context, PreparedModel<XYResult> model)
        : this(input, context, model, model.Objects, input.Request.Options, model.Details.Warnings, (doc, also) => model.Commit(doc, also)) { }

    private SitePlan(SiteInput input, ModelContext context, IDisposable model, IReadOnlyList<ModelDocumentObject> objects,
        ModelOptions applied, IEnumerable<string> warnings, Action<RhinoDoc, Action<ModelResult>> commit)
    {
        Input = input; Context = context; this.model = model; Applied = applied; Commit = commit;
        ObjectCount = objects.Count;
        Warnings = input.Warnings.Concat(warnings).ToArray();
        // 숨은 원본 선은 Z=0에 있어 모델의 바닥이 아니다. 선만 있는 대지에서는 그 선의 상자다.
        var solids = objects.Where(o => o.Geometry is not Curve).ToArray();
        var bounds = BoundingBox.Empty;
        foreach (var item in solids.Length > 0 ? solids : objects) bounds.Union(item.Geometry.GetBoundingBox(true));
        ModelBounds = bounds;
    }

    public SiteInput Input { get; }
    public ModelContext Context { get; }
    /// <summary>실제로 쓰인 옵션(가까운 영역을 끄면 등고선 판과 파라펫도 꺼진다).</summary>
    public ModelOptions Applied { get; }
    public int ObjectCount { get; }
    public IReadOnlyList<string> Warnings { get; }
    /// <summary>만들 형상의 상자(문서 단위).</summary>
    public BoundingBox ModelBounds { get; }
    /// <summary>선만 있는 대지이면 null.</summary>
    public ModelResult? Details { get; }
    public double ReadSeconds { get; internal set; }
    public double ComputeSeconds { get; internal set; }
    internal Action<RhinoDoc, Action<ModelResult>> Commit { get; }
    internal SiteCreation? Created { get; set; }

    /// <summary>고른 필지들을 합친 면적(m²). 경계로 계산한 값이다.</summary>
    public double SiteArea => Geo.Area(Input.Selection.Boundary, new LocalProjection(Input.Origin));

    /// <summary>고른 필지 안의 땅 높이의 범위(m, 원본 표고). 높이 표본과 경계를 따라 잰다.</summary>
    public (double Minimum, double Maximum)? SiteElevation()
    {
        if (Details?.SurfaceField is not { } field) return null;
        double low = double.PositiveInfinity, high = double.NegativeInfinity;
        void Add(double z) { low = Math.Min(low, z); high = Math.Max(high, z); }
        var paths = SiteSelection.FeaturePaths(Input.Selection.Boundary, new LocalProjection(Input.Origin));
        foreach (var path in paths)
        for (var i = 0; i < path.Count; i++)
        {
            var a = path[i]; var b = path[(i + 1) % path.Count];
            foreach (var t in field.ModelSegmentCuts(a.x, a.y, b.x, b.y)) Add(field.SampleModelLocal(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t));
        }
        var points = paths.SelectMany(p => p).ToArray();
        var first = field.ModelCell(points.Min(p => p.x), points.Min(p => p.y));
        var last = field.ModelCell(points.Max(p => p.x), points.Max(p => p.y));
        for (var row = first.Row; row <= last.Row + 1; row++)
        for (var column = first.Column; column <= last.Column + 1; column++)
        {
            var node = new PointD(field.ModelX(column), field.ModelY(row));
            // 바깥 고리는 반시계, 구멍은 시계 방향이다: 바깥 안에 있고 구멍 안에 없으면 땅이다.
            var inside = paths.Sum(p => Clipper.PointInPolygon(node, p) == PointInPolygonResult.IsInside ? Clipper.Area(p) > 0 ? 1 : -1 : 0);
            if (inside > 0) Add(field.Node(column, row));
        }
        return (low, high);
    }

    public void Dispose() => model.Dispose();
}

/// <summary>문서에 만든 것.</summary>
internal sealed record SiteCreation(string RecordId, string Layer, Guid LayerId, IReadOnlyList<Guid> ObjectIds,
    IReadOnlyDictionary<string, int> LayerCounts, bool LocationWritten, IReadOnlyList<string> Warnings, double Seconds)
{
    /// <summary>만든 개체마다 모델에서 무엇인가(메모리에만 있다).</summary>
    public required IReadOnlyDictionary<Guid, ModelPart> Parts { get; init; }
}

/// <summary>
/// 대지를 만드는 일. 패널과 MCP가 함께 쓴다. 두 걸음이고 따로 부른다:
/// <see cref="ComputeAsync"/>(UI 스레드 밖, 문서를 건드리지 않음, 진행 알림과 취소) → <see cref="Create"/>(UI 스레드, 되돌리기 한 번).
/// </summary>
internal sealed class SiteBuilder(Func<string?> readKey, Func<string, ISiteSource>? open = null)
{
    // 형상 계산은 한 번에 하나만 한다(원본과 같다). 읽는 일은 겹쳐도 된다.
    private static readonly SemaphoreSlim Slot = new(1, 1);

    /// <summary>
    /// 자료를 읽고 형상을 계산한다. context는 UI 스레드에서 ModelContext.Capture(doc)로 뜬 것.
    /// 잘못 준 값이면 ArgumentException, 취소하면 OperationCanceledException이고, 그 밖의 실패는 상태와 알림이다.
    /// </summary>
    public async Task<SiteAnswer<SitePlan>> ComputeAsync(ModelContext context, SiteRequest request,
        IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        request.Validate();
        var key = readKey();
        if (string.IsNullOrWhiteSpace(key)) return new(SiteStatus.NoKey, null, SiteData.NoKeyNotice);
        var watch = Stopwatch.StartNew();
        SiteAnswer<SiteInput> read;
        using (var source = open is null ? new VWorldSiteSource(key) : open(key))
            read = await SiteReader.ReadAsync(source, request, progress, cancel).ConfigureAwait(false);
        if (read.Value is not { } input) return new(read.Status, null, read.Notice);
        var readSeconds = watch.Elapsed.TotalSeconds;

        progress?.Report("형상 계산 순서를 기다리고 있습니다…");
        await Slot.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            watch.Restart();
            var plan = await Task.Run(() => Prepare(context, input, progress, cancel), cancel).ConfigureAwait(false);
            plan.ReadSeconds = readSeconds;
            plan.ComputeSeconds = watch.Elapsed.TotalSeconds;
            return new(read.Status, plan, read.Notice);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            // 엔진이 직접 쓴 글만 그대로 보인다.
            var reason = error is ArgumentException or InvalidOperationException ? error.Message : error.GetType().Name;
            return new(SiteStatus.Failed, null, "대지의 형상을 계산하지 못했습니다. " + reason);
        }
        finally { Slot.Release(); }
    }

    private static SitePlan Prepare(ModelContext context, SiteInput input, IProgress<string>? progress, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        progress?.Report("지형·건물 형상을 계산하고 있습니다…");
        var options = input.Request.Options;
        if (input.XYOnly)
            return new(input, context, XYModel.Prepare(context, input.Origin, input.Bounds, input.Selection.Parcels, input.Parcels, input.Buildings,
                options.IncludeRoads, options.MinArea, cancel));
        var model = RhinoModel.Prepare(context, input.Origin, input.Bounds, input.Selection.Parcels, input.Parcels, input.Buildings,
            input.Terrain!, options, cancel, progress);
        model.Details.TerrainLevel = input.Request.TerrainLevel;
        return new(input, context, model);
    }

    /// <summary>Rhino 명령이 도는 중이면 만들 수 없다. 명령이 끝난 뒤에 같은 계산으로 다시 Create를 부르면 된다.</summary>
    public static bool InCommand(RhinoDoc doc) => doc.InCommand(false) > 0;

    /// <summary>
    /// 계산한 것을 문서에 만든다: 레이어와 개체, 문서의 위치, 기록(JOHO\site). 되돌리기 한 번에 모두 사라진다. UI 스레드에서 부른다.
    /// 만들지 못하면 문서는 앞의 상태로 돌아가고 Failed와 알림을 준다. 같은 계산을 두 번 만들지 않는다.
    /// </summary>
    public static SiteAnswer<SiteCreation> Create(RhinoDoc doc, SitePlan plan)
    {
        if (RhinoApp.InvokeRequired) throw new InvalidOperationException("대지는 Rhino의 화면 스레드에서 만듭니다.");
        if (plan.Created is { } done) return new(SiteStatus.Ok, done);
        if (InCommand(doc)) return new(SiteStatus.Failed, null, "Rhino 명령이 진행 중입니다. 명령을 마치고 다시 만드세요.");
        if (!plan.Context.Matches(doc)) return new(SiteStatus.Failed, null, "계산한 뒤에 문서의 단위나 허용오차가 바뀌었습니다. 다시 계산하세요.");
        var watch = Stopwatch.StartNew();
        try
        {
            SiteCreation? created = null;
            plan.Commit(doc, model =>
            {
                var warnings = new List<string>(plan.Warnings);
                foreach (var other in JohoDoc.GetSites(doc))
                    if (SiteRecords.Origin(other) is { } origin && !SameOrigin(origin, plan.Input.Origin) && SiteLayers.Root(doc, other) is not null)
                        warnings.Add($"이 문서에는 원점이 다른 대지 '{SiteRecords.Text(other, "layer")}'가 있습니다. 대지마다 자기 원점이 모델의 0,0에 놓이므로 둘의 자리는 실제와 다르게 겹칩니다.");
                var record = SiteRecords.Create(plan.Input, plan.Applied, model.LayerName, model.ParentLayerId, DateTimeOffset.Now);
                JohoDoc.SetSite(doc, SiteRecords.Text(record, "id")!, record);
                var written = false;
                try { written = WriteLocation(doc, plan.Input.Origin, warnings); }
                catch { JohoDoc.SetSite(doc, SiteRecords.Text(record, "id")!, null); throw; }
                created = new(SiteRecords.Text(record, "id")!, model.LayerName, model.ParentLayerId, model.ObjectIds.ToArray(),
                    SiteLayers.Counts(doc, model.ParentLayerId), written, warnings, 0) { Parts = new Dictionary<Guid, ModelPart>(model.Parts) };
            });
            plan.Created = created! with { Seconds = watch.Elapsed.TotalSeconds };
            JohoDoc.RaiseChanged(doc, JohoChange.Site);
            return new(SiteStatus.Ok, plan.Created);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or AggregateException)
        {
            return new(SiteStatus.Failed, null, "대지를 만들지 못했습니다. " + error.Message);
        }
    }

    private static bool SameOrigin(GeoPoint a, GeoPoint b) => Math.Abs(a.Lat - b.Lat) < 1e-6 && Math.Abs(a.Lon - b.Lon) < 1e-6;

    /// <summary>문서에 위치가 없으면 대지의 원점을 적는다. 이미 다른 위치가 있으면 그대로 두고 알린다.</summary>
    private static bool WriteLocation(RhinoDoc doc, GeoPoint origin, List<string> warnings)
    {
        var (location, sun) = DocLocation.Read(doc);
        if (location is null)
        {
            DocLocation.Write(doc, new(origin.Lat, origin.Lon, 0));
            return true;
        }
        bool Same(DocLocation? other) => other is null || SameOrigin(new(other.Longitude, other.Latitude), origin) && Math.Min(other.North, 360 - other.North) < 0.01;
        if (Same(location) && Same(sun)) return false;
        warnings.Add($"문서에 이미 다른 위치(위도 {location.Latitude}, 경도 {location.Longitude}, 북쪽 {location.North}°)가 있어 바꾸지 않았습니다. " +
            $"이 대지의 원점은 위도 {Math.Round(origin.Lat, 7)}, 경도 {Math.Round(origin.Lon, 7)}이고 +Y가 북쪽입니다.");
        return false;
    }
}

/// <summary>대지의 레이어를 찾고 센다. 만든 결과와 joho_site_read가 함께 쓴다.</summary>
internal static class SiteLayers
{
    /// <summary>기록이 가리키는 뿌리 레이어. id로 찾고, 없으면 이름으로 찾는다(다른 파일로 옮긴 경우). 지워졌으면 null.</summary>
    public static Rhino.DocObjects.Layer? Root(RhinoDoc doc, System.Text.Json.Nodes.JsonObject record)
    {
        if (Guid.TryParse(SiteRecords.Text(record, "layer_id"), out var id) && doc.Layers.FindId(id) is { IsDeleted: false } byId) return byId;
        var name = SiteRecords.Text(record, "layer");
        return doc.Layers.FirstOrDefault(l => !l.IsDeleted && l.ParentLayerId == Guid.Empty && l.Name == name);
    }

    /// <summary>뿌리 아래에서 개체가 있는 레이어마다의 개수. 이름은 뿌리를 뺀 길("주변 건물::기초"), 차례는 레이어 창의 차례.</summary>
    public static IReadOnlyDictionary<string, int> Counts(RhinoDoc doc, Guid root)
    {
        var counts = new Dictionary<string, int>();
        var children = doc.Layers.Where(l => !l.IsDeleted).ToLookup(l => l.ParentLayerId);
        var all = new Rhino.DocObjects.ObjectEnumeratorSettings { HiddenObjects = true, LockedObjects = true, DeletedObjects = false };
        var perLayer = doc.Objects.GetObjectList(all).GroupBy(o => o.Attributes.LayerIndex).ToDictionary(g => g.Key, g => g.Count());
        void Walk(Rhino.DocObjects.Layer layer, string path)
        {
            if (perLayer.TryGetValue(layer.Index, out var count)) counts[path.Length == 0 ? layer.Name : path] = count;
            foreach (var child in children[layer.Id].OrderBy(l => l.SortIndex).ThenBy(l => l.Index))
                Walk(child, path.Length == 0 ? child.Name : path + "::" + child.Name);
        }
        if (doc.Layers.FindId(root) is { } top) Walk(top, "");
        return counts;
    }
}
