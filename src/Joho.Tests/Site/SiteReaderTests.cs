using System.Text.Json.Nodes;
using Joho.Site;
using Xunit;

namespace Joho.Tests;

/// <summary>대지를 만들 재료를 읽는 일: 범위, 없는 것이 있을 때, 기록의 모양. 꾸민 자료만 쓴다.</summary>
public class SiteReaderTests
{
    private const string A = "9900000000100310000", B = "9900000000100320000", Absent = "9900000000100990000";
    private static readonly LocalProjection Projection = new(new GeoPoint(126.9782, 37.5666));

    private static GeoFeature Box(string id, string pnu, string label, double x0, double y0, double x1, double y1, int category = 0) => new()
    {
        Id = id, Pnu = pnu, ParcelLabel = label, Address = "가상시 예시구 예시동 " + label, SourceLayer = "시험", LandCategoryCode = category,
        Polygons = new() { new() { new[] { (x0, y0), (x1, y0), (x1, y1), (x0, y1), (x0, y0) }.Select(p => Projection.ToGeo(p.Item1, p.Item2)).ToList() } },
    };

    private sealed class Source : ISiteSource
    {
        public Dictionary<string, GeoFeature> Parcels = new() { [A] = Box("a", A, "31대", -20, -15, 0, 15), [B] = Box("b", B, "32대", 0, -15, 20, 15) };
        public Exception? Around, Buildings, Terrain;
        public List<string> Calls { get; } = new();
        public GeoBounds? TerrainBounds;

        public Task<GeoFeature> ParcelByPnuAsync(string pnu, CancellationToken cancel) => Parcels.TryGetValue(pnu, out var p)
            ? Task.FromResult(p) : Task.FromException<GeoFeature>(new ParcelNotFoundException("없음"));
        public Task<List<GeoFeature>> ParcelsAsync(GeoBounds bounds, CancellationToken cancel) => Answer("parcels", Around, Parcels.Values.ToList());
        public Task<List<GeoFeature>> BuildingsAsync(GeoBounds bounds, CancellationToken cancel) =>
            Answer("buildings", Buildings, new List<GeoFeature> { Box("edge", "", "", 180, 0, 210, 10) });
        public Task<TerrainGrid> TerrainAsync(GeoBounds bounds, int level, CancellationToken cancel, IProgress<string>? progress)
        {
            TerrainBounds = bounds;
            var plan = TerrainClient.Plan(bounds, level);
            return Answer("terrain", Terrain, new TerrainGrid(
                from x in Enumerable.Range(plan.MinX, plan.MaxX - plan.MinX + 1)
                from y in Enumerable.Range(plan.MinY, plan.MaxY - plan.MinY + 1)
                select new TerrainTile(level, x, y, Enumerable.Repeat(50f, TerrainTile.ValueCount).ToArray())));
        }
        public string Explain(Exception error) => "[" + error.Message + "]";
        public void Dispose() { }

        private Task<T> Answer<T>(string call, Exception? error, T value)
        {
            Calls.Add(call);
            return error is null ? Task.FromResult(value) : Task.FromException<T>(error);
        }
    }

    [Fact]
    public async Task 다_읽으면_ok이고_원점은_고른_필지들의_가운데다()
    {
        var source = new Source();
        var answer = await SiteReader.ReadAsync(source, new SiteRequest(new[] { A, B }));
        Assert.Equal(SiteStatus.Ok, answer.Status);
        var input = answer.Value!;
        Assert.Equal(126.9782, input.Origin.Lon, 9);
        Assert.Equal(37.5666, input.Origin.Lat, 9);
        Assert.Equal((400d, 400d), (input.WidthMetres, input.DepthMetres));
        Assert.Single(input.Selection.Components);
        Assert.False(input.XYOnly);
        Assert.Empty(input.Missing);
        // 가운데가 범위 안인 건물은 통째로 놓이므로 지형을 그만큼 더 받는다.
        Assert.True(source.TerrainBounds!.East > input.Bounds.East);
        Assert.Equal(source.TerrainBounds, input.Terrain!.Bounds);
        Assert.Equal(3, input.Sources.Count);
    }

    [Fact]
    public async Task 없는_필지가_하나라도_있으면_만들지_않는다()
    {
        var source = new Source();
        var answer = await SiteReader.ReadAsync(source, new SiteRequest(new[] { A, Absent }));
        Assert.Equal(SiteStatus.NotFound, answer.Status);
        Assert.Contains(Absent, answer.Notice);
        Assert.DoesNotContain(A, answer.Notice);
        Assert.Empty(source.Calls);
    }

    [Fact]
    public async Task 일부를_읽지_못하면_있는_것으로_이어_간다()
    {
        var source = new Source { Buildings = new IOException("건물 끊김"), Around = new IOException("필지 끊김") };
        var answer = await SiteReader.ReadAsync(source, new SiteRequest(new[] { A }));
        Assert.Equal(SiteStatus.Partial, answer.Status);
        Assert.Equal(new[] { "buildings", "parcels" }, answer.Value!.Missing);
        Assert.NotNull(answer.Value.Terrain);
        Assert.Contains(answer.Value.Warnings, w => w.Contains("[건물 끊김]"));
        Assert.Contains(answer.Value.Warnings, w => w.Contains("[필지 끊김]"));
        Assert.Equal(2, answer.Value.Sources.Count);
    }

    [Fact]
    public async Task 지형을_읽지_못하면_원본_선만_남는다()
    {
        var answer = await SiteReader.ReadAsync(new Source { Terrain = new InvalidDataException("타일 없음") }, new SiteRequest(new[] { A }));
        Assert.Equal(SiteStatus.Partial, answer.Status);
        Assert.True(answer.Value!.XYOnly);
        Assert.Equal(new[] { "terrain" }, answer.Value.Missing);
    }

    [Fact]
    public async Task 원본_선만_만들면_지형을_부르지_않는다()
    {
        var source = new Source();
        var answer = await SiteReader.ReadAsync(source, new SiteRequest(new[] { A }) { XYOnly = true });
        Assert.Equal(SiteStatus.Ok, answer.Status);
        Assert.DoesNotContain("terrain", source.Calls);
    }

    [Fact]
    public async Task 범위를_비우면_필요한_만큼_넓히고_준_값이_모자라면_얼마가_필요한지_말한다()
    {
        var source = new Source { Parcels = new() { [A] = Box("a", A, "31대", -150, -10, 150, 10) } };
        var grown = await SiteReader.ReadAsync(source, new SiteRequest(new[] { A }));
        Assert.Equal(SiteStatus.Ok, grown.Status);
        Assert.True(grown.Value!.WidthMetres > 600 && grown.Value.DepthMetres > 600);

        var small = await SiteReader.ReadAsync(source, new SiteRequest(new[] { A }) { WidthMetres = 400, DepthMetres = 400 });
        Assert.Equal(SiteStatus.Failed, small.Status);
        Assert.Contains($"최소 {grown.Value.WidthMetres:0.#} × {grown.Value.DepthMetres:0.#} m", small.Notice);

        var flat = await SiteReader.ReadAsync(source, new SiteRequest(new[] { A }) { WidthMetres = 400, DepthMetres = 400, Options = new(UseNearRegion: false) });
        Assert.Equal(SiteStatus.Ok, flat.Status);
    }

    [Fact]
    public void 잘못_준_값은_읽기_전에_예외다()
    {
        void Bad(SiteRequest request) => Assert.ThrowsAny<ArgumentException>(request.Validate);
        Bad(new(Array.Empty<string>()));
        Bad(new(new[] { "123" }));
        Bad(new(new[] { A, A }));
        Bad(new(new[] { A }) { WidthMetres = 49 });
        Bad(new(new[] { A }) { DepthMetres = 3001 });
        Bad(new(new[] { A }) { TerrainLevel = 2 });
        Bad(new(new[] { A }) { Options = new(NearRatio: 1.4) });
        Bad(new(new[] { A }) { Options = new(UseNearRegion: false, Contour: true) });
        new SiteRequest(new[] { A }).Validate();
    }

    [Fact]
    public void 옵션의_이름은_읽고_쓸_때_같고_기본값은_원본의_것이다()
    {
        Assert.Equal(new ModelOptions(), SiteOptions.Read(new JsonObject()));
        var changed = new ModelOptions(7, 3.3, 12, 2.5, .1, true, 40, true, true, false, false, false, true, 2, true, false, .2, .9);
        Assert.Equal(changed, SiteOptions.Read(SiteOptions.Write(changed, false)));
    }

    [Fact]
    public async Task 기록은_적은_그대로_읽힌다()
    {
        var input = (await SiteReader.ReadAsync(new Source(), new SiteRequest(new[] { A, B }))).Value!;
        var id = Guid.NewGuid();
        var record = SiteRecords.Create(input, input.Request.Options, "대지 31 외 1필지", id, new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.FromHours(9)));
        var read = Assert.Single(SiteRecords.Parse(SiteRecords.Format(new[] { record })));
        Assert.True(JsonNode.DeepEquals(record, read) || record.ToJsonString() == read.ToJsonString());
        Assert.Equal("2026-12-28T09:00:00+09:00", SiteRecords.Text(read, "created_at"));
        Assert.Equal(input.Origin.Lat, SiteRecords.Origin(read)!.Lat, 8);
        Assert.Empty(SiteRecords.Parse("깨진 글"));
        Assert.Null(SiteRecords.Format(Array.Empty<JsonObject>()));
    }

    [Fact]
    public void 뿌리_레이어의_이름은_지번이다()
    {
        string Root(params string[] labels) => SiteNames.Root(labels.Select(l => new GeoFeature { ParcelLabel = l, Pnu = A }).ToArray());
        Assert.Equal("대지 31", Root("31대"));
        Assert.Equal("대지 산 1-2", Root("산 1-2임"));
        Assert.Equal("대지 31 외 2필지", Root("31대", "32대", "33도"));
        Assert.Equal("대지 " + A, Root(""));
        Assert.Equal("대지 31-4", SiteNames.Root(new[] { new GeoFeature { Address = "가상시 예시동 31-4", Pnu = A } }));
    }

    [Fact]
    public void 토지이음이_화면_대신_준_글을_그대로_알린다()
    {
        const string said = "해당 시ㆍ군ㆍ구와의 지적관련정보 전송이 원활하지 않습니다. 잠시 후에 다시 이용하여주십시요. (코드:-1)";
        string Fail(string script) => Assert.Throws<InvalidDataException>(() =>
            EumParser.ValidateParcel("<html><script>" + script + "</script><input name='pnu' value=''></html>", A)).Message;
        var told = Fail($"var resultCode = \"-1\"; var errMsg = \"{said}\";");
        Assert.Contains(said, told);
        Assert.Contains("토지이음의 안내", told);
        // 글이 없거나 비어 있으면 앞의 알림 그대로다.
        Assert.Contains("확인하지 못했습니다", Fail("var errMsg = \"\";"));
        Assert.Contains("확인하지 못했습니다", Fail("var other = 1;"));
    }
}
