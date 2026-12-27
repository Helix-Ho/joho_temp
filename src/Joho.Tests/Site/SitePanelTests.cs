using System.Net;
using Joho.Site;
using Xunit;
using static Joho.Tests.SiteChecks;

namespace Joho.Tests;

/// <summary>대지 패널의 글과 토지이용계획 구역의 자료. 화면은 Joho.SiteChecks의 "Panel"이 본다.</summary>
public class SitePanelTests
{
    private const string EumPnu = "9900000000100010000";

    [Fact]
    public void 연산하는_동안_보이는_입력의_요약()
    {
        var text = SitePanelText.Input(new SiteRequest(new[] { "9900000000100030000" })
            { WidthMetres = 500, DepthMetres = 600, Options = new ModelOptions(Contour: true, NearDepthMetres: 45) });
        foreach (var part in new[] { "선택 필지 1개 · 9900000000100030000", "범위 500 × 600 m", "지형 표본 레벨 12", "깊이 45 m", "Contour 1 m", "파라펫 ON · 폭 300 mm · 높이 300 mm" })
            Assert.Contains(part, text);
        var off = SitePanelText.Input(new SiteRequest(new[] { "9900000000100030000" }) { Options = new ModelOptions(UseNearRegion: false, Contour: true) });
        Assert.Contains("Near OFF\nContour OFF", off);
        Assert.Contains("파라펫 OFF", off);
    }

    [Fact]
    public void 알림은_있을_때만_차례대로_붙는다()
    {
        var ready = SitePanelText.Ready("준비 완료 · 생성 가능", 7, new[] { "", "평면 상세 기준 100mm", "  ", "생략 면적 12.34m²" });
        Assert.StartsWith("준비 완료 · 생성 가능\n객체 7개 준비. 생성 버튼을", ready);
        Assert.EndsWith("\n\n안내\n· 평면 상세 기준 100mm\n· 생략 면적 12.34m²", ready);
        foreach (var none in new[] { null, Array.Empty<string>(), new[] { "", " " } })
            Assert.DoesNotContain("안내", SitePanelText.Completed(new SiteBuilt(3, 2, null), none));
    }

    [Fact]
    public void 만든_수는_있는_것만_말한다()
    {
        Assert.Equal("생성 완료\n객체 3개", SitePanelText.Completed(new SiteBuilt(3, null, null), null));
        Assert.Equal("생성 완료\n객체 3개 / 근접 입체 2개 / 도로 필지 1개 / 건물: 층수 추정 2, 기본 높이 3, 지하 제외 4, 지상·지하 미확인 5, 면적 제외 6, 범위 밖 7, 형상 제외 8.",
            SitePanelText.Completed(new SiteBuilt(3, 2, new(1, 2, 3, 4, 5, 6, 7, 8)), null));
    }

    [Fact]
    public async Task 토지이용계획의_후보에는_확인_필요가_붙는다()
    {
        var read = (await new SiteData(() => null, () => new FixtureHandler()).RegulationAsync(EumPnu)).Value!;
        var fields = RegulationView.Fields(read).ToDictionary(f => f.Key);
        Assert.Equal(RegulationView.Labels.Select(l => l.Key), RegulationView.Fields(read).Select(f => f.Key));
        Assert.All(fields.Values, f => Assert.True(f.NeedsCheck));
        Assert.Equal(Facts.GetProperty("bcr_percent").GetDouble().ToString(), fields["bcr_percent"].Text);
        Assert.StartsWith("조건부\n", fields["setback_m"].Text);
        Assert.Equal("미확인", fields["max_height_m"].Text);
        Assert.Contains("국토계획법: ", fields["land_use_zones"].Text);
        Assert.NotEmpty(fields["notes"].Text);
        var details = RegulationView.Details(read);
        Assert.Contains(EumParser.RatioPolicyNotice, details);
        Assert.Contains("기준일: ", details);
        Assert.Contains("https://www.eum.go.kr/", details);
    }

    [Fact]
    public async Task 구역별_표는_합친_칸을_펴서_줄마다_열의_수가_같다()
    {
        var read = (await new SiteData(() => null, () => new FixtureHandler()).RegulationAsync(EumPnu)).Value!;
        var parts = RegulationView.Parts(read);
        Assert.Equal(5, parts.Count);
        var tables = parts.SelectMany(p => p.Blocks).Where(b => b.Rows is not null).ToArray();
        Assert.NotEmpty(tables);
        Assert.All(tables, t => Assert.All(t.Rows!, row => Assert.Equal(t.Columns, row.Sum(c => c.Columns))));

        var failed = (await new SiteData(() => null, () => new FixtureHandler(failTab: true)).RegulationAsync(EumPnu)).Value!;
        Assert.Contains(RegulationView.Parts(failed), p => p.Notice.StartsWith("읽지 못했습니다."));
    }

    [Fact]
    public void 위에서_내려온_칸은_빈_칸으로_채운다()
    {
        var section = System.Text.Json.Nodes.JsonNode.Parse("""
            {"sections":[{"title":"t","status":"ok","reference_date":"2026-01-01","blocks":[{"type":"table","caption":"표","rows":[
              {"cells":[{"header":true,"rowspan":2,"colspan":1,"blocks":[{"type":"paragraph","text":"가"}]},{"header":true,"rowspan":1,"colspan":2,"blocks":[{"type":"paragraph","text":"나"}]}]},
              {"cells":[{"header":false,"rowspan":1,"colspan":1,"blocks":[{"type":"paragraph","text":"다"}]}]}]}]}]}
            """)!.AsObject();
        var part = Assert.Single(RegulationView.Parts(new SiteRegulation(new(), section)));
        Assert.Equal("기준일: 2026-01-01", part.Notice);
        Assert.Equal(("표", true), (part.Blocks[0].Text, part.Blocks[0].Heading));
        Assert.Equal(3, part.Blocks[1].Columns);
        Assert.Equal(new[] { ("", 1), ("다", 1), ("", 1) }, part.Blocks[1].Rows![1].Select(c => (c.Text, c.Columns)));
    }

    [Fact]
    public async Task 지도_조각은_그림만_주고_실패의_글에_키가_없다()
    {
        const string key = "TEST-0000";
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.Concat(new byte[24]).ToArray();
        HttpResponseMessage Image() => new(HttpStatusCode.OK) { Content = new ByteArrayContent(png) { Headers = { ContentType = new("image/png") } } };
        Assert.Equal(png, (await new SiteData(() => key, () => new FakeHandler(_ => Image())).TileAsync(16, 55880, 25380)).Value);
        Assert.Equal(SiteStatus.NoKey, (await new SiteData(() => null, () => throw new Exception("부르지 않는다")).TileAsync(16, 55880, 25380)).Status);
        var failed = await new SiteData(() => key, () => new FakeHandler(uri => throw new HttpRequestException(uri.AbsoluteUri))).TileAsync(16, 55880, 25380);
        Assert.Null(failed.Value);
        Assert.DoesNotContain(key, failed.Notice);
    }

    [Fact]
    public void 지도에서_본_범위의_검사가_만들_때와_같다()
    {
        var projection = new LocalProjection(new GeoPoint(127, 37.5));
        GeoFeature Box(string id, double x0, double x1) => new()
        {
            Id = id, Polygons = new() { new() { new() { projection.ToGeo(x0, -5), projection.ToGeo(x1, -5), projection.ToGeo(x1, 5), projection.ToGeo(x0, 5), projection.ToGeo(x0, -5) } } },
        };
        var parcels = new[] { Box("a", -80, 0), Box("b", 0, 80) };
        var centre = SiteReader.Centre(parcels);
        var local = new LocalProjection(centre);
        var (width, depth) = SiteReader.ParcelRange(SiteSelection.Create(parcels, local), local);
        Assert.InRange(width, 160, 160.2);
        Assert.InRange(depth, 10, 10.2);
    }
}
