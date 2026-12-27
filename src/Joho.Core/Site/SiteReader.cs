namespace Joho.Site;

/// <summary>대지를 만들 때 바깥에서 받는 것. 시험은 꾸민 것을 준다.</summary>
public interface ISiteSource : IDisposable
{
    Task<GeoFeature> ParcelByPnuAsync(string pnu, CancellationToken cancel);
    Task<List<GeoFeature>> ParcelsAsync(GeoBounds bounds, CancellationToken cancel);
    Task<List<GeoFeature>> BuildingsAsync(GeoBounds bounds, CancellationToken cancel);
    Task<TerrainGrid> TerrainAsync(GeoBounds bounds, int level, CancellationToken cancel, IProgress<string>? progress);
    /// <summary>사람에게 보일 실패의 글. 주소(URL)와 키가 들어가지 않는다.</summary>
    string Explain(Exception error);
}

public sealed class VWorldSiteSource(string key) : ISiteSource
{
    private readonly VWorldClient features = new(key);
    private readonly TerrainClient terrain = new(key);

    public Task<GeoFeature> ParcelByPnuAsync(string pnu, CancellationToken cancel) => features.ParcelByPnuAsync(pnu, cancel);
    public Task<List<GeoFeature>> ParcelsAsync(GeoBounds bounds, CancellationToken cancel) => features.ParcelsAsync(bounds, cancel);
    public Task<List<GeoFeature>> BuildingsAsync(GeoBounds bounds, CancellationToken cancel) => features.BuildingsAsync(bounds, cancel);
    public Task<TerrainGrid> TerrainAsync(GeoBounds bounds, int level, CancellationToken cancel, IProgress<string>? progress) =>
        terrain.FetchAsync(bounds, level, cancel, progress);
    public string Explain(Exception error) => SiteData.Explain(error, "VWorld", key.Trim());

    public void Dispose()
    {
        features.Dispose();
        terrain.Dispose();
    }
}

/// <summary>모델 하나를 계산할 재료. 읽지 못한 것은 비어 있고 Missing과 Warnings가 말한다.</summary>
public sealed record SiteInput(SiteRequest Request, SiteSelection Selection, GeoPoint Origin, GeoBounds Bounds,
    double WidthMetres, double DepthMetres, IReadOnlyList<GeoFeature> Parcels, IReadOnlyList<GeoFeature> Buildings,
    TerrainField? Terrain, IReadOnlyList<string> Missing, IReadOnlyList<string> Warnings)
{
    public const string MissingBuildings = "buildings", MissingParcels = "parcels", MissingTerrain = "terrain";

    /// <summary>지형이 없으면 세울 땅이 없으므로 원본 선만 만든다.</summary>
    public bool XYOnly => Terrain is null;

    /// <summary>쓴 원본(제공처와 데이터 이름). 읽지 못한 것은 들지 않는다.</summary>
    public IReadOnlyList<string> Sources
    {
        get
        {
            var sources = new List<string> { "VWorld 연속지적도 (LP_PA_CBND_BUBUN" + (Missing.Contains(MissingParcels) ? ")" : ", dt_d002)") };
            if (!Missing.Contains(MissingBuildings)) sources.Add("VWorld 도로명주소 건물 (LT_C_SPBD)");
            if (Terrain is not null) sources.Add($"VWorld 3D 지도 지형 (dem, 레벨 {Request.TerrainLevel})");
            return sources;
        }
    }
}

/// <summary>
/// 대지의 재료를 읽는다. 차례와 범위는 원본(AHA의 TopoWorkflow)과 같다: 건물 → 건물까지 덮는 지형 범위 → 필지와 지형.
/// 고른 필지가 없으면 만들지 않는다. 나머지는 읽지 못한 것이 있어도 있는 것으로 이어 간다.
/// </summary>
public static class SiteReader
{
    public static async Task<SiteAnswer<SiteInput>> ReadAsync(ISiteSource source, SiteRequest request,
        IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        request.Validate();
        try
        {
            progress?.Report("선택 필지의 경계를 읽고 있습니다…");
            var targets = new List<GeoFeature>();
            var absent = new List<string>();
            if (request.Parcels is { } given) targets.AddRange(given);
            else
                foreach (var pnu in request.Pnus)
                {
                    cancel.ThrowIfCancellationRequested();
                    try { targets.Add(await source.ParcelByPnuAsync(pnu, cancel).ConfigureAwait(false)); }
                    catch (ParcelNotFoundException) { absent.Add(pnu); }
                }
            if (absent.Count > 0)
                return new(SiteStatus.NotFound, null, $"VWorld의 연속지적도에 없는 PNU입니다: {string.Join(", ", absent)}. 아무것도 만들지 않았습니다.");
            return await ReadAroundAsync(source, request, targets, progress, cancel).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
        // 필지의 모양이나 범위 때문에 계산할 수 없다는 엔진의 글이다. 주소(URL)는 들지 않는다.
        catch (ArgumentException error) { return new(SiteStatus.Failed, null, error.Message); }
        catch (Exception error) { return new(SiteStatus.Failed, null, source.Explain(error)); }
    }

    private static async Task<SiteAnswer<SiteInput>> ReadAroundAsync(ISiteSource source, SiteRequest request,
        IReadOnlyList<GeoFeature> targets, IProgress<string>? progress, CancellationToken cancel)
    {
        var origin = Centre(targets);
        var projection = new LocalProjection(origin);
        var selection = SiteSelection.Create(targets, projection);
        var (width, depth) = Range(request, selection, projection);
        var bounds = BoundsFor(origin, width, depth);
        if (!request.XYOnly) TerrainClient.Plan(bounds, request.TerrainLevel);

        var missing = new List<string>();
        var warnings = new List<string>();
        async Task<T?> Try<T>(Func<Task<T>> read, string what, string lost) where T : class
        {
            try { return await read().ConfigureAwait(false); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                lock (missing)
                {
                    missing.Add(what);
                    warnings.Add($"{lost} {source.Explain(error)}");
                }
                return null;
            }
        }

        progress?.Report("주변 건물과 필지를 읽고 있습니다…");
        var buildings = await Try(() => source.BuildingsAsync(bounds, cancel), SiteInput.MissingBuildings,
            "주변 건물을 읽지 못해 건물 없이 계산했습니다.").ConfigureAwait(false) ?? new();
        var calculation = request.XYOnly ? bounds : TerrainCoverage.For(selection, projection, bounds, buildings, request.Options);
        if (!request.XYOnly) TerrainClient.Plan(calculation, request.TerrainLevel);
        var parcels = Try(() => source.ParcelsAsync(calculation, cancel), SiteInput.MissingParcels,
            "주변 필지를 읽지 못해 도로와 필지선 없이 계산했습니다.");
        var terrain = request.XYOnly ? Task.FromResult<TerrainField?>(null) : Try(async () => TerrainField.FromGrid(calculation, projection,
                await source.TerrainAsync(calculation, request.TerrainLevel, cancel, progress).ConfigureAwait(false)), SiteInput.MissingTerrain,
            "지형을 읽지 못해 원본 선(XY 원본)만 계산했습니다.");
        await Task.WhenAll(parcels, terrain).ConfigureAwait(false);

        if (buildings.Count == 0 && !missing.Contains(SiteInput.MissingBuildings)) warnings.Add("이 범위 안에 VWorld의 건물 자료가 없습니다.");
        var input = new SiteInput(request, selection, origin, bounds, width, depth, parcels.Result ?? new(), buildings, terrain.Result, missing, warnings);
        return missing.Count == 0
            ? new(SiteStatus.Ok, input)
            : new(SiteStatus.Partial, input, "읽지 못한 자료가 있어 있는 것만 썼습니다. 무엇이 빠졌는지는 warnings에 있습니다.");
    }

    /// <summary>고른 필지들을 감싸는 상자의 가운데. 모델의 원점이다.</summary>
    public static GeoPoint Centre(IReadOnlyList<GeoFeature> parcels)
    {
        var points = parcels.SelectMany(p => p.Polygons).SelectMany(p => p).SelectMany(r => r).ToArray();
        if (points.Length == 0) throw new ArgumentException("대상 필지를 하나 이상 선택하세요.");
        return new((points.Min(p => p.Lon) + points.Max(p => p.Lon)) / 2, (points.Min(p => p.Lat) + points.Max(p => p.Lat)) / 2);
    }

    public static GeoBounds BoundsFor(GeoPoint centre, double widthMetres, double depthMetres)
    {
        var projection = new LocalProjection(centre);
        var sw = projection.ToGeo(-widthMetres / 2, -depthMetres / 2);
        var ne = projection.ToGeo(widthMetres / 2, depthMetres / 2);
        return new(sw.Lon, sw.Lat, ne.Lon, ne.Lat);
    }

    /// <summary>고른 필지가 모두 들어가는 가장 작은 범위(m). 가까운 영역은 셈하지 않는다.</summary>
    public static (double Width, double Depth) ParcelRange(SiteSelection selection, LocalProjection projection)
    {
        var points = selection.Parcels.SelectMany(p => p.Polygons).SelectMany(p => p).SelectMany(r => r).Select(projection.ToLocal).ToArray();
        static double Needed(double half) => Math.Ceiling(2 * half * 10) / 10;
        return (Needed(points.Max(p => Math.Abs(p.X))), Needed(points.Max(p => Math.Abs(p.Y))));
    }

    /// <summary>쓸 범위(m). 준 값이 모자라면 얼마가 필요한지 말하고, 비워 둔 값은 필요한 만큼 넓힌다.</summary>
    private static (double Width, double Depth) Range(SiteRequest request, SiteSelection selection, LocalProjection projection)
    {
        var (width, depth) = ParcelRange(selection, projection);
        if (!request.XYOnly && request.Options.UseNearRegion)
        {
            var circles = EditRegion.CreateUnbounded(selection, projection, request.Options.NearRatio).Circles;
            width = Math.Max(width, Math.Ceiling(2 * circles.Max(c => Math.Abs(c.CenterX) + c.RadiusMetres)));
            depth = Math.Max(depth, Math.Ceiling(2 * circles.Max(c => Math.Abs(c.CenterY) + c.RadiusMetres)));
        }
        if (width > SiteRequest.MaximumRange || depth > SiteRequest.MaximumRange)
            throw new ArgumentException($"고른 필지에 필요한 모델 범위({width:0.#} × {depth:0.#} m)가 가장 큰 범위(3,000 × 3,000 m)를 넘습니다." + NearHint(request));
        if (request.WidthMetres < width || request.DepthMetres < depth)
            throw new ArgumentException($"모델 범위가 모자랍니다. 최소 {Math.Max(SiteRequest.MinimumRange, width):0.#} × {Math.Max(SiteRequest.MinimumRange, depth):0.#} m가 필요합니다." + NearHint(request));
        return (request.WidthMetres ?? Math.Max(SiteRequest.DefaultRange, width), request.DepthMetres ?? Math.Max(SiteRequest.DefaultRange, depth));

        static string NearHint(SiteRequest request) => !request.XYOnly && request.Options.UseNearRegion
            ? $" 가까운 영역(배수 {request.Options.NearRatio:0.##})이 들어가는 크기입니다." : "";
    }
}
