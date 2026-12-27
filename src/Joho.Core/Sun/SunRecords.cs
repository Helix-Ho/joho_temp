using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Joho.Sun;

/// <summary>
/// 일조 분석의 숫자를 JSON으로 적는 모양과, 문서에 남기는 기록(문서 사용자 텍스트 JOHO\sun). 기록은 분석마다 하나씩 뒤에 붙는 배열이다.
/// 모양은 docs/SCHEMA.md. joho_sun_read가 이것을 그대로 돌려준다.
/// </summary>
public static class SunRecords
{
    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>분석 하나의 조건. 결과와 기록이 함께 쓴다.</summary>
    public static JsonObject Conditions(SunHoursTime time, double grid, bool colorByLongest) => new()
    {
        ["date"] = time.DateText,
        ["start_time"] = time.StartText,
        ["end_time"] = time.EndText,
        ["step_minutes"] = time.StepMinutes,
        ["grid_m"] = grid,
        ["color_by"] = colorByLongest ? "longest" : "total",
    };

    /// <summary>{min, max, mean}(시간).</summary>
    public static JsonObject Hours(SunFigures figures) => new() { ["min"] = Round(figures.Min), ["max"] = Round(figures.Max), ["mean"] = Round(figures.Mean) };

    /// <summary>한 시간 칸마다의 넓이.</summary>
    public static JsonArray Areas(SunFigures figures)
    {
        var all = figures.Areas.Sum();
        return new(figures.Areas.Select((area, hour) => (JsonNode?)new JsonObject
        {
            ["from"] = hour, ["to"] = hour + 1, ["area_m2"] = Round(area), ["percent"] = all > 0 ? Math.Round(area / all * 100, 1) : 0,
        }).ToArray());
    }

    public static double Round(double value) => Math.Round(value, 3);

    public static JsonObject Create(string layer, Guid layerId, JsonObject conditions, JsonObject location, double sunUp, int objects, int cells, double area,
        SunFigures total, SunFigures longest, DateTimeOffset now)
    {
        var record = new JsonObject
        {
            ["id"] = Guid.NewGuid().ToString("N")[..8],
            ["created_at"] = now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
            ["layer"] = layer,
            ["layer_id"] = layerId.ToString(),
        };
        foreach (var (key, value) in conditions) record[key] = value?.DeepClone();
        record["location"] = location.DeepClone();
        record["sun_up_hours"] = Round(sunUp);
        record["objects"] = objects;
        record["cells"] = cells;
        record["area_m2"] = Round(area);
        record["total"] = Hours(total);
        record["longest"] = Hours(longest);
        return record;
    }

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
}

/// <summary>패널에 보이는 결과의 표.</summary>
public static class SunHoursText
{
    /// <summary>줄마다 이름, 총 일조 시간, 가장 긴 연속 시간. 위는 요약(시간), 아래는 한 시간 단위의 넓이 비율(%).</summary>
    public static IEnumerable<string[]> Rows(double area, SunFigures total, SunFigures longest)
    {
        static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
        string Part(double value) => (area > 0 ? value / area * 100 : 0).ToString("0.0", CultureInfo.InvariantCulture) + "%";
        yield return new[] { "", "총 시간", "가장 긴 연속" };
        yield return new[] { "평균", N(total.Mean), N(longest.Mean) };
        yield return new[] { "최소", N(total.Min), N(longest.Min) };
        yield return new[] { "최대", N(total.Max), N(longest.Max) };
        for (var hour = 0; hour < total.Areas.Length; hour++)
            yield return new[] { $"{hour}–{hour + 1}시간", Part(total.Areas[hour]), Part(longest.Areas[hour]) };
    }
}
