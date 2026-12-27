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

    private static JsonObject OutlineProp(string tail) => Prop("boolean",
        ("Draw the outline: the outer edge of everything that is not a backdrop class (ground, surroundings), taken as one mass, goes to the heavy outline layer (J-ELEV-OUT1) " +
        "instead of the seen-line layer. Turn it on for elevations (the building's silhouette) and site/roof plans; sections and floor plans usually leave it off, " +
        "since their heavy line is the cut. It works the same whether or not anything is cut. " + tail).TrimEnd());

    private static JsonObject StairFillProp(string tail) => Prop("boolean",
        ("Fill cut stairs: in this drawing, the cut face of objects on a layer linked to the 'stair' class is drawn like the structure class " +
        "(heavy cut line, solid fill, merged with the slabs it touches). Seen lines stay stair lines. Turn it on for sections that cut through a stair; " +
        "leave it off for floor plans (there the step at the cut height would be filled like a wall). Does nothing if no layer is linked to 'stair'. " + tail).TrimEnd());

    public static void Register()
    {
        McpHost.Add("joho_section_list",
            "List the JohoSections of a document. A JohoSection is a rectangle that is both the cut plane and the view direction, plus a depth: " +
            "laid level it gives a plan, upright a section, outside the building an elevation (the code makes no such distinction). Frame: origin = lower-left corner of the drawing, " +
            "x_axis = drawing right, y_axis = drawing up, view_direction = what the viewer looks toward. rect_fits_a3 only says whether the rectangle itself " +
            "is within the A3 drawing area at that scale; a larger rectangle is fine as long as what is drawn stays inside (fits_a3 of joho_drawing_update). " +
            "For a section that has a drawing: sheet_origin = lower-left corner of its sheet in model space, model_to_sheet = row-major 4×4 matrix taking a model point " +
            "to its place on the drawing (for drawing by hand; joho_annotate does this for you), annotation_sets = annotation sets on it with object counts. " +
            "An entry with blank = true is a blank drawing (joho_section_create kind=blank): a sheet without a cut plane, so it has no frame, size or depth, only the sheet fields; its scale 0 means no scale (NONE).",
            new() { ["document_id"] = CoreTools.DocProp() }, [], readOnly: true,
            args => new JsonObject { ["sections"] = SectionList(CoreTools.Doc(args)) });

        McpHost.Add("joho_section_create",
            "Create a JohoSection the same three ways the JohoSection command does. " +
            "kind=point: a rectangle centred on 'center', sized to the part of the A3 drawing area that is left inside the band for grid bubbles " +
            "and grid dimensions (296×233 mm on paper; scale defaults to 200). " +
            "kind=two_point: the rectangle whose diagonal corners are corner_a and corner_b, on the plane through corner_a. " +
            "kind=three_point: lower-left 'origin', lower-right 'right', and a point 'up' that sets the height (only its component perpendicular " +
            "to the base is used); any orientation, taken exactly as given, and the view looks along −(right × up). " +
            "For point and two_point, 'plane' picks the face in world axes: xy is seen from +Z (a plan: X right, Y up), zx from −Y (like the Front view: " +
            "X right, Z up), yz from +X (like the Right view: Y right, Z up). " +
            "flip, offset, depth, opposite, outline and stair_fill apply the same way to every section, whatever its orientation. " +
            "Only what lies inside the rectangle and within depth behind it is drawn. joho_context gives model_bounds for choosing points. " +
            "Does not create the drawing; call joho_drawing_update. " +
            "kind=blank is a drawing without a section: a sheet with only the frame and the title block, for what is not cut from the model — tables (building summary, " +
            "area schedule, drawing list), legends, notes. It takes only name and scale, has no rectangle, and its sheet is made at once (has_drawing is true in the result). " +
            "Everything else works as on any drawing: joho_annotate (give points in paper mm [x, y]; there is no model on it, so model points and grid/level names are refused), " +
            "joho_sheet_update, joho_export, joho_section_delete. Whether a table gets a sheet of its own or sits beside a drawing is yours to choose.",
            new()
            {
                ["document_id"] = CoreTools.DocProp(),
                ["kind"] = McpTool.Enum("How the rectangle is given. blank = no rectangle (a sheet with only the frame and title block).", "point", "two_point", "three_point", "blank"),
                ["name"] = Prop("string", "Drawing title, e.g. '1층 평면도'. Default '도면 N'."),
                ["scale"] = Prop("integer", "Scale denominator (100 = 1/100). Default: 200 for kind=point; otherwise the largest common scale at which the rectangle fits the A3 drawing area. " +
                    "kind=blank: default 0 = no scale: the SCALE cell reads NONE, as the office's drawing list writes it for a cover, a drawing list or a building summary " +
                    "(the sheet then lies in model space as large as a 1/100 sheet; what prints is in paper mm either way). Give a scale only when things drawn to that scale go on the sheet."),
                ["plane"] = McpTool.Enum("point, two_point: face of the world axes the rectangle lies on. Default xy.", "xy", "yz", "zx"),
                ["center"] = Vec("point: centre of the rectangle [x, y, z].", 3),
                ["corner_a"] = Vec("two_point: one corner [x, y, z]. The rectangle's plane passes through this point.", 3),
                ["corner_b"] = Vec("two_point: the diagonally opposite corner [x, y, z] (projected onto that plane).", 3),
                ["origin"] = Vec("three_point: lower-left corner of the drawing [x, y, z].", 3),
                ["right"] = Vec("three_point: lower-right corner [x, y, z].", 3),
                ["up"] = Vec("three_point: a point on the upper side [x, y, z]; its distance from the base line is the height.", 3),
                ["flip"] = Prop("boolean", "Look at the same rectangle from the other side (drawing-up stays, left and right swap). Default false."),
                ["offset"] = Prop("number", "Move the cut plane this far toward the viewer (after flip), mm. E.g. give floor-level points and offset 1200 for a plan. Default 0."),
                ["depth"] = Prop("number", "How far behind the cut plane to draw, mm. Default (or 0): to the far end of the model."),
                ["opposite"] = Prop("boolean", "Also draw outlines of what is in front of the cut plane (e.g. the slab edge, voids and eaves above a plan) as hidden lines. Default false."),
                ["opposite_depth"] = Prop("number", "Depth of the opposite side, mm, used when 'opposite' is true. Default 1800."),
                ["outline"] = OutlineProp("Default false."),
                ["stair_fill"] = StairFillProp("Default false."),
            }, ["kind"], readOnly: false, Create);

        McpHost.Add("joho_section_update",
            "Change a JohoSection: title, scale, size (lower-left corner stays), depth, opposite side, outline, stair fill, title-block fields, move, where it sits on the sheet (sheet_offset), or flip the view direction. " +
            "A blank drawing (kind=blank) has no cut plane: only name, scale (0 = no scale, NONE in the title block), number, file_number and date apply to it; the others are refused. " +
            "If the drawing already exists and auto-update is on, it is regenerated shortly after. " +
            "The rectangle sits in the middle of the sheet's content area unless sheet_offset says otherwise, so moving or resizing it (or changing the scale) moves the lines on the paper. " +
            "Annotations already placed follow on the next regeneration: every set is re-placed from what was sent " +
            "(model-coordinate points go with the lines, paper-coordinate points and the bands stay on the paper), so nothing has to be sent again.",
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
                ["outline"] = OutlineProp(""),
                ["stair_fill"] = StairFillProp(""),
                ["number"] = Prop("string", "Title block DWG NO."),
                ["file_number"] = Prop("string", "Title block DWG FILE NO."),
                ["date"] = Prop("string", "Title block date. Empty string = automatic (yyyy.MM at generation time)."),
                ["move"] = Vec("Translate the section by [dx, dy, dz] in model coordinates.", 3),
                ["sheet_offset"] = Vec("Where the drawing sits on the sheet: [dx, dy] in paper mm from the default position (the rectangle centred in the content area), + is right and up. " +
                    "Yours to choose, e.g. to leave room for a table or legend. [0, 0] = centred. Lines move at the next joho_drawing_update; annotations follow as after any move " +
                    "(model-coordinate items with the lines, paper-coordinate and band items stay).", 2),
                ["flip"] = Prop("boolean", "true = look from the other side of the same rectangle."),
                ["refs"] = Prop("object", "How grid lines and levels (joho_refs_set) appear on this drawing: {show: bool, grid_vertical: top|bottom|both, grid_horizontal: left|right|both, level: left|right}. " +
                    "grid_vertical is the bubble side of grid lines that run up the sheet, grid_horizontal of those that run across. Give only what changes. Default: shown, top, left, left."),
            }, ["section"], readOnly: false, Update);

        McpHost.Add("joho_section_delete",
            "Delete a JohoSection with everything that belongs to its drawing: the generated lines, all its annotation sets (annotation_sets_removed: set name → object count) and whatever was drawn by hand inside its sheet frame on the JOHO drawing layers (hand_drawn_removed). " +
            "What belongs to a drawing is decided by place: objects on the drawing layers whose centre lies inside the sheet frame move with the drawing, are exported with it and are deleted with it. Things drawn outside any sheet frame, or on other layers, are never touched. One undo brings it all back.",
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
            "Generate or regenerate the 2D drawing of a section (all sections that already have a drawing when 'section' is omitted; a section that has none yet is made only when named). The drawing is " +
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
        if (frame.Blank) return DescribeBlank(doc, frame);
        var item = new JsonObject
        {
            ["id"] = frame.Data.Id,
            ["name"] = frame.Data.Name,
            ["scale"] = frame.Data.Scale,
            ["origin"] = Arr(frame.Plane.Origin),
            ["x_axis"] = Arr(frame.Plane.XAxis),
            ["y_axis"] = Arr(frame.Plane.YAxis),
            ["view_direction"] = Arr(frame.ViewDir),
            ["width"] = Round(frame.Width),
            ["height"] = Round(frame.Height),
            ["depth"] = frame.Depth >= SectionFrame.UnlimitedDepth ? null : Round(frame.Depth),
            ["opposite"] = frame.Data.Opposite,
            ["opposite_depth"] = frame.Data.OppositeDepth,
            ["outline"] = frame.Data.Outline,
            ["stair_fill"] = frame.Data.StairFill,
            ["sheet_offset"] = new JsonArray(frame.Data.OffsetX, frame.Data.OffsetY),
            ["rect_fits_a3"] = PaperFit.Fits(paper, frame.Data.Scale, frame.Width, frame.Height, 0.01),
            ["has_drawing"] = DrawingService.HasDrawing(frame),
            ["preview"] = frame.PreviewViewports.Length > 0,
        };
        if (frame.Data.Refs is { } show)
            item["refs"] = new JsonObject { ["show"] = show.Show, ["grid_vertical"] = show.GridVertical, ["grid_horizontal"] = show.GridHorizontal, ["level"] = show.Level };
        SheetFields(item, frame);
        if (frame.Data.Origin is { Length: 2 } o)
        {
            item["sheet_origin"] = new JsonArray(Round(o[0]), Round(o[1]));
            // 모델 좌표 → 도면이 놓인 자리(모델 공간 XY). 행 우선 4×4. 직접 덧그릴 때 쓴다.
            var place = DrawingWriter.Place(doc, frame, allocate: false);
            var m = Annotator.ModelToSheet(frame, place);
            var matrix = new JsonArray();
            for (var r = 0; r < 4; r++)
                for (var c = 0; c < 4; c++) matrix.Add(Math.Round(m[r, c], 9));
            item["model_to_sheet"] = matrix;
            var sets = Annotator.Sets(doc, frame.Data.Id);
            if (sets.Count > 0) item["annotation_sets"] = new JsonObject(sets.Select(s => new KeyValuePair<string, JsonNode?>(s.Key, s.Value)));
        }
        return item;
    }

    private static void SheetFields(JsonObject item, SectionFrame frame)
    {
        if (frame.Data.Number.Length > 0) item["number"] = frame.Data.Number;
        if (frame.Data.FileNumber.Length > 0) item["file_number"] = frame.Data.FileNumber;
        if (frame.Data.Date.Length > 0) item["date"] = frame.Data.Date;
        if (frame.Data.Revisions.Count > 0)
            item["revisions"] = new JsonArray(frame.Data.Revisions.Select(r => (JsonNode?)new JsonObject { ["no"] = r.No, ["note"] = r.Note, ["date"] = r.Date, ["app"] = r.App }).ToArray());
    }

    // 빈 도면에는 자르는 면이 없다. 없는 것(틀, 크기, 깊이, 모델 좌표의 자리)은 적지 않는다.
    private static JsonObject DescribeBlank(RhinoDoc doc, SectionFrame frame)
    {
        var item = new JsonObject
        {
            ["id"] = frame.Data.Id,
            ["name"] = frame.Data.Name,
            ["scale"] = frame.Data.NoScale ? 0 : frame.Data.Scale,
            ["blank"] = true,
            ["has_drawing"] = DrawingService.HasDrawing(frame),
        };
        SheetFields(item, frame);
        if (frame.Data.Origin is { Length: 2 } o)
        {
            item["sheet_origin"] = new JsonArray(Round(o[0]), Round(o[1]));
            var sets = Annotator.Sets(doc, frame.Data.Id);
            if (sets.Count > 0) item["annotation_sets"] = new JsonObject(sets.Select(s => new KeyValuePair<string, JsonNode?>(s.Key, s.Value)));
        }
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
        data.Outline = args.Bool("outline") ?? false;
        data.StairFill = args.Bool("stair_fill") ?? false;
        var blank = args.Str("kind") == "blank";
        if (args.Int("scale") is { } given && (given < 0 || given == 0 && !blank)) throw new ArgumentException("'scale' must be 1 or more.");
        if (blank)
        {
            // 빈 도면은 자르는 면이 없다. 면에 관한 인자를 받고도 모른 척하지 않는다.
            foreach (var (key, _) in args)
                if (key is not ("document_id" or "kind" or "name" or "scale")) throw new ArgumentException($"kind=blank takes only name and scale ('{key}' describes a cut plane, and a blank drawing has none).");
            var sheet = SectionService.CreateBlank(doc, new SectionData { Name = (args.Str("name") ?? "").Trim(), Scale = args.Int("scale") ?? 0 });
            doc.Views.Redraw();
            return Describe(doc, sheet);
        }
        var depth = args.Num("depth");
        var opposite = args.Bool("opposite");
        static Point3d P(double[] v) => new(v[0], v[1], v[2]);
        var plane = args.Str("plane") ?? "xy";
        SectionRect rect;
        switch (args.NeedStr("kind"))
        {
            case "point":
            {
                var c = args.Vec("center", 3) ?? throw new ArgumentException("point needs center.");
                if (data.Scale <= 0) data.Scale = PaperFit.DefaultScale;
                var (width, height) = PaperFit.FitSize(JohoDoc.GetStandard(doc).DefaultPaper, data.Scale);
                rect = SectionService.AtPoint(P(c), Plane.WorldXY, plane, width, height);
                break;
            }
            case "two_point":
            {
                var a = args.Vec("corner_a", 3) ?? throw new ArgumentException("two_point needs corner_a and corner_b.");
                var b = args.Vec("corner_b", 3) ?? throw new ArgumentException("two_point needs corner_a and corner_b.");
                rect = SectionService.ByTwoPoints(P(a), P(b), Plane.WorldXY, plane);
                break;
            }
            case "three_point":
            {
                var o = args.Vec("origin", 3) ?? throw new ArgumentException("three_point needs origin, right and up.");
                var r = args.Vec("right", 3) ?? throw new ArgumentException("three_point needs origin, right and up.");
                var u = args.Vec("up", 3) ?? throw new ArgumentException("three_point needs origin, right and up.");
                rect = SectionService.ByThreePoints(P(o), P(r), P(u)) ?? throw new ArgumentException("origin, right and up are on one line.");
                break;
            }
            default: throw new ArgumentException("kind must be point, two_point, three_point or blank.");
        }
        rect = SectionService.Finish(rect, args.Bool("flip") ?? false, args.Num("offset") ?? 0);
        var frame = SectionService.Create(doc, rect, depth, opposite, data);
        doc.Views.Redraw();
        return Describe(doc, frame);
    }

    private static JsonNode Update(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var frame = SectionStore.Find(doc, args.NeedStr("section"));
        if (args.Int("scale") is { } given && (given < 0 || given == 0 && !frame.Blank)) throw new ArgumentException("'scale' must be 1 or more.");
        if (frame.Blank)
            foreach (var (key, _) in args)
                if (key is not ("document_id" or "section" or "name" or "scale" or "number" or "file_number" or "date"))
                    throw new ArgumentException($"'{frame.Data.Name}' is a blank drawing: it has no cut plane, so '{key}' does not apply. It takes name, scale, number, file_number and date.");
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
            var keys = new[] { "name", "scale", "opposite", "opposite_depth", "outline", "stair_fill", "number", "file_number", "date", "sheet_offset" };
            var offset = args.Vec("sheet_offset", 2);
            if (keys.Any(args.ContainsKey))
            {
                frame = SectionStore.SetData(doc, frame, d =>
                {
                    if (args.Str("name") is { } name) d.Name = string.IsNullOrWhiteSpace(name) ? d.Name : name.Trim();
                    if (args.Int("scale") is { } scale)
                    {
                        // 빈 도면의 0은 축척 없음이다(SCALE 칸에 NONE).
                        d.NoScale = d.Blank && scale == 0;
                        d.Scale = d.NoScale ? PaperFit.BlankScale : scale;
                    }
                    if (args.Bool("opposite") is { } opposite) d.Opposite = opposite;
                    if (args.Num("opposite_depth") is { } oppositeDepth) d.OppositeDepth = oppositeDepth;
                    if (args.Bool("outline") is { } outline) d.Outline = outline;
                    if (args.Bool("stair_fill") is { } stairFill) d.StairFill = stairFill;
                    if (offset is not null) d.SheetOffset = Math.Abs(offset[0]) < 1e-9 && Math.Abs(offset[1]) < 1e-9 ? null : new[] { offset[0], offset[1] };
                    if (args.Str("number") is { } number) d.Number = number;
                    if (args.Str("file_number") is { } fileNumber) d.FileNumber = fileNumber;
                    if (args.Str("date") is { } date) d.Date = date;
                });
            }
            if (args["refs"] is { } refs)
            {
                if (refs is not JsonObject r) throw new ArgumentException("'refs' must be an object.");
                var show = frame.Data.Refs ?? new RefShow();
                static string Side(JsonObject r, string key, string[] allowed, string current)
                {
                    if (r.Str(key) is not { } value) return current;
                    return allowed.Contains(value) ? value : throw new ArgumentException($"refs.{key} '{value}': {string.Join(", ", allowed)}.");
                }
                foreach (var (key, _) in r)
                    if (key is not ("show" or "grid_vertical" or "grid_horizontal" or "level")) throw new ArgumentException($"refs에 '{key}'는 없습니다: show, grid_vertical, grid_horizontal, level.");
                var next = new RefShow
                {
                    Show = r.Bool("show") ?? show.Show,
                    GridVertical = Side(r, "grid_vertical", RefShow.VerticalSides, show.GridVertical),
                    GridHorizontal = Side(r, "grid_horizontal", RefShow.HorizontalSides, show.GridHorizontal),
                    Level = Side(r, "level", RefShow.LevelSides, show.Level),
                };
                frame = SectionStore.SetData(doc, frame, d => d.Refs = next);
                // 선은 그대로이므로 축선·레벨만 지금 다시 놓는다.
                if (DrawingService.HasDrawing(frame)) RefStore.Apply(doc, frame);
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
        var removed = SectionStore.Delete(doc, frame, deleteDrawing: true);
        var sets = new JsonObject();
        foreach (var (name, count) in removed.Sets) sets[name] = count;
        return new JsonObject { ["deleted"] = frame.Data.Id, ["annotation_sets_removed"] = sets, ["hand_drawn_removed"] = removed.Drawn, ["sections"] = SectionStore.All(doc).Count };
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
        if (frame.Blank) throw new ArgumentException($"'{frame.Data.Name}' is a blank drawing: it has no cut plane to preview.");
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
