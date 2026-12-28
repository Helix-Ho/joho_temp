using System.Text.Json.Nodes;
using Joho.Drawing;
using Rhino;
using static Joho.Mcp.McpTool;

namespace Joho.Mcp;

/// <summary>주기 도구와 안내문 도구.</summary>
internal static class AnnotateTools
{
    /// <summary>안내문 도구. 도구 목록의 맨 앞에 오도록 가장 먼저 등록한다.</summary>
    public static void RegisterGuide()
    {
        McpHost.Add("joho_guide",
            "How to use JOHO's tools, in short texts (Korean). Without 'topic' it lists the topics grouped by tool; read those of the tool you are using. " +
            "Drawing tool: how to go from a model to finished sheets, what the classes mean, how to place sections, " +
            "how to annotate, how to draw things JOHO does not automate, what to check before exporting. " +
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
            "A point is model coordinates [x, y, z] (projected onto the drawing along the view direction), paper millimetres [x, y] from the sheet's lower-left corner, " +
            "or the name of a grid line or level (joho_refs_set): the point where it crosses this drawing, which follows the reference when it moves. " +
            "On a blank drawing (joho_section_create kind=blank) there is no model, so only paper millimetres [x, y] are taken. " +
            "The objects are ordinary Rhino objects on JOHO::도면::J-… layers: they survive joho_drawing_update and are exported. " +
            "A 'set' is replaced as a whole: send the complete set again to change it (e.g. after the model changed); items=[] removes it. If any item is invalid nothing is placed. " +
            "Item types — " +
            "text {at, text, style: label|room|note|title, align: left|center|right, angle}: 'at' is the middle of the text height and, by align, its left end, centre (default) or right end. " +
            "dimension {points: [p, p, …], side: top|bottom|left|right, tier: 1.., overall: bool}: a chain between consecutive points. side top and left put it in the sheet's band — " +
            "fixed places measured from the top / left edge of the drawing area, wherever the building is: on top, dimension lines at 32, 28, 24 mm (tier 1, 2, 3), " +
            "extension lines starting at 36 mm, grid bubbles beyond at 12–20 mm; the left band is 10 mm deeper (lines at 42, 38, 34, extension lines from 46, bubbles still at 12–20) " +
            "so that floor level marks stand at 12–30 mm, as far from the frame as the bubbles. Each tier of the band holds one kind of dimension, so that every sheet reads the same: " +
            "tier 2 = between grids (plans) or between levels (elevations, sections), tier 3 = the overall, tier 1 = details (openings, parts) or left empty. " +
            "Without 'tier' a dimension whose points are all grid / level names goes on tier 2, any other on tier 1; 'overall' adds the total on tier 3. " +
            "side right and bottom have no band: the line goes 8, 12, 16 mm outside the drawn content ('overall' one tier further out). Or give 'through' (a point on the dimension line, anywhere — e.g. inside a room for a detail dimension, or a dimension that has nothing to do with the grids). A 'through' dimension may run at any angle: it measures along the line from the first point to the last, unless you give direction: x | y (sheet horizontal / vertical) | [p, q] (along the line p→q, e.g. two points on a slanted wall), or across: [p, q] | a grid or level name (perpendicular to that line: the clear distance between slanted grids, or from a boundary line to a corner). " +
            "extension: short|long — short (the standard's default) draws only a stub of the extension lines at the dimension line; long draws them from the measured points, for when it must be plain what is measured. " +
            "A number stands at the middle of its own segment, also when it is wider than the segment; numbers of neighbouring segments that would touch are pushed apart along the line just far enough (the standard's notation rule — nothing to do by hand). " +
            "shift: [mm, …] overrides that: one value per segment in paper mm, segments counted as they lie on the sheet (left to right, or bottom to top — not the order the points were sent in); + moves right on the sheet (up for a vertical dimension); the overall dimension is one more value at the end. A segment with a value has its number fixed at the middle of the segment plus that value; null or a missing value leaves it to the rule. " +
            "A number whose place is crossed by a grid line steps aside along the dimension line by itself, just clear of it, toward the nearer side; a number fixed by shift stays where it is. " +
            "grid {name, at, line: vertical|horizontal, bubble: top|bottom|left|right|both}: a grid line across the drawing through 'at' (and 'to' for a slanted one), pulled to the sheet's band where its bubble stands at a fixed place (top for vertical lines, left for horizontal ones by default). " +
            "level {at, name, side: left|right, layout: split|above|below}: a floor level mark at the height of 'at' (filled triangle on a line; the name above the line, the height below it); JOHO writes the height from the datum. side left (default) puts the mark in the sheet's band, 12–30 mm from the left edge of the drawing area (the same margin as the grid bubbles), its line running in to the building; side right has no band: the mark stands 20 mm outside the drawn content. " +
            "Grid lines and levels defined with joho_refs_set are drawn on every drawing automatically (set '" + Annotator.RefSet + "', owned by JOHO); use grid and level items only for a one-off. " +
            "Of two levels sent together that are too close for that (GL and the 1st floor) the upper one gets both rows above its line (above) and the lower one both below (below). " +
            "level_mark {at, name, side: right|left, symbol}: the height of one particular line or surface, written where it is (not a floor level): an open triangle touching 'at', a shelf line and the height JOHO reads from the point's model Z (give 'value', a model Z in mm, to state it; it is written relative to the datum like every level). On a plan give symbol: 'level-spot' and 'value'. " +
            "leader {points: [tip, …, text end], text, end: arrow|dot|none}. " +
            "section_mark {name, sheet, section}: marks where another JohoSection cuts this drawing and which way it looks (both taken from that section); 'sheet' is the number of the sheet that section is drawn on (lower half of the bubble). " +
            "Where its two ends sit is your call (no fixed place on the sheet): give 'from' and 'to', any two points, and they are moved onto the cut line and become the two ends (the inner end of each tail; the symbol reaches about 11.5 paper mm further out) - " +
            "use the same two points on every floor plan; or 'offset', paper mm outside the building (the drawn content without backdrop classes such as ground); with neither: 20 mm outside the building, stopping inside the content area (never in the band or margin) - look at the image and move it if it lands on something. " +
            "connect: true joins the two ends with a chain line across the drawing. Without 'section': {name, sheet, from, to, look} where 'look' is any point on the side the section looks toward. " +
            "One end carries the head (circle with name / sheet and a triangle pointing the way it looks), the other a short thick bar on the looking side: the head is at 'from', or for 'section' at the end that is the left edge of that section's own drawing. " +
            "arrow {points, text, text_at}: a direction arrow, e.g. stair UP; the text sits behind the tail unless text_at gives its centre. break {from, to}: a break line. north {at?}: north arrow, plans only; it points to the project's north (joho_refs_set north; model +Y while unset) and turns when that changes. " +
            "symbol {name, at, toward | angle, mirror, texts: {slot: text}}: one symbol of the office's symbol library (joho_standard_read part=annotation → symbols lists them with their text slots): " +
            "entrance / entrance-parking (tip at 'at', pointing 'toward'), slope (arrow tip at 'at'), window (number, type), room / room-number (name, number; the box fits the name), " +
            "title (number, series, sheet, title; the scale line is written by JOHO), level-mark and level-spot (placed with a level_mark item, which writes the height). " +
            "'toward' is a point the symbol's +X points at, 'angle' the same in degrees on the sheet; texts never rotate. " +
            "detail_mark {from, to, name, sheet, bubble?}: marks the part drawn as a detail: a rounded box (two-dot chain line) with corners 'from' and 'to', a bubble with the detail's name over the number of the sheet it is on, and a line from the bubble (centre 'bubble', default outside the top-left corner) to the box. " +
            "notes {points, to, texts: [..], side: right|left, grow: up|down}: a stacked material note for a wall or roof build-up: a dot at each of 'points' (one per layer), a line from the point farthest from 'to' through the others to 'to', and from 'to' one row per text with a tick. texts[i] names the material at points[i]; rows stack upward, so the first point's text is the bottom row, level with 'to' (grow: down stacks them downward instead). " +
            "table {at, rows: [[cell, …], …], header: true|false, title, widths: [mm|null, …], align: [left|center|right, …]}: a table (building summary, area schedule, drawing list). 'at' is its top-left corner; it grows down and to the right. The look is the standard's and the same for every table: lines on J-ANNO-GRA1 (a line under every row, lines between columns, open at both sides), text 2.0 mm, rows 6 mm; header: true makes the first row a header (8 mm, centred); 'title' stands above the table at 3.0 mm with a bar in front. " +
            "What the table says and where it stands is yours to decide. A column without a width is as wide as its longest text plus the margins; give widths (paper mm) to line several tables up. Never build a table from polyline and text items. " +
            "revision {points | from, to}: a revision cloud around a closed polygon or a rectangle; write what changed next to it with a text item on layer J-REV1. " +
            "polyline {points, layer, closed, fill}: free lines or a solid fill on any J layer. " +
            "arc {center, from, to, layer}: an arc around 'center' from 'from' to the direction of 'to', the shorter way round (a door swing: hinge, leaf end when open, leaf end when closed). " +
            "Any item may give 'layer' (a J layer name) to override its default layer. Look at the result with joho_drawing_image. More: joho_guide topic=annotation.",
            new()
            {
                ["document_id"] = CoreTools.DocProp(),
                ["section"] = Prop("string", "Section id or name; it must already have a drawing."),
                ["set"] = Prop("string", $"Name of the set these items form, e.g. '치수', '실명'. Default '{Annotator.DefaultSet}'."),
                ["replace"] = Prop("boolean", "Default true: the existing set of this name on this drawing is replaced. false adds to it."),
                ["around"] = Prop("array", "Two points [p, p]: place this set's side-placed items (dimension side/tier, grid bubbles, level marks) around this box instead of in the sheet's band. " +
                    "Default: grid bubbles and top/left dimensions go to the sheet's band; level marks and right/bottom dimensions stay outside everything drawn except the sheet frame and backdrop classes (ground, surrounding buildings)."),
                ["items"] = ArrayOf(new JsonObject { ["type"] = "object", ["description"] = "{type, …} as described above." }, "Annotation items."),
            }, ["section", "items"], readOnly: false, Annotate);

        McpHost.Add("joho_annotate_edit",
            "Change single items of one annotation set without sending the set again: replace an item, remove items, append items. " +
            "'index' is the item's position in that set as joho_annotate_read lists it, counted from 0; every index in one call refers to the list as it was before the call. " +
            "The set is then re-placed as a whole from the edited list, exactly as if that list had been sent with joho_annotate, so the result and the warnings cover the whole set. " +
            "Use it after a model change (one dimension points at a wall that is gone, one room label has a new area) and when fixing an overlap (move one text). " +
            "A set left with no items is removed.",
            new()
            {
                ["document_id"] = CoreTools.DocProp(),
                ["section"] = Prop("string", "Section id or name."),
                ["set"] = Prop("string", "The set to edit."),
                ["update"] = ArrayOf(new JsonObject { ["type"] = "object", ["description"] = "{index, item}: 'item' is the complete new item {type, …}; it replaces the item at 'index'." },
                    "Items to replace."),
                ["remove"] = ArrayOf(new JsonObject { ["type"] = "integer" }, "Indexes of items to remove."),
                ["add"] = ArrayOf(new JsonObject { ["type"] = "object", ["description"] = "{type, …} as in joho_annotate." }, "Items to append after the existing ones."),
            }, ["section", "set"], readOnly: false, Edit);

        McpHost.Add("joho_annotate_read",
            "Read back the annotation sets of a drawing as the items they were placed with (the same shape joho_annotate takes), so a set can be changed without rewriting it: " +
            "find the item's index here and change just that item with joho_annotate_edit, or edit the list and send it whole again with joho_annotate. " +
            "Items are returned as sent: an object moved by hand afterwards is not reflected, and an item whose objects were all deleted is gone.",
            new()
            {
                ["document_id"] = CoreTools.DocProp(),
                ["section"] = Prop("string", "Section id or name."),
                ["set"] = Prop("string", "One set. Omit for all sets of this drawing."),
            }, ["section"], readOnly: true, Read);
    }

    private static JsonNode Read(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var frame = SectionStore.Find(doc, args.NeedStr("section"));
        var counts = Annotator.Sets(doc, frame.Data.Id);
        var wanted = args.Str("set") is { Length: > 0 } one ? one.Trim() : null;
        if (wanted is not null && !counts.ContainsKey(wanted))
            throw new ArgumentException($"이 도면에 '{wanted}' 묶음이 없습니다. 있는 묶음: {(counts.Count > 0 ? string.Join(", ", counts.Keys) : "없음")}");
        var sets = new JsonArray();
        foreach (var (name, count) in counts)
        {
            if (wanted is not null && name != wanted) continue;
            var (items, around, unknown) = Annotator.Items(doc, frame.Data.Id, name);
            var node = new JsonObject { ["set"] = name, ["objects"] = count };
            if (around is not null) node["around"] = around;
            node["items"] = new JsonArray(items.Select(i => (JsonNode?)i).ToArray());
            // 항목이 적혀 있지 않은 개체(이 기능 전에 놓았거나 손으로 태그를 붙인 것)
            if (unknown > 0) node["objects_without_item"] = unknown;
            sets.Add(node);
        }
        return new JsonObject { ["section"] = frame.Data.Id, ["sets"] = sets };
    }

    private static JsonNode Guide(JsonObject args)
    {
        if (args.Str("topic") is not { Length: > 0 } topic)
        {
            var topics = Joho.Guide.Topics().ToLookup(t => McpHost.Registry.SetOf(t.Id));
            return new JsonObject
            {
                ["tools"] = new JsonArray(McpHost.Registry.Sets.Select(set => (JsonNode?)new JsonObject
                {
                    ["tool"] = set.Id, ["name"] = set.Name,
                    ["topics"] = new JsonArray(topics[set].Select(t => (JsonNode?)new JsonObject { ["topic"] = t.Id, ["title"] = t.Title, ["about"] = t.About }).ToArray()),
                }).ToArray()),
            };
        }
        return JsonValue.Create(Joho.Guide.Read(topic))!;
    }

    private static JsonNode Annotate(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var frame = SectionStore.Find(doc, args.NeedStr("section"));
        if (args["items"] is not JsonArray array) throw new ArgumentException("'items' must be an array.");
        var items = array.Select((n, i) => n as JsonObject ?? throw new ArgumentException($"items[{i}] must be an object.")).ToList();
        if (args.Str("set")?.Trim() == Annotator.RefSet)
            throw new ArgumentException($"'{Annotator.RefSet}' 묶음은 JOHO가 3D의 축선·레벨에서 놓습니다. 기준은 joho_refs_set으로, 이 도면에서의 자리는 joho_section_update의 refs로 바꾸세요.");
        var result = Annotator.Apply(doc, frame, args.Str("set"), args.Bool("replace") ?? true, items, args["around"]);
        return Placed(doc, frame, result);
    }

    /// <summary>
    /// 묶음의 항목을 하나씩 고친다. 보낸 내용을 읽어 고친 목록으로 묶음을 다시 놓는다(joho_annotate로 그 목록을 보낸 것과 같다).
    /// 번호는 고치기 전 목록에서의 자리다.
    /// </summary>
    private static JsonNode Edit(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var frame = SectionStore.Find(doc, args.NeedStr("section"));
        var set = args.NeedStr("set").Trim();
        if (set == Annotator.RefSet)
            throw new ArgumentException($"'{Annotator.RefSet}' 묶음은 JOHO가 3D의 축선·레벨에서 놓습니다. 기준은 joho_refs_set으로, 이 도면에서의 자리는 joho_section_update의 refs로 바꾸세요.");
        var counts = Annotator.Sets(doc, frame.Data.Id);
        if (!counts.ContainsKey(set))
            throw new ArgumentException($"이 도면에 '{set}' 묶음이 없습니다. 있는 묶음: {(counts.Count > 0 ? string.Join(", ", counts.Keys) : "없음")}");
        var (items, around, unknown) = Annotator.Items(doc, frame.Data.Id, set);
        if (unknown > 0)
            throw new ArgumentException($"'{set}' 묶음에는 보낸 내용이 적혀 있지 않은 개체가 {unknown}개 있어 하나씩 고칠 수 없습니다(다시 놓으면 그 개체가 사라집니다). 묶음을 joho_annotate로 통째로 다시 보내세요.");

        static JsonArray List(JsonObject args, string key) =>
            args[key] is null ? new JsonArray() : args[key] as JsonArray ?? throw new ArgumentException($"'{key}' must be an array.");
        int Index(JsonNode? node, string where)
        {
            if (node is not JsonValue value || !value.TryGetValue<double>(out var number) || number != Math.Floor(number))
                throw new ArgumentException($"{where}: 번호는 정수여야 합니다.");
            var index = (int)number;
            if (index < 0 || index >= items.Count)
                throw new ArgumentException($"{where}: {index}번 항목이 없습니다. '{set}' 묶음의 항목은 0 ~ {items.Count - 1}번입니다(joho_annotate_read).");
            return index;
        }
        var updates = new Dictionary<int, JsonObject>();
        var u = 0;
        foreach (var node in List(args, "update"))
        {
            var where = $"update[{u++}]";
            if (node is not JsonObject entry) throw new ArgumentException($"{where} must be an object {{index, item}}.");
            var index = Index(entry["index"], where);
            if (entry["item"] is not JsonObject item) throw new ArgumentException($"{where}: 'item'에 새 항목 전체({{type, …}})를 주세요.");
            if (!updates.TryAdd(index, item)) throw new ArgumentException($"{where}: {index}번이 두 번 나옵니다.");
        }
        var removed = new HashSet<int>();
        var r = 0;
        foreach (var node in List(args, "remove"))
        {
            var index = Index(node, $"remove[{r++}]");
            if (updates.ContainsKey(index)) throw new ArgumentException($"{index}번을 고치면서 지울 수는 없습니다.");
            removed.Add(index);
        }
        var added = List(args, "add").Select((n, i) => n as JsonObject ?? throw new ArgumentException($"add[{i}] must be an object.")).ToList();
        if (updates.Count + removed.Count + added.Count == 0) throw new ArgumentException("update, remove, add 가운데 하나는 주세요.");

        var edited = new List<JsonObject>();
        for (var i = 0; i < items.Count; i++)
        {
            if (removed.Contains(i)) continue;
            edited.Add(updates.TryGetValue(i, out var changed) ? changed : items[i]);
        }
        edited.AddRange(added);
        if (edited.Count == 0)
        {
            var gone = Annotator.Remove(doc, frame, set);
            return new JsonObject
            {
                ["section"] = frame.Data.Id, ["set"] = set, ["removed_objects"] = gone, ["items"] = 0,
                ["sets"] = new JsonObject(Annotator.Sets(doc, frame.Data.Id).Select(s => new KeyValuePair<string, JsonNode?>(s.Key, s.Value))),
            };
        }
        JsonObject node2;
        try { node2 = Placed(doc, frame, Annotator.Apply(doc, frame, set, true, edited, around)); }
        catch (ArgumentException error)
        {
            // Apply의 번호(items[n])는 고친 뒤 목록에서의 자리다.
            throw new ArgumentException($"고친 목록을 놓지 못해 아무것도 바꾸지 않았습니다. {error.Message} (items[n]은 고친 뒤 목록에서의 자리)");
        }
        node2["items"] = edited.Count;
        node2["edited"] = new JsonObject { ["updated"] = updates.Count, ["removed"] = removed.Count, ["added"] = added.Count };
        return node2;
    }

    private static JsonObject Placed(RhinoDoc doc, SectionFrame frame, AnnotateResult result)
    {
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
        // 빈 도면에는 모델에서 그려진 내용이 없다. 없는 범위를 적지 않는다.
        if (frame.Blank) node.Remove("content_bounds_mm");
        if (result.Warnings.Count > 0) node["warnings"] = new JsonArray(result.Warnings.Select(w => (JsonNode?)JsonValue.Create(w)).ToArray());
        return node;
    }
}
