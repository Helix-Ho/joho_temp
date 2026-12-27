using System.Text.Json.Nodes;
using Joho.Site;
using Xunit;
using static Joho.Tests.SiteChecks;

namespace Joho.Tests;

/// <summary>토지이음의 필지 사실과 후보값. AHA 0.1.1의 EumCrawl 검사에서 개체 정보(EumApply)를 뺀 부분을 옮겼다. 응답은 모두 꾸민 것이다.</summary>
public class EumParserTests
{
    private static readonly System.Text.Json.JsonElement facts = Facts;
    private static readonly string sourcePnu = facts.GetProperty("pnu").GetString()!;
    private static readonly string sourceAddress = facts.GetProperty("address").GetString()!;
    private static readonly double sourceArea = facts.GetProperty("area_m2").GetDouble();
    private static readonly string sourceAreaText = facts.GetProperty("area_text").GetString()!;
    private static readonly string sourceMarkCodes = facts.GetProperty("mark_codes").GetString()!;
    private static readonly string sourceOrdinance = facts.GetProperty("ordinance").GetString()!;
    private static readonly double sourceBcr = facts.GetProperty("bcr_percent").GetDouble();
    private static readonly double sourceFar = facts.GetProperty("far_percent").GetDouble();
    private static readonly double sourceFarConditional = facts.GetProperty("far_conditional_percent").GetDouble();
    private static readonly string sourceFarCondition = facts.GetProperty("far_condition_text").GetString()!;
    private static readonly string sourceRatioDate = facts.GetProperty("ratio_date").GetString()!;
    private static readonly string sourceSetbackDate = facts.GetProperty("setback_date").GetString()!;
    private static readonly string main = Fixture("parcel-synthetic.html");
    private static string RatioCell(string name, string visible, string hidden = "999") => $"<td><input name='{name}' value='{hidden}'>{visible}</td>";

    [Fact]
    public void 필지_사실을_화면의_칸에서만_읽는다()
    {
        EumParser.ValidateParcel(main, sourcePnu);
        Check(EumParser.ParcelAddress(main) == sourceAddress, "Parcel identity/address");
        var reference = EumParser.ParcelReferenceText(main);
        Check(reference.Contains("지목: 대") && reference.Contains("면적: " + sourceAreaText), "Read exact main-page category and area");
        Check(reference.Contains("제2종일반주거지역") && reference.Contains("소로2류(폭 8m~10m)(접합)")
            && reference.Contains("상대보호구역<교육환경 보호에 관한 법률>") && reference.Contains("허가대상:외국인"),
            "Preserve parcel designations, adjacent-road qualifiers, other laws and specific conditions");
        Check(!reference.Contains("닫기") && !reference.Contains("자세히") && !reference.Contains("중층 중심의 주거용")
            && reference.Split("제2종일반주거지역").Length == 2, "Exclude nested popup explanations and duplicate titles");
        Check(EumParser.ParcelReferenceText("<td id='present_area'>자료 없음</td><li>제3종일반주거지역 범례</li>") == "",
            "Unknown area and map legend never become parcel facts");
        var parcelFields = EumParser.ParseParcelFields(main);
        Check(parcelFields["land_category"]?["value"]?.GetValue<string>() == "대"
            && parcelFields["area_m2"]?["value"]?.GetValue<double>() == sourceArea, "Parcel facts have named text/number candidates");
        Check(parcelFields["land_use_zones"]?["value"]?["national_plan"]?.GetValue<string>().Contains("소로2류(폭 8m~10m)(접합)") == true
            && parcelFields["land_use_zones"]?["value"]?["other_laws"]?.GetValue<string>().Contains("상대보호구역") == true,
            "Preserve original legal groups and qualifiers, not a union of zones");
    }

    [Fact]
    public void 없는_사실은_미확인이고_적힌_0은_값이다()
    {
        var missingFacts = EumParser.ParseParcelFields("<td id='present_area'>자료 없음</td><td id='present_mark1'>-</td>");
        Check(EumParser.ParcelFields.All(f => missingFacts[f]?["status"]?.GetValue<string>() == "unknown" && missingFacts[f]?["value"] is null),
            "Absent parcel facts remain unknown, never zero or no restriction");
        Check(EumParser.ParseParcelFields("<td id='present_area'>0 ㎡</td>")["area_m2"]?["value"]?.GetValue<double>() == 0,
            "An explicit zero area is not an omitted value");
    }

    [Fact]
    public void 높이_요청에_쓸_지역_코드와_필지_주소()
    {
        Check(EumParser.MarkCodes(main) == sourceMarkCodes, "Use actual marked parcel zones for the height request");
        Check(EumClient.ParcelUrl(sourcePnu).StartsWith("https://www.eum.go.kr/web/ar/lu/luLandDet.jsp?pnu="),
            "Official parcel URL is available without a lookup");
        try { EumClient.ParcelUrl("https://example.com/"); throw new Exception("Arbitrary parcel URL accepted"); }
        catch (ArgumentException) { }
    }

    [Fact]
    public void 건폐율과_용적률은_조례_칸의_가장_작은_백분율이고_확인이_필요하다()
    {
        var fields = EumParser.ParseFields(Fixture("ratios-synthetic.html"), Fixture("height-synthetic.html"), "", Fixture("setback-synthetic.html"));
        Check(fields["bcr_percent"]?["value"]?.GetValue<double>() == sourceBcr, "Use the ordinance cell, never 0% diagram");
        Check(fields["far_percent"]?["status"]?.GetValue<string>() == "candidate"
            && fields["far_percent"]?["value"]?.GetValue<double>() == sourceFar, "Conditional FAR uses the observed minimum as a numerical reference");
        Check(fields["far_percent"]?["method"]?.GetValue<string>() == "minimum_percentage"
            && fields["far_percent"]?["notice"]?.GetValue<string>() == EumParser.RatioPolicyNotice
            && fields["far_percent"]?["observed_percentages"] is JsonArray { Count: 2 }
            && fields["far_percent"]!["observed_percentages"]!.AsArray().Any(v => v?.GetValue<double>() == sourceFarConditional)
            && fields["far_percent"]?["requires_confirmation"]?.GetValue<bool>() == true,
            "Minimum is an explicitly identified heuristic with original observed numbers and confirmation, not a legal determination");
        Check(fields["far_percent"]?["text"]?.GetValue<string>().Contains(sourceFarCondition) == true, "Preserve condition text");
        Check(fields["max_height_m"]?["value"] is null && fields["setback_m"]?["value"] is null, "Daylight diagram is not a sitewide height/setback");
        Check(EumParser.ReferenceDate(Fixture("setback-synthetic.html"), "K2") == sourceSetbackDate, "Preserve hidden legal reference date");
        Check(EumParser.ReferenceDate(Fixture("ratios-synthetic.html"), "GY") == sourceRatioDate, "Preserve displayed legal reference date");
    }

    [Fact]
    public void 빈_응답은_미확인이고_높이는_분명한_한_값만_읽는다()
    {
        var empty = EumParser.ParseFields(Fixture("empty.html"), "", "", "");
        Check(EumParser.NumericFields.All(f => empty[f]?["status"]?.GetValue<string>() == "unknown" && empty[f]?["value"] is null), "Empty means unknown, never unlimited or zero");
        var explicitHeight = EumParser.ParseFields("", "<table><tr><th>최고높이</th><td>25m 이하</td></tr><tr><th>최고층수</th><td>7층</td></tr></table>", "", "");
        Check(explicitHeight["max_height_m"]?["value"]?.GetValue<double>() == 25 && explicitHeight["max_floors"]?["value"]?.GetValue<double>() == 7, "Strict labelled table grammar");
    }

    [Fact]
    public void 겹친_지역은_칸마다_가장_작은_값을_쓴다()
    {
        var multi = EumParser.ParseFields(Fixture("ratios-synthetic.html") + Fixture("ratios-synthetic.html"), "", "", "");
        Check(multi["bcr_percent"]?["value"]?.GetValue<double>() == sourceBcr
            && multi["bcr_percent"]?["observed_percentages"] is JsonArray { Count: 1 }, "Duplicate zone values do not change the minimum");
        var overlap = EumParser.ParseFields("<td>5% 법률 일반 설명</td>" +
            RatioCell("gun_basic_A", "60%") + RatioCell("gun_basic_B", "40% (특정 용도)") +
            RatioCell("yong_basic_A", "230% · 재건축 250%") + RatioCell("yong_basic_B", "180%"), "", "", "");
        Check(overlap["bcr_percent"]?["value"]?.GetValue<double>() == 40
            && overlap["far_percent"]?["value"]?.GetValue<double>() == 180,
            "Overlapping zones and conditional values use their own column minima; unrelated cells are excluded");
    }

    [Fact]
    public void 백분율의_범위와_소수를_읽는다()
    {
        foreach (var range in new[] { "100~250%", "100 % ~ 250 %", "100～250％", "100–250퍼센트", "100부터 250%", "250~100%" })
        {
            var parsed = EumParser.ParseFields(RatioCell("yong_basic_A", range), "", "", "");
            Check(parsed["far_percent"]?["value"]?.GetValue<double>() == 100
                && parsed["far_percent"]?["observed_percentages"] is JsonArray { Count: 2 },
                "A shared range unit covers both endpoints: " + range);
        }
        var decimals = EumParser.ParseFields(RatioCell("gun_basic_A", "60.5% 또는 45.25퍼센트") +
            RatioCell("yong_basic_A", "1,200.5% / 999.75%"), "", "", "");
        Check(decimals["bcr_percent"]?["value"]?.GetValue<double>() == 45.25
            && decimals["far_percent"]?["value"]?.GetValue<double>() == 999.75, "Decimal percentages and grouped thousands preserve numeric precision");
    }

    [Fact]
    public void 백분율이_아닌_것은_값이_되지_않는다()
    {
        foreach (var unsupported in new[] { "60", "자료 없음", "면적 60㎡ · 2026.10.05 · 20m · 7층", "101%", "-10%", "−10%", "+10%", "- 20%", "− 20%", "+ 20%", "1,00%", "1,50%", "1.2.3%" })
        {
            var parsed = EumParser.ParseFields(RatioCell("gun_basic_A", unsupported, "60"), "", "", "");
            Check(parsed["bcr_percent"]?["status"]?.GetValue<string>() == "unknown"
                && parsed["bcr_percent"]?["value"] is null, "Missing/invalid BCR remains unknown despite a hidden value: " + unsupported);
        }
        var explicitRange = EumParser.ParseFields(RatioCell("yong_basic_A", "100 % 이상 250 % 이하"), "", "", "");
        Check(explicitRange["far_percent"]?["value"]?.GetValue<double>() == 100
            && explicitRange["far_percent"]?["observed_percentages"] is JsonArray { Count: 2 }, "Two explicit units with prose keep both percentages");
        var mixedUnits = EumParser.ParseFields(RatioCell("yong_basic_A", "3~10m 이격, 200%"), "", "", "");
        Check(mixedUnits["far_percent"]?["value"]?.GetValue<double>() == 200
            && mixedUnits["far_percent"]?["observed_percentages"] is JsonArray { Count: 1 }, "A metre range does not borrow a later unrelated percent unit");
        var invalidMaximum = EumParser.ParseFields(RatioCell("yong_basic_A", "10001% / -200%") +
            RatioCell("gun_basic_A", "105% 또는 75%"), "", "", "");
        Check(invalidMaximum["far_percent"]?["value"] is null
            && invalidMaximum["bcr_percent"]?["value"]?.GetValue<double>() == 75, "Out-of-domain tokens do not become ratio references");
        var explicitZero = EumParser.ParseFields(RatioCell("gun_basic_A", "0% 또는 60%"), "", "", "");
        Check(explicitZero["bcr_percent"]?["value"]?.GetValue<double>() == 0,
            "Explicit ordinance-cell zero is a value, distinct from excluded diagram placeholders or missing data");
    }

    [Fact]
    public void 조건이_있는_높이는_숫자로_읽지_않는다()
    {
        var conditionalHeight = EumParser.ParseFields("", "<tr><th>최고높이</th><td>25m 또는 30m</td></tr>", "", "");
        Check(conditionalHeight["max_height_m"]?["value"] is null,
            "Minimum policy does not leak into heights, floors or boundary-dependent setbacks");
        Check(!EumParser.IsPnu("9900000000300010000"), "Invalid parcel discriminator rejected");
        Check(EumParser.Text("<script>bad()</script><p>조건 &amp; 예외</p>") == "조건 & 예외", "Discard scripts, preserve decoded terms");
    }

    [Fact]
    public void 점검_화면은_필지로_보지_않는다()
    {
        try { EumParser.ValidateParcel(Fixture("failure.html"), sourcePnu); throw new Exception("Failure page accepted"); }
        catch (InvalidDataException) { }
    }

    [Fact]
    public async Task 한_번의_조회로_필지와_네_구역을_읽는다()
    {
        var handler = new FixtureHandler();
        using (var client = new EumClient(handler))
        {
            var result = await client.LookupAsync(sourcePnu);
            Check(result["url"]?.GetValue<string>() ==
                EumClient.ParcelUrl(sourcePnu),
                "Successful lookup returns the queried parcel's public land-use-plan page, not an AJAX endpoint");
            Check(result["sources"] is JsonArray { Count: 5 }, "Main-page reference plus four regulation responses");
            Check(result["fields"]?["bcr_percent"]?["value"]?.GetValue<double>() == sourceBcr, "HTTP codepage decoding and extraction");
            Check(result["warnings"]!.AsArray().Any(w => w?.GetValue<string>() == EumParser.RatioPolicyNotice),
                "Every lookup includes the minimum extraction policy for callers");
            Check(handler.Requests.Count == 5 && handler.Requests.Single(u => u.AbsolutePath.Contains("CAjax")).Query.Contains("markUcodes=" + Uri.EscapeDataString(sourceMarkCodes)),
                "Main facts add no requests and height parameters match the official screen");
            var notes = EumParser.Notes(new[] { result });
            Check(!notes.Contains("면적:") && !notes.Contains("지목:") && notes.Contains($"제2종일반주거지역 · 용적률(조례): {sourceFar}%")
                && notes.Contains(sourceFarCondition) && notes.Contains("최고높이: 명확한 단일 수치를 확인하지 못했습니다.")
                && notes.Contains(EumParser.RatioPolicyNotice) && notes.Contains($"용적률(조례) 최솟값 참고: {sourceFar}%"),
                "Parcel facts are separate from notes; regulatory evidence and unknown limits stay explicit");
            Check(notes.Contains("건축선: ") && notes.Contains("대지 안의 공지: ")
                && notes.Contains(sourceOrdinance) && notes.Contains("별표4") && notes.Contains("대지 안의 공지기준"),
                "Notes retain fetched building-line and open-space source text without a numeric setback");
            Check(result["sources"]![1]?["text"]?.GetValue<string>().Contains("0%") == true,
                "Original regulation evidence stays in the lookup result for review");
        }
    }

    [Fact]
    public async Task 한_구역이_실패해도_나머지와_원문_주소는_남는다()
    {
        using (var client = new EumClient(new FixtureHandler(failTab: true)))
        {
            var result = await client.LookupAsync(sourcePnu);
            Check(result["warnings"] is JsonArray { Count: 2 }, "A failed tab remains visible alongside the ratio policy notice");
            Check(result["fields"]?["bcr_percent"]?["value"] is null, "Failed ratio tab never yields default values");
            Check(result["url"]?.GetValue<string>() == EumClient.ParcelUrl(sourcePnu),
                "Partial regulation failure still provides the successfully verified parcel's public review link");
        }
    }

    [Fact]
    public async Task 멈춘_응답은_제한_시간에_끊는다()
    {
        using (var client = new EumClient(new FixtureHandler(stalledPath: "luLandDet.jsp"), TimeSpan.FromMilliseconds(40)))
        using (var safety = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
        {
            try { await client.LookupAsync(sourcePnu, safety.Token); throw new Exception("Stalled body escaped the request deadline"); }
            catch (HttpRequestException) { Check(!safety.IsCancellationRequested, "The request deadline cancels a body after headers arrive"); }
        }
        using (var client = new EumClient(new FixtureHandler(stalledPath: "GYAjax"), TimeSpan.FromMilliseconds(40)))
        using (var safety = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
        {
            var result = await client.LookupAsync(sourcePnu, safety.Token);
            Check(result["warnings"] is JsonArray { Count: 2 } && result["sources"] is JsonArray { Count: 4 }
                && result["fields"]?["bcr_percent"]?["value"] is null, "A stalled tab becomes unknown while remaining tabs continue");
        }
    }

    [Fact]
    public async Task 부른_쪽의_취소는_취소로_남는다()
    {
        using (var client = new EumClient(new FixtureHandler(stalledPath: "luLandDet.jsp"), TimeSpan.FromSeconds(2)))
        using (var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(40)))
        {
            try { await client.LookupAsync(sourcePnu, cancel.Token); throw new Exception("Caller cancellation was ignored"); }
            catch (OperationCanceledException) { Check(cancel.IsCancellationRequested, "Caller cancellation stays cancellation, not a recoverable tab failure"); }
        }
    }
}
