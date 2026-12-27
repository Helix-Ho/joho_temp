using System.Text.Json.Nodes;

namespace Joho.Site;

/// <summary>토지이용계획 구역이 보여 주는 한 칸. NeedsCheck이면 '확인 필요'를 붙인다.</summary>
public sealed record RegulationField(string Key, string Label, string Text, bool NeedsCheck);

/// <summary>구역별 표의 한 칸. 합친 칸은 Columns(가로로 차지하는 열 수)에 들어 있고, 위에서 내려온 칸(rowspan)은 빈 글이다.</summary>
public sealed record RegulationCell(string Text, bool Header, int Columns);

/// <summary>구역 원문의 한 덩어리: 글(Rows가 null)이거나 표.</summary>
public sealed record RegulationBlock(string Text, bool Heading, int Columns = 0, IReadOnlyList<IReadOnlyList<RegulationCell>>? Rows = null);

public sealed record RegulationPart(string Title, string Notice, IReadOnlyList<RegulationBlock> Blocks);

/// <summary>
/// SiteData가 읽은 토지이음의 답을 사람이 볼 글과 표로 옮긴다. 값을 고르거나 판정하지 않는다(MCP의 결과와 같은 값이다).
/// 항목과 글은 원본(AHA의 EumPanel)을 따른다.
/// </summary>
public static class RegulationView
{
    public static readonly IReadOnlyList<(string Key, string Label)> Labels =
    [
        ("land_category", "지목"), ("area_m2", "면적 (㎡)"), ("land_use_zones", "용도지역·지구"),
        ("bcr_percent", "건폐율 (%)"), ("far_percent", "용적률 (%)"), ("setback_m", "이격거리 (m)"),
        ("max_height_m", "최고높이 (m)"), ("max_floors", "최고층수"), ("notes", "메모"),
    ];

    public static IReadOnlyList<RegulationField> Fields(SiteRegulation read) => Labels.Select(item =>
    {
        if (item.Key == "notes") return new RegulationField(item.Key, item.Label, EumParser.Notes([read.Lookup]), true);
        var field = read.Lookup["parcel_fields"]?[item.Key] ?? read.Lookup["fields"]?[item.Key];
        var text = Str(field, "status") switch
        {
            "candidate" => Format(field!["value"]),
            "conditional" => "조건부\n" + Str(field, "text"),
            _ => "미확인",
        };
        return new RegulationField(item.Key, item.Label, text, field?["requires_confirmation"]?.GetValue<bool>() != false);
    }).ToArray();

    /// <summary>'조회 참고'의 글: 알림과 출처마다의 기준일, 읽은 때, 원문.</summary>
    public static string Details(SiteRegulation read) =>
        string.Join("\n", new[] { read.Lookup["warnings"], read.Evidence["warnings"] }.OfType<JsonArray>().SelectMany(w => w).Select(w => w!.ToString()).Distinct()) +
        "\n\n" + string.Join("\n\n", (read.Lookup["sources"] as JsonArray ?? new()).Select(s =>
            $"{s?["title"]}\n기준일: {EmptyUnknown(s?["reference_date"])} · 조회: {s?["retrieved_at"]}\n{s?["url"]}\n{s?["text"]}"));

    /// <summary>다섯 구역의 표와 문단. 원문의 차례와 칸 그대로다.</summary>
    public static IReadOnlyList<RegulationPart> Parts(SiteRegulation read) => (read.Evidence["sections"] as JsonArray ?? new()).OfType<JsonObject>().Select(section =>
    {
        var date = Str(section, "reference_date");
        var notice = Str(section, "status") switch
        {
            "ok" => date.Length > 0 ? "기준일: " + date : "",
            "no_content" => "읽을 수 있는 본문을 확인하지 못했습니다. 규제가 없다는 뜻이 아닙니다.",
            _ => "읽지 못했습니다. " + Str(section, "error"),
        };
        return new RegulationPart(Str(section, "title"), notice, Blocks(section["blocks"] as JsonArray).ToArray());
    }).ToArray();

    private static IEnumerable<RegulationBlock> Blocks(JsonArray? blocks)
    {
        foreach (var block in (blocks ?? new()).OfType<JsonObject>())
        {
            if (Str(block, "type") != "table")
            {
                yield return new(Str(block, "text"), Str(block, "type") == "heading");
                continue;
            }
            if (Str(block, "caption") is { Length: > 0 } caption) yield return new(caption, true);
            var (columns, rows) = Grid(block["rows"] as JsonArray ?? new());
            if (rows.Count > 0) yield return new("", false, columns, rows);
            foreach (var note in Blocks(block["notes"] as JsonArray)) yield return note;
        }
    }

    /// <summary>합친 칸(rowspan·colspan)을 펴서 줄마다 같은 수의 열을 채운다.</summary>
    private static (int Columns, IReadOnlyList<IReadOnlyList<RegulationCell>> Rows) Grid(JsonArray rows)
    {
        var result = new List<IReadOnlyList<RegulationCell>>();
        // 열마다: 위의 칸이 아직 몇 줄을 더 차지하는가.
        var held = new List<int>();
        foreach (var row in rows.OfType<JsonObject>())
        {
            var line = new List<RegulationCell>();
            var column = 0;
            void Skip()
            {
                while (column < held.Count && held[column] > 0)
                {
                    held[column++]--;
                    line.Add(new("", false, 1));
                }
            }
            foreach (var cell in (row["cells"] as JsonArray ?? new()).OfType<JsonObject>())
            {
                Skip();
                int across = Math.Min(Int(cell, "colspan"), 50), down = Int(cell, "rowspan");
                line.Add(new(CellText(cell["blocks"] as JsonArray), cell["header"]?.GetValue<bool>() == true, across));
                for (var i = 0; i < across; i++, column++)
                {
                    if (column == held.Count) held.Add(0);
                    // 0은 표의 끝까지라는 뜻이다.
                    held[column] = down == 0 ? int.MaxValue : down - 1;
                }
            }
            Skip();
            if (line.Count > 0) result.Add(line);
        }
        var columns = result.Count == 0 ? 0 : result.Max(line => line.Sum(c => c.Columns));
        return (columns, result.Select(line =>
        {
            var missing = columns - line.Sum(c => c.Columns);
            return missing == 0 ? line : (IReadOnlyList<RegulationCell>)line.Append(new("", false, missing)).ToArray();
        }).ToArray());
    }

    private static string CellText(JsonArray? blocks) => string.Join("\n", Blocks(blocks).Select(b => b.Rows is null
        ? b.Text : string.Join("\n", b.Rows.Select(r => string.Join(" | ", r.Select(c => c.Text).Where(t => t.Length > 0)))))
        .Where(text => text.Length > 0));

    private static string Str(JsonNode? node, string key) => node?[key]?.ToString() ?? "";
    private static int Int(JsonNode node, string key) => node[key]?.GetValue<int>() ?? 1;
    private static string EmptyUnknown(JsonNode? node) => node is null || string.IsNullOrWhiteSpace(node.ToString()) ? "미확인" : node.ToString();

    private static string Format(JsonNode? node) => node is JsonObject value
        ? string.Join("\n", value.Select(p => (p.Key == "national_plan" ? "국토계획법" : p.Key == "other_laws" ? "다른 법령" : p.Key) + ": " + Format(p.Value)))
        : EmptyUnknown(node);
}
