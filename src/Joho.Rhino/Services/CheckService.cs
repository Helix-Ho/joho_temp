using System.Text.Json.Nodes;
using Joho.Data;
using Joho.Drawing;
using Joho.Export;
using Rhino;

namespace Joho.Services;

/// <summary>검사가 찾은 것. 판정이 아니라 사실의 목록이고, 없으면 비어 있다.</summary>
public sealed record CheckReport(
    List<CheckReport.LayerRow> Unclassified, List<CheckReport.StaleRow> Stale, List<CheckReport.ExportRow> NotExported, List<CheckReport.MarkRow> Marks)
{
    public sealed record LayerRow(string Layer, int Objects);
    /// <param name="Known">만든 때의 지문이 3dm에 있어 바뀐 것을 아는가. 전의 JOHO로 만든 도면에는 없다.</param>
    public sealed record StaleRow(string Id, string Sheet, bool Known);
    /// <param name="Before">전에 내보낸 적이 있는가.</param>
    public sealed record ExportRow(string Id, string Sheet, bool Before);
    public sealed record MarkRow(string Id, string Sheet, string Type, string Name, string Number, string Set);

    public bool IsEmpty => Unclassified.Count + Stale.Count + NotExported.Count + Marks.Count == 0;

    /// <summary>사람이 읽는 글(패널과 명령).</summary>
    public string Text()
    {
        if (IsEmpty) return "검사: 알릴 것이 없습니다.";
        var lines = new List<string>();
        void Add(string title, IEnumerable<string> rows)
        {
            var list = rows.ToList();
            if (list.Count == 0) return;
            lines.Add($"{title} ({list.Count})");
            lines.AddRange(list.Select(row => "  " + row));
        }
        Add("분류에 연결되지 않은 레이어", Unclassified.Select(r => $"{r.Layer}: 개체 {r.Objects}개"));
        Add("다시 만들지 않은 도면", Stale.Select(r => r.Sheet + (r.Known ? ": 모델이나 설정이 바뀌었습니다" : ": 만든 때의 기록이 없어 바뀌었는지 알 수 없습니다")));
        Add("내보낸 파일이 지금과 다른 장", NotExported.Select(r => r.Sheet + (r.Before ? ": 내보낸 뒤 내용이 달라졌습니다" : ": 내보낸 적 없음")));
        Add("없는 도면 번호를 가리키는 표시", Marks.Select(r => $"{r.Sheet}: {(r.Type == "section_mark" ? "단면 표시" : "상세 표시")} '{r.Name}' → {r.Number}"));
        return string.Join("\n", lines);
    }
}

/// <summary>검사. 출력 탭의 단추, JohoCheck 명령, MCP의 joho_drawing_check가 함께 쓴다. 아무것도 바꾸지 않는다(도면을 다시 만들지도 않는다).</summary>
public static class CheckService
{
    public static CheckReport Run(RhinoDoc doc)
    {
        var frames = SectionStore.All(doc);
        var numbers = frames.Select(f => f.Data.Number.Trim()).Where(n => n.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var exports = JohoDoc.GetPrints(doc, JohoKeys.Exports);
        var report = new CheckReport(
            LayerService.Read(doc).Where(r => r.ClassName is null && r.Objects > 0).Select(r => new CheckReport.LayerRow(r.Path, r.Objects)).ToList(),
            new(), new(), new());
        foreach (var frame in frames)
        {
            if (!DrawingService.HasDrawing(frame)) continue;
            var id = frame.Data.Id;
            var sheet = string.IsNullOrWhiteSpace(frame.Data.Number) ? frame.Data.Name : $"{frame.Data.Number.Trim()} {frame.Data.Name}";
            var behind = DrawingService.IsBehind(doc, frame);
            if (behind != false) report.Stale.Add(new(id, sheet, behind == true));
            var before = exports.TryGetValue(id, out var last);
            if (!before || last != ExportLog.Fingerprint(doc, frame)) report.NotExported.Add(new(id, sheet, before));
            foreach (var set in Annotator.Sets(doc, id).Keys)
            {
                foreach (var item in Annotator.Items(doc, id, set).Items)
                {
                    var type = Value(item, "type");
                    if (type is not ("section_mark" or "detail_mark")) continue;
                    // 번호를 적지 않은 표시는 아무 도면도 가리키지 않는다.
                    var number = Value(item, "sheet").Trim();
                    if (number.Length > 0 && !numbers.Contains(number)) report.Marks.Add(new(id, sheet, type, Value(item, "name"), number, set));
                }
            }
        }
        return report;
    }

    private static string Value(JsonObject item, string key) => item[key] is JsonValue value ? value.ToString() : "";
}
