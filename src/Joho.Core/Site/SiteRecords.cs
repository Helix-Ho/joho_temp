using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Joho.Site;

/// <summary>
/// 문서에 남기는 대지의 기록(문서 사용자 텍스트 JOHO\site). 만든 때마다 하나씩 뒤에 붙는 JSON 배열이다.
/// 모양은 docs/SCHEMA.md. joho_site_read가 이것을 그대로 돌려준다.
/// </summary>
public static class SiteRecords
{
    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static JsonObject Create(SiteInput input, ModelOptions applied, string layer, Guid layerId, DateTimeOffset now) => new()
    {
        ["id"] = Guid.NewGuid().ToString("N")[..8],
        ["created_at"] = now.ToString("yyyy-MM-ddTHH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture),
        ["layer"] = layer,
        ["layer_id"] = layerId.ToString(),
        ["mode"] = input.XYOnly ? "xy" : "model",
        ["origin"] = Place(input.Origin),
        ["parcels"] = Parcels(input.Selection.Parcels),
        ["width_m"] = input.WidthMetres,
        ["depth_m"] = input.DepthMetres,
        ["terrain_level"] = input.XYOnly ? null : input.Request.TerrainLevel,
        ["options"] = SiteOptions.Write(applied, input.XYOnly),
        ["sources"] = Strings(input.Sources),
        ["missing"] = Strings(input.Missing),
    };

    public static JsonObject Place(GeoPoint point) => new() { ["latitude"] = Math.Round(point.Lat, 9), ["longitude"] = Math.Round(point.Lon, 9) };

    public static JsonArray Parcels(IEnumerable<GeoFeature> parcels) => new(parcels.Select(p => (JsonNode?)new JsonObject
    {
        ["pnu"] = p.Pnu,
        ["address"] = SiteResults.Text(p.Address),
        ["jibun"] = SiteResults.Text(p.ParcelLabel),
    }).ToArray());

    public static JsonArray Strings(IEnumerable<string> values) => new(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());

    /// <summary>읽을 수 없는 글이면 빈 목록이다.</summary>
    public static List<JsonObject> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try { return JsonNode.Parse(json) is JsonArray list ? list.OfType<JsonObject>().Select(o => (JsonObject)o.DeepClone()).ToList() : new(); }
        catch (JsonException) { return new(); }
    }

    public static string? Format(IReadOnlyList<JsonObject> records) =>
        records.Count == 0 ? null : new JsonArray(records.Select(r => (JsonNode?)r.DeepClone()).ToArray()).ToJsonString(Options);

    public static string? Text(JsonObject record, string name) =>
        record[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>기록의 원점. 없거나 읽을 수 없으면 null.</summary>
    public static GeoPoint? Origin(JsonObject record) =>
        record["origin"] is JsonObject origin && origin["latitude"] is JsonValue lat && lat.TryGetValue<double>(out var latitude) &&
        origin["longitude"] is JsonValue lon && lon.TryGetValue<double>(out var longitude) ? new(longitude, latitude) : null;
}
