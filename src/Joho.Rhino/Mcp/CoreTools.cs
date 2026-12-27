using System.Text.Json;
using System.Text.Json.Nodes;
using Joho.Data;
using Joho.Services;
using Rhino;
using static Joho.Mcp.McpTool;

namespace Joho.Mcp;

/// <summary>문서·표준·레이어 연결 도구. 패널의 레이어 탭과 같은 서비스를 쓴다.</summary>
internal static class CoreTools
{
    internal static JsonObject DocProp() =>
        Prop("integer", "document_id from joho_context. Omit to use the active Rhino document.");

    /// <summary>도구가 다룰 문서. document_id가 없으면 활성 문서.</summary>
    internal static RhinoDoc Doc(JsonObject args)
    {
        var id = args.Int("document_id");
        var doc = id is null ? DefaultDoc() : RhinoDoc.FromRuntimeSerialNumber((uint)id.Value);
        return doc ?? throw new InvalidOperationException(id is null
            ? "쓸 문서가 정해지지 않았습니다(활성 문서가 없고 열린 문서가 여럿). joho_context의 document_id를 주세요."
            : "Rhino 문서를 찾을 수 없습니다. joho_context로 문서 목록을 다시 읽으세요.");
    }

    /// <summary>
    /// document_id를 주지 않았을 때 쓰는 문서: 활성 문서. Mac에서는 문서 창을 닫은 뒤 활성 문서가 없는 상태가 된다.
    /// 그때 열린 문서가 하나뿐이면 그 문서다.
    /// </summary>
    internal static RhinoDoc? DefaultDoc()
    {
        if (RhinoDoc.ActiveDoc is { } active) return active;
        var open = RhinoDoc.OpenDocuments();
        return open.Length == 1 ? open[0] : null;
    }

    internal static JsonNode ToNode<T>(T value) => JsonSerializer.SerializeToNode(value, Standard.Json)!;

    private const string DrawingInstructions =
        "DRAWING tool: turns a Rhino 3D model into the office's standard 2D drawings (A3 sheets, J layers, pen widths, title block). " +
        "When the task is to make, change or export drawings from a Rhino model, do it with this tool rather than drawing 2D by hand. " +
        "Call joho_guide topic=workflow first: it explains the method and is short. " +
        "A drawing has three tiers. (1) Automatic: lines and fills cut from the model, plus the sheet frame — joho_section_create → joho_drawing_update; never edit these, change the model, " +
        "the layer links or the section instead. (2) Annotation: dimensions, text, leaders, symbols — joho_annotate; you decide what goes where, JOHO decides how it looks. " +
        "Grid lines and levels are defined once in 3D (joho_refs_set) and appear on every drawing. " +
        "(3) Free: anything else, drawn by you on JOHO::도면::J-… layers (joho_guide topic=freehand). Tiers 2 and 3 survive regeneration and are exported. " +
        "Everything is layer-centric: Rhino layers are linked to drawing classes (joho_layers_update); objects carry no JOHO data, so never tag objects. " +
        "Which drawings to make, where to cut, where grid lines and levels sit, the scales, where a drawing sits on its sheet and what to annotate follow the design and are your judgement: JOHO gives no values for them. " +
        "joho_drawing_check lists what may be worth a look before an export (unlinked layers, sheets changed since the last export, marks to missing sheets); it is optional. " +
        "Shapes (layers, text heights, symbol sizes) come from the standard, do not invent them. " +
        "Lengths are millimetres. " +
        "Do not guess a class for a layer whose purpose is unclear; leave it unclassified and tell the user.";

    /// <summary>도면 도구를 도구 모음에 올린다. 앞머리 없는 이름의 주인이라 가장 먼저 부른다.</summary>
    public static void RegisterSet() => McpHost.Registry.Add(new ToolSet("drawing", "도면", DrawingInstructions));

    public static void Register()
    {
        McpHost.Add("joho_context",
            "Start here. Lists open Rhino documents (document_id is runtime-only) with file path, units, model_bounds (world-axis box of the model, for placing sections), " +
            "location (where on earth the model stands: latitude, longitude in degrees and north in degrees clockwise from model +Y, read from Rhino's own earth anchor point or sun settings; null = not set), " +
            "layer-link summary, JohoSections and settings, " +
            "plus the drawing classes available for linking. active=true marks the document JOHO uses when document_id is omitted; " +
            "rhino_pid is the Rhino process this server lives in (to match it with other Rhino tools). " +
            "vworld_key: whether the user's own VWorld key (Korean map and parcel service) is stored on this computer (null = cannot tell). No tool can read or set the key: the user enters it in Rhino with the JohoSiteKey command.",
            new() { ["document_id"] = Prop("integer", "Only this document. Omit to list every open document.") }, [], readOnly: true,
            args => Context(args.Int("document_id") is null ? null : Doc(args)));

        McpHost.Add("joho_layers_read",
            "Read the user's Rhino layers and the drawing class each one is linked to. A layer without its own link inherits the nearest " +
            "linked ancestor (inherited=true). class=null means unclassified. JOHO's own output layers are not listed.",
            new()
            {
                ["document_id"] = DocProp(),
                ["unclassified_only"] = Prop("boolean", "Only layers with no class (own or inherited). Default false."),
            }, [], readOnly: true, LayersRead);

        McpHost.Add("joho_layers_update",
            "Link Rhino layers to drawing classes and/or set a short note per layer. Stored on the layer inside the 3dm; objects are never touched. " +
            "One Undo step. Link the highest layer that is uniformly one class and let children inherit.",
            new()
            {
                ["document_id"] = DocProp(),
                ["links"] = ArrayOf(new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["layer"] = Prop("string", "Layer full path (Parent::Child), unique name, or id."),
                        ["class"] = new JsonObject { ["type"] = new JsonArray("string", "null"), ["description"] = "Class id from joho_context, or null to remove the link. Omit to keep." },
                        ["note"] = Prop("string", "Short note about what the layer holds. Empty string clears it. Omit to keep."),
                    },
                    ["required"] = new JsonArray("layer"),
                    ["additionalProperties"] = false,
                }, "Changes to apply."),
            }, ["links"], readOnly: false, LayersUpdate);

        McpHost.Add("joho_standard_read",
            "Read the drawing standard in effect for the document: classes (class → cut layer, fill, seen layer), J layers (ACI colour, linetype, use), " +
            "rules (outline layer, opposite side, unclassified), lineweight presets, paper. custom=true means this file carries its own edited copy. " +
            "Each class also carries 'lines': its cut / seen / fill lines resolved to J layer, ACI colour number, linetype and pen width (mm) under the preset in use. " +
            "Every class has one seen layer. The outline (rules.outline) is one global rule: the outer edge of everything that is not a backdrop class, merged into one mass; " +
            "it is drawn only on drawings whose section has outline=true, and replaces the seen line where they coincide.",
            new()
            {
                ["document_id"] = DocProp(),
                ["part"] = McpTool.Enum("Which part to return. Default classes. annotation = shapes of annotation elements (text styles, dimension, grid bubble, level mark …; paper mm).", "classes", "layers", "rules", "annotation", "presets", "paper"),
                ["preset"] = Prop("string", "With part=presets: a preset id to get its full pen table (default pen + the colours that differ). Omit for the list."),
            }, [], readOnly: true, StandardRead);

        McpHost.Add("joho_standard_update",
            "Edit this file's copy of the standard (saved only in this 3dm). Upsert classes or J layers by id/name, merge rules, remove classes, " +
            "or reset to the built-in company standard. Rejected if the result is inconsistent (e.g. a class pointing at a missing layer).",
            new()
            {
                ["document_id"] = DocProp(),
                ["classes"] = ArrayOf(Prop("object", "Class: {id, name, ifc, note, cut, seen, fill:{layer, pattern, scale, rotation}|null, exclude, backdrop}. Missing fields keep their current value. backdrop=true keeps the class out of the outline mass."), "Classes to add or change, matched by id."),
                ["remove_classes"] = ArrayOf(Prop("string", "Class id."), "Classes to delete."),
                ["layers"] = ArrayOf(Prop("object", "J layer: {name, aci, linetype, use, plot}."), "J layers to add or change, matched by name."),
                ["rules"] = Prop("object", "Partial rules object to merge: outline, opposite, unclassified, highlightAci, frame."),
                ["annotation"] = Prop("object", "Partial annotation object to merge (same shape as joho_standard_read part=annotation), e.g. {\"dimension\": {\"textHeight\": 1.8}} or {\"text\": {\"room\": {\"height\": 2.5, \"layer\": \"J-ANNO-TEXT1\"}}}. Lengths are paper mm."),
                ["reset"] = Prop("boolean", "true discards this file's copy and returns to the built-in standard (other arguments are ignored)."),
            }, [], readOnly: false, StandardUpdate, destructive: true);
    }

    private static JsonNode Context(RhinoDoc? only = null)
    {
        var docs = new JsonArray();
        foreach (var doc in RhinoDoc.OpenDocuments())
        {
            if (only is not null && doc.RuntimeSerialNumber != only.RuntimeSerialNumber) continue;
            var rows = LayerService.Read(doc);
            var summary = LayerService.Summarize(rows);
            var bounds = SectionService.ModelBounds(doc);
            static JsonArray Xyz(Rhino.Geometry.Point3d p) => new(Math.Round(p.X, 3), Math.Round(p.Y, 3), Math.Round(p.Z, 3));
            docs.Add(new JsonObject
            {
                ["document_id"] = doc.RuntimeSerialNumber,
                ["name"] = string.IsNullOrEmpty(doc.Name) ? "(저장 안 됨)" : doc.Name,
                ["path"] = string.IsNullOrEmpty(doc.Path) ? null : doc.Path,
                ["active"] = doc.RuntimeSerialNumber == DefaultDoc()?.RuntimeSerialNumber,
                ["units"] = doc.ModelUnitSystem.ToString(),
                ["model_bounds"] = bounds.IsValid ? new JsonObject { ["min"] = Xyz(bounds.Min), ["max"] = Xyz(bounds.Max) } : null,
                ["location"] = Location(doc),
                ["layers"] = ToNode(summary),
                ["sections"] = SectionTools.SectionList(doc),
                ["refs"] = new JsonObject { ["grids"] = Drawing.RefStore.Grids(doc).Count, ["levels"] = Drawing.RefStore.Levels(doc).Count },
                ["settings"] = ToNode(JohoDoc.GetSettings(doc)),
                ["custom_standard"] = JohoDoc.HasCustomStandard(doc),
            });
        }
        var std = DefaultDoc() is { } active ? JohoDoc.GetStandard(active) : Standard.LoadBuiltIn();
        return new JsonObject
        {
            ["joho_version"] = JohoInfo.Version,
            ["rhino_pid"] = Environment.ProcessId,
            ["vworld_key"] = Site.VWorldKey.Stored(),
            ["documents"] = docs,
            ["classes"] = new JsonArray(std.Classes.Select(c => (JsonNode?)new JsonObject { ["id"] = c.Id, ["name"] = c.Name, ["note"] = c.Note }).ToArray()),
        };
    }

    private static JsonNode? Location(RhinoDoc doc)
    {
        var (location, sun) = DocLocation.Read(doc);
        if (location is null) return null;
        var node = (JsonObject)ToNode(location);
        // Rhino는 두 자리를 늘 같게 두지 않는다. 다르면 그대로 알린다.
        if (sun is not null && sun != location) node["sun_settings"] = ToNode(sun);
        return node;
    }

    private static JsonNode LayersRead(JsonObject args)
    {
        var doc = Doc(args);
        var rows = LayerService.Read(doc);
        var only = args.Bool("unclassified_only") ?? false;
        var list = new JsonArray();
        foreach (var r in rows)
        {
            if (only && r.ClassName is not null) continue;
            var item = new JsonObject { ["layer"] = r.Path, ["class"] = r.ClassId, ["objects"] = r.Objects };
            if (r.Inherited) item["inherited"] = true;
            if (r.UnknownClass) item["unknown_class"] = true;
            if (r.Note.Length > 0) item["note"] = r.Note;
            list.Add(item);
        }
        return new JsonObject { ["summary"] = ToNode(LayerService.Summarize(rows)), ["layers"] = list };
    }

    private static JsonNode LayersUpdate(JsonObject args)
    {
        var doc = Doc(args);
        if (args["links"] is not JsonArray links) throw new ArgumentException("'links' must be an array.");
        // 먼저 모두 확인하고, 문제가 없을 때만 바꾼다.
        var std = JohoDoc.GetStandard(doc);
        var plan = new List<(Rhino.DocObjects.Layer Layer, bool SetClass, string? ClassId, string? Note)>();
        foreach (var node in links)
        {
            if (node is not JsonObject link) throw new ArgumentException("Each link must be an object.");
            var layer = LayerService.Find(doc, link.NeedStr("layer"));
            var setClass = link.ContainsKey("class");
            var classId = setClass ? link.Str("class") : null;
            if (setClass && classId is not null && std.FindClass(classId) is null)
                throw new ArgumentException($"없는 분류입니다: {classId}. 쓸 수 있는 분류: {string.Join(", ", std.Classes.Select(c => c.Id))}");
            plan.Add((layer, setClass, classId, link.Str("note")));
        }
        var undo = doc.BeginUndoRecord("JOHO 레이어 연결");
        try
        {
            foreach (var (layer, setClass, classId, note) in plan)
            {
                if (setClass) JohoDoc.SetClass(doc, layer, classId is null ? null : std.FindClass(classId)!.Id);
                if (note is not null) JohoDoc.SetNote(doc, layer, note);
            }
        }
        finally { doc.EndUndoRecord(undo); }
        JohoDoc.RaiseChanged(doc, JohoChange.Links);
        return new JsonObject { ["updated"] = plan.Count, ["summary"] = ToNode(LayerService.Summarize(LayerService.Read(doc))) };
    }

    private static JsonNode StandardRead(JsonObject args)
    {
        var doc = Doc(args);
        var std = JohoDoc.GetStandard(doc);
        var result = new JsonObject { ["version"] = std.Version, ["custom"] = JohoDoc.HasCustomStandard(doc) };
        switch (args.Str("part") ?? "classes")
        {
            case "classes":
                var pen = PresetService.Current(doc);
                var mode = JohoDoc.GetSettings(doc).Unclassified;
                result["preset"] = pen.Id;
                result["classes"] = new JsonArray(std.Classes.Select(c =>
                {
                    var node = (JsonObject)ToNode(c);
                    var look = ClassLook.Resolve(std, c, pen, mode);
                    if (!look.Hidden)
                    {
                        node["lines"] = new JsonObject
                        {
                            ["cut"] = LineNode(look.Cut),
                            ["seen"] = LineNode(look.Seen),
                            ["fill"] = LineNode(look.FillLayer),
                        };
                    }
                    return (JsonNode?)node;
                }).ToArray());
                break;
            case "layers": result["layers"] = ToNode(std.Layers); result["linetypes"] = ToNode(std.Linetypes); break;
            case "rules": result["rules"] = ToNode(std.Rules); break;
            case "annotation": result["annotation"] = ToNode(std.Annotation); break;
            case "presets":
                result["in_use"] = PresetService.Current(doc).Id;
                if (args.Str("preset") is { } one)
                {
                    result["preset"] = PresetNode(PresetService.Find(doc, one), full: true);
                    break;
                }
                // 펜 표 전체는 길다. J 레이어가 실제로 쓰는 색만 돌려준다.
                var used = std.Layers.Select(l => l.Aci).Distinct().OrderBy(a => a).ToList();
                result["presets"] = new JsonArray(std.Presets.Select(p =>
                {
                    var node = PresetNode(p, full: false);
                    node["mm_by_aci"] = new JsonObject(used.Select(a => new KeyValuePair<string, JsonNode?>(a.ToString(), p.Resolve(a).Mm)));
                    return (JsonNode?)node;
                }).ToArray());
                break;
            case "paper": result["paper"] = ToNode(std.Paper); break;
            default: throw new ArgumentException("Unknown part.");
        }
        return result;
    }

    private static JsonNode? LineNode(LineLook? line) => line is null ? null : new JsonObject
    {
        ["layer"] = line.Layer, ["aci"] = line.Aci, ["linetype"] = line.Linetype, ["mm"] = line.Mm,
    };

    /// <summary>선두께표 하나. full이면 펜 표(기본 펜 + 다른 색들)까지.</summary>
    internal static JsonObject PresetNode(PenPreset preset, bool full)
    {
        var node = new JsonObject
        {
            ["id"] = preset.Id, ["name"] = preset.Name, ["source"] = preset.Source,
            ["built_in"] = PresetService.IsBuiltIn(preset.Id), ["edited"] = PresetService.IsEdited(preset),
        };
        if (full)
        {
            node["default"] = PenNode(preset.Default);
            node["pens"] = new JsonObject(preset.Pens.OrderBy(p => int.Parse(p.Key)).Select(p => new KeyValuePair<string, JsonNode?>(p.Key, PenNode(p.Value))));
        }
        return node;
    }

    internal static JsonObject PenNode(Pen pen) => new() { ["mm"] = pen.Mm, ["color"] = pen.Color, ["screen"] = pen.Screen };

    private static JsonNode StandardUpdate(JsonObject args)
    {
        var doc = Doc(args);
        if (args.Bool("reset") == true)
        {
            JohoDoc.SetStandard(doc, null);
            return new JsonObject { ["custom"] = false, ["version"] = JohoDoc.GetStandard(doc).Version };
        }
        var std = JohoDoc.GetStandard(doc).Clone();
        if (args["classes"] is JsonArray classes)
        {
            foreach (var node in classes)
            {
                if (node is not JsonObject patch) throw new ArgumentException("Each class must be an object.");
                var id = patch.NeedStr("id");
                var existing = std.FindClass(id);
                var merged = existing is null ? new JsonObject() : (JsonObject)ToNode(existing);
                foreach (var (key, value) in patch) merged[key] = value?.DeepClone();
                var cls = merged.Deserialize<ClassDef>(Standard.Json) ?? throw new ArgumentException("Invalid class.");
                if (existing is null) std.Classes.Add(cls);
                else std.Classes[std.Classes.IndexOf(existing)] = cls;
            }
        }
        foreach (var id in args.StrList("remove_classes") ?? new())
            std.Classes.RemoveAll(c => c.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (args["layers"] is JsonArray layers)
        {
            foreach (var node in layers)
            {
                if (node is not JsonObject patch) throw new ArgumentException("Each layer must be an object.");
                var name = patch.NeedStr("name");
                var existing = std.FindLayer(name);
                var merged = existing is null ? new JsonObject() : (JsonObject)ToNode(existing);
                foreach (var (key, value) in patch) merged[key] = value?.DeepClone();
                var layer = merged.Deserialize<LayerDef>(Standard.Json) ?? throw new ArgumentException("Invalid layer.");
                if (existing is null) std.Layers.Add(layer);
                else std.Layers[std.Layers.IndexOf(existing)] = layer;
            }
        }
        if (args["rules"] is JsonObject rules)
        {
            var old = new[] { "sceneOutline", "objectOutline", "innerEdge" }.Where(rules.ContainsKey).ToArray();
            if (old.Length > 0)
                throw new ArgumentException($"rules.{string.Join(", ", old)}: 보이는 선을 윤곽 종류로 나누는 규칙은 없어졌습니다. 외곽선의 레이어는 rules.outline, 보이는 선은 분류마다 seen으로 정합니다.");
            var merged = (JsonObject)ToNode(std.Rules);
            foreach (var (key, value) in rules) merged[key] = value?.DeepClone();
            std.Rules = merged.Deserialize<RuleSet>(Standard.Json) ?? throw new ArgumentException("Invalid rules.");
        }
        if (args["annotation"] is JsonObject annotation)
        {
            // 한 단계 아래까지 합친다: {"dimension": {"textHeight": 1.8}}는 치수의 다른 값을 그대로 둔다.
            var merged = (JsonObject)ToNode(std.Annotation);
            foreach (var (key, value) in annotation)
            {
                if (value is JsonObject part && merged[key] is JsonObject current)
                    foreach (var (name, item) in part) current[name] = item?.DeepClone();
                else merged[key] = value?.DeepClone();
            }
            std.Annotation = merged.Deserialize<AnnotationDef>(Standard.Json) ?? throw new ArgumentException("Invalid annotation.");
        }
        JohoDoc.SetStandard(doc, std);
        return new JsonObject { ["custom"] = true, ["classes"] = std.Classes.Count, ["layers"] = std.Layers.Count };
    }
}
