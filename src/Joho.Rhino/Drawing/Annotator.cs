using System.Text.Json.Nodes;
using Joho.Data;
using Joho.Mcp;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace Joho.Drawing;

/// <param name="Added">요소 종류 → 넣은 수.</param>
/// <param name="Bounds">도면 내용의 범위 [x0, y0, x1, y1] (종이 위 mm).</param>
public sealed record AnnotateResult(string Set, int Removed, Dictionary<string, int> Added, int Objects, double[] Bounds, List<string> Warnings);

/// <summary>
/// 주기 요소(치수, 축선, 레벨, 문자, 지시선, 기호)를 도면 위에 놓는다.
/// 모양(글자 높이, 기호 크기, 레이어)은 표준의 annotation 블록이 정하고, 무엇을 어디에 놓을지는 부르는 쪽이 정한다.
/// 점은 모델 좌표 [x, y, z](그 도면에 투영된다) 또는 종이 위 mm [x, y](도곽 왼쪽 아래가 원점)로 준다.
/// 결과는 평범한 Rhino 개체(덧그린 것)다. 손으로 고칠 수 있고 도면을 다시 만들어도 남는다.
/// 한 묶음(set)은 통째로 바뀐다: 같은 이름의 묶음을 다시 넣으면 앞의 것이 지워진다.
/// </summary>
public static class Annotator
{
    public const string DefaultSet = "주기";
    /// <summary>3D의 축선·레벨에서 JOHO가 놓는 묶음. 도면을 만들 때마다 다시 놓는다.</summary>
    public const string RefSet = "축선·레벨";

    private static string Tag(string sectionId, string set) => sectionId + ":" + set;

    /// <summary>이 도면에 놓인 주기 개체. set을 주면 그 묶음만.</summary>
    public static IEnumerable<RhinoObject> Objects(RhinoDoc doc, string sectionId, string? set = null)
    {
        foreach (var obj in DrawingWriter.Additions(doc))
        {
            var tag = obj.Attributes.GetUserString(JohoKeys.Annotation);
            if (string.IsNullOrEmpty(tag)) continue;
            if (set is null ? tag.StartsWith(sectionId + ":", StringComparison.Ordinal) : tag == Tag(sectionId, set)) yield return obj;
        }
    }

    /// <summary>이 도면의 묶음 이름 → 개체 수.</summary>
    public static Dictionary<string, int> Sets(RhinoDoc doc, string sectionId)
    {
        var sets = new Dictionary<string, int>();
        foreach (var obj in Objects(doc, sectionId))
        {
            var name = obj.Attributes.GetUserString(JohoKeys.Annotation)[(sectionId.Length + 1)..];
            sets[name] = sets.GetValueOrDefault(name) + 1;
        }
        return sets;
    }

    /// <summary>
    /// 묶음을 놓을 때 보낸 항목을 개체에서 다시 읽는다(보낸 순서). 항목의 개체가 모두 지워졌으면 그 항목은 없다.
    /// 개체를 손으로 옮긴 것은 반영되지 않는다: 돌려주는 것은 보낸 그대로다.
    /// </summary>
    public static (List<JsonObject> Items, JsonNode? Around, int Unknown) Items(RhinoDoc doc, string sectionId, string set)
    {
        var found = new SortedDictionary<int, string>();
        string? around = null;
        var unknown = 0;
        foreach (var obj in Objects(doc, sectionId, set))
        {
            around ??= obj.Attributes.GetUserString(JohoKeys.AnnotationAround);
            var source = obj.Attributes.GetUserString(JohoKeys.AnnotationItem);
            var cut = source?.IndexOf(':') ?? -1;
            if (cut > 0 && int.TryParse(source![..cut], out var index)) found[index] = source[(cut + 1)..];
            else unknown++;
        }
        var items = new List<JsonObject>();
        foreach (var json in found.Values)
            if (JsonNode.Parse(json) is JsonObject item) items.Add(item);
        return (items, string.IsNullOrEmpty(around) ? null : JsonNode.Parse(around), unknown);
    }

    private static int NextItemIndex(RhinoDoc doc, string sectionId, string set)
    {
        var next = 0;
        foreach (var obj in Objects(doc, sectionId, set))
        {
            var source = obj.Attributes.GetUserString(JohoKeys.AnnotationItem);
            var cut = source?.IndexOf(':') ?? -1;
            if (cut > 0 && int.TryParse(source![..cut], out var index)) next = Math.Max(next, index + 1);
        }
        return next;
    }

    /// <summary>모델 좌표 → 도면이 놓인 자리(모델 공간의 XY 평면). 보는 방향으로 투영한다.</summary>
    public static Transform ModelToSheet(SectionFrame frame, SheetPlace place) =>
        DrawingWriter.ToSheet(frame, place) * Transform.PlanarProjection(Plane.WorldXY) * frame.ToDrawing;

    /// <summary>
    /// 그려진 도면 내용의 범위(모델 공간의 도면 자리 기준). 도곽과 표제란, 배경 분류(지형, 주변 건물)의 선은 뺀다:
    /// 치수와 기호는 건물의 바깥에 놓는 것이지 대지의 바깥에 놓는 것이 아니다. 배경 말고 그려진 것이 없으면 전부를 본다.
    /// </summary>
    public static BoundingBox ContentBounds(RhinoDoc doc, string sectionId, Standard std, PaperDef paper)
    {
        var backdrop = BackdropLayers(std);
        BoundingBox box = BoundingBox.Empty, all = BoundingBox.Empty;
        foreach (var obj in DrawingWriter.Generated(doc, sectionId))
        {
            if (obj.Attributes.GetUserString(JohoKeys.Part) == JohoKeys.PartTitle) continue;
            var layer = doc.Layers[obj.Attributes.LayerIndex].Name;
            // 표제란에 적힌 값(도면명, 축척 …)도 도곽의 것이다.
            if (layer.Equals(paper.FieldLayer, StringComparison.OrdinalIgnoreCase)) continue;
            var bounds = obj.Geometry.GetBoundingBox(false);
            all.Union(bounds);
            if (!backdrop.Contains(layer)) box.Union(bounds);
        }
        return box.IsValid ? box : all;
    }

    /// <summary>배경 분류만 쓰는 J 레이어.</summary>
    private static HashSet<string> BackdropLayers(Standard std)
    {
        static IEnumerable<string> Of(ClassDef c) => new[] { c.Cut, c.Seen, c.Fill?.Layer }.Where(l => !string.IsNullOrEmpty(l))!;
        var layers = new HashSet<string>(std.Classes.Where(c => c.Backdrop).SelectMany(Of), StringComparer.OrdinalIgnoreCase);
        layers.ExceptWith(std.Classes.Where(c => !c.Backdrop).SelectMany(Of));
        return layers;
    }

    /// <param name="around">옆에 놓는 요소(치수의 단, 축선 기호, 레벨)가 비켜 설 상자의 두 모서리. 없으면 그려진 내용의 범위.</param>
    public static AnnotateResult Apply(RhinoDoc doc, SectionFrame frame, string? set, bool replace, IReadOnlyList<JsonObject> items, JsonNode? around = null)
    {
        if (!DrawingService.HasDrawing(frame)) throw new InvalidOperationException("이 단면의 도면을 먼저 만드세요(joho_drawing_update).");
        set = string.IsNullOrWhiteSpace(set) ? DefaultSet : set.Trim();
        var context = new Context(doc, frame, Tag(frame.Data.Id, set), around);
        var old = replace ? Objects(doc, frame.Data.Id, set).Select(o => o.Id).ToList() : new List<Guid>();
        var added = new Dictionary<string, int>();
        var undo = doc.BeginUndoRecord("JOHO 주기");
        var redraw = doc.Views.RedrawEnabled;
        doc.Views.RedrawEnabled = false;
        using var quiet = DrawingWriter.Quiet();
        try
        {
            context.CollectLevels(items);
            // 더하는 경우(replace=false)에는 있던 항목 뒤에 순번을 잇는다.
            var first = replace ? 0 : NextItemIndex(doc, frame.Data.Id, set);
            context.Around = around?.ToJsonString();
            for (var i = 0; i < items.Count; i++)
            {
                var type = items[i].Str("type") ?? "";
                context.Item = $"{first + i}:{items[i].ToJsonString()}";
                try { context.Add(type, items[i]); }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException or FormatException)
                {
                    // 하나라도 틀리면 아무것도 남기지 않는다.
                    foreach (var id in context.Created) doc.Objects.Delete(id, true);
                    throw new ArgumentException($"items[{i}] ({(type.Length > 0 ? type : "type 없음")}): {error.Message}");
                }
                added[type] = added.GetValueOrDefault(type) + 1;
            }
            foreach (var id in old) doc.Objects.Delete(id, true);
            context.CheckInsideArea();
            context.CheckDimensionText(frame.Data.Id);
            context.CheckTextOverlap(frame.Data.Id);
        }
        finally
        {
            doc.Views.RedrawEnabled = redraw;
            doc.EndUndoRecord(undo);
        }
        doc.Views.Redraw();
        var b = context.Content;
        var o = context.Place.Origin;
        var s = context.S;
        double R(double v) => Math.Round(v, 1);
        return new AnnotateResult(set, old.Count, added, context.Created.Count,
            new[] { R((b.Min.X - o.X) / s), R((b.Min.Y - o.Y) / s), R((b.Max.X - o.X) / s), R((b.Max.Y - o.Y) / s) }, context.Warnings);
    }

    /// <summary>묶음 하나(또는 이 도면의 주기 전부)를 지운다.</summary>
    public static int Remove(RhinoDoc doc, SectionFrame frame, string? set)
    {
        var ids = Objects(doc, frame.Data.Id, string.IsNullOrWhiteSpace(set) ? null : set.Trim()).Select(o => o.Id).ToList();
        var undo = doc.BeginUndoRecord("JOHO 주기 지우기");
        using var quiet = DrawingWriter.Quiet();
        try { foreach (var id in ids) doc.Objects.Delete(id, true); }
        finally { doc.EndUndoRecord(undo); }
        doc.Views.Redraw();
        return ids.Count;
    }

    /// <summary>이 축척의 도면에 쓰는 JOHO 치수 스타일. 표준의 값으로 만들거나 맞춘다.</summary>
    /// <remarks>
    /// 보조선의 방식(짧게 / 길게)마다 스타일이 하나다. 표준의 기본 방식이 'JOHO 1:100'이고,
    /// 다른 방식은 치수 하나하나가 고를 때만 생긴다('JOHO 1:100 긴 보조선').
    /// </remarks>
    public static DimensionStyle EnsureDimStyle(RhinoDoc doc, Standard std, int scale, string? extension = null)
    {
        var a = std.Annotation;
        var standard = a.Dimension.Extension == "long" ? "long" : "short";
        var mode = extension ?? standard;
        var name = $"JOHO 1:{scale}" + (mode == standard ? "" : mode == "long" ? " 긴 보조선" : " 짧은 보조선");
        // 글자와 같은 규칙(DrawingWriter.MakeText): 레이아웃 주석 축척이 켜져 있으면 종이 크기 + 축척, 꺼져 있으면 축척배로 키운 크기.
        var scaled = doc.LayoutSpaceAnnotationScalingEnabled;
        var k = scaled ? 1.0 : scale;
        var font = DrawingLayers.TitleFont(std, std.DefaultPaper);
        void Fill(DimensionStyle style)
        {
            style.Name = name;
            if (font is not null) style.Font = font;
            style.DimensionScale = scaled ? scale : 1.0;
            style.TextHeight = a.Dimension.TextHeight * k;
            style.TextGap = a.Dimension.TextGap * k;
            style.ArrowType1 = DimensionStyle.ArrowType.Dot;
            style.ArrowType2 = DimensionStyle.ArrowType.Dot;
            style.ArrowLength = a.Dimension.Dot * k;
            style.ExtensionLineExtension = a.Dimension.ExtensionBeyond * k;
            style.ExtensionLineOffset = a.Dimension.ExtensionOffset * k;
            style.FixedExtensionOn = mode == "short";
            style.FixedExtensionLength = a.Dimension.ExtensionLength * k;
            style.DimensionLineExtension = 0;
            style.LengthResolution = 0;
            style.DimTextLocation = DimensionStyle.TextLocation.AboveDimLine;
            style.LeaderArrowType = DimensionStyle.ArrowType.SolidTriangle;
            style.LeaderArrowLength = a.Leader.Arrow * k;
            style.LeaderHasLanding = true;
            style.LeaderLandingLength = a.Leader.Landing * k;
            style.DrawTextMask = false;
        }
        var existing = doc.DimStyles.FindName(name);
        if (existing is not null)
        {
            var changed = existing.Duplicate();
            Fill(changed);
            doc.DimStyles.Modify(changed, existing.Id, true);
            return doc.DimStyles.FindId(existing.Id) ?? existing;
        }
        var created = new DimensionStyle();
        Fill(created);
        var index = doc.DimStyles.Add(created, false);
        return index >= 0 ? doc.DimStyles[index] : throw new InvalidOperationException("치수 스타일을 만들지 못했습니다.");
    }

    // ---- 그리기

    private sealed class Context
    {
        private readonly RhinoDoc doc;
        private readonly SectionFrame frame;
        private readonly Standard std;
        private readonly JohoSettings settings;
        private readonly AnnotationDef a;
        private readonly Transform toSheet;
        private readonly string tag;
        private readonly Rhino.DocObjects.Font? font;
        private readonly Dictionary<string, int> layers = new(StringComparer.OrdinalIgnoreCase);
        private readonly int solid;
        private DimensionStyle? dimStyle;
        private int group = -1;

        public List<(JsonObject Item, double Y, string Side)> Levels { get; } = new();
        public SheetPlace Place { get; }
        public BoundingBox Content { get; }
        public double S { get; }
        public List<Guid> Created { get; } = new();
        /// <summary>지금 놓는 항목("<순번>:<JSON>")과 이 요청의 around. 만든 개체에 적어 둔다.</summary>
        public string? Item { get; set; }
        public string? Around { get; set; }
        public List<string> Warnings { get; } = new();

        public Context(RhinoDoc doc, SectionFrame frame, string tag, JsonNode? around)
        {
            this.doc = doc;
            this.frame = frame;
            this.tag = tag;
            std = JohoDoc.GetStandard(doc);
            settings = JohoDoc.GetSettings(doc);
            a = std.Annotation;
            Place = DrawingWriter.Place(doc, frame, allocate: false);
            S = Place.Scale;
            toSheet = ModelToSheet(frame, Place);
            font = DrawingLayers.TitleFont(std, Place.Paper);
            solid = doc.HatchPatterns.FindName("Solid")?.Index ?? 0;
            var content = BoundingBox.Empty;
            if (around is JsonArray { Count: 2 } corners)
                content = new BoundingBox(new[] { Point(corners[0], "around[0]"), Point(corners[1], "around[1]") });
            else if (around is not null) throw new ArgumentException("'around'는 두 점 [p, p]입니다.");
            else content = ContentBounds(doc, frame.Data.Id, std, Place.Paper);
            if (!content.IsValid)
            {
                // 그려진 것이 없으면 단면 사각형을 내용으로 본다.
                var corner = DrawingWriter.ToSheet(frame, Place) * Point3d.Origin;
                content = new BoundingBox(corner, corner + new Vector3d(frame.Width, frame.Height, 0));
            }
            Content = content;
        }

        private double Mm(double paper) => paper * S;

        /// <summary>이 요청의 레벨들이 놓일 높이. 가까운 것끼리 비켜 적기 위해 먼저 본다(틀린 항목은 그릴 때 알린다).</summary>
        public void CollectLevels(IReadOnlyList<JsonObject> items)
        {
            foreach (var item in items)
            {
                if (item.Str("type") != "level") continue;
                try { Levels.Add((item, Point(item["at"], "at").Y, item.Str("side") ?? "left")); }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException or FormatException) { }
            }
        }

        /// <summary>놓은 것이 종이의 도면 칸을 벗어났으면 알린다(도곽 밖의 것은 이 도면의 것으로 치지 않는다).</summary>
        public void CheckInsideArea()
        {
            var box = BoundingBox.Empty;
            foreach (var id in Created)
                if (doc.Objects.FindId(id) is { } obj) box.Union(obj.Geometry.GetBoundingBox(false));
            if (!box.IsValid) return;
            var area = Place.Paper.DrawingArea;
            Point3d min = Place.At(area[0], area[1]), max = Place.At(area[2], area[3]);
            var over = new List<string>();
            void Side(string name, double amount) { if (amount > 0.05 * S) over.Add($"{name} {amount / S:0.#}mm"); }
            Side("왼쪽", min.X - box.Min.X);
            Side("오른쪽", box.Max.X - max.X);
            Side("아래", min.Y - box.Min.Y);
            Side("위", box.Max.Y - max.Y);
            if (over.Count > 0)
                Warnings.Add($"주기가 도면 칸을 벗어났습니다({string.Join(", ", over)}, 종이 기준). 자리를 안쪽으로 옮기거나 단(tier)을 줄이거나 축척을 작게 하세요.");
        }

        // ---- 인자 읽기

        private Point3d Point(JsonNode? node, string what)
        {
            // 축선이나 레벨의 이름: 그 기준이 이 도면과 만나는 선 위의 점. 기준을 옮기면 따라간다.
            if (node is JsonValue named && named.TryGetValue<string>(out var name))
            {
                var on = toSheet * RefStore.PointOf(doc, frame, name);
                return new Point3d(on.X, on.Y, 0);
            }
            if (node is JsonArray array && array.Count is 2 or 3 && array.All(v => v is JsonValue))
            {
                var v = array.Select(n => n!.GetValue<double>()).ToArray();
                if (v.Length == 2) return Place.At(v[0], v[1]);
                var p = toSheet * new Point3d(v[0], v[1], v[2]);
                return new Point3d(p.X, p.Y, 0);
            }
            throw new ArgumentException($"'{what}'은(는) 모델 좌표 [x, y, z], 종이 위 mm [x, y], 또는 축선·레벨의 이름이어야 합니다.");
        }

        private double? ModelZ(JsonNode? node)
        {
            if (node is JsonArray { Count: 3 } array) return array[2]!.GetValue<double>();
            if (node is JsonValue named && named.TryGetValue<string>(out var name)) return RefStore.Levels(doc).FirstOrDefault(l => l.Name == name.Trim())?.Z;
            return null;
        }

        private List<Point3d> Points(JsonObject item, string key, int min)
        {
            if (item[key] is not JsonArray array || array.Count < min) throw new ArgumentException($"'{key}'에 점이 {min}개 이상 있어야 합니다.");
            return array.Select((n, i) => Point(n, $"{key}[{i}]")).ToList();
        }

        private string LayerOf(JsonObject item, string fallback) => item.Str("layer") is { Length: > 0 } name ? name : fallback;

        // ---- 개체 넣기

        private ObjectAttributes Attributes(string layer)
        {
            if (!layers.TryGetValue(layer, out var index))
            {
                if (std.FindLayer(layer) is null) throw new ArgumentException($"표준에 없는 레이어 '{layer}'. joho_standard_read의 layers를 보세요.");
                index = layers[layer] = DrawingLayers.Ensure(doc, std, settings, layer);
            }
            var attributes = new ObjectAttributes { LayerIndex = index };
            attributes.SetUserString(JohoKeys.Annotation, tag);
            if (Item is not null) attributes.SetUserString(JohoKeys.AnnotationItem, Item);
            if (Around is not null) attributes.SetUserString(JohoKeys.AnnotationAround, Around);
            // 선종류 무늬는 종이 위 mm로 정의되어 있다. 1:1 모델 공간에서는 축척배로 키운다(만든 도면과 같다).
            if (std.FindLayer(layer) is { IsContinuous: false }) attributes.LinetypePatternScale = S;
            if (group >= 0) attributes.AddToGroup(group);
            return attributes;
        }

        private void Keep(Guid id)
        {
            if (id == Guid.Empty) throw new InvalidOperationException("개체를 만들지 못했습니다.");
            Created.Add(id);
        }

        private void BeginGroup() => group = doc.Groups.Add();
        private void EndGroup() => group = -1;

        private void Line(Point3d from, Point3d to, string layer) => Keep(doc.Objects.AddLine(from, to, Attributes(layer)));

        private void Polyline(IEnumerable<Point3d> points, string layer) => Keep(doc.Objects.AddPolyline(points, Attributes(layer)));

        private void Circle(Point3d center, double radius, string layer) =>
            Keep(doc.Objects.AddCircle(new Circle(new Plane(center, Vector3d.ZAxis), radius), Attributes(layer)));

        private void Fill(IEnumerable<Point3d> polygon, string layer)
        {
            var points = polygon.ToList();
            points.Add(points[0]);
            var hatches = Hatch.Create(new PolylineCurve(points), solid, 0, 1, doc.ModelAbsoluteTolerance);
            if (hatches is null || hatches.Length == 0) throw new InvalidOperationException("채움을 만들지 못했습니다.");
            Keep(doc.Objects.AddHatch(hatches[0], Attributes(layer)));
        }

        private void Text(string value, Point3d at, double paperHeight, TextJustification justification, string layer, double angle = 0)
        {
            var text = DrawingWriter.MakeText(doc, value, at, paperHeight, Place.Scale, justification, font);
            if (Math.Abs(angle) > 1e-9) text.Transform(Transform.Rotation(angle, Vector3d.ZAxis, at));
            Keep(doc.Objects.AddText(text, Attributes(layer)));
        }

        private DimensionStyle DimStyle => dimStyle ??= EnsureDimStyle(doc, std, Place.Scale);

        // ---- 요소

        public void Add(string type, JsonObject item)
        {
            switch (type)
            {
                case "text": AddText(item); break;
                case "dimension": AddDimension(item); break;
                case "grid": AddGrid(item); break;
                case "level": AddLevel(item); break;
                case "leader": AddLeader(item); break;
                case "section_mark": AddSectionMark(item); break;
                case "arrow": AddArrow(item); break;
                case "break": AddBreak(item); break;
                case "north": AddNorth(item); break;
                case "polyline": AddPolyline(item); break;
                case "arc": AddArc(item); break;
                default:
                    throw new ArgumentException("type은 text, dimension, grid, level, leader, section_mark, arrow, break, north, polyline, arc 중 하나여야 합니다.");
            }
        }

        private void AddText(JsonObject item)
        {
            var style = a.FindText(item.Str("style"));
            var justification = (item.Str("align") ?? "center") switch
            {
                "left" => TextJustification.MiddleLeft,
                "center" => TextJustification.MiddleCenter,
                "right" => TextJustification.MiddleRight,
                var other => throw new ArgumentException($"align '{other}' (left, center, right)"),
            };
            var text = item.NeedStr("text");
            if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("text가 비어 있습니다.");
            Text(text, Point(item["at"], "at"), style.Height, justification, LayerOf(item, style.Layer), (item.Num("angle") ?? 0) * Math.PI / 180);
        }

        private void AddDimension(JsonObject item)
        {
            var d = a.Dimension;
            var points = Points(item, "points", 2);
            var side = item.Str("side");
            Point3d? through = item["through"] is { } node ? Point(node, "through") : null;
            Vector3d direction;
            switch (side)
            {
                case "top" or "bottom": direction = Vector3d.XAxis; break;
                case "left" or "right": direction = Vector3d.YAxis; break;
                case null:
                    if (through is null) throw new ArgumentException("치수선의 자리를 'side'(top, bottom, left, right) 또는 'through'(치수선이 지나는 점)로 주세요.");
                    switch (item.Str("direction"))
                    {
                        case "x": direction = Vector3d.XAxis; break;
                        case "y": direction = Vector3d.YAxis; break;
                        case null:
                            direction = points[^1] - points[0];
                            if (!direction.Unitize()) throw new ArgumentException("첫 점과 끝 점이 같습니다.");
                            break;
                        default: throw new ArgumentException("direction은 x(도면 가로) 또는 y(도면 세로)입니다. 생략하면 첫 점에서 끝 점 방향입니다.");
                    }
                    break;
                default: throw new ArgumentException($"side '{side}' (top, bottom, left, right)");
            }
            var tier = item.Int("tier") ?? 1;
            if (tier < 1) throw new ArgumentException("tier는 1 이상입니다(1이 도면에 가장 가깝다).");
            var offset = Mm(d.FirstOffset + (tier - 1) * d.TierSpacing);
            var normal = new Vector3d(-direction.Y, direction.X, 0);
            var linePoint = side switch
            {
                "top" => new Point3d(points[0].X, Content.Max.Y + offset, 0),
                "bottom" => new Point3d(points[0].X, Content.Min.Y - offset, 0),
                "left" => new Point3d(Content.Min.X - offset, points[0].Y, 0),
                "right" => new Point3d(Content.Max.X + offset, points[0].Y, 0),
                _ => through!.Value,
            };
            // 이름으로 준 점은 그 기준선 위 어디에서 재도 값이 같다: 보조선이 도면을 가로지르지 않도록
            // 치수선 쪽 내용의 가장자리(through로 준 치수는 치수선)까지 기준선을 따라 옮긴다.
            if (item["points"] is JsonArray raw)
            {
                var edge = side switch
                {
                    "top" => new Point3d(0, Content.Max.Y, 0),
                    "bottom" => new Point3d(0, Content.Min.Y, 0),
                    "left" => new Point3d(Content.Min.X, 0, 0),
                    "right" => new Point3d(Content.Max.X, 0, 0),
                    _ => linePoint,
                };
                for (var i = 0; i < raw.Count && i < points.Count; i++)
                {
                    if (raw[i] is not JsonValue value || !value.TryGetValue<string>(out var name)) continue;
                    var model = RefStore.LineOf(doc, frame, name);
                    Point3d from = toSheet * model.From, to = toSheet * model.To;
                    var along = new Vector3d(to.X - from.X, to.Y - from.Y, 0);
                    var cross = along.X * direction.Y - along.Y * direction.X;
                    if (Math.Abs(cross) < 1e-9 * along.Length) continue;
                    var t = ((edge.X - from.X) * direction.Y - (edge.Y - from.Y) * direction.X) / cross;
                    points[i] = new Point3d(from.X + along.X * t, from.Y + along.Y * t, 0);
                }
            }
            double Along(Point3d p) => (p - Point3d.Origin) * direction;
            var ordered = points.OrderBy(Along).ToList();
            var chain = new List<Point3d> { ordered[0] };
            foreach (var p in ordered.Skip(1))
                if (Along(p) - Along(chain[^1]) > 0.5) chain.Add(p);
            if (chain.Count < 2) throw new ArgumentException("잰 방향으로 떨어진 점이 둘 이상 있어야 합니다.");
            var angle = Math.Atan2(direction.Y, direction.X);
            // shift: 구간마다(전체 치수는 그 뒤에 하나 더) 숫자를 치수선을 따라 옮기는 거리, 종이 mm. 구간의 순서와 +는 종이에서 본 방향(오른쪽, 세로 치수는 위쪽)이다.
            var shifts = new List<double>();
            if (item["shift"] is JsonArray array)
                foreach (var value in array) shifts.Add(value is JsonValue v && v.TryGetValue<double>(out var mm) ? mm : throw new ArgumentException("shift는 숫자 목록입니다(구간마다 종이 mm)."));
            else if (item["shift"] is not null) throw new ArgumentException("shift는 숫자 목록입니다(구간마다 종이 mm).");
            var overall = item.Bool("overall") == true && chain.Count > 2;
            var segments = chain.Count - 1 + (overall ? 1 : 0);
            if (shifts.Count > segments) throw new ArgumentException($"shift가 {shifts.Count}개인데 치수는 {segments}개입니다(구간 {chain.Count - 1}개{(overall ? " + 전체 1개" : "")}).");
            // 보조선: 표준의 기본 방식을 쓰거나, 이 치수만 short / long으로 정한다.
            var extension = item.Str("extension");
            if (extension is not (null or "short" or "long")) throw new ArgumentException("extension은 short 또는 long입니다.");
            var style = extension is null ? DimStyle : EnsureDimStyle(doc, std, Place.Scale, extension);
            void One(Point3d from, Point3d to, Point3d at, int index)
            {
                var dimension = LinearDimension.Create(AnnotationType.Rotated, style, Plane.WorldXY, Vector3d.XAxis, from, to, at, angle)
                    ?? throw new InvalidOperationException("치수를 만들지 못했습니다.");
                var length = Along(to) - Along(from);
                // 1,000 단위 쉼표는 Rhino 치수 스타일에 없다. 글자를 직접 적는다(잰 값 그대로).
                if (d.Thousands && length >= 999.5) dimension.PlainText = d.Format(length);
                var shift = index < shifts.Count ? shifts[index] : 0;
                if (Math.Abs(shift) > 1e-9)
                {
                    var position = dimension.TextPosition;
                    dimension.UseDefaultTextPoint = false;
                    // 치수의 평면은 잰 방향과 반대로 놓일 수 있다(세로 치수). +가 뒤 점 쪽이 되게 맞춘다.
                    var sign = dimension.Plane.XAxis * direction >= 0 ? 1.0 : -1.0;
                    dimension.TextPosition = new Point2d(position.X + sign * Mm(shift), position.Y);
                }
                Keep(doc.Objects.AddLinearDimension(dimension, Attributes(LayerOf(item, d.Layer))));
            }
            for (var i = 1; i < chain.Count; i++) One(chain[i - 1], chain[i], linePoint, i - 1);
            if (overall)
            {
                // 전체 치수는 한 단 바깥에 둔다. 바깥 = 잰 점들에서 치수선 쪽.
                var outward = (linePoint - chain[0]) * normal >= 0 ? normal : -normal;
                One(chain[0], chain[^1], linePoint + outward * Mm(d.TierSpacing), chain.Count - 1);
            }
        }

        /// <summary>치수 숫자의 폭(모델 단위).</summary>
        private double TextWidth(LinearDimension dimension)
        {
            if (!dimension.GetTextRectangle(out var corners) || corners is not { Length: >= 2 }) return 0;
            return corners[0].DistanceTo(corners[1]) * DimStyle.DimensionScale;
        }

        /// <summary>
        /// 읽기 어려운 치수 숫자를 알린다(고치지는 않는다. 자리는 부르는 쪽이 정한다):
        /// 구간보다 넓어 옆으로 밀린 숫자, 축선이 지나가는 숫자.
        /// </summary>
        /// <summary>
        /// 글자(문자 요소)가 이 도면의 다른 주기(글자, 선, 치수선·보조선, 지시선, 축선)와 겹치면 알린다. 고치지는 않는다.
        /// 모델에서 나온 선은 보지 않는다(실명이 가구 선 위에 놓이는 것은 흔하다). 같은 항목 안의 것끼리도 보지 않는다.
        /// </summary>
        public void CheckTextOverlap(string sectionId)
        {
            var created = Created.ToHashSet();
            var texts = new List<(Guid Id, string Item, string Value, BoundingBox Box)>();
            var lines = new List<(Guid Id, string Item, Curve Curve, BoundingBox Box)>();
            foreach (var obj in Objects(doc, sectionId))
            {
                var item = obj.Attributes.GetUserString(JohoKeys.AnnotationItem) ?? "";
                var tag = obj.Attributes.GetUserString(JohoKeys.Annotation) + "|" + item;
                void Line(Curve curve) => lines.Add((obj.Id, tag, curve, curve.GetBoundingBox(true)));
                switch (obj.Geometry)
                {
                    case TextEntity text:
                    {
                        // 글자 둘레의 여백은 빼고 본다(닿기만 한 것은 겹친 것이 아니다).
                        var box = text.GetBoundingBox(true);
                        var inset = Math.Min(text.TextHeight * text.DimensionScale * 0.15, Math.Min(box.Diagonal.X, box.Diagonal.Y) * 0.3);
                        box.Inflate(-inset, -inset, 0);
                        if (box.IsValid) texts.Add((obj.Id, tag, text.PlainText, box));
                        break;
                    }
                    case LinearDimension dim when dim.Get3dPoints(out var e1, out var e2, out var a1, out var a2, out _, out _):
                        // 짧은 보조선은 치수선 곁의 그 길이만 그려진다.
                        if (doc.DimStyles.FindId(dim.DimensionStyleId) is { FixedExtensionOn: true } fixedStyle)
                        {
                            var length = fixedStyle.FixedExtensionLength * fixedStyle.DimensionScale;
                            Point3d Near(Point3d e, Point3d a) => e.DistanceTo(a) > length ? a + (e - a) / e.DistanceTo(a) * length : e;
                            e1 = Near(e1, a1);
                            e2 = Near(e2, a2);
                        }
                        Line(new LineCurve(e1, a1));
                        Line(new LineCurve(e2, a2));
                        Line(new LineCurve(a1, a2));
                        break;
                    case Leader leader when leader.Points3D is { Length: > 1 } path:
                        Line(new PolylineCurve(path));
                        break;
                    case Curve curve:
                        Line(curve);
                        break;
                }
            }
            if (texts.Count == 0) return;
            var tolerance = doc.ModelAbsoluteTolerance;
            static bool Overlap(BoundingBox x, BoundingBox y) => x.Min.X < y.Max.X && y.Min.X < x.Max.X && x.Min.Y < y.Max.Y && y.Min.Y < x.Max.Y;
            var found = new List<string>();
            for (var i = 0; i < texts.Count; i++)
            {
                var t = texts[i];
                var hit = false;
                for (var j = 0; j < texts.Count && !hit; j++)
                {
                    var other = texts[j];
                    if (i == j || t.Item == other.Item || (!created.Contains(t.Id) && !created.Contains(other.Id))) continue;
                    hit = Overlap(t.Box, other.Box);
                }
                if (!hit)
                {
                    Curve? frame = null;
                    foreach (var line in lines)
                    {
                        if (t.Item == line.Item || (!created.Contains(t.Id) && !created.Contains(line.Id)) || !Overlap(t.Box, line.Box)) continue;
                        frame ??= new Rectangle3d(Plane.WorldXY, new Point3d(t.Box.Min.X, t.Box.Min.Y, 0), new Point3d(t.Box.Max.X, t.Box.Max.Y, 0)).ToNurbsCurve();
                        var start = line.Curve.PointAtStart;
                        var inside = start.X > t.Box.Min.X && start.X < t.Box.Max.X && start.Y > t.Box.Min.Y && start.Y < t.Box.Max.Y;
                        if (inside || Rhino.Geometry.Intersect.Intersection.CurveCurve(frame, line.Curve, tolerance, tolerance).Count > 0) { hit = true; break; }
                    }
                }
                if (hit) found.Add("'" + (t.Value.Length > 14 ? t.Value[..14] + "…" : t.Value).Replace("\n", " ").Replace("\r", "") + "'");
            }
            if (found.Count > 0)
                Warnings.Add($"글자가 다른 주기(글자, 선, 치수선, 지시선, 축선)와 겹칩니다: {string.Join(", ", found.Distinct().Take(8))}{(found.Distinct().Count() > 8 ? " 외" : "")}. " +
                    "at을 옮기거나, 자리가 없으면 leader로 바깥에 적으세요.");
        }

        public void CheckDimensionText(string sectionId)
        {
            var d = a.Dimension;
            var grids = new List<(Guid Id, Curve Curve)>();
            var dims = new List<(Guid Id, LinearDimension Dim)>();
            foreach (var obj in Objects(doc, sectionId))
            {
                if (obj.Geometry is LinearDimension dim) dims.Add((obj.Id, dim));
                else if (obj.Geometry is Curve curve && doc.Layers[obj.Attributes.LayerIndex].Name == a.Grid.LineLayer) grids.Add((obj.Id, curve));
            }
            var created = Created.ToHashSet();
            // 구간보다 넓은 숫자는 Rhino가 옆으로 밀어 그린다(그 자리는 알 수 없다). 숫자의 폭은 문서에 넣은 뒤에 잰다.
            var narrow = new List<string>();
            var moved = new HashSet<Guid>();
            foreach (var (id, dim) in dims)
            {
                if (!dim.UseDefaultTextPoint) continue;
                var width = TextWidth(dim);
                // 숫자 양옆에 글자 간격만큼도 남지 않으면 옆 구간의 숫자와 붙어 읽힌다(400900400).
                if (width + 2 * Mm(d.TextGap) <= dim.NumericValue) continue;
                if (width > dim.NumericValue) moved.Add(id);
                if (created.Contains(id)) narrow.Add(dim.PlainText);
            }
            if (narrow.Count > 0)
                Warnings.Add($"치수 숫자가 구간에 꽉 차거나 넘칩니다(넘치면 옆으로 밀려 그려지고, 꽉 차면 옆 숫자와 붙어 읽힙니다): {string.Join(", ", narrow.Distinct().Take(6))}. " +
                    "그 치수의 shift로 자리를 정하거나(구간마다 종이 mm), 좁은 구간을 옆 구간과 합치세요.");
            if (grids.Count == 0) return;
            var crossed = new List<string>();
            var band = Mm(d.TextGap + d.TextHeight);
            foreach (var (id, dim) in dims)
            {
                if (moved.Contains(id)) continue;
                var half = TextWidth(dim) / 2;
                if (half <= 0) continue;
                var plane = dim.Plane;
                var at = dim.TextPosition;
                var box = new Polyline
                {
                    plane.PointAt(at.X - half, at.Y - band), plane.PointAt(at.X + half, at.Y - band),
                    plane.PointAt(at.X + half, at.Y + band), plane.PointAt(at.X - half, at.Y + band), plane.PointAt(at.X - half, at.Y - band),
                }.ToNurbsCurve();
                foreach (var (gridId, curve) in grids)
                {
                    if (!created.Contains(id) && !created.Contains(gridId)) continue;
                    if (Rhino.Geometry.Intersect.Intersection.CurveCurve(box, curve, 0.01, 0.01).Count == 0) continue;
                    crossed.Add(dim.PlainText);
                    break;
                }
            }
            if (crossed.Count > 0)
                Warnings.Add($"축선이 치수 숫자를 지나갑니다: {string.Join(", ", crossed.Distinct().Take(6))}. 그 치수의 shift로 숫자를 옆으로 옮기세요(종이에서 왼쪽→오른쪽·아래→위 순서의 구간마다 종이 mm, +는 오른쪽·위, 전체 치수는 마지막 값).");
        }

        private void AddGrid(JsonObject item)
        {
            var g = a.Grid;
            var at = Point(item["at"], "at");
            var name = item.NeedStr("name");
            // 방향: 'to'(선이 지나는 둘째 점)를 주면 그 방향, 아니면 line(세로·가로).
            bool vertical;
            Vector3d along;
            if (item["to"] is { } second)
            {
                along = Point(second, "to") - at;
                if (!along.Unitize()) throw new ArgumentException("'at'과 'to'가 같은 점입니다.");
                vertical = Math.Abs(along.X) <= Math.Abs(along.Y);
                if ((vertical ? along.Y : along.X) < 0) along = -along;
            }
            else
            {
                var line = item.Str("line") ?? "vertical";
                if (line is not ("vertical" or "horizontal")) throw new ArgumentException("line은 vertical(도면에서 세로선) 또는 horizontal(가로선)입니다.");
                vertical = line == "vertical";
                along = vertical ? Vector3d.YAxis : Vector3d.XAxis;
            }
            var bubble = item.Str("bubble") ?? (vertical ? "top" : "left");
            var allowed = vertical ? new[] { "top", "bottom", "both" } : new[] { "left", "right", "both" };
            if (!allowed.Contains(bubble)) throw new ArgumentException($"bubble '{bubble}': {(vertical ? "세로" : "가로")} 축선에는 {string.Join(", ", allowed)}.");
            var radius = Mm(g.Bubble / 2);
            double min = vertical ? Content.Min.Y : Content.Min.X, max = vertical ? Content.Max.Y : Content.Max.X;
            // 선 위에서 주축(세로선이면 Y) 좌표가 t인 점.
            double origin = vertical ? at.Y : at.X, rate = vertical ? along.Y : along.X;
            Point3d On(double t) => at + along * ((t - origin) / rate);
            var low = bubble is "bottom" or "left" or "both";
            var high = bubble is "top" or "right" or "both";
            var start = On(low ? min - Mm(g.Offset) : min - Mm(g.Overshoot));
            var end = On(high ? max + Mm(g.Offset) : max + Mm(g.Overshoot));
            BeginGroup();
            try
            {
                Line(low ? start + along * radius : start, high ? end - along * radius : end, LayerOf(item, g.LineLayer));
                foreach (var center in new[] { low ? start : (Point3d?)null, high ? end : null })
                {
                    if (center is not { } c) continue;
                    Circle(c, radius, g.BubbleLayer);
                    Text(name, c, g.TextHeight, TextJustification.MiddleCenter, g.BubbleLayer);
                }
            }
            finally { EndGroup(); }
        }

        private void AddLevel(JsonObject item)
        {
            var l = a.Level;
            var at = Point(item["at"], "at");
            var value = item.Num("value") ?? ModelZ(item["at"])
                ?? throw new ArgumentException("'at'을 종이 좌표로 줄 때는 높이 'value'(모델 Z, mm)를 함께 주세요.");
            var side = item.Str("side") ?? "left";
            if (side is not ("left" or "right")) throw new ArgumentException("side는 left 또는 right입니다.");
            var sign = side == "right" ? 1.0 : -1.0;
            var edge = side == "right" ? Content.Max.X : Content.Min.X;
            var inner = item["position"] is { } node ? Point(node, "position").X : edge + sign * Mm(l.Offset);
            var outer = inner + sign * Mm(l.Length);
            var left = Math.Min(inner, outer);
            var y = at.Y;
            var layer = LayerOf(item, l.Layer);
            BeginGroup();
            try
            {
                // 기준선: 바깥 끝에서 도면 내용 바로 앞까지. 어느 높이를 가리키는지 읽을 수 있게 한다.
                var near = item["position"] is null ? edge + sign * Mm(a.Dimension.ExtensionOffset) : inner;
                Line(new Point3d(outer, y, 0), new Point3d(near, y, 0), layer);
                // 적는 방식. split: 이름은 선 위, 높이는 선 아래(기본). above / below: 기호와 글자를 한 줄로 선 위 / 아래에.
                // 가까운 두 레벨(GL과 1층 바닥)은 split으로 적으면 겹친다. 정하지 않았으면 위의 것은 above, 아래 것은 below가 된다.
                var layout = item.Str("layout") ?? CloseLayout(item, y, side) ?? "split";
                if (layout is not ("split" or "above" or "below")) throw new ArgumentException("layout은 split, above, below 중 하나입니다.");
                var up = layout == "below" ? -1.0 : 1.0;
                var cx = left + Mm(1.0 + l.SymbolWidth / 2);
                Fill(new[]
                {
                    new Point3d(cx, y, 0), new Point3d(cx - Mm(l.SymbolWidth / 2), y + up * Mm(l.SymbolHeight), 0), new Point3d(cx + Mm(l.SymbolWidth / 2), y + up * Mm(l.SymbolHeight), 0),
                }, layer);
                var tx = cx + Mm(l.SymbolWidth / 2 + 1.5);
                // 이름이 기준 이름(GL)과 같으면 높이만 적는다("GL ± 0.00").
                // 이름이 기준 이름과 같으면(G.L, gl 포함) 높이 글자에 이미 있으므로 적지 않는다.
                var name = item.Str("name") is { Length: > 0 } given && !Plain(given).Equals(Plain(l.Datum), StringComparison.OrdinalIgnoreCase) ? given.Trim() : null;
                var height = l.Format(value);
                switch (layout)
                {
                    case "split":
                        if (name is not null) Text(name, new Point3d(tx, y + Mm(0.9), 0), l.TextHeight, TextJustification.BottomLeft, layer);
                        Text(height, new Point3d(tx, y - Mm(0.9), 0), l.TextHeight, TextJustification.TopLeft, layer);
                        break;
                    case "above":
                        Text(name is null ? height : name + "  " + height, new Point3d(tx, y + Mm(0.9), 0), l.TextHeight, TextJustification.BottomLeft, layer);
                        break;
                    default:
                        Text(name is null ? height : name + "  " + height, new Point3d(tx, y - Mm(0.9), 0), l.TextHeight, TextJustification.TopLeft, layer);
                        break;
                }
            }
            finally { EndGroup(); }
        }

        /// <summary>같은 요청 안에서 같은 쪽의 다른 레벨이 글자 두 줄보다 가까이 있으면 above(위의 것) 또는 below(아래 것).</summary>
        private string? CloseLayout(JsonObject item, double y, string side)
        {
            var room = Mm(2 * (a.Level.TextHeight + 0.9) + 0.6);
            string? layout = null;
            foreach (var other in Levels)
            {
                if (ReferenceEquals(other.Item, item) || other.Side != side) continue;
                var gap = other.Y - y;
                if (Math.Abs(gap) >= room || Math.Abs(gap) < 1e-6) continue;
                // 위에 가까운 것이 있으면 아래로 비킨다. 위아래 모두 가까우면(셋이 몰린 경우) 가운데 것은 스스로 정해야 한다.
                layout = gap > 0 ? "below" : layout ?? "above";
            }
            return layout;
        }

        private void AddLeader(JsonObject item)
        {
            var l = a.Leader;
            var points = Points(item, "points", 2);
            var leader = Leader.Create(item.NeedStr("text"), Plane.WorldXY, DimStyle, points.ToArray())
                ?? throw new InvalidOperationException("지시선을 만들지 못했습니다.");
            var k = doc.LayoutSpaceAnnotationScalingEnabled ? 1.0 : S;
            switch (item.Str("end") ?? "arrow")
            {
                case "arrow": break;
                case "dot":
                    leader.LeaderArrowType = DimensionStyle.ArrowType.Dot;
                    leader.LeaderArrowSize = l.Dot * k;
                    break;
                case "none": leader.LeaderArrowType = DimensionStyle.ArrowType.None; break;
                default: throw new ArgumentException("end는 arrow, dot, none 중 하나입니다.");
            }
            if (Math.Abs(l.TextHeight - a.Dimension.TextHeight) > 1e-9) leader.TextHeight = l.TextHeight * k;
            Keep(doc.Objects.AddLeader(leader, Attributes(LayerOf(item, l.Layer))));
        }

        private void AddSectionMark(JsonObject item)
        {
            var m = a.SectionMark;
            Point3d from, to;
            Vector3d view;
            var derived = item.Str("section") is { Length: > 0 };
            if (item.Str("section") is { Length: > 0 } key)
            {
                var other = SectionStore.Find(doc, key);
                if (Math.Abs(other.Plane.ZAxis * frame.Plane.ZAxis) > 0.02)
                    throw new ArgumentException($"'{other.Data.Name}'의 절단면이 이 도면과 직각이 아닙니다. 'from', 'to', 'look'으로 직접 주세요.");
                var corners = other.Corners().Select(c => { var p = toSheet * c; return new Point3d(p.X, p.Y, 0); }).ToList();
                var direction = corners[1] - corners[0];
                if (direction.Length < 1) direction = corners[3] - corners[0];
                direction.Unitize();
                var ordered = corners.OrderBy(c => (c - Point3d.Origin) * direction).ToList();
                from = ordered[0];
                to = ordered[^1];
                var v = toSheet * (other.Center + other.ViewDir * 1000) - toSheet * other.Center;
                view = new Vector3d(v.X, v.Y, 0);
            }
            else
            {
                from = Point(item["from"], "from");
                to = Point(item["to"], "to");
                var look = Point(item["look"], "look") - from;
                var along = to - from;
                along.Unitize();
                view = look - along * (look * along);
            }
            var axis = to - from;
            if (!axis.Unitize() || !view.Unitize()) throw new ArgumentException("자르는 선이나 보는 방향을 정할 수 없습니다.");
            // 도면 내용의 바로 바깥으로 줄인다(단면 사각형은 보통 건물보다 넉넉하다).
            var box = Content;
            var offset = item.Num("offset") ?? m.Offset;
            if (offset < 0) throw new ArgumentException("offset은 0 이상입니다(종이 mm).");
            box.Inflate(Mm(offset));
            double t0 = (from - Point3d.Origin) * axis, t1 = (to - Point3d.Origin) * axis;
            var anchor = from - axis * t0;
            // 다른 단면에서 가져온 선은 양 끝을 내용에서 offset만큼 떨어진 곳에 둔다(단면 사각형의 크기와 상관없이 같은 자리).
            // 직접 준 두 점은 그대로 쓴다.
            if (derived && Rhino.Geometry.Intersect.Intersection.LineBox(new Line(from, to), box, 0, out var hit))
            {
                var a0 = (from + (to - from) * hit.Min - Point3d.Origin) * axis;
                var a1 = (from + (to - from) * hit.Max - Point3d.Origin) * axis;
                t0 = Math.Min(a0, a1);
                t1 = Math.Max(a0, a1);
            }
            var name = item.NeedStr("name");
            var radius = Mm(m.Bubble / 2);
            var layer = LayerOf(item, m.Layer);
            BeginGroup();
            try
            {
                foreach (var (t, outward) in new[] { (t0, -axis), (t1, axis) })
                {
                    var end = anchor + axis * t;
                    var tail = end + outward * Mm(m.Tail);
                    Line(end, tail, layer);
                    var center = tail + outward * radius;
                    Circle(center, radius, layer);
                    Text(name, center, m.TextHeight, TextJustification.MiddleCenter, layer);
                    // 보는 방향을 가리키는 채운 삼각형(원 바깥).
                    var foot = center + view * (radius + Mm(0.4));
                    Fill(new[] { foot + axis * (radius * 0.8), foot - axis * (radius * 0.8), foot + view * Mm(1.8) }, layer);
                }
            }
            finally { EndGroup(); }
        }

        private void AddArrow(JsonObject item)
        {
            var w = a.Arrow;
            var points = Points(item, "points", 2);
            var layer = LayerOf(item, w.Layer);
            var last = points[^1] - points[^2];
            var first = points[1] - points[0];
            if (!last.Unitize() || !first.Unitize()) throw new ArgumentException("이웃한 두 점이 같습니다.");
            var side = new Vector3d(-last.Y, last.X, 0);
            var neck = points[^1] - last * Mm(w.Head);
            BeginGroup();
            try
            {
                var shaft = points.Take(points.Count - 1).Append(neck).ToList();
                shaft[0] = points[0] + first * Mm(w.Dot / 2);
                Polyline(shaft, layer);
                Fill(new[] { points[^1], neck + side * Mm(w.HeadWidth / 2), neck - side * Mm(w.HeadWidth / 2) }, layer);
                Circle(points[0], Mm(w.Dot / 2), layer);
                if (item.Str("text") is { Length: > 0 } text)
                {
                    // 글자는 꼬리 뒤에 놓인다. 거기가 막혀 있으면 text_at으로 자리를 정한다.
                    var at = item["text_at"] is { } node ? Point(node, "text_at") : points[0] - first * Mm(w.Dot / 2 + 1.0 + w.TextHeight / 2);
                    Text(text, at, w.TextHeight, TextJustification.MiddleCenter, layer);
                }
            }
            finally { EndGroup(); }
        }

        private void AddBreak(JsonObject item)
        {
            var b = a.Break;
            var from = Point(item["from"], "from");
            var to = Point(item["to"], "to");
            var along = to - from;
            if (!along.Unitize()) throw new ArgumentException("두 점이 같습니다.");
            var across = new Vector3d(-along.Y, along.X, 0);
            var middle = from + (to - from) * 0.5;
            var size = Mm(b.Size);
            Polyline(new[]
            {
                from - along * Mm(b.Overshoot), middle - along * (size * 0.5), middle - along * (size * 0.17) + across * (size * 0.6),
                middle + along * (size * 0.17) - across * (size * 0.6), middle + along * (size * 0.5), to + along * Mm(b.Overshoot),
            }, LayerOf(item, b.Layer));
        }

        private void AddNorth(JsonObject item)
        {
            var n = a.North;
            var area = Place.Paper.DrawingArea;
            var center = item["at"] is { } node ? Point(node, "at") : Place.At(area[0] + 6 + n.Size / 2, area[3] - 10 - n.Size / 2);
            // 북쪽 = 모델의 +Y. 이 도면에서 그 방향이 보이지 않으면(입면·단면) 놓지 않는다.
            var projected = toSheet * new Point3d(0, 1000, 0) - toSheet * Point3d.Origin;
            var north = new Vector3d(projected.X, projected.Y, 0);
            if (north.Length < 500) throw new ArgumentException("이 도면에서는 북쪽(모델 +Y)이 보이지 않습니다. 평면 도면에만 놓으세요.");
            north.Unitize();
            var east = new Vector3d(north.Y, -north.X, 0);
            var radius = Mm(n.Size / 2);
            var layer = LayerOf(item, n.Layer);
            BeginGroup();
            try
            {
                Circle(center, radius, layer);
                Fill(new[] { center + north * radius, center - north * (radius * 0.6) + east * (radius * 0.45), center - north * (radius * 0.25), center - north * (radius * 0.6) - east * (radius * 0.45) }, layer);
                Text("N", center + north * (radius + Mm(1.2 + n.TextHeight / 2)), n.TextHeight, TextJustification.MiddleCenter, layer);
            }
            finally { EndGroup(); }
        }

        private static string Plain(string text) => new(text.Where(char.IsLetterOrDigit).ToArray());

        /// <summary>호: 중심, 시작점, 끝 방향. 시작점에서 끝 방향까지 짧은 쪽으로 돈다(문 열림 등).</summary>
        private void AddArc(JsonObject item)
        {
            var layer = item.Str("layer") is { Length: > 0 } name ? name : throw new ArgumentException("arc에는 'layer'(J 레이어 이름)가 필요합니다.");
            var center = Point(item["center"], "center");
            var from = Point(item["from"], "from");
            var to = Point(item["to"], "to");
            var radius = center.DistanceTo(from);
            var toward = to - center;
            if (radius < 1e-6 || !toward.Unitize()) throw new ArgumentException("center, from, to가 서로 달라야 합니다.");
            var start = from - center;
            var angle = Vector3d.VectorAngle(start, toward, Plane.WorldXY);   // 반시계 0..2π
            if (angle < 1e-9 || Math.Abs(angle - Math.PI) < 1e-6) throw new ArgumentException("from과 to의 방향이 같거나 정반대입니다. 반 바퀴 이상은 호 둘로 나눠 보내세요.");
            var end = center + toward * radius;
            // 가운데 점을 지나는 호: 짧은 쪽
            var sweep = angle > Math.PI ? angle - 2 * Math.PI : angle;
            var middle = start;
            middle.Rotate(sweep / 2, Vector3d.ZAxis);
            Keep(doc.Objects.AddArc(new Arc(from, center + middle, end), Attributes(layer)));
        }

        private void AddPolyline(JsonObject item)
        {
            var layer = item.Str("layer") is { Length: > 0 } name ? name : throw new ArgumentException("polyline에는 'layer'(J 레이어 이름)가 필요합니다.");
            var points = Points(item, "points", 2);
            var closed = item.Bool("closed") ?? false;
            if (item.Bool("fill") == true)
            {
                if (points.Count < 3) throw new ArgumentException("채우려면 점이 3개 이상 있어야 합니다.");
                Fill(points, layer);
                return;
            }
            if (closed) points.Add(points[0]);
            Polyline(points, layer);
        }
    }
}
