using System.Text.Json.Nodes;
using Joho.Data;
using Joho.Drawing;
using Joho.Services;
using Rhino;
using Rhino.Geometry;
using static Joho.Mcp.McpTool;

namespace Joho.Mcp;

/// <summary>JohoSection과 도면 도구. 패널의 도면 탭과 같은 서비스를 쓴다.</summary>
internal static class SectionTools
{
    private static JsonObject Vec(string description, int length) => new()
    {
        ["type"] = "array", ["description"] = description, ["items"] = new JsonObject { ["type"] = "number" }, ["minItems"] = length, ["maxItems"] = length,
    };

    private static JsonObject SectionProp() => Prop("string", "Section id or name from joho_section_list.");

    public static void Register()
    {
        McpHost.Add("joho_section_list",
            "List the JohoSections of a document. A JohoSection is a rectangle that is both the cut plane and the view direction, plus a depth: " +
            "horizontal = plan, vertical = section, placed outside the building = elevation. Frame: origin = lower-left corner of the drawing, " +
            "x_axis = drawing right, y_axis = drawing up, view_direction = what the viewer looks toward. rect_fits_a3 only says whether the rectangle itself " +
            "is within the A3 drawing area at that scale; a larger rectangle is fine as long as what is drawn stays inside (fits_a3 of joho_drawing_update).",
            new() { ["document_id"] = CoreTools.DocProp() }, [], readOnly: true,
            args => new JsonObject { ["sections"] = SectionList(CoreTools.Doc(args)) });

        McpHost.Add("joho_section_create",
            "Create a JohoSection. kind=point (what the JohoSection command does by default): a rectangle centred on 'center', sized so that it fits " +
            "the A3 drawing area at 'scale' with room left for grid lines and dimensions (280×210 mm on paper; scale defaults to 200); " +
            "plane=xy looks down (plan), zx looks from −Y toward +Y (like the Front view), yz looks from +X toward −X (like the Right view); flip=true looks from the other side. " +
            "kind=horizontal: a plan cut at cut_z over the XY rectangle corner_a..corner_b (look down by default). " +
            "kind=vertical: a section/elevation along the line from→to between bottom_z and top_z, looking to the LEFT of the from→to direction " +
            "(look_side=right for the other side). kind=plane: any orientation from origin, x_axis, y_axis, width, height (the view looks along " +
            "−(x_axis × y_axis)). Only what lies inside the rectangle and within depth behind it is drawn. Does not create the drawing; call joho_drawing_update.",
            new()
            {
                ["document_id"] = CoreTools.DocProp(),
                ["kind"] = McpTool.Enum("How the rectangle is given.", "point", "horizontal", "vertical", "plane"),
                ["name"] = Prop("string", "Drawing title, e.g. '1층 평면도'. Default '도면 N'."),
                ["scale"] = Prop("integer", "Scale denominator (100 = 1/100). Default: 200 for kind=point; otherwise the largest common scale at which the rectangle fits the A3 drawing area."),
                ["depth"] = Prop("number", "How far behind the cut plane to draw, mm. Default 3000 for horizontal sections, to the far end of the model otherwise."),
                ["opposite"] = Prop("boolean", "Also draw outlines of what is in front of the cut plane (e.g. the slab edge, voids and eaves above a plan) as hidden lines. Default true for horizontal sections, false otherwise."),
                ["opposite_depth"] = Prop("number", "Depth of the opposite side, mm. Default 1800 (cut height 1200 + 1800 = a 3000 storey)."),
                ["center"] = Vec("point: centre of the rectangle [x, y, z]. For a plan, z is the cut height (typically floor level + 1200).", 3),
                ["plane"] = McpTool.Enum("point: orientation in world axes. Default xy.", "xy", "yz", "zx"),
                ["flip"] = Prop("boolean", "point: look from the other side. Default false."),
                ["corner_a"] = Vec("horizontal: one corner [x, y].", 2),
                ["corner_b"] = Vec("horizontal: opposite corner [x, y].", 2),
                ["cut_z"] = Prop("number", "horizontal: height of the cut plane (model Z), typically floor level + 1200."),
                ["look"] = McpTool.Enum("horizontal: down (plan, default) or up (reflected ceiling).", "down", "up"),
                ["from"] = Vec("vertical: start of the section line [x, y].", 2),
                ["to"] = Vec("vertical: end of the section line [x, y].", 2),
                ["bottom_z"] = Prop("number", "vertical: bottom of the rectangle. Default: model bottom − 500."),
                ["top_z"] = Prop("number", "vertical: top of the rectangle. Default: model top + 500."),
                ["look_side"] = McpTool.Enum("vertical: side of the from→to line the view looks toward. Default left.", "left", "right"),
                ["origin"] = Vec("plane: lower-left corner [x, y, z].", 3),
                ["x_axis"] = Vec("plane: drawing-right direction.", 3),
                ["y_axis"] = Vec("plane: drawing-up direction.", 3),
                ["width"] = Prop("number", "plane: rectangle width, mm."),
                ["height"] = Prop("number", "plane: rectangle height, mm."),
            }, ["kind"], readOnly: false, Create);

        McpHost.Add("joho_section_update",
            "Change a JohoSection: title, scale, size (lower-left corner stays), depth, opposite side, title-block fields, move, or flip the view direction. " +
            "If the drawing already exists and auto-update is on, it is regenerated shortly after.",
            new()
            {
                ["document_id"] = CoreTools.DocProp(),
                ["section"] = SectionProp(),
                ["name"] = Prop("string", "Drawing title."),
                ["scale"] = Prop("integer", "Scale denominator."),
                ["width"] = Prop("number", "Rectangle width, mm."),
                ["height"] = Prop("number", "Rectangle height, mm."),
                ["depth"] = Prop("number", "Depth behind the cut plane, mm."),
                ["opposite"] = Prop("boolean", "Draw the opposite side."),
                ["opposite_depth"] = Prop("number", "Opposite depth, mm."),
                ["number"] = Prop("string", "Title block DWG NO."),
                ["file_number"] = Prop("string", "Title block DWG FILE NO."),
                ["date"] = Prop("string", "Title block date. Empty string = automatic (yyyy.MM at generation time)."),
                ["move"] = Vec("Translate the section by [dx, dy, dz] in model coordinates.", 3),
                ["flip"] = Prop("boolean", "true = look from the other side of the same rectangle."),
            }, ["section"], readOnly: false, Update);

        McpHost.Add("joho_section_delete",
            "Delete a JohoSection and its generated drawing. Things the user drew on top of the drawing are kept.",
            new()
            {
                ["document_id"] = CoreTools.DocProp(),
                ["section"] = SectionProp(),
            }, ["section"], readOnly: false, Delete, destructive: true);

        McpHost.Add("joho_section_preview",
            "Turn the 3D preview on or off. On: the active viewport is clipped by the section, and the cut faces inside the rectangle are shown " +
            "with their drawing fills and lineweights. Only one section is previewed at a time.",
            new()
            {
                ["document_id"] = CoreTools.DocProp(),
                ["section"] = SectionProp(),
                ["on"] = Prop("boolean", "Default true. false turns every preview off (section may be omitted)."),
            }, [], readOnly: false, Preview);

        McpHost.Add("joho_drawing_update",
            "Generate or regenerate the 2D drawing of a section (all sections that already have a drawing when 'section' is omitted). The drawing is " +
            "placed in model space at 1:1 with a title block scaled by the drawing scale, on layers JOHO::도면::J-…. Returns counts per J layer, fills, " +
            "the number of unclassified objects and warnings. fits_a3 = the drawn content stays inside the A3 drawing area at the section's scale " +
            "(the drawing is never scaled down to fit; if false, choose a smaller scale or move the section). User-drawn additions are never touched.",
            new()
            {
                ["document_id"] = CoreTools.DocProp(),
                ["section"] = SectionProp(),
            }, [], readOnly: false, DrawingUpdate);
    }

    // ---- 설명

    private static JsonArray Arr(Point3d p) => new(Round(p.X), Round(p.Y), Round(p.Z));
    private static JsonArray Arr(Vector3d v) => new(Math.Round(v.X, 6), Math.Round(v.Y, 6), Math.Round(v.Z, 6));
    private static double Round(double v) => Math.Round(v, 3);

    internal static JsonObject Describe(RhinoDoc doc, SectionFrame frame)
    {
        var paper = JohoDoc.GetStandard(doc).DefaultPaper;
        var item = new JsonObject
        {
            ["id"] = frame.Data.Id,
            ["name"] = frame.Data.Name,
            ["scale"] = frame.Data.Scale,
            ["orientation"] = frame.IsHorizontal ? "horizontal" : frame.IsVertical ? "vertical" : "inclined",
            ["origin"] = Arr(frame.Plane.Origin),
            ["x_axis"] = Arr(frame.Plane.XAxis),
            ["y_axis"] = Arr(frame.Plane.YAxis),
            ["view_direction"] = Arr(frame.ViewDir),
            ["width"] = Round(frame.Width),
            ["height"] = Round(frame.Height),
            ["depth"] = frame.Depth >= SectionFrame.UnlimitedDepth ? null : Round(frame.Depth),
            ["opposite"] = frame.Data.Opposite,
            ["opposite_depth"] = frame.Data.OppositeDepth,
            ["rect_fits_a3"] = PaperFit.Fits(paper, frame.Data.Scale, frame.Width, frame.Height, 0.01),
            ["has_drawing"] = DrawingService.HasDrawing(frame),
            ["preview"] = frame.PreviewViewports.Length > 0,
        };
        if (frame.Data.Number.Length > 0) item["number"] = frame.Data.Number;
        if (frame.Data.FileNumber.Length > 0) item["file_number"] = frame.Data.FileNumber;
        if (frame.Data.Date.Length > 0) item["date"] = frame.Data.Date;
        if (frame.Data.Origin is { Length: 2 } o) item["sheet_origin"] = new JsonArray(Round(o[0]), Round(o[1]));
        return item;
    }

    internal static JsonArray SectionList(RhinoDoc doc) =>
        new(SectionStore.All(doc).Select(f => (JsonNode?)Describe(doc, f)).ToArray());

    // ---- 실행

    private static JsonNode Create(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var data = new SectionData
        {
            Name = args.Str("name") ?? "",
            Scale = args.Int("scale") ?? 0,
        };
        if (args.Num("opposite_depth") is { } od) data.OppositeDepth = od;
        if (args.Int("scale") is <= 0) throw new ArgumentException("'scale' must be 1 or more.");
        var depth = args.Num("depth");
        var opposite = args.Bool("opposite");
        SectionFrame frame;
        switch (args.NeedStr("kind"))
        {
            case "point":
            {
                var c = args.Vec("center", 3) ?? throw new ArgumentException("point needs center.");
                frame = SectionService.CreateAtPoint(doc, new Point3d(c[0], c[1], c[2]), Plane.WorldXY, args.Str("plane") ?? "xy", args.Bool("flip") ?? false, depth, opposite, data);
                break;
            }
            case "horizontal":
            {
                var a = args.Vec("corner_a", 2) ?? throw new ArgumentException("horizontal needs corner_a, corner_b and cut_z.");
                var b = args.Vec("corner_b", 2) ?? throw new ArgumentException("horizontal needs corner_a, corner_b and cut_z.");
                var z = args.Num("cut_z") ?? throw new ArgumentException("horizontal needs cut_z.");
                frame = SectionService.CreateHorizontal(doc, new Point2d(a[0], a[1]), new Point2d(b[0], b[1]), z, (args.Str("look") ?? "down") != "up", depth, opposite, data);
                break;
            }
            case "vertical":
            {
                var from = args.Vec("from", 2) ?? throw new ArgumentException("vertical needs from and to.");
                var to = args.Vec("to", 2) ?? throw new ArgumentException("vertical needs from and to.");
                var bounds = SectionService.ModelBounds(doc);
                var bottom = args.Num("bottom_z") ?? (bounds.IsValid ? bounds.Min.Z - 500 : throw new ArgumentException("The model is empty; give bottom_z and top_z."));
                var top = args.Num("top_z") ?? (bounds.IsValid ? bounds.Max.Z + 500 : throw new ArgumentException("The model is empty; give bottom_z and top_z."));
                frame = SectionService.CreateVertical(doc, new Point2d(from[0], from[1]), new Point2d(to[0], to[1]), bottom, top, args.Str("look_side") == "right", depth, opposite, data);
                break;
            }
            case "plane":
            {
                var o = args.Vec("origin", 3) ?? throw new ArgumentException("plane needs origin, x_axis, y_axis, width and height.");
                var x = args.Vec("x_axis", 3) ?? throw new ArgumentException("plane needs x_axis.");
                var y = args.Vec("y_axis", 3) ?? throw new ArgumentException("plane needs y_axis.");
                var w = args.Num("width") ?? throw new ArgumentException("plane needs width.");
                var h = args.Num("height") ?? throw new ArgumentException("plane needs height.");
                frame = SectionService.CreateOnPlane(doc, new Point3d(o[0], o[1], o[2]), new Vector3d(x[0], x[1], x[2]), new Vector3d(y[0], y[1], y[2]), w, h, depth, opposite, data);
                break;
            }
            default: throw new ArgumentException("kind must be point, horizontal, vertical or plane.");
        }
        doc.Views.Redraw();
        return Describe(doc, frame);
    }

    private static JsonNode Update(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var frame = SectionStore.Find(doc, args.NeedStr("section"));
        if (args.Int("scale") is <= 0) throw new ArgumentException("'scale' must be 1 or more.");
        var undo = doc.BeginUndoRecord("JohoSection 수정");
        try
        {
            if (args.Vec("move", 3) is { } m)
            {
                doc.Objects.Transform(frame.ObjectId, Transform.Translation(m[0], m[1], m[2]), true);
                JohoDoc.RaiseChanged(doc, JohoChange.Sections);
                frame = SectionStore.Find(doc, frame.Data.Id);
            }
            if (args.Bool("flip") == true) frame = SectionStore.Flip(doc, frame);
            if (args.Num("width") is not null || args.Num("height") is not null || args.Num("depth") is not null)
                frame = SectionStore.SetSize(doc, frame, args.Num("width"), args.Num("height"), args.Num("depth"));
            var keys = new[] { "name", "scale", "opposite", "opposite_depth", "number", "file_number", "date" };
            if (keys.Any(args.ContainsKey))
            {
                frame = SectionStore.SetData(doc, frame, d =>
                {
                    if (args.Str("name") is { } name) d.Name = string.IsNullOrWhiteSpace(name) ? d.Name : name.Trim();
                    if (args.Int("scale") is { } scale) d.Scale = scale;
                    if (args.Bool("opposite") is { } opposite) d.Opposite = opposite;
                    if (args.Num("opposite_depth") is { } oppositeDepth) d.OppositeDepth = oppositeDepth;
                    if (args.Str("number") is { } number) d.Number = number;
                    if (args.Str("file_number") is { } fileNumber) d.FileNumber = fileNumber;
                    if (args.Str("date") is { } date) d.Date = date;
                });
            }
        }
        finally { doc.EndUndoRecord(undo); }
        doc.Views.Redraw();
        return Describe(doc, frame);
    }

    private static JsonNode Delete(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var frame = SectionStore.Find(doc, args.NeedStr("section"));
        SectionStore.Delete(doc, frame, deleteDrawing: true);
        return new JsonObject { ["deleted"] = frame.Data.Id, ["sections"] = SectionStore.All(doc).Count };
    }

    private static JsonNode Preview(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var on = args.Bool("on") ?? true;
        if (!on)
        {
            SectionStore.SetPreview(doc, null, null);
            return new JsonObject { ["preview"] = null };
        }
        var frame = SectionStore.Find(doc, args.Str("section") ?? throw new ArgumentException("Give 'section' to turn the preview on."));
        var view = doc.Views.ActiveView ?? throw new InvalidOperationException("활성 뷰가 없습니다.");
        if (view is Rhino.Display.RhinoPageView) throw new InvalidOperationException("레이아웃이 아닌 모델 뷰를 활성화하세요.");
        SectionStore.SetPreview(doc, frame, view.ActiveViewport);
        return new JsonObject { ["preview"] = frame.Data.Id, ["viewport"] = view.ActiveViewport.Name };
    }

    internal static JsonObject Describe(SectionFrame frame, WriteResult result)
    {
        var layers = new JsonObject();
        foreach (var (layer, count) in result.ByLayer) layers[layer] = count;
        var item = new JsonObject
        {
            ["section"] = frame.Data.Id,
            ["name"] = frame.Data.Name,
            ["lines"] = result.Lines,
            ["fills"] = result.Fills,
            ["lines_by_layer"] = layers,
            ["unclassified_objects"] = result.Unclassified,
            ["fits_a3"] = result.FitsPaper,
            ["seconds"] = Math.Round(result.Seconds, 2),
        };
        if (result.Warnings.Count > 0) item["warnings"] = new JsonArray(result.Warnings.Select(w => (JsonNode?)JsonValue.Create(w)).ToArray());
        return item;
    }

    private static JsonNode DrawingUpdate(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var results = new JsonArray();
        if (args.Str("section") is { } key)
        {
            var frame = SectionStore.Find(doc, key);
            results.Add(Describe(frame, DrawingService.Update(doc, frame)));
        }
        else
        {
            foreach (var frame in SectionStore.All(doc).Where(DrawingService.HasDrawing))
                results.Add(Describe(frame, DrawingService.Update(doc, frame)));
            AutoUpdater.Clear(doc);
        }
        return new JsonObject { ["drawings"] = results };
    }
}
