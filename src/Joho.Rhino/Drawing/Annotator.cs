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
            if (obj.Attributes.GetUserString(JohoKeys.Part) is JohoKeys.PartTitle or JohoKeys.PartTitleMark) continue;
            var layer = doc.Layers[obj.Attributes.LayerIndex].Name;
            // 표제란에 적힌 값(도면명, 축척 …)도 도곽의 것이다.
            if (layer.Equals(paper.FieldLayer, StringComparison.OrdinalIgnoreCase)) continue;
            var bounds = obj.Geometry.GetBoundingBox(false);
            all.Union(bounds);
            if (!backdrop.Contains(layer)) box.Union(bounds);
        }
        return box.IsValid ? box : all;
    }

    /// <summary>바깥에 놓는 주기(치수의 단, 축선 기호, 레벨)가 비켜 서는 상자: 그려진 내용의 범위. 그려진 것이 없으면 단면 사각형.</summary>
    public static BoundingBox Content(RhinoDoc doc, SectionFrame frame, SheetPlace place)
    {
        var content = ContentBounds(doc, frame.Data.Id, JohoDoc.GetStandard(doc), place.Paper);
        if (content.IsValid) return content;
        var corner = DrawingWriter.ToSheet(frame, place) * Point3d.Origin;
        return new BoundingBox(corner, corner + new Vector3d(frame.Width, frame.Height, 0));
    }

    /// <summary>
    /// 그 쪽 tier단의 치수선 자리(top·bottom은 Y, left·right는 X).
    /// 종이의 띠가 있는 쪽(banded)은 도면 칸의 끝에서 잰 고정된 자리, 아니면 상자(content)의 끝에서 바깥으로 센다.
    /// </summary>
    public static double DimLine(SheetPlace place, DimensionDef d, BoundingBox content, string side, int tier, bool banded)
    {
        if (banded) return place.FromFrame(side, place.Paper.Band.DimOf(side, tier, d.TierSpacing));
        var offset = (d.FirstOffset + (tier - 1) * d.TierSpacing) * place.Scale;
        return side switch
        {
            "top" => content.Max.Y + offset,
            "bottom" => content.Min.Y - offset,
            "left" => content.Min.X - offset,
            _ => content.Max.X + offset,
        };
    }

    /// <summary>
    /// 도면 위의 점이 놓인 치수 자리: 그 쪽(top, bottom, left, right), 가장 가까운 단, 그 단의 치수선 자리(top·bottom은 Y, left·right는 X).
    /// 종이의 띠 안이면 그 띠의 단, 띠가 없는 쪽에서 내용 바깥이면 내용에서 센 단. 그 밖이면 null.
    /// 사람이 찍은 자리를 MCP의 side·tier와 같은 자리로 맞추는 데 쓴다.
    /// </summary>
    public static (string Side, int Tier, double Line)? BandAt(RhinoDoc doc, SectionFrame frame, SheetPlace place, Point3d point)
    {
        var d = JohoDoc.GetStandard(doc).Annotation.Dimension;
        var band = place.Paper.Band;
        // 띠: 도면 칸의 끝에서 안쪽 끝까지. 두 띠가 겹치는 모퉁이에서는 더 깊이 들어간 쪽.
        (string Side, double Depth)? inBand = null;
        foreach (var side in band.Sides)
        {
            var edge = place.FromFrame(side, 0);
            var depth = (side switch { "top" => edge - point.Y, "bottom" => point.Y - edge, "left" => point.X - edge, _ => edge - point.X }) / place.Scale;
            if (depth < band.InnerOf(side) && (inBand is null || depth < inBand.Value.Depth)) inBand = (side, depth);
        }
        if (inBand is { } hit)
        {
            var nearest = Enumerable.Range(1, band.Dims.Length).OrderBy(i => Math.Abs(band.DimOf(hit.Side, i, d.TierSpacing) - hit.Depth)).First();
            return (hit.Side, nearest, DimLine(place, d, BoundingBox.Empty, hit.Side, nearest, true));
        }
        var box = Content(doc, frame, place);
        var far = 0.0;
        string? outside = null;
        foreach (var (side, amount) in new[] { ("top", point.Y - box.Max.Y), ("bottom", box.Min.Y - point.Y), ("left", box.Min.X - point.X), ("right", point.X - box.Max.X) })
            if (!band.Has(side) && amount > far) (outside, far) = (side, amount);
        if (outside is null) return null;
        var tier = (int)Math.Round((far / place.Scale - d.FirstOffset) / d.TierSpacing, MidpointRounding.AwayFromZero) + 1;
        tier = Math.Clamp(tier, 1, Math.Max(d.Tiers, 1));
        return (outside, tier, DimLine(place, d, box, outside, tier, false));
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
    /// <param name="check">놓은 것을 바로 검사해 경고에 담는가. 여러 묶음을 이어 놓고 끝에 한 번 Check를 부르는 쪽은 끈다.</param>
    public static AnnotateResult Apply(RhinoDoc doc, SectionFrame frame, string? set, bool replace, IReadOnlyList<JsonObject> items, JsonNode? around = null, bool check = true)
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
            context.ClearNumbers();
            if (check) context.Check();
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

    /// <summary>
    /// 이 도면의 주기 전부를 지금 놓인 대로 검사한다(도면 칸 밖, 치수 숫자, 글자 겹침). 아무것도 바꾸지 않는다.
    /// 주기를 놓을 때의 경고는 그때 놓은 것만 본다. 도면을 다시 만든 뒤와 내보낼 때는 이것으로 지금의 상태를 알린다.
    /// </summary>
    public static List<string> Check(RhinoDoc doc, SectionFrame frame)
    {
        if (!DrawingService.HasDrawing(frame)) return new List<string>();
        var context = new Context(doc, frame, Tag(frame.Data.Id, DefaultSet), null);
        context.Created.AddRange(Objects(doc, frame.Data.Id).Select(o => o.Id));
        if (context.Created.Count > 0) context.Check();
        return context.Warnings;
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
    public static DimensionStyle EnsureDimStyle(RhinoDoc doc, Standard std, int scale, string? extension = null, bool band = false)
    {
        var a = std.Annotation;
        // 띠의 치수(축선 치수)는 보조선이 띠의 안쪽 끝에서 치수선까지 가고(long), 글자가 크다.
        var standard = band ? "long" : a.Dimension.Extension == "long" ? "long" : "short";
        var mode = extension ?? standard;
        var name = $"JOHO 1:{scale}" + (band ? " 축선" : "") + (mode == standard ? "" : mode == "long" ? " 긴 보조선" : " 짧은 보조선");
        // 글자와 같은 규칙(DrawingWriter.MakeText): 레이아웃 주석 축척이 켜져 있으면 종이 크기 + 축척, 꺼져 있으면 축척배로 키운 크기.
        var scaled = doc.LayoutSpaceAnnotationScalingEnabled;
        var k = scaled ? 1.0 : scale;
        var font = DrawingLayers.TitleFont(std, std.DefaultPaper);
        void Fill(DimensionStyle style)
        {
            style.Name = name;
            if (font is not null) style.Font = font;
            style.DimensionScale = scaled ? scale : 1.0;
            style.TextHeight = (band ? a.Dimension.BandTextHeight : a.Dimension.TextHeight) * k;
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
            aroundGiven = around is not null;
            if (around is JsonArray { Count: 2 } corners)
                content = new BoundingBox(new[] { Point(corners[0], "around[0]"), Point(corners[1], "around[1]") });
            else if (around is not null) throw new ArgumentException("'around'는 두 점 [p, p]입니다.");
            else content = Content(doc, frame, Place);
            Content = content;
        }

        private double Mm(double paper) => paper * S;

        private readonly bool aroundGiven;
        /// <summary>그 쪽에 종이의 띠가 있는가. around로 상자를 준 묶음은 그 상자의 둘레에 놓으므로 종이의 띠를 쓰지 않는다.</summary>
        private bool Banded(string side) => !aroundGiven && Place.Paper.Band.Has(side);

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
        /// <summary>Created에 든 것을 검사해 Warnings에 담는다.</summary>
        public void Check()
        {
            CheckInsideArea();
            CheckDimensionText(frame.Data.Id);
            CheckTextOverlap(frame.Data.Id);
        }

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
                // 빈 도면에는 모델이 놓인 자리가 없다. 짐작해서 놓지 않는다.
                if (frame.Blank) throw new ArgumentException($"'{what}': {SectionStore.NoPlane}. 점은 종이 위 mm [x, y]로 주세요.");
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
            Fill(new PolylineCurve(points), layer);
        }

        private void Fill(Curve closed, string layer)
        {
            var hatches = Hatch.Create(closed, solid, 0, 1, doc.ModelAbsoluteTolerance);
            if (hatches is null || hatches.Length == 0) throw new InvalidOperationException("채움을 만들지 못했습니다.");
            foreach (var hatch in hatches) Keep(doc.Objects.AddHatch(hatch, Attributes(layer)));
        }

        /// <summary>이 글자가 차지하는 폭(모델 길이).</summary>
        private double TextWidth(string value, double paperHeight)
        {
            var text = DrawingWriter.MakeText(doc, value, Point3d.Origin, paperHeight, Place.Scale, TextJustification.BottomLeft, font);
            // 문서에 넣기 전의 글자는 주석 축척이 곱해지지 않은 크기로 잰다.
            var box = text.GetBoundingBox(true);
            return box.IsValid ? (box.Max.X - box.Min.X) * text.DimensionScale : 0;
        }

        // ---- 기호

        /// <summary>
        /// 기호 모음의 기호 하나를 놓는다. x와 y는 기호의 +X와 +Y가 도면에서 향하는 방향(단위 벡터. 뒤집힌 짝도 된다).
        /// 글자는 돌지 않고 자리만 따라간다. 기호가 뒤집히면 글자의 맞춤도 따라 뒤집힌다(왼쪽 ↔ 오른쪽, 아래 ↔ 위).
        /// </summary>
        private void Symbol(string name, Point3d origin, Vector3d x, Vector3d y, IReadOnlyDictionary<string, string>? texts = null, string? layer = null)
        {
            var def = a.FindSymbol(name);
            var slots = def.Slots().ToList();
            if (texts is not null)
                foreach (var key in texts.Keys)
                    if (!slots.Contains(key))
                        throw new ArgumentException($"기호 '{name}'에 '{key}' 칸이 없습니다. 이 기호의 글자 칸: {(slots.Count > 0 ? string.Join(", ", slots) : "없음")}");
            Point3d At(double px, double py, bool still) =>
                still ? origin + new Vector3d(Mm(px), Mm(py), 0) : origin + x * Mm(px) + y * Mm(py);
            string? Value(string slot)
            {
                if (texts is not null && texts.TryGetValue(slot, out var given)) return given.Trim().Length > 0 ? given.Trim() : null;
                var fallback = def.Parts.FirstOrDefault(p => p.Text == slot)?.Value;
                // 축척 없는 장(빈 도면)에서는 "1/{scale}" 자리에 NONE을 적는다.
                if (frame.Blank && frame.Data.NoScale) fallback = fallback?.Replace("1/{scale}", PaperFit.NoScaleText);
                return fallback?.Replace("{scale}", Place.Scale.ToString(System.Globalization.CultureInfo.InvariantCulture)).Replace("{paper}", PaperDef.DefaultId);
            }
            Curve ArcOf(double[] v, bool still)
            {
                double a0 = v[3] * Math.PI / 180, a1 = v[4] * Math.PI / 180, am = (a0 + a1) / 2;
                Point3d On(double angle) => At(v[0] + v[2] * Math.Cos(angle), v[1] + v[2] * Math.Sin(angle), still);
                return new ArcCurve(new Arc(On(a0), On(am), On(a1)));
            }
            var own = group < 0;
            if (own) BeginGroup();
            try
            {
                foreach (var part in def.Parts)
                {
                    var on = layer ?? part.Layer ?? def.Layer;
                    var still = part.Fixed == true;
                    switch (part.Kind)
                    {
                        case "line":
                            Polyline(part.Line!.Select(p => At(p[0], p[1], still)), on);
                            break;
                        case "circle":
                            Circle(At(part.Circle![0], part.Circle[1], still), Mm(part.Circle[2]), on);
                            break;
                        case "arc":
                            Keep(doc.Objects.AddCurve(ArcOf(part.Arc!, still), Attributes(on)));
                            break;
                        case "pie":
                        {
                            var arc = ArcOf(part.Pie!, still);
                            var center = At(part.Pie![0], part.Pie[1], still);
                            var closed = new PolyCurve();
                            closed.Append(new LineCurve(center, arc.PointAtStart));
                            closed.Append(arc);
                            closed.Append(new LineCurve(arc.PointAtEnd, center));
                            Fill(closed, on);
                            break;
                        }
                        case "fill":
                        {
                            var points = part.Fill!.Select(p => At(p[0], p[1], still)).ToList();
                            if (part.Minus is not { } hole) { Fill(points, on); break; }
                            points.Add(points[0]);
                            var cut = new ArcCurve(new Circle(new Plane(At(hole[0], hole[1], still), Vector3d.ZAxis), Mm(hole[2])));
                            var left = Curve.CreateBooleanDifference(new PolylineCurve(points), cut, doc.ModelAbsoluteTolerance);
                            if (left is null || left.Length == 0) throw new InvalidOperationException($"기호 '{name}'의 채움을 만들지 못했습니다.");
                            foreach (var piece in left) Fill(piece, on);
                            break;
                        }
                        case "text":
                        {
                            if (Value(part.Text!) is not { } value) break;
                            // 글자가 뻗는 쪽이 도면에서 반대가 되면 맞춤을 뒤집는다.
                            var align = part.Align ?? "center";
                            var anchor = part.Anchor ?? "middle";
                            if (anchor == "side")
                            {
                                // 선 옆의 글자: 기호의 +Y가 도면에서 향하는 쪽으로 놓는다. 기호를 돌려도 선에 겹치지 않는다.
                                align = y.X > 0.38 ? "left" : y.X < -0.38 ? "right" : "center";
                                anchor = y.Y > 0.38 ? "bottom" : y.Y < -0.38 ? "top" : "middle";
                            }
                            else
                            {
                                if (!still && x.X < -0.5) align = align == "left" ? "right" : align == "right" ? "left" : align;
                                if (!still && y.Y < -0.5) anchor = anchor == "bottom" ? "top" : anchor == "top" ? "bottom" : anchor;
                            }
                            var justification = (anchor, align) switch
                            {
                                ("bottom", "left") => TextJustification.BottomLeft, ("bottom", "right") => TextJustification.BottomRight, ("bottom", _) => TextJustification.BottomCenter,
                                ("top", "left") => TextJustification.TopLeft, ("top", "right") => TextJustification.TopRight, ("top", _) => TextJustification.TopCenter,
                                (_, "left") => TextJustification.MiddleLeft, (_, "right") => TextJustification.MiddleRight, _ => TextJustification.MiddleCenter,
                            };
                            Text(value, At(part.At![0], part.At[1], still), part.Height!.Value, justification, on);
                            break;
                        }
                        case "frame":
                        {
                            // 글자 폭에 맞춘 상자. 칸이 비었으면 그리지 않는다.
                            var slot = def.Parts.First(p => p.Text == part.Frame);
                            if (Value(part.Frame!) is not { } value) break;
                            var half = TextWidth(value, slot.Height!.Value) / 2 + Mm(part.Pad ?? 0);
                            var tall = Mm(part.Height!.Value / 2);
                            var c = At(part.At![0], part.At[1], true);
                            Polyline(new[]
                            {
                                new Point3d(c.X - half, c.Y - tall, 0), new Point3d(c.X + half, c.Y - tall, 0), new Point3d(c.X + half, c.Y + tall, 0),
                                new Point3d(c.X - half, c.Y + tall, 0), new Point3d(c.X - half, c.Y - tall, 0),
                            }, on);
                            break;
                        }
                        case "under":
                        {
                            var from = At(part.At![0], part.At[1], true);
                            var end = from.X;
                            foreach (var slot in def.Parts.Where(p => p.Text is not null && part.Under!.Contains(p.Text)))
                                if (Value(slot.Text!) is { } value)
                                    end = Math.Max(end, origin.X + Mm(slot.At![0]) + TextWidth(value, slot.Height!.Value));
                            Line(from, new Point3d(end + Mm(part.Pad ?? 0), from.Y, 0), on);
                            break;
                        }
                    }
                }
            }
            finally { if (own) EndGroup(); }
        }

        private void AddSymbol(JsonObject item)
        {
            var name = item.NeedStr("name");
            var at = Point(item["at"], "at");
            var x = Vector3d.XAxis;
            if (item["toward"] is { } target)
            {
                if (item["angle"] is not null) throw new ArgumentException("angle과 toward 가운데 하나만 주세요.");
                x = Point(target, "toward") - at;
                if (!x.Unitize()) throw new ArgumentException("'at'과 'toward'가 같은 점입니다.");
            }
            else if (item.Num("angle") is { } angle) x.Rotate(angle * Math.PI / 180, Vector3d.ZAxis);
            var y = new Vector3d(-x.Y, x.X, 0);
            if (item.Bool("mirror") == true) y = -y;
            Dictionary<string, string>? texts = null;
            if (item["texts"] is JsonObject given)
            {
                texts = new Dictionary<string, string>();
                foreach (var (key, value) in given)
                    texts[key] = value is JsonValue v && v.TryGetValue<string>(out var text) ? text : value?.ToString() ?? "";
            }
            else if (item["texts"] is not null) throw new ArgumentException("texts는 {칸 이름: 글자}입니다.");
            Symbol(name, at, x, y, texts, item.Str("layer") is { Length: > 0 } layer ? layer : null);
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
                case "level_mark": AddLevelMark(item); break;
                case "detail_mark": AddDetailMark(item); break;
                case "notes": AddNotes(item); break;
                case "table": AddTable(item); break;
                case "revision": AddRevision(item); break;
                case "leader": AddLeader(item); break;
                case "section_mark": AddSectionMark(item); break;
                case "arrow": AddArrow(item); break;
                case "break": AddBreak(item); break;
                case "north": AddNorth(item); break;
                case "polyline": AddPolyline(item); break;
                case "arc": AddArc(item); break;
                case "symbol": AddSymbol(item); break;
                default:
                    throw new ArgumentException("type은 text, dimension, grid, level, level_mark, leader, notes, table, section_mark, detail_mark, revision, arrow, break, north, symbol, polyline, arc 중 하나여야 합니다.");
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
                    direction = FreeDirection(item, points);
                    break;
                default: throw new ArgumentException($"side '{side}' (top, bottom, left, right)");
            }
            var banded = side is not null && Banded(side);
            // 띠의 단에는 놓는 것이 정해져 있다: 기준(축선, 레벨) 사이의 치수는 RefTier단(2), 전체 치수는 마지막 단(3), 그 안쪽은 세부.
            // 점을 모두 기준의 이름으로 주고 단을 주지 않으면 기준 사이의 단에 놓는다. 단을 주면 그대로 따른다.
            var named = item["points"] is JsonArray all && all.Count > 0 && all.All(p => p is JsonValue v && v.TryGetValue<string>(out _));
            var tier = item.Int("tier") ?? (banded && named ? Place.Paper.Band.RefTier : 1);
            if (tier < 1) throw new ArgumentException("tier는 1 이상입니다(1이 도면에 가장 가깝다).");
            // 바깥 치수의 자리는 정해진 단까지다. 넘으면 축선 기호의 자리와 겹친다(막지는 않는다).
            var tiers = banded ? Place.Paper.Band.Dims.Length : d.Tiers;
            // 전체 치수: 띠에서는 언제나 마지막 단(구간 치수가 이미 거기 있으면 그 바깥), 띠가 없는 쪽에서는 한 단 바깥.
            var overallTier = banded ? Math.Max(tiers, tier + 1) : tier + 1;
            if (side is not null && (item.Bool("overall") == true ? overallTier : tier) > tiers)
                Warnings.Add($"치수가 {tiers}단을 넘었습니다({side} {tier}단{(item.Bool("overall") == true ? " + 전체" : "")}). 그 바깥은 축선 기호와 레벨의 자리입니다. 단을 줄이거나 도면 안에 through로 놓으세요.");
            double LineAt(int t) => DimLine(Place, d, Content, side!, t, banded);
            var normal = new Vector3d(-direction.Y, direction.X, 0);
            var linePoint = side switch
            {
                "top" or "bottom" => new Point3d(points[0].X, LineAt(tier), 0),
                "left" or "right" => new Point3d(LineAt(tier), points[0].Y, 0),
                _ => through!.Value,
            };
            // 보조선이 시작하는 선. 띠의 치수는 띠의 안쪽 끝(보조선이 정확히 거기서 시작하도록 잰 점은 떨어지는 거리만큼 안쪽),
            // 띠 밖의 바깥 치수는 내용의 가장자리, through로 준 치수는 치수선.
            var inner = banded ? Place.FromFrame(side!, Place.Paper.Band.InnerOf(side!) + d.ExtensionOffset) : 0;
            var edge = side switch
            {
                "top" => new Point3d(0, banded ? inner : Content.Max.Y, 0),
                "bottom" => new Point3d(0, banded ? inner : Content.Min.Y, 0),
                "left" => new Point3d(banded ? inner : Content.Min.X, 0, 0),
                "right" => new Point3d(banded ? inner : Content.Max.X, 0, 0),
                _ => linePoint,
            };
            // 띠의 치수는 보조선이 띠 안에만 있다: 잰 점을 모두 띠의 안쪽 끝으로 옮긴다(잰 값은 그대로다).
            if (banded)
                for (var i = 0; i < points.Count; i++)
                    points[i] = direction.X != 0 ? new Point3d(points[i].X, edge.Y, 0) : new Point3d(edge.X, points[i].Y, 0);
            // 이름으로 준 점은 그 기준선 위 어디에서 재도 값이 같다: 보조선이 도면을 가로지르지 않도록 그 선까지 기준선을 따라 옮긴다.
            if (item["points"] is JsonArray raw)
            {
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
            // 값을 준 구간의 숫자는 구간의 가운데에서 그만큼 옮긴 자리에 고정된다(0이면 가운데). null이거나 주지 않은 구간은 아래의 규칙대로 놓인다.
            var shifts = new List<double?>();
            if (item["shift"] is JsonArray array)
                foreach (var value in array)
                    shifts.Add(value is null ? null : value is JsonValue v && v.TryGetValue<double>(out var mm) ? mm : throw new ArgumentException("shift는 숫자 목록입니다(구간마다 종이 mm, 그대로 둘 구간은 null)."));
            else if (item["shift"] is not null) throw new ArgumentException("shift는 숫자 목록입니다(구간마다 종이 mm).");
            var overall = item.Bool("overall") == true && chain.Count > 2;
            var segments = chain.Count - 1 + (overall ? 1 : 0);
            if (shifts.Count > segments) throw new ArgumentException($"shift가 {shifts.Count}개인데 치수는 {segments}개입니다(구간 {chain.Count - 1}개{(overall ? " + 전체 1개" : "")}).");
            // 보조선: 표준의 기본 방식을 쓰거나, 이 치수만 short / long으로 정한다.
            var extension = item.Str("extension");
            if (extension is not (null or "short" or "long")) throw new ArgumentException("extension은 short 또는 long입니다.");
            var style = banded ? EnsureDimStyle(doc, std, Place.Scale, extension, band: true) : extension is null ? DimStyle : EnsureDimStyle(doc, std, Place.Scale, extension);
            // 숫자의 자리(표기의 규칙): 제 구간의 가운데에 놓는다(구간보다 넓어도). 이웃한 숫자와 닿으면 닿지 않을 만큼만 치수선을 따라 서로 밀어 낸다.
            // shift를 준 구간은 준 자리에 고정되고 밀어 내기에서 빠진다(그 양옆은 따로 본다).
            // 축선이 지나는 숫자는 요청의 항목을 다 놓은 뒤에 비킨다(ClearNumbers): 축선이 치수보다 뒤에 놓일 수 있다.
            // 숫자의 폭은 글자로 미리 잰다: Rhino는 화면에 한 번 그린 뒤에야 치수 글자의 크기를 알려 준다.
            var moves = new double[chain.Count - 1];
            var numberHeight = banded ? d.BandTextHeight : d.TextHeight;
            bool Fixed(int index) => index < shifts.Count && shifts[index] is not null;
            for (int start = 0, i = 0; i <= moves.Length; i++)
            {
                if (i < moves.Length && !Fixed(i)) continue;
                if (i - start > 1)
                {
                    var centers = Enumerable.Range(start, i - start).Select(k => (Along(chain[k]) + Along(chain[k + 1])) / 2).ToList();
                    var widths = Enumerable.Range(start, i - start).Select(k => TextWidth(d.Format(Along(chain[k + 1]) - Along(chain[k])), numberHeight)).ToList();
                    var placed = NumberSpread.Place(centers, widths, Mm(d.NumberGap));
                    for (var k = 0; k < placed.Length; k++) moves[start + k] = placed[k] - centers[k];
                }
                start = i + 1;
            }
            void One(Point3d from, Point3d to, Point3d at, int index, double move)
            {
                // Rhino의 회전은 부호가 반대다(시계 방향이 +): 잰 방향이 direction이 되려면 -angle을 준다. 가로(0°)와 세로(90°)에서는 드러나지 않는다.
                var dimension = LinearDimension.Create(AnnotationType.Rotated, style, Plane.WorldXY, Vector3d.XAxis, from, to, at, Math.Abs(direction.X) <= 1e-9 ? angle : -angle)
                    ?? throw new InvalidOperationException("치수를 만들지 못했습니다.");
                var length = Along(to) - Along(from);
                // 1,000 단위 쉼표는 Rhino 치수 스타일에 없다. 글자를 직접 적는다(잰 값 그대로).
                if (d.Thousands && length >= 999.5) dimension.PlainText = d.Format(length);
                if (Fixed(index)) move = Mm(shifts[index]!.Value);
                // 숫자의 자리는 언제나 JOHO가 정한다. Rhino에 맡기면 좁은 구간의 숫자를 옆으로 밀어 놓는다.
                var position = dimension.TextPosition;
                dimension.UseDefaultTextPoint = false;
                // 치수의 평면은 잰 방향과 반대로 놓일 수 있다(세로 치수). +가 뒤 점 쪽이 되게 맞춘다.
                var sign = dimension.Plane.XAxis * direction >= 0 ? 1.0 : -1.0;
                dimension.TextPosition = new Point2d(position.X + sign * move, position.Y);
                var attributes = Attributes(LayerOf(item, banded ? d.BandLayer : d.Layer));
                if (Fixed(index)) attributes.SetUserString(JohoKeys.AnnotationPinned, "1");
                Keep(doc.Objects.AddLinearDimension(dimension, attributes));
            }
            for (var i = 1; i < chain.Count; i++) One(chain[i - 1], chain[i], linePoint, i - 1, moves[i - 1]);
            if (overall)
            {
                // 전체 치수의 단(overallTier). through로 준 치수는 한 단만큼 바깥 = 잰 점들에서 치수선 쪽.
                var outward = (linePoint - chain[0]) * normal >= 0 ? normal : -normal;
                var next = side switch
                {
                    "top" or "bottom" => new Point3d(linePoint.X, LineAt(overallTier), 0),
                    "left" or "right" => new Point3d(LineAt(overallTier), linePoint.Y, 0),
                    _ => linePoint + outward * Mm(d.TierSpacing),
                };
                One(chain[0], chain[^1], next, chain.Count - 1, 0);
            }
        }

        /// <summary>
        /// through로 놓는 치수가 재는 방향. 어느 각도든 된다.
        /// direction: x, y(종이의 가로, 세로) 또는 두 점 [p, q](그 선을 따라). across: 두 점 [p, q]나 축선·레벨의 이름(그 선에 직각으로).
        /// 둘 다 없으면 첫 점에서 끝 점 방향. 방향은 종이에서 오른쪽(세로면 위쪽)을 보게 맞춘다: 구간의 순서와 shift의 +가 종이에서 본 방향이 된다.
        /// </summary>
        private Vector3d FreeDirection(JsonObject item, List<Point3d> points)
        {
            const string help = "direction은 x(도면 가로), y(도면 세로) 또는 두 점 [p, q](그 선을 따라 잰다)입니다. across는 두 점 [p, q]나 축선·레벨의 이름입니다(그 선에 직각으로 잰다). 둘 다 없으면 첫 점에서 끝 점 방향입니다.";
            JsonNode? along = item["direction"], across = item["across"];
            if (along is not null && across is not null) throw new ArgumentException("direction과 across는 하나만 줍니다. " + help);
            Vector3d Pair(JsonNode node, string what)
            {
                if (node is not JsonArray { Count: 2 } pair || pair.Any(p => p is not JsonArray && !(p is JsonValue v && v.TryGetValue<string>(out _))))
                    throw new ArgumentException($"'{what}'의 두 점을 [p, q]로 주세요. " + help);
                Point3d p = Point(pair[0], what), q = Point(pair[1], what);
                return new Vector3d(q.X - p.X, q.Y - p.Y, 0);
            }
            Vector3d v;
            if (across is JsonValue lineName && lineName.TryGetValue<string>(out var name))
            {
                var model = RefStore.LineOf(doc, frame, name);
                Point3d from = toSheet * model.From, to = toSheet * model.To;
                v = new Vector3d(from.Y - to.Y, to.X - from.X, 0);
            }
            else if (across is not null)
            {
                var line = Pair(across, "across");
                v = new Vector3d(-line.Y, line.X, 0);
            }
            else if (along is JsonValue word && word.TryGetValue<string>(out var axis))
                v = axis switch { "x" => Vector3d.XAxis, "y" => Vector3d.YAxis, _ => throw new ArgumentException(help) };
            else if (along is not null) v = Pair(along, "direction");
            else v = points[^1] - points[0];
            v.Z = 0;
            if (!v.Unitize()) throw new ArgumentException(along is null && across is null ? "첫 점과 끝 점이 같습니다." : "방향을 정하는 두 점이 같습니다.");
            if (v.X < -1e-9 || (Math.Abs(v.X) <= 1e-9 && v.Y < 0)) v = -v;
            return v;
        }

        /// <summary>치수 숫자의 폭(모델 단위).</summary>
        private double TextWidth(LinearDimension dimension)
        {
            if (!dimension.GetTextRectangle(out var corners) || corners is not { Length: >= 2 }) return 0;
            // 그 치수 자신의 스타일로 잰다(검사만 할 때 스타일을 만들거나 고치지 않는다).
            return corners[0].DistanceTo(corners[1]) * (doc.DimStyles.FindId(dimension.DimensionStyleId) ?? DimStyle).DimensionScale;
        }

        /// <summary>축선으로 그려진 선(기호의 원도)과 치수를 이 도면의 주기에서 모은다.</summary>
        private (List<(Guid Id, Curve Curve)> Grids, List<(RhinoObject Object, LinearDimension Dim)> Dims) GridsAndDimensions(string sectionId)
        {
            var grids = new List<(Guid, Curve)>();
            var dims = new List<(RhinoObject, LinearDimension)>();
            // 축선과, 띠에서 축선을 기호까지 잇는 선(기호의 레이어).
            var gridLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { a.Grid.LineLayer, a.FindSymbol(a.Grid.Symbol).Layer };
            foreach (var obj in Objects(doc, sectionId))
            {
                if (obj.Geometry is LinearDimension dim) dims.Add((obj, dim));
                else if (obj.Geometry is Curve curve && gridLayers.Contains(doc.Layers[obj.Attributes.LayerIndex].Name)) grids.Add((obj.Id, curve));
            }
            return (grids, dims);
        }

        /// <summary>
        /// 치수 숫자가 놓인 곳. 숫자는 치수선의 한쪽에만 있다(가로 치수는 위, 세로 치수는 왼쪽: 글자가 바로 읽히는 방향에서 선의 위).
        /// Along은 글자가 읽히는 방향(왼쪽에서 오른쪽, 세로면 아래에서 위), Low와 High는 Center(치수선 위)에서 Up 쪽으로 잰 글자의 아래와 위.
        /// </summary>
        private (Point3d Center, Vector3d Along, Vector3d Up, double Low, double High) NumberSpot(RhinoObject obj, LinearDimension dim)
        {
            var d = a.Dimension;
            var along = dim.Plane.XAxis;
            if (along.X < -1e-6 || (Math.Abs(along.X) <= 1e-6 && along.Y < 0)) along = -along;
            return (dim.Plane.PointAt(dim.TextPosition.X, dim.TextPosition.Y), along, new Vector3d(-along.Y, along.X, 0),
                Mm(0.2), Mm(d.TextGap + (OnBand(obj) ? d.BandTextHeight : d.TextHeight)));
        }

        private bool OnBand(RhinoObject obj) => doc.Layers[obj.Attributes.LayerIndex].Name.Equals(a.Dimension.BandLayer, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// 축선이 지나는 치수 숫자를 치수선을 따라 옆으로 비킨다(NumberSpread.Clear). shift로 자리를 준 숫자는 건드리지 않는다.
        /// 이번에 놓은 치수를 보고, 이번에 축선을 놓았으면 이미 있던 치수도 본다(축선은 치수보다 나중에 놓이거나 옮겨질 수 있다).
        /// 치수선과 나란한 쪽(45도 안쪽)으로 지나는 축선은 옆으로 옮겨서 벗어날 수 없으므로 두고, 검사가 알린다.
        /// </summary>
        public void ClearNumbers()
        {
            var d = a.Dimension;
            var (grids, dims) = GridsAndDimensions(frame.Data.Id);
            if (grids.Count == 0 || dims.Count == 0) return;
            var created = Created.ToHashSet();
            var newGrid = grids.Any(g => created.Contains(g.Id));
            // 한 치수(항목)의 한 치수선에 있는 숫자들이 한 줄이다. 전체 치수는 다른 줄이다.
            var rows = dims.Where(x => newGrid || created.Contains(x.Object.Id))
                .Select(x => (x.Object, x.Dim, Spot: NumberSpot(x.Object, x.Dim)))
                .GroupBy(x => (x.Object.Attributes.GetUserString(JohoKeys.Annotation), x.Object.Attributes.GetUserString(JohoKeys.AnnotationItem),
                    Math.Round((x.Spot.Center - Point3d.Origin) * x.Spot.Up / Mm(1))));
            foreach (var group in rows)
            {
                var (_, along, up, low, high) = group.First().Spot;
                double Along(Point3d p) => (p - Point3d.Origin) * along;
                var row = group.OrderBy(x => Along(x.Spot.Center)).ToList();
                var level = (row[0].Spot.Center - Point3d.Origin) * up;
                var crossing = new List<(double From, double To)>();
                foreach (var (_, curve) in grids)
                {
                    Point3d from = curve.PointAtStart, to = curve.PointAtEnd;
                    double x0 = Along(from), y0 = (from - Point3d.Origin) * up - level, x1 = Along(to), y1 = (to - Point3d.Origin) * up - level;
                    if (!curve.IsLinear() || Math.Abs(y1 - y0) < Math.Abs(x1 - x0)) continue;
                    if (Math.Max(y0, y1) <= low || Math.Min(y0, y1) >= high) continue;
                    // 숫자의 높이를 지나는 부분.
                    double At(double y) => x0 + (x1 - x0) * (Math.Clamp(y, Math.Min(y0, y1), Math.Max(y0, y1)) - y0) / (y1 - y0);
                    double p = At(low), q = At(high);
                    crossing.Add((Math.Min(p, q), Math.Max(p, q)));
                }
                if (crossing.Count == 0) continue;
                var centers = row.Select(x => Along(x.Spot.Center)).ToList();
                var widths = row.Select(x => TextWidth(d.Format(x.Dim.NumericValue), OnBand(x.Object) ? d.BandTextHeight : d.TextHeight)).ToList();
                var pinned = row.Select(x => x.Object.Attributes.GetUserString(JohoKeys.AnnotationPinned) is not null).ToList();
                var placed = NumberSpread.Clear(centers, widths, pinned, crossing, Mm(d.NumberGap));
                for (var i = 0; i < placed.Length; i++)
                {
                    if (Math.Abs(placed[i] - centers[i]) < 1e-6) continue;
                    var moved = (LinearDimension)row[i].Dim.Duplicate();
                    var way = moved.Plane.XAxis * along >= 0 ? 1.0 : -1.0;
                    var at = moved.TextPosition;
                    moved.UseDefaultTextPoint = false;
                    moved.TextPosition = new Point2d(at.X + way * (placed[i] - centers[i]), at.Y);
                    doc.Objects.Replace(row[i].Object.Id, moved, true);
                }
            }
        }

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

        /// <summary>
        /// 읽기 어려운 치수 숫자를 알린다(고치지는 않는다. 자리는 부르는 쪽이 정한다):
        /// 같은 치수선 위에서 서로 겹친 숫자(shift로 옮겼거나, 따로 보낸 두 치수가 한 선에서 만날 때),
        /// ClearNumbers가 비키지 못한 숫자(shift로 고정했거나, 축선이 치수선과 나란할 때).
        /// 구간보다 넓은 숫자는 알리지 않는다: 제 구간의 가운데에 놓이는 것이 규칙이다.
        /// </summary>
        public void CheckDimensionText(string sectionId)
        {
            var d = a.Dimension;
            var (grids, dims) = GridsAndDimensions(sectionId);
            var created = Created.ToHashSet();
            // 숫자의 자리(가운데, 치수선 방향, 반 폭). 숫자의 폭은 문서에 넣은 뒤에 잰다.
            var numbers = new List<(Guid Id, string Text, Point3d Center, Vector3d Along, double Half)>();
            foreach (var (obj, dim) in dims)
            {
                var half = TextWidth(dim) / 2;
                if (half <= 0) continue;
                var spot = NumberSpot(obj, dim);
                numbers.Add((obj.Id, dim.PlainText, spot.Center, spot.Along, half));
            }
            var touching = new List<string>();
            for (var i = 0; i < numbers.Count; i++)
            {
                for (var j = i + 1; j < numbers.Count; j++)
                {
                    var (p, q) = (numbers[i], numbers[j]);
                    if (!created.Contains(p.Id) && !created.Contains(q.Id)) continue;
                    if (Math.Abs(p.Along.X * q.Along.Y - p.Along.Y * q.Along.X) > 1e-6) continue;
                    var between = q.Center - p.Center;
                    // 같은 치수선 위(단이 다르면 TierSpacing만큼 떨어져 있다)에서 폭이 겹치는가.
                    if (Math.Abs(between.X * p.Along.Y - between.Y * p.Along.X) > Mm(d.TierSpacing) / 2) continue;
                    if (Math.Abs(between * p.Along) >= p.Half + q.Half - Mm(0.05)) continue;
                    touching.Add($"{p.Text}·{q.Text}");
                }
            }
            if (touching.Count > 0)
                Warnings.Add($"치수 숫자끼리 겹칩니다: {string.Join(", ", touching.Distinct().Take(6))}. shift로 옮긴 숫자면 값을 고치거나 빼고(주지 않으면 JOHO가 닿지 않게 놓는다), 따로 보낸 두 치수가 한 선에서 만난 것이면 한 치수로 이으세요.");
            if (grids.Count == 0) return;
            var crossed = new List<string>();
            foreach (var (obj, dim) in dims)
            {
                var half = TextWidth(dim) / 2;
                if (half <= 0) continue;
                // 숫자가 있는 자리만 본다: 치수선 바로 옆을 반대쪽으로 지나는 축선은 숫자를 지나가지 않는다.
                var (center, along, up, low, high) = NumberSpot(obj, dim);
                var box = new Polyline
                {
                    center - along * half + up * low, center + along * half + up * low,
                    center + along * half + up * high, center - along * half + up * high, center - along * half + up * low,
                }.ToNurbsCurve();
                foreach (var (gridId, curve) in grids)
                {
                    if (!created.Contains(obj.Id) && !created.Contains(gridId)) continue;
                    if (Rhino.Geometry.Intersect.Intersection.CurveCurve(box, curve, 0.01, 0.01).Count == 0) continue;
                    crossed.Add(dim.PlainText);
                    break;
                }
            }
            if (crossed.Count > 0)
                Warnings.Add($"축선이 치수 숫자를 지나갑니다: {string.Join(", ", crossed.Distinct().Take(6))}. shift로 고정한 숫자면 값을 고치거나 빼고(주지 않으면 JOHO가 비킨다), 치수선과 나란한 축선이면 치수선의 자리를 옮기세요(shift는 종이에서 왼쪽→오른쪽·아래→위 순서의 구간마다 종이 mm, +는 오른쪽·위, 전체 치수는 마지막 값).");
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
            double min = vertical ? Content.Min.Y : Content.Min.X, max = vertical ? Content.Max.Y : Content.Max.X;
            // 선 위에서 주축(세로선이면 Y) 좌표가 t인 점.
            double origin = vertical ? at.Y : at.X, rate = vertical ? along.Y : along.X;
            Point3d On(double t) => at + along * ((t - origin) / rate);
            var low = bubble is "bottom" or "left" or "both";
            var high = bubble is "top" or "right" or "both";
            // 기호가 있는 끝: 종이 위에서는 축선을 그 쪽의 띠까지 끌어온다(띠의 안쪽 끝까지가 축선, 거기서 기호까지는 기호의 선).
            // 띠가 없는 쪽은 여백에 기호를 둔다. around로 상자를 준 묶음은 그 상자에서 센다.
            (double Line, double Symbol) End(string side, bool given, double edge, double sign)
            {
                if (!given) return (edge + sign * Mm(g.Overshoot), double.NaN);
                if (aroundGiven) return (edge + sign * Mm(g.Offset), edge + sign * Mm(g.Offset));
                var band = Place.Paper.Band;
                return band.Has(side) ? (Place.FromFrame(side, band.InnerOf(side)), Place.FromFrame(side, band.Grid)) : (Place.FromFrame(side, band.Margin), Place.FromFrame(side, band.Margin));
            }
            var (startLine, startSymbol) = End(vertical ? "bottom" : "left", low, min, -1);
            var (endLine, endSymbol) = End(vertical ? "top" : "right", high, max, +1);
            var texts = new Dictionary<string, string> { ["name"] = name };
            var symbolLayer = a.FindSymbol(g.Symbol).Layer;
            BeginGroup();
            try
            {
                Line(On(startLine), On(endLine), LayerOf(item, g.LineLayer));
                // 기호는 축선의 끝에서 바깥으로 놓인다.
                if (low)
                {
                    if (Math.Abs(startSymbol - startLine) > 1e-6) Line(On(startLine), On(startSymbol), symbolLayer);
                    Symbol(g.Symbol, On(startSymbol), -along, new Vector3d(along.Y, -along.X, 0), texts);
                }
                if (high)
                {
                    if (Math.Abs(endSymbol - endLine) > 1e-6) Line(On(endLine), On(endSymbol), symbolLayer);
                    Symbol(g.Symbol, On(endSymbol), along, new Vector3d(-along.Y, along.X, 0), texts);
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
            // 종이의 띠가 있는 쪽: 기호는 띠의 정해진 칸에 놓이고(건물이 어디에 있든 같은 자리), 기준선이 거기서 건물 앞까지 온다.
            // position을 주거나 띠가 없는 쪽이면 그 자리(내용의 끝)에서 센다.
            var banded = item["position"] is null && Banded(side);
            var inner = item["position"] is { } node ? Point(node, "position").X : banded ? Place.FromFrame(side, Place.Paper.Band.Level + Place.Paper.Band.LevelLength) : edge + sign * Mm(l.Offset);
            var outer = banded ? Place.FromFrame(side, Place.Paper.Band.Level) : inner + sign * Mm(l.Length);
            var y = at.Y;
            var layer = LayerOf(item, l.Layer);
            BeginGroup();
            try
            {
                // 기준선: 바깥 끝에서 도면 내용 바로 앞까지. 어느 높이를 가리키는지 읽을 수 있게 한다.
                var near = item["position"] is null ? edge + sign * Mm(a.Dimension.ExtensionOffset) : inner;
                Line(new Point3d(outer, y, 0), new Point3d(near, y, 0), layer);
                // 이름은 선 위, 높이는 선 아래(split, 기본). 가까운 두 레벨(GL과 1층 바닥)은 겹치므로 위의 것은 모두 선 위에(above), 아래 것은 모두 선 아래에(below) 적는다.
                var layout = item.Str("layout") ?? CloseLayout(item, y, side) ?? "split";
                if (layout is not ("split" or "above" or "below")) throw new ArgumentException("layout은 split, above, below 중 하나입니다.");
                // 이름이 기준 이름과 같으면(G.L, gl 포함) 높이 글자에 이미 있으므로 적지 않는다.
                var name = item.Str("name") is { Length: > 0 } given && !Plain(given).Equals(Plain(l.Datum), StringComparison.OrdinalIgnoreCase) ? given.Trim() : null;
                var height = l.Format(value);
                // 이름이 있으면 이름이 윗줄, 높이가 아랫줄. 없으면 높이만 윗줄에.
                var texts = name is null
                    ? new Dictionary<string, string> { ["upper"] = height }
                    : new Dictionary<string, string> { ["upper"] = name, ["lower"] = height };
                // 기호는 어느 쪽에 놓이든 왼쪽에서 오른쪽으로 읽는다: 원점은 기호 선의 왼쪽 끝.
                Symbol(layout switch { "above" => l.SymbolAbove, "below" => l.SymbolBelow, _ => l.Symbol }, new Point3d(Math.Min(inner, outer), y, 0), Vector3d.XAxis, Vector3d.YAxis, texts, item.Str("layer") is { Length: > 0 } ? layer : null);
            }
            finally { EndGroup(); }
        }

        /// <summary>
        /// 특정한 선이나 면의 높이를 그 자리에 적는다. 층 레벨(level)과 다른 기호다: 가리키는 점에 ▽, 그 위의 가로선에 글자.
        /// 높이는 점의 모델 Z에서 JOHO가 적는다. 평면에서는 symbol을 level-spot으로 준다.
        /// </summary>
        private void AddLevelMark(JsonObject item)
        {
            var l = a.Level;
            var at = Point(item["at"], "at");
            var value = item.Num("value") ?? ModelZ(item["at"])
                ?? throw new ArgumentException("'at'을 종이 좌표로 줄 때는 높이 'value'(모델 Z, mm)를 함께 주세요.");
            var side = item.Str("side") ?? "right";
            if (side is not ("left" or "right")) throw new ArgumentException("side는 left 또는 right입니다(글자가 뻗는 쪽).");
            var height = l.Format(value);
            var texts = item.Str("name") is { Length: > 0 } name
                ? new Dictionary<string, string> { ["upper"] = name.Trim(), ["lower"] = height }
                : new Dictionary<string, string> { ["upper"] = height };
            Symbol(item.Str("symbol") ?? l.MarkSymbol, at, new Vector3d(side == "right" ? 1 : -1, 0, 0), Vector3d.YAxis, texts, item.Str("layer") is { Length: > 0 } ? LayerOf(item, l.Layer) : null);
        }

        /// <summary>같은 요청 안에서 같은 쪽의 다른 레벨이 기호의 높이보다 가까이 있으면: 바로 위에 있으면 below, 바로 아래에 있으면 above.</summary>
        private string? CloseLayout(JsonObject item, double y, string side)
        {
            var room = Mm(a.Level.Clearance);
            var above = false;
            foreach (var other in Levels)
            {
                if (ReferenceEquals(other.Item, item) || other.Side != side) continue;
                var gap = other.Y - y;
                if (gap > 1e-6 && gap < room) return "below";
                if (gap < -1e-6 && gap > -room) above = true;
            }
            return above ? "above" : null;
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
                if (frame.Blank || other.Blank)
                    throw new ArgumentException($"{SectionStore.NoPlane}('{(other.Blank ? other : frame).Data.Name}'). 'from', 'to', 'look'으로 직접 주세요.");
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
                if ((item["from"] is null) != (item["to"] is null))
                    throw new ArgumentException("'section'과 함께 양 끝의 자리를 줄 때는 'from'과 'to'를 모두 줍니다(자르는 선 위로 옮겨 쓴다).");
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
            // 양 끝(꼬리 선의 안쪽 끝)의 자리는 종이에 정해져 있지 않다(표준도에 자리가 없다. 도면의 상황에 맞춰 놓는다).
            var offset = item.Num("offset") ?? m.Offset;
            if (offset < 0) throw new ArgumentException("offset은 0 이상입니다(종이 mm).");
            double t0 = (from - Point3d.Origin) * axis, t1 = (to - Point3d.Origin) * axis;
            var anchor = from - axis * t0;
            if (derived && item["from"] is { } first && item["to"] is { } second)
            {
                // 두 점을 주면 그 점을 자르는 선 위로 옮겨 양 끝으로 쓴다(순서는 상관없다. 머리는 그 단면이 정한 쪽).
                double a0 = (Point(first, "from") - Point3d.Origin) * axis, a1 = (Point(second, "to") - Point3d.Origin) * axis;
                if (Math.Abs(a1 - a0) < 1e-6) throw new ArgumentException("'from'과 'to'가 자르는 선 위에서 같은 자리입니다.");
                t0 = Math.Min(a0, a1);
                t1 = Math.Max(a0, a1);
            }
            else if (derived)
            {
                // 주지 않으면 도면 내용에서 offset만큼 떨어진 곳(단면 사각형은 보통 건물보다 넉넉하다. 그 크기와 상관없이 같은 자리).
                var box = Content;
                box.Inflate(Mm(offset));
                if (item.Num("offset") is null && !aroundGiven)
                {
                    // 띠와 여백으로는 넘어가지 않는다: 기호 전체(꼬리, 원, 원에 외접하는 삼각형의 끝)가 내용 칸 안에 있게 멈춘다.
                    var c = Place.Paper.ContentArea;
                    var reach = Mm(m.Tail + m.Bubble / 2 * (1 + Math.Sqrt(2)));
                    Point3d low = Place.At(c[0], c[1]), high = Place.At(c[2], c[3]);
                    var inside = BoundingBox.Intersection(box, new BoundingBox(new Point3d(low.X + reach, low.Y + reach, box.Min.Z), new Point3d(high.X - reach, high.Y - reach, box.Max.Z)));
                    if (inside.IsValid) box = inside;
                }
                if (Rhino.Geometry.Intersect.Intersection.LineBox(new Line(from, to), box, 0, out var hit))
                {
                    var a0 = (from + (to - from) * hit.Min - Point3d.Origin) * axis;
                    var a1 = (from + (to - from) * hit.Max - Point3d.Origin) * axis;
                    t0 = Math.Min(a0, a1);
                    t1 = Math.Max(a0, a1);
                }
            }
            var texts = new Dictionary<string, string> { ["name"] = item.NeedStr("name") };
            if (item.Str("sheet") is { Length: > 0 } sheet) texts["sheet"] = sheet;
            var layer = LayerOf(item, m.Layer);
            BeginGroup();
            try
            {
                // 머리(원과 삼각형)는 from 쪽 끝에, 반대쪽 끝에는 보는 방향으로 굵은 막대.
                foreach (var (t, outward, head) in new[] { (t0, -axis, true), (t1, axis, false) })
                {
                    var end = anchor + axis * t;
                    var tail = end + outward * Mm(m.Tail);
                    Line(end, tail, layer);
                    if (head) Symbol(m.Symbol, tail + outward * Mm(m.Bubble / 2), view, -outward, texts, layer);
                    else Symbol(m.EndSymbol, tail, view, -outward, null, layer);
                }
                // connect: 양 끝 사이를 일점쇄선으로 잇는다. 선종류가 아니라 도형으로 그린다(CAD 파일에서 모든 개체가 ByLayer이도록).
                // 긴 선이 Dash를 넘지 않는 가장 적은 수의 무늬(틈, 점, 틈)를 같은 간격으로 둔다. 무늬가 들어가지 않게 짧으면 이어 긋는다.
                if (item.Bool("connect") == true)
                {
                    double gap = Mm(m.Gap), dot = Mm(m.Dot), pattern = 2 * gap + dot, length = t1 - t0, dash = Mm(m.Dash);
                    var breaks = length < pattern + 2 * dot ? 0 : Math.Max(1, (int)Math.Ceiling((length - dash) / (dash + pattern)));
                    var piece = (length - breaks * pattern) / (breaks + 1);
                    var at = t0;
                    for (var i = 0; i <= breaks; i++)
                    {
                        Line(anchor + axis * at, anchor + axis * (at + piece), layer);
                        at += piece;
                        if (i == breaks) break;
                        Line(anchor + axis * (at + gap), anchor + axis * (at + gap + dot), layer);
                        at += pattern;
                    }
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
            // 북쪽은 프로젝트의 설정이다(정하지 않았으면 모델의 +Y). 이 도면에서 그 방향이 보이지 않으면(입면·단면) 놓지 않는다.
            var (nx, ny) = JohoDoc.GetProject(doc).NorthVector();
            var projected = toSheet * new Point3d(nx * 1000, ny * 1000, 0) - toSheet * Point3d.Origin;
            var north = new Vector3d(projected.X, projected.Y, 0);
            // 방위는 땅을 내려다보는 도면의 것이다: 북쪽과 그에 직각인 수평 방향(동쪽)이 둘 다 보여야 한다.
            // 입면·단면에서는 수평 방향 하나가 보는 방향과 겹쳐 사라진다(북쪽만 보이는 입면에도 놓지 않는다).
            var east = toSheet * new Point3d(ny * 1000, -nx * 1000, 0) - toSheet * Point3d.Origin;
            if (north.Length < 500 || new Vector3d(east.X, east.Y, 0).Length < 500)
                throw new ArgumentException("이 도면에서는 방위를 놓을 수 없습니다(땅을 내려다보는 도면이 아닙니다). 평면 도면에만 놓으세요.");
            north.Unitize();
            // 기호의 +Y가 북쪽.
            Symbol(n.Symbol, center, new Vector3d(north.Y, -north.X, 0), north, null, LayerOf(item, n.Layer));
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

        /// <summary>
        /// 상세 표시: 두 점이 모서리인 둥근 사각형(이점쇄선)과 원(상세 이름 / 도면 번호), 원에서 상자까지의 선.
        /// 원의 자리(bubble)를 주지 않으면 상자의 왼쪽 위 바깥이다.
        /// </summary>
        private void AddDetailMark(JsonObject item)
        {
            var m = a.DetailMark;
            Point3d p = Point(item["from"], "from"), q = Point(item["to"], "to");
            double x0 = Math.Min(p.X, q.X), x1 = Math.Max(p.X, q.X), y0 = Math.Min(p.Y, q.Y), y1 = Math.Max(p.Y, q.Y);
            if (x1 - x0 < 1e-6 || y1 - y0 < 1e-6) throw new ArgumentException("'from'과 'to'는 상자의 마주 보는 두 모서리입니다(가로와 세로가 모두 있어야 한다).");
            var layer = LayerOf(item, m.Layer);
            var radius = Math.Min(Mm(m.Radius), Math.Min(x1 - x0, y1 - y0) / 2 * 0.999);
            var corners = new[] { new Point3d(x0, y0, 0), new Point3d(x1, y0, 0), new Point3d(x1, y1, 0), new Point3d(x0, y1, 0) };
            var box = Curve.CreateFilletCornersCurve(new PolylineCurve(corners.Append(corners[0])), radius, doc.ModelAbsoluteTolerance, doc.ModelAngleToleranceRadians)
                ?? throw new InvalidOperationException("상세 표시의 상자를 만들지 못했습니다.");
            var bubble = Mm(m.Bubble) / 2;
            var center = item["bubble"] is { } node ? Point(node, "bubble") : new Point3d(x0 - bubble * 1.5, y1 + bubble * 1.5, 0);
            BeginGroup();
            try
            {
                // 이점쇄선: 변마다 가운데에 틈·점·틈·점·틈. 변이 짧아 무늬가 들어가지 않으면 그 변은 이어 긋는다.
                double gap = Mm(m.Gap), dot = Mm(m.Dot), pattern = 3 * gap + 2 * dot;
                Vector3d Along(int i) { var d = corners[(i + 1) % 4] - corners[i]; d.Unitize(); return d; }
                Point3d Middle(int i) => corners[i] + (corners[(i + 1) % 4] - corners[i]) / 2;
                double Half(int i) => corners[i].DistanceTo(corners[(i + 1) % 4]) - 2 * radius >= pattern + 2 * dot ? pattern / 2 : 0;
                for (var i = 0; i < 4; i++)
                {
                    var next = (i + 1) % 4;
                    Vector3d d = Along(i), e = Along(next);
                    var corner = corners[next];
                    // 이 변의 가운데(무늬의 끝)에서 모서리를 돌아 다음 변의 가운데(무늬의 시작)까지.
                    var piece = new PolyCurve();
                    piece.Append(new LineCurve(Middle(i) + d * Half(i), corner - d * radius));
                    piece.Append(new ArcCurve(new Arc(corner - d * radius, corner + (e - d) * (radius * (1 - Math.Sqrt(0.5))), corner + e * radius)));
                    piece.Append(new LineCurve(corner + e * radius, Middle(next) - e * Half(next)));
                    Keep(doc.Objects.AddCurve(piece, Attributes(layer)));
                    if (Half(i) > 0)
                        foreach (var way in new[] { -1.0, 1.0 })
                            Line(Middle(i) + d * (way * gap / 2), Middle(i) + d * (way * (gap / 2 + dot)), layer);
                }
                // 원의 가장자리에서 상자의 가장 가까운 곳까지.
                if (box.ClosestPoint(center, out var t))
                {
                    var near = box.PointAt(t);
                    var way = near - center;
                    if (way.Length > bubble + 1e-6) { way.Unitize(); Line(center + way * bubble, near, layer); }
                }
                var texts = new Dictionary<string, string> { ["name"] = item.NeedStr("name") };
                if (item.Str("sheet") is { Length: > 0 } sheet) texts["sheet"] = sheet;
                Symbol(m.Symbol, center, Vector3d.XAxis, Vector3d.YAxis, texts, item.Str("layer") is { Length: > 0 } ? layer : null);
            }
            finally { EndGroup(); }
        }

        /// <summary>
        /// 여러 줄 주기(벽체·지붕의 재료 표기): 켜마다 가리키는 점을 찍고, 그 점들을 지나 'to'까지 선을 긋고,
        /// 'to'에서 세운 선에 줄마다 눈금과 글자를 놓는다. 글은 점의 차례대로이고(texts[i]가 points[i]의 재료) 줄은 아래에서 위로 쌓인다:
        /// 첫 점의 글이 'to'의 높이에 있는 맨 아래 줄이다(사용자가 정한 관례). grow: down이면 첫 줄에서 아래로 쌓인다.
        /// </summary>
        private void AddNotes(JsonObject item)
        {
            var l = a.Leader;
            var points = Points(item, "points", 1);
            var to = Point(item["to"], "to");
            var texts = item["texts"] is JsonArray rows
                ? rows.Select(r => r is JsonValue v && v.TryGetValue<string>(out var text) ? text : throw new ArgumentException("texts는 글자의 목록입니다.")).ToList()
                : throw new ArgumentException("'texts'(글자의 목록, 한 줄에 하나)가 필요합니다.");
            if (texts.Count == 0) throw new ArgumentException("texts가 비어 있습니다.");
            var side = item.Str("side") ?? "right";
            if (side is not ("left" or "right")) throw new ArgumentException("side는 left 또는 right입니다(글자가 놓이는 쪽).");
            var grow = item.Str("grow") ?? "up";
            if (grow is not ("down" or "up")) throw new ArgumentException("grow는 up 또는 down입니다(줄이 쌓이는 쪽).");
            double sign = side == "right" ? 1 : -1, step = (grow == "down" ? -1 : 1) * Mm(l.LineSpacing);
            var layer = LayerOf(item, l.Layer);
            BeginGroup();
            try
            {
                foreach (var point in points)
                    Fill(new ArcCurve(new Circle(new Plane(point, Vector3d.ZAxis), Mm(l.Dot) / 2)), layer);
                // 선은 to에서 가장 먼 점부터 차례로 지나 to에 닿는다. 점을 준 차례와 상관없다(차례대로 그으면 선이 벽을 되짚어 가로지를 수 있다).
                var path = points.OrderByDescending(p => p.DistanceTo(to)).ToList();
                path.Add(to);
                if (texts.Count > 1) path.Add(to + new Vector3d(0, step * (texts.Count - 1), 0));
                Polyline(path, layer);
                for (var i = 0; i < texts.Count; i++)
                {
                    var row = to + new Vector3d(0, step * i, 0);
                    Line(row, row + new Vector3d(sign * Mm(l.Tick), 0, 0), layer);
                    Text(texts[i], row + new Vector3d(sign * Mm(l.Tick + l.TextGap), 0, 0), l.TextHeight,
                        side == "right" ? TextJustification.MiddleLeft : TextJustification.MiddleRight, layer);
                }
            }
            finally { EndGroup(); }
        }

        /// <summary>
        /// 표. at은 표의 왼쪽 위 모서리, rows는 줄마다 칸의 글자다. 모양(선, 글자, 줄 높이, 여백, 제목)은 표준의 table이 정한다.
        /// 가로선은 줄마다 폭 전체에, 세로선은 칸 사이에만 긋는다. header가 참이면 첫 줄이 머리줄이다(높고, 가운데로 맞춘다).
        /// 칸의 폭(widths, 종이 mm)을 주지 않으면 그 칸의 가장 긴 글자에 여백을 더한 폭이다.
        /// </summary>
        private void AddTable(JsonObject item)
        {
            var t = a.Table;
            var at = Point(item["at"], "at");
            if (item["rows"] is not JsonArray given || given.Count == 0) throw new ArgumentException("'rows'(줄마다 칸의 글자 목록)가 필요합니다. 예: [[\"대지면적\", \"280.00㎡\"], [\"건축면적\", \"119.56㎡\"]]");
            var rows = new List<List<string>>();
            foreach (var row in given)
            {
                if (row is not JsonArray cells) throw new ArgumentException("rows의 줄은 칸의 글자 목록입니다. 예: [\"대지면적\", \"280.00㎡\"]");
                rows.Add(cells.Select(c => c is null ? "" : c is JsonValue v && v.TryGetValue<string>(out var text) ? text.Trim() : c.ToString().Trim()).ToList());
            }
            var columns = rows.Max(r => r.Count);
            if (columns == 0) throw new ArgumentException("rows에 칸이 없습니다.");
            var header = item.Bool("header") == true;
            var aligns = new string[columns];
            for (var c = 0; c < columns; c++) aligns[c] = "left";
            if (item["align"] is JsonArray alignment)
            {
                if (alignment.Count > columns) throw new ArgumentException($"align이 {alignment.Count}개인데 칸은 {columns}개입니다.");
                for (var c = 0; c < alignment.Count; c++)
                {
                    if (alignment[c] is null) continue;
                    aligns[c] = alignment[c] is JsonValue v && v.TryGetValue<string>(out var name) && name is "left" or "center" or "right" ? name
                        : throw new ArgumentException("align은 칸마다 left, center, right입니다.");
                }
            }
            else if (item["align"] is not null) throw new ArgumentException("align은 칸마다 left, center, right의 목록입니다.");
            // 칸의 폭(종이 mm): 준 값, 없으면 가장 긴 글자 + 여백.
            var widths = new double[columns];
            var widest = new double[columns];
            foreach (var row in rows)
                for (var c = 0; c < row.Count; c++)
                    if (row[c].Length > 0) widest[c] = Math.Max(widest[c], TextWidth(row[c], t.TextHeight) / S);
            JsonArray? givenWidths = null;
            if (item["widths"] is JsonArray array) givenWidths = array;
            else if (item["widths"] is not null) throw new ArgumentException("widths는 칸마다 종이 mm의 목록입니다(정하지 않을 칸은 null).");
            if (givenWidths is not null && givenWidths.Count > columns) throw new ArgumentException($"widths가 {givenWidths.Count}개인데 칸은 {columns}개입니다.");
            var tight = new List<string>();
            for (var c = 0; c < columns; c++)
            {
                if (givenWidths is not null && c < givenWidths.Count && givenWidths[c] is { } node)
                {
                    widths[c] = node is JsonValue v && v.TryGetValue<double>(out var mm) && mm > 0 ? mm : throw new ArgumentException("widths는 0보다 큰 종이 mm입니다(정하지 않을 칸은 null).");
                    if (widest[c] + (aligns[c] == "left" ? t.PadLeft : t.PadRight) + t.PadRight > widths[c] + 1e-6)
                        tight.Add($"{c + 1}번째 칸({widths[c]:0.#}mm, 글자는 {t.ColumnWidth(widest[c]):0}mm가 필요)");
                }
                else widths[c] = t.ColumnWidth(widest[c]);
            }
            if (tight.Count > 0) Warnings.Add($"표의 칸보다 긴 글자가 있습니다: {string.Join(", ", tight)}. 그 칸의 widths를 키우거나 빼세요(빼면 글자에 맞춘다).");
            var title = item.Str("title")?.Trim();
            double total = widths.Sum(), y = at.Y;
            BeginGroup();
            try
            {
                if (!string.IsNullOrEmpty(title))
                {
                    var middle = at.Y + Mm(t.TitleRise);
                    if (t.TitleBar is { Length: 2 } bar && bar[0] > 0 && bar[1] > 0)
                        Fill(new[]
                        {
                            new Point3d(at.X, middle - Mm(bar[1]) / 2, 0), new Point3d(at.X + Mm(bar[0]), middle - Mm(bar[1]) / 2, 0),
                            new Point3d(at.X + Mm(bar[0]), middle + Mm(bar[1]) / 2, 0), new Point3d(at.X, middle + Mm(bar[1]) / 2, 0),
                        }, LayerOf(item, t.TitleLayer));
                    Text(title, new Point3d(at.X + Mm(t.TitleInset), middle, 0), t.TitleHeight, TextJustification.MiddleLeft, LayerOf(item, t.TitleLayer));
                }
                var lines = LayerOf(item, t.LineLayer);
                Line(at, at + new Vector3d(Mm(total), 0, 0), lines);
                for (var r = 0; r < rows.Count; r++)
                {
                    var head = header && r == 0;
                    var height = Mm(head ? t.HeaderHeight : t.RowHeight);
                    var x = at.X;
                    for (var c = 0; c < columns; c++)
                    {
                        var width = Mm(widths[c]);
                        var value = c < rows[r].Count ? rows[r][c] : "";
                        if (value.Length > 0)
                        {
                            var align = head ? "center" : aligns[c];
                            var (point, justification) = align switch
                            {
                                "center" => (new Point3d(x + width / 2, y - height / 2, 0), TextJustification.MiddleCenter),
                                "right" => (new Point3d(x + width - Mm(t.PadRight), y - height / 2, 0), TextJustification.MiddleRight),
                                _ => (new Point3d(x + Mm(t.PadLeft), y - height / 2, 0), TextJustification.MiddleLeft),
                            };
                            Text(value, point, t.TextHeight, justification, LayerOf(item, head ? t.HeaderLayer : t.TextLayer));
                        }
                        x += width;
                    }
                    y -= height;
                    Line(new Point3d(at.X, y, 0), new Point3d(at.X + Mm(total), y, 0), lines);
                }
                // 세로선은 칸 사이에만(표의 양옆은 열려 있다).
                var edge = at.X;
                for (var c = 0; c < columns - 1; c++)
                {
                    edge += Mm(widths[c]);
                    Line(new Point3d(edge, at.Y, 0), new Point3d(edge, y, 0), lines);
                }
            }
            finally { EndGroup(); }
        }

        /// <summary>변경 구름: 닫힌 다각형(points) 또는 두 모서리(from, to)의 사각형을 따라 바깥으로 볼록한 호를 잇는다.</summary>
        private void AddRevision(JsonObject item)
        {
            var r = a.Revision;
            List<Point3d> corners;
            if (item["points"] is not null) corners = Points(item, "points", 3);
            else
            {
                Point3d p = Point(item["from"], "from"), q = Point(item["to"], "to");
                corners = new List<Point3d> { new(Math.Min(p.X, q.X), Math.Min(p.Y, q.Y), 0), new(Math.Max(p.X, q.X), Math.Min(p.Y, q.Y), 0), new(Math.Max(p.X, q.X), Math.Max(p.Y, q.Y), 0), new(Math.Min(p.X, q.X), Math.Max(p.Y, q.Y), 0) };
            }
            if (corners.Count > 1 && corners[0].DistanceTo(corners[^1]) < 1e-6) corners.RemoveAt(corners.Count - 1);
            double area = 0;
            for (var i = 0; i < corners.Count; i++) { var u = corners[i]; var v = corners[(i + 1) % corners.Count]; area += u.X * v.Y - v.X * u.Y; }
            if (Math.Abs(area) < 1e-6) throw new ArgumentException("변경 구름의 점들이 넓이를 이루지 않습니다.");
            if (area < 0) corners.Reverse();   // 반시계 방향: 가는 쪽의 오른편이 바깥이다.
            var chord = Mm(r.Chord);
            var stops = new List<Point3d>();
            for (var i = 0; i < corners.Count; i++)
            {
                Point3d u = corners[i], v = corners[(i + 1) % corners.Count];
                var along = v - u;
                var length = along.Length;
                if (length < 1e-6) continue;
                along.Unitize();
                // 모서리에서 한 칸씩 물러난 점 사이를 고르게 나눈다. 모서리는 두 변을 잇는 호 하나가 감싼다.
                var inset = Math.Min(chord, length / 3);
                var count = Math.Max(1, (int)Math.Round((length - 2 * inset) / chord));
                for (var k = 0; k <= count; k++) stops.Add(u + along * (inset + (length - 2 * inset) * k / count));
            }
            var cloud = new PolyCurve();
            for (var i = 0; i < stops.Count; i++)
            {
                Point3d u = stops[i], v = stops[(i + 1) % stops.Count];
                var along = v - u;
                var length = along.Length;
                if (length < 1e-6) continue;
                along.Unitize();
                var crest = u + along * (length / 2) + new Vector3d(along.Y, -along.X, 0) * (length * r.Rise);
                cloud.Append(new ArcCurve(new Arc(u, crest, v)));
            }
            cloud.MakeClosed(doc.ModelAbsoluteTolerance);
            Keep(doc.Objects.AddCurve(cloud, Attributes(LayerOf(item, r.Layer))));
        }

        private void AddPolyline(JsonObject item)
        {
            var layer = item.Str("layer") is { Length: > 0 } name ? name : throw new ArgumentException("polyline에는 'layer'(J 레이어 이름)가 필요합니다.");
            var points = Points(item, "points", 2);
            var closed = item.Bool("closed") ?? false;
            // 닫히는 것(closed, fill)은 첫 점으로 돌아가는 변을 여기서 더한다. 끝에 첫 점을 한 번 더 준 것도 같은 모양이므로 받는다(시험 루프 T1).
            if ((closed || item.Bool("fill") == true) && points.Count > 2 && points[^1].DistanceTo(points[0]) <= doc.ModelAbsoluteTolerance) points.RemoveAt(points.Count - 1);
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
