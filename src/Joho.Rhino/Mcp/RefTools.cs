using System.Text.Json.Nodes;
using Joho.Data;
using Joho.Drawing;
using Rhino;
using Rhino.Geometry;
using static Joho.Mcp.McpTool;

namespace Joho.Mcp;

/// <summary>축선과 레벨(프로젝트의 기준) 도구.</summary>
internal static class RefTools
{
    public static void Register()
    {
        McpHost.Add("joho_refs_read",
            "The project's grid lines and levels: reference objects kept in the 3D model (layers JOHO::축선, JOHO::레벨), independent of model geometry. " +
            "JOHO draws them on every drawing they cross, in the standard shape (set '축선·레벨'), and redraws them when they are moved. " +
            "Also the project's north: degrees clockwise from model +Y (0 = +Y is north), used by the north symbol.",
            new() { ["document_id"] = CoreTools.DocProp() }, [], readOnly: true, args => Describe(CoreTools.Doc(args)));

        McpHost.Add("joho_refs_set",
            "Create, move, rename or remove grid lines and levels by name. Define them once. Where a grid line runs (column centres, wall centres, a wall face…) and which heights are levels (structural or finished floor…) follow the design's own references: JOHO prescribes neither; " +
            "every drawing then shows them at the true position and follows later changes, so do not place grid or level items per drawing with joho_annotate. " +
            "A grid is a line in plan (a vertical plane); it appears on plans, and on sections and elevations it is not parallel to. A level is a height; it appears on sections and elevations. " +
            "In joho_annotate a point may be given as a grid or level name instead of coordinates, e.g. a dimension {points: [\"X1\", \"X2\", \"X3\"]} — such items follow the reference when it moves. " +
            "Where the bubbles and level marks sit on one drawing: joho_section_update refs. " +
            "'north' sets the project's north (the site's orientation is a fact of the design; unset it is model +Y); north symbols already placed turn with it.",
            new()
            {
                ["document_id"] = CoreTools.DocProp(),
                ["grids"] = ArrayOf(new JsonObject { ["type"] = "object", ["description"] = "{name, from: [x, y], to: [x, y]} in model coordinates (plan)." },
                    "Grid lines to create or move, matched by name."),
                ["levels"] = ArrayOf(new JsonObject { ["type"] = "object", ["description"] = "{name, z} — z in model coordinates, mm." },
                    "Levels to create or move, matched by name. Drawings write the height from the datum next to the name."),
                ["north"] = Prop("number", "Direction of north in degrees clockwise from model +Y: 0 = +Y, 90 = +X, 180 = −Y. Read it from the site, do not assume."),
                ["remove"] = ArrayOf(new JsonObject { ["type"] = "string" }, "Names of grid lines or levels to remove."),
                ["rename"] = ArrayOf(new JsonObject { ["type"] = "object", ["description"] = "{from, to}" },
                    "Rename grid lines or levels (done first). Annotation items that use the old name as a point are rewritten to the new name."),
            }, [], readOnly: false, Set);
    }

    private static JsonObject Describe(RhinoDoc doc)
    {
        static JsonArray Xy(Point3d p) => new(Math.Round(p.X, 3), Math.Round(p.Y, 3));
        return new JsonObject
        {
            ["grids"] = new JsonArray(RefStore.Grids(doc).Select(g => (JsonNode?)new JsonObject { ["name"] = g.Name, ["from"] = Xy(g.From), ["to"] = Xy(g.To) }).ToArray()),
            ["levels"] = new JsonArray(RefStore.Levels(doc).Select(l => (JsonNode?)new JsonObject { ["name"] = l.Name, ["z"] = Math.Round(l.Z, 3) }).ToArray()),
            ["north"] = RefStore.North(doc),
        };
    }

    private static List<JsonObject> Objects(JsonObject args, string key) =>
        args[key] is null ? new List<JsonObject>()
        : args[key] is JsonArray array ? array.Select((n, i) => n as JsonObject ?? throw new ArgumentException($"{key}[{i}] must be an object.")).ToList()
        : throw new ArgumentException($"'{key}' must be an array.");

    private static JsonNode Set(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var grids = Objects(args, "grids");
        var levels = Objects(args, "levels");
        var remove = args.StrList("remove") ?? new List<string>();
        var renames = Objects(args, "rename").Select((r, i) => (From: r.NeedStr("from").Trim(), To: r.NeedStr("to").Trim(), Index: i)).ToList();
        var north = args.Num("north");
        if (grids.Count + levels.Count + remove.Count + renames.Count == 0 && north is null) throw new ArgumentException("grids, levels, north, remove, rename 가운데 하나는 주세요.");

        // 먼저 전부 읽어 본다: 하나라도 틀리면 아무것도 바꾸지 않는다.
        var newGrids = new List<(string Name, Point3d From, Point3d To)>();
        for (var i = 0; i < grids.Count; i++)
        {
            var name = grids[i].NeedStr("name").Trim();
            var from = grids[i].Vec("from", 2) ?? throw new ArgumentException($"grids[{i}] ({name}): from [x, y]가 필요합니다.");
            var to = grids[i].Vec("to", 2) ?? throw new ArgumentException($"grids[{i}] ({name}): to [x, y]가 필요합니다.");
            var a = new Point3d(from[0], from[1], 0);
            var b = new Point3d(to[0], to[1], 0);
            if (name.Length == 0) throw new ArgumentException($"grids[{i}]: 이름이 비어 있습니다.");
            if (a.DistanceTo(b) < 1) throw new ArgumentException($"grids[{i}] ({name}): from과 to가 같습니다.");
            newGrids.Add((name, a, b));
        }
        var newLevels = new List<(string Name, double Z)>();
        for (var i = 0; i < levels.Count; i++)
        {
            var name = levels[i].NeedStr("name").Trim();
            var z = levels[i].Num("z") ?? throw new ArgumentException($"levels[{i}] ({name}): z가 필요합니다.");
            if (name.Length == 0) throw new ArgumentException($"levels[{i}]: 이름이 비어 있습니다.");
            newLevels.Add((name, z));
        }
        var names = newGrids.Select(g => g.Name).Concat(newLevels.Select(l => l.Name)).ToList();
        if (names.GroupBy(n => n).FirstOrDefault(g => g.Count() > 1) is { } twice) throw new ArgumentException($"'{twice.Key}'이(가) 두 번 나옵니다. 축선과 레벨의 이름은 서로 달라야 합니다.");
        var gridNames = RefStore.Grids(doc).Select(g => g.Name).ToHashSet();
        var levelNames = RefStore.Levels(doc).Select(l => l.Name).ToHashSet();
        // 이름 바꾸기를 먼저 한 것으로 치고 나머지를 본다.
        foreach (var (from, to, index) in renames)
        {
            var set = gridNames.Contains(from) ? gridNames : levelNames.Contains(from) ? levelNames : throw new ArgumentException($"rename[{index}]: '{from}'이라는 축선이나 레벨이 없습니다.");
            if (to.Length == 0) throw new ArgumentException($"rename[{index}]: 새 이름이 비어 있습니다.");
            if (to != from && (gridNames.Contains(to) || levelNames.Contains(to))) throw new ArgumentException($"rename[{index}]: '{to}'은(는) 이미 있는 이름입니다.");
            set.Remove(from);
            set.Add(to);
        }
        foreach (var g in newGrids) if (levelNames.Contains(g.Name) && !remove.Contains(g.Name)) throw new ArgumentException($"'{g.Name}'은(는) 이미 레벨의 이름입니다.");
        foreach (var l in newLevels) if (gridNames.Contains(l.Name) && !remove.Contains(l.Name)) throw new ArgumentException($"'{l.Name}'은(는) 이미 축선의 이름입니다.");
        foreach (var name in remove)
            if (!gridNames.Contains(name) && !levelNames.Contains(name)) throw new ArgumentException($"지울 '{name}'이(가) 없습니다.");

        var warnings = new List<string>();
        var undo = doc.BeginUndoRecord("JOHO 축선·레벨");
        int drawings;
        try
        {
            using (DrawingWriter.Quiet())
            {
                foreach (var (from, to, _) in renames) warnings.AddRange(RefStore.Rename(doc, from, to));
                foreach (var name in remove)
                {
                    RefStore.RemoveGrid(doc, name);
                    RefStore.RemoveLevel(doc, name);
                }
                foreach (var g in newGrids) RefStore.SetGrid(doc, g.Name, g.From, g.To);
                foreach (var l in newLevels) RefStore.SetLevel(doc, l.Name, l.Z);
                if (north is { } degrees) RefStore.SetNorth(doc, degrees);
            }
            drawings = RefStore.ApplyAll(doc, warnings);
        }
        finally { doc.EndUndoRecord(undo); }
        doc.Views.Redraw();
        JohoDoc.RaiseChanged(doc, JohoChange.Drawings);
        var result = Describe(doc);
        result["drawings_updated"] = drawings;
        if (warnings.Count > 0) result["warnings"] = new JsonArray(warnings.Select(w => (JsonNode?)JsonValue.Create(w)).ToArray());
        return result;
    }
}
