using System.Net;
using System.Text.Json;
using Joho.Site;
using Xunit;
using static Joho.Tests.SiteChecks;

namespace Joho.Tests;

/// <summary>패널과 MCP가 함께 쓰는 서비스: 실패를 상태와 알림으로 돌려주고, 키를 어디에도 적지 않는다.</summary>
public class SiteDataTests
{
    // 주소(URL)에 들어갈 때 모양이 바뀌는 글자를 넣어, 그대로 적힌 것과 바뀌어 적힌 것을 모두 찾는다.
    private const string Key = "OFFLINE/FAKE+KEY 0000";
    private const string Pnu = "9900000000100310000";

    private static string EumPnu => Facts.GetProperty("pnu").GetString()!;

    private static SiteData Site(Func<Uri, HttpResponseMessage> respond, string? key = Key) => new(() => key, () => new FakeHandler(respond));

    private static void NoKeyIn(string text)
    {
        Assert.DoesNotContain(Key, text);
        Assert.DoesNotContain(Uri.EscapeDataString(Key), text);
        Assert.DoesNotContain("FAKE", text);
    }

    private static string ParcelResponse(string pnu = Pnu) => JsonSerializer.Serialize(new
    {
        response = new
        {
            status = "OK", record = new { total = "1" }, result = new
            {
                featureCollection = new
                {
                    type = "FeatureCollection", features = new[]
                    {
                        new
                        {
                            type = "Feature", id = "parcel.1", properties = new { pnu, addr = "가상시 예시구 예시동 1-1", jibun = "1-1대" },
                            geometry = new { type = "MultiPolygon", coordinates = new[] { new[]
                            {
                                Square(100), Square(20),
                            } } },
                        },
                    },
                },
            },
        },
    });

    /// <summary>한 변이 size 미터인 닫힌 네모.</summary>
    private static double[][] Square(double size)
    {
        var projection = new LocalProjection(new GeoPoint(126.9782, 37.5666));
        return new[] { (-1, -1), (1, -1), (1, 1), (-1, 1), (-1, -1) }
            .Select(c => projection.ToGeo(c.Item1 * size / 2, c.Item2 * size / 2)).Select(p => new[] { p.Lon, p.Lat }).ToArray();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task 키가_없으면_요청하지_않고_넣는_길을_알린다(string? key)
    {
        var site = Site(_ => throw new Exception("Unexpected request"), key);
        var search = SiteResults.Search("예시로 1", await site.SearchAsync("예시로 1"));
        var parcel = SiteResults.Parcel(await site.ParcelAsync(Pnu));
        foreach (var result in new[] { search, parcel })
        {
            Assert.Equal("no_key", (string)result["status"]!);
            Assert.Contains("JohoSiteKey", (string)result["notice"]!);
        }
        Assert.Empty(search["candidates"]!.AsArray());
    }

    [Fact]
    public async Task 찾은_주소는_준_글_그대로이고_없는_것은_비운다()
    {
        var site = Site(uri => Json(JsonSerializer.Serialize(new
        {
            response = Query(uri)["category"] == "ROAD"
                ? (object)new { status = "NOT_FOUND" }
                : new { status = "OK", result = new { items = new[] { new { id = Pnu, address = new { road = "", parcel = "예시동 1-1", bldnm = "" }, point = new { x = "126.9782", y = "37.5666" } } } } },
        })));
        var result = SiteResults.Search("예시동 1-1", await site.SearchAsync("예시동 1-1"));
        Assert.Equal("ok", (string)result["status"]!);
        var candidate = result["candidates"]!.AsArray().Single()!;
        Assert.Equal(Pnu, (string)candidate["pnu"]!);
        Assert.Equal("예시동 1-1", (string)candidate["parcel_address"]!);
        Assert.Null(candidate["road_address"]);
        Assert.Null(candidate["building"]);
        Assert.Equal(126.9782, (double)candidate["longitude"]!);
        Assert.Equal(37.5666, (double)candidate["latitude"]!);
    }

    [Fact]
    public async Task 못_찾으면_빈_목록과_알림이다()
    {
        var site = Site(_ => Json("{\"response\":{\"status\":\"NOT_FOUND\"}}"));
        var search = SiteResults.Search("없는 주소", await site.SearchAsync("없는 주소"));
        Assert.Equal("not_found", (string)search["status"]!);
        Assert.Empty(search["candidates"]!.AsArray());
        Assert.Contains("없는 주소", (string)search["notice"]!);
        Assert.Equal("not_found", (string)SiteResults.Parcel(await site.ParcelAsync(Pnu))["status"]!);
        Assert.Equal("not_found", (string)SiteResults.Parcel(await site.ParcelAtAsync(126.9782, 37.5666))["status"]!);
    }

    [Fact]
    public async Task 필지의_면적은_구멍을_뺀_경계로_계산한다()
    {
        var result = SiteResults.Parcel(await Site(_ => Json(ParcelResponse())).ParcelAsync(Pnu));
        Assert.Equal("ok", (string)result["status"]!);
        Assert.Equal(100 * 100 - 20 * 20, (double)result["area_m2"]!, 1);
        Assert.Equal(SiteResults.AreaMethod, (string)result["area_method"]!);
        Assert.Equal("1-1대", (string)result["jibun"]!);
        Assert.Equal(2, result["polygons"]![0]!.AsArray().Count);
        Assert.Equal(5, result["polygons"]![0]![0]!.AsArray().Count);
        Assert.InRange((double)result["polygons"]![0]![0]![0]![0]!, 126.9, 127);
    }

    [Fact]
    public async Task 다른_필지가_오면_실패다() =>
        Assert.Equal(SiteStatus.Failed, (await Site(_ => Json(ParcelResponse("9900000000100320000"))).ParcelAsync(Pnu)).Status);

    [Fact]
    public async Task 어떤_실패에도_결과와_예외의_글에_키가_없다()
    {
        // 서버의 답과 통신 예외가 주소와 키를 그대로 되풀이하는 경우까지.
        var failures = new Dictionary<string, Func<Uri, HttpResponseMessage>>
        {
            ["http"] = uri => new HttpResponseMessage(HttpStatusCode.Forbidden) { ReasonPhrase = "Forbidden", Content = new StringContent(uri.ToString()) },
            ["redirect"] = uri => new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = uri } },
            ["transport"] = uri => throw new HttpRequestException("failed: " + uri.AbsoluteUri),
            ["io"] = uri => throw new IOException("failed: " + uri.AbsoluteUri),
            ["unexpected"] = uri => throw new NotSupportedException("failed: " + uri.AbsoluteUri),
            ["invalid"] = uri => throw new InvalidOperationException("failed: " + uri.AbsoluteUri + " " + Key),
            ["html"] = uri => Json("<html>" + uri.AbsoluteUri + Key + "</html>"),
            ["refused"] = uri => Json(JsonSerializer.Serialize(new { response = new { status = "ERROR", error = new { code = "INVALID_KEY", text = Key + uri.AbsoluteUri } } })),
        };
        foreach (var (name, respond) in failures)
        {
            var site = Site(respond);
            var results = new[]
            {
                SiteResults.Search("예시로 1", await site.SearchAsync("예시로 1")),
                SiteResults.Parcel(await site.ParcelAsync(Pnu)),
                SiteResults.Parcel(await site.ParcelAtAsync(126.9782, 37.5666)),
            };
            foreach (var result in results)
            {
                Check((string)result["status"]! == "failed" && !string.IsNullOrWhiteSpace((string?)result["notice"]), name + ": 실패와 알림");
                NoKeyIn(result.ToJsonString(Joho.Mcp.McpProtocol.JsonOptions));
            }
        }
    }

    [Fact]
    public async Task 데이터_코드의_예외에도_키가_없다()
    {
        // 4단계의 코드는 SiteData를 거치지 않고 부를 수도 있다. 안쪽 예외까지 본다.
        var bounds = new LocalProjection(new GeoPoint(126.9782, 37.5666)).Bounds(100);
        foreach (var respond in new Func<Uri, HttpResponseMessage>[]
                 {
                     uri => throw new HttpRequestException("failed: " + uri.AbsoluteUri),
                     uri => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent(uri.AbsoluteUri) },
                     uri => Json(uri.AbsoluteUri),
                 })
        {
            using var features = new VWorldClient(Key, new FakeHandler(respond));
            using var terrain = new TerrainClient(Key, new FakeHandler(respond));
            NoKeyIn((await Fails(() => features.SearchAsync("예시로 1"), "search")).ToString());
            NoKeyIn((await Fails(() => features.ParcelByPnuAsync(Pnu), "parcel")).ToString());
            NoKeyIn((await Fails(() => features.ParcelsAsync(bounds), "parcels")).ToString());
            NoKeyIn((await Fails(() => features.BuildingsAsync(bounds), "buildings")).ToString());
            NoKeyIn((await Fails(() => features.TileAsync(18, 223528, 101433), "map tile")).ToString());
            NoKeyIn((await Fails(() => terrain.FetchAsync(bounds, 12, CancellationToken.None), "terrain")).ToString());
        }
    }

    [Fact]
    public async Task 지형_타일_하나를_받는다()
    {
        var tile = TerrainTile.IndexAt(new GeoPoint(126.9782, 37.5666), 12);
        var box = new TerrainTile(12, tile.X, tile.Y, new float[TerrainTile.ValueCount]).Bounds;
        double x = (box.West + box.East) / 2, y = (box.South + box.North) / 2;
        using var client = new TerrainClient(Key, new FakeHandler(uri =>
        {
            if (uri.Host == "map.vworld.kr") return Json("{\"apiKey\":\"offline-sdk-token\"}");
            Assert.Equal(($"{tile.X}", $"{tile.Y}", "12", "offline-sdk-token"), (Query(uri)["IDX"], Query(uri)["IDY"], Query(uri)["Level"], Query(uri)["Key"]));
            NoKeyIn(uri.AbsoluteUri);
            return new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new ByteArrayContent(new byte[TerrainTile.ByteCount]) { Headers = { ContentType = new("application/octet-stream") } } };
        }));
        var grid = await client.FetchAsync(new GeoBounds(x - 1e-5, y - 1e-5, x + 1e-5, y + 1e-5), 12, CancellationToken.None);
        Assert.Equal(16900, TerrainTile.ByteCount);
        Assert.Equal(0, Assert.Single(grid.Tiles).Heights.Max());
    }

    [Fact]
    public async Task 잘못_준_인자와_취소만_예외다()
    {
        var site = Site(_ => throw new Exception("Unexpected request"));
        await Assert.ThrowsAsync<ArgumentException>(() => site.SearchAsync(" "));
        await Assert.ThrowsAsync<ArgumentException>(() => site.ParcelAsync("123"));
        await Assert.ThrowsAsync<ArgumentException>(() => site.ParcelAtAsync(double.NaN, 37));
        await Assert.ThrowsAsync<ArgumentException>(() => site.RegulationAsync("9900000000300010000"));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => site.ParcelAsync(Pnu, cancel.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => site.RegulationAsync(EumPnu, cancel.Token));
    }

    [Fact]
    public async Task 규제는_한_번_읽어_후보와_원문을_함께_주고_확인_필요를_지우지_않는다()
    {
        var handler = new FixtureHandler();
        var site = new SiteData(() => null, () => handler);
        var result = SiteResults.Regulation(EumPnu, await site.RegulationAsync(EumPnu));
        Assert.Equal(5, handler.Requests.Count);
        Assert.Equal("ok", (string)result["status"]!);
        Assert.Equal(Facts.GetProperty("address").GetString(), (string)result["address"]!);
        Assert.Equal(EumClient.ParcelUrl(EumPnu), (string)result["url"]!);
        Assert.Equal(Facts.GetProperty("area_m2").GetDouble(), (double)result["parcel"]!["area_m2"]!["value"]!);
        var bcr = result["candidates"]!["bcr_percent"]!;
        Assert.Equal(("candidate", "minimum_percentage", Facts.GetProperty("bcr_percent").GetDouble()), ((string)bcr["status"]!, (string)bcr["method"]!, (double)bcr["value"]!));
        Assert.Equal("conditional", (string)result["candidates"]!["setback_m"]!["status"]!);
        Assert.Equal("unknown", (string)result["candidates"]!["max_height_m"]!["status"]!);
        foreach (var (_, value) in result["candidates"]!.AsObject().Concat(result["parcel"]!.AsObject()))
            Assert.True((bool)value!["requires_confirmation"]!);
        Assert.Equal(EumEvidence.SectionNames, result["sections"]!.AsArray().Select(s => (string)s!["name"]!));
        Assert.Equal(5, result["sources"]!.AsArray().Count);
        Assert.Contains(EumParser.RatioPolicyNotice, result["warnings"]!.AsArray().Select(w => (string)w!));
    }

    [Fact]
    public async Task 규제의_일부만_읽으면_partial이고_아무것도_못_읽으면_주소만_준다()
    {
        var some = SiteResults.Regulation(EumPnu, await new SiteData(() => null, () => new FixtureHandler(failTab: true)).RegulationAsync(EumPnu));
        Assert.Equal("partial", (string)some["status"]!);
        Assert.Null(some["candidates"]!["bcr_percent"]!["value"]);
        Assert.Equal("failed", (string)some["sections"]![1]!["status"]!);
        foreach (var respond in new Func<Uri, HttpResponseMessage>[]
                 { _ => throw new HttpRequestException("no network"), _ => new(HttpStatusCode.ServiceUnavailable), _ => Json(Fixture("failure.html")) })
        {
            var none = SiteResults.Regulation(EumPnu, await Site(respond, null).RegulationAsync(EumPnu));
            Assert.Equal("failed", (string)none["status"]!);
            Assert.False(string.IsNullOrWhiteSpace((string)none["notice"]!));
            Assert.Equal(EumClient.ParcelUrl(EumPnu), (string)none["url"]!);
            Assert.Null(none["candidates"]);
        }
    }
}
