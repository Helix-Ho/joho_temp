using System.Text.Json.Nodes;
using Joho.Drawing;
using static Joho.Mcp.McpTool;

namespace Joho.Mcp;

/// <summary>주기 도구와 안내문 도구.</summary>
internal static class AnnotateTools
{
    /// <summary>안내문 도구. 도구 목록의 맨 앞에 오도록 가장 먼저 등록한다.</summary>
    public static void RegisterGuide()
    {
        McpHost.Add("joho_guide",
            "JOHO's drawing method in short texts (Korean): how to go from a model to finished sheets, what the classes mean, how to place sections, " +
            "how to annotate, how to draw things JOHO does not automate, what to check before exporting. Without 'topic' it lists the topics. " +
            "Read 'workflow' before making drawings; read the others when you reach that step.",
            new()
            {
                ["topic"] = Prop("string", "Topic id from the list. Omit to list topics."),
            }, [], readOnly: true, Guide);
    }

    public static void Register()
    {
        McpHost.Add("joho_annotate",
            "Place annotation on a drawing in the office's standard shapes. You decide what to place and where; JOHO decides how it looks " +
            "(text heights, symbol sizes and J layers come from the standard: joho_standard_read part=annotation). " +
            "A point is model coordinates [x, y, z] (projected onto the drawing along the view direction) or paper millimetres [x, y] from the sheet's lower-left corner. " +
            "The objects are ordinary Rhino objects on JOHO::도면::J-… layers: they survive joho_drawing_update and are exported. " +
            "A 'set' is replaced as a whole: send the complete set again to change it (e.g. after the model changed); items=[] removes it. If any item is invalid nothing is placed. " +
            "Item types — " +
            "text {at, text, style: label|room|note|title, align: left|center|right, angle}. " +
            "dimension {points: [p, p, …], side: top|bottom|left|right, tier: 1.., overall: bool}: a chain between consecutive points, placed outside the drawn content " +
            "on that side (tier 1 is nearest; 'overall' adds the total one tier further out); or give 'through' (a point on the dimension line) with optional direction: x|y. " +
            "grid {name, at, line: vertical|horizontal, bubble: top|bottom|left|right|both}: a grid line across the drawing through 'at', its bubble outside the dimension tiers. " +
            "level {at, name, side: left|right, layout: split|above|below}: a level mark outside the drawing at the height of 'at'; JOHO writes the height from the datum. " +
            "split (default) = name above the line, height below; two levels sent together that are too close for that (GL and the 1st floor) are written above / below their lines instead. " +
            "leader {points: [tip, …, text end], text, end: arrow|dot|none}. " +
            "section_mark {name, section, offset}: marks where another JohoSection cuts this drawing and which way it looks (taken from that section), its two ends 'offset' paper mm outside the content " +
            "(default: beyond three dimension tiers); or {name, from, to, look}. " +
            "arrow {points, text}: a direction arrow, e.g. stair UP. break {from, to}: a break line. north {at?}: north arrow (model +Y), plans only. " +
            "polyline {points, layer, closed, fill}: free lines or a solid fill on any J layer. " +
            "Any item may give 'layer' (a J layer name) to override its default layer. Look at the result with joho_drawing_image. More: joho_guide topic=annotation.",
            new()
            {
                ["document_id"] = CoreTools.DocProp(),
                ["section"] = Prop("string", "Section id or name; it must already have a drawing."),
                ["set"] = Prop("string", $"Name of the set these items form, e.g. '치수', '실명'. Default '{Annotator.DefaultSet}'."),
                ["replace"] = Prop("boolean", "Default true: the existing set of this name on this drawing is replaced. false adds to it."),
                ["around"] = Prop("array", "Two points [p, p]: the box that side-placed items (dimension side/tier, grid bubbles, level marks) stay outside of. " +
                    "Default: everything drawn except the sheet frame and backdrop classes (ground, surrounding buildings), i.e. usually the building."),
                ["items"] = ArrayOf(new JsonObject { ["type"] = "object", ["description"] = "{type, …} as described above." }, "Annotation items."),
            }, ["section", "items"], readOnly: false, Annotate);
    }

    private static JsonNode Guide(JsonObject args)
    {
        if (args.Str("topic") is not { Length: > 0 } topic)
            return new JsonObject
            {
                ["topics"] = new JsonArray(Joho.Guide.Topics().Select(t => (JsonNode?)new JsonObject { ["topic"] = t.Id, ["title"] = t.Title, ["about"] = t.About }).ToArray()),
            };
        return JsonValue.Create(Joho.Guide.Read(topic))!;
    }

    private static JsonNode Annotate(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var frame = SectionStore.Find(doc, args.NeedStr("section"));
        if (args["items"] is not JsonArray array) throw new ArgumentException("'items' must be an array.");
        var items = array.Select((n, i) => n as JsonObject ?? throw new ArgumentException($"items[{i}] must be an object.")).ToList();
        var result = Annotator.Apply(doc, frame, args.Str("set"), args.Bool("replace") ?? true, items, args["around"]);
        var added = new JsonObject();
        foreach (var (type, count) in result.Added) added[type] = count;
        var node = new JsonObject
        {
            ["section"] = frame.Data.Id,
            ["set"] = result.Set,
            ["removed_objects"] = result.Removed,
            ["placed"] = added,
            ["objects"] = result.Objects,
            ["content_bounds_mm"] = new JsonArray(result.Bounds.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray()),
            ["sets"] = new JsonObject(Annotator.Sets(doc, frame.Data.Id).Select(s => new KeyValuePair<string, JsonNode?>(s.Key, s.Value))),
        };
        if (result.Warnings.Count > 0) node["warnings"] = new JsonArray(result.Warnings.Select(w => (JsonNode?)JsonValue.Create(w)).ToArray());
        return node;
    }
}
