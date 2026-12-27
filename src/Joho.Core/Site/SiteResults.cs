using System.Text.Json.Nodes;

namespace Joho.Site;

/// <summary>SiteData의 답을 JSON으로 적는다(MCP 결과). status와 notice는 모든 결과에 같은 뜻으로 들어간다.</summary>
public static class SiteResults
{
    public const string AreaMethod = "calculated_from_boundary";

    public static JsonObject Search(string query, SiteAnswer<IReadOnlyList<AddressCandidate>> answer)
    {
        var result = Begin(answer.Status, answer.Notice);
        result["query"] = query;
        result["candidates"] = new JsonArray((answer.Value ?? []).Select(c => (JsonNode?)new JsonObject
        {
            ["pnu"] = c.Pnu,
            ["parcel_address"] = Text(c.ParcelAddress),
            ["road_address"] = Text(c.RoadAddress),
            ["building"] = Text(c.Building),
            ["longitude"] = c.Location.Lon,
            ["latitude"] = c.Location.Lat,
        }).ToArray());
        return result;
    }

    public static JsonObject Parcel(SiteAnswer<GeoFeature> answer)
    {
        var result = Begin(answer.Status, answer.Notice);
        if (answer.Value is not { } parcel) return result;
        var rings = parcel.Polygons.SelectMany(p => p).SelectMany(r => r).ToArray();
        var centre = new GeoPoint((rings.Min(p => p.Lon) + rings.Max(p => p.Lon)) / 2, (rings.Min(p => p.Lat) + rings.Max(p => p.Lat)) / 2);
        result["pnu"] = parcel.Pnu;
        result["address"] = Text(parcel.Address);
        result["jibun"] = Text(parcel.ParcelLabel);
        result["area_m2"] = Math.Round(Geo.Area(parcel, new LocalProjection(centre)), 2);
        result["area_method"] = AreaMethod;
        result["polygons"] = new JsonArray(parcel.Polygons.Select(polygon => (JsonNode?)new JsonArray(polygon.Select(ring =>
            (JsonNode?)new JsonArray(ring.Select(p => (JsonNode?)new JsonArray(p.Lon, p.Lat)).ToArray())).ToArray())).ToArray());
        result["source"] = "VWorld 연속지적도 (" + parcel.SourceLayer + ")";
        return result;
    }

    public static JsonObject Regulation(string pnu, SiteAnswer<SiteRegulation> answer)
    {
        var result = Begin(answer.Status, answer.Notice);
        result["pnu"] = pnu;
        // 읽지 못했을 때도 사람이 직접 열어 볼 주소는 준다.
        result["url"] = EumClient.ParcelUrl(pnu);
        if (answer.Value is not { } read) return result;
        var (lookup, evidence) = read;
        result["address"] = lookup["address"]?.DeepClone();
        result["retrieved_at"] = evidence["retrieved_at"]?.DeepClone();
        result["parcel"] = lookup["parcel_fields"]?.DeepClone();
        result["additional_reference"] = Text(lookup["additional_reference_text"]?.GetValue<string>() ?? "");
        result["candidates"] = lookup["fields"]?.DeepClone();
        // 구역의 원문은 sections에 표 그대로 있다. 출처에는 어디서 언제 읽었는지만 적는다.
        result["sections"] = evidence["sections"]?.DeepClone();
        result["sources"] = new JsonArray(lookup["sources"]!.AsArray().OfType<JsonObject>().Select(s => (JsonNode?)new JsonObject
        {
            ["title"] = s["title"]?.DeepClone(),
            ["url"] = s["url"]?.DeepClone(),
            ["retrieved_at"] = s["retrieved_at"]?.DeepClone(),
            ["reference_date"] = Text(s["reference_date"]?.GetValue<string>() ?? ""),
        }).ToArray());
        result["warnings"] = new JsonArray(new[] { lookup["warnings"], evidence["warnings"] }.OfType<JsonArray>()
            .SelectMany(w => w).Select(w => w!.GetValue<string>()).Distinct().Append(EumEvidence.Notice).Select(w => (JsonNode?)JsonValue.Create(w)).ToArray());
        return result;
    }

    internal static JsonObject Begin(SiteStatus status, string? notice)
    {
        var result = new JsonObject
        {
            ["status"] = status switch
            {
                SiteStatus.Ok => "ok", SiteStatus.Partial => "partial", SiteStatus.NotFound => "not_found", SiteStatus.NoKey => "no_key", _ => "failed",
            },
        };
        if (notice is not null) result["notice"] = notice;
        return result;
    }

    internal static string? Text(string value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
