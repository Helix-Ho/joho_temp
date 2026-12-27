using System.Diagnostics;
using Joho.Data;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;
using Rhino.Geometry.Intersect;

namespace Joho.Drawing;

/// <summary>엔진에 넣는 개체 하나.</summary>
public sealed class EngineItem
{
    /// <summary>문서의 형상(읽기만 한다).</summary>
    public required GeometryBase Source { get; init; }
    /// <summary>블록 안의 개체일 때, 모델 좌표로 옮기는 변환.</summary>
    public Transform Xform { get; init; } = Transform.Identity;
    public bool Transformed { get; init; }
    /// <summary>레이어에 연결된 분류. 없으면 미분류.</summary>
    public ClassDef? Class { get; init; }
    /// <summary>계산에 쓰는 사본(모델 좌표). Materialize 뒤에 있다.</summary>
    public GeometryBase Geometry { get; set; } = null!;
    public bool Solid { get; set; }
    /// <summary>도면 좌표계에서의 경계 상자. Compute가 채운다.</summary>
    public BoundingBox Box { get; set; }
}

public sealed class EngineInput
{
    public required SectionFrame Frame { get; init; }
    public required Standard Standard { get; init; }
    public UnclassifiedMode Mode { get; init; }
    public double Tolerance { get; init; } = 0.01;
    public List<EngineItem> Items { get; private set; } = new();
    /// <summary>true면 절단면만 계산한다(미리보기용).</summary>
    public bool CutOnly { get; init; }
    public int SkippedObjects { get; set; }
    /// <summary>수직면 분류(대지경계선)에 있지만 곡선이 아니어서 그리지 않은 개체.</summary>
    public int NotCurveObjects { get; set; }
    public int UnclassifiedObjects { get; set; }
    /// <summary>범위 안의 개체들이 같으면 같은 값. 도면을 다시 만들 필요가 있는지 가리는 데 쓴다.</summary>
    public ulong Signature { get; private set; } = 14695981039346656037UL;
    private bool materialized;

    internal void Mix(ulong value) => Signature = Mix(Signature, value);

    // 이 값은 3dm에 적히므로 Rhino를 다시 켜도 같아야 한다. GetHashCode와 RuntimeSerialNumber는 켤 때마다 달라 쓰지 않는다.
    internal static ulong Mix(ulong hash, ulong value)
    {
        unchecked
        {
            for (var i = 0; i < 8; i++)
            {
                hash ^= (value >> (i * 8)) & 0xFF;
                hash *= 1099511628211UL;
            }
        }
        return hash;
    }

    internal static ulong Mix(ulong hash, ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes) hash = unchecked((hash ^ b) * 1099511628211UL);
        return hash;
    }

    /// <summary>문서의 형상을 복사해 계산에 쓸 수 있게 한다. UI 스레드에서 불러야 한다.</summary>
    public void Materialize()
    {
        if (materialized) return;
        materialized = true;
        var kept = new List<EngineItem>(Items.Count);
        foreach (var item in Items)
        {
            GeometryBase? g = item.Source switch
            {
                Extrusion e => e.ToBrep(),
                SubD s => s.ToBrep(),
                Surface s => s.ToBrep(),
                _ => item.Source.Duplicate(),
            };
            if (g is null) { SkippedObjects++; continue; }
            if (item.Transformed) g.Transform(item.Xform);
            item.Geometry = g;
            item.Solid = g switch { Brep b => b.IsSolid, Mesh m => m.IsClosed, _ => false };
            kept.Add(item);
        }
        Items = kept;
    }
}

/// <summary>도면 좌표(XY 평면, 원점 = 단면 사각형 왼쪽 아래)의 선 하나.</summary>
public sealed record DrawLine(Curve Curve, string Layer, LineKind Kind);

/// <summary>절단면 한 조각. 바깥 테두리와 구멍들. 도면 좌표.</summary>
public sealed record DrawRegion(Curve Outer, IReadOnlyList<Curve> Holes, ClassDef? Class);

public sealed class EngineOutput
{
    public List<DrawLine> Lines { get; } = new();
    public List<DrawRegion> Regions { get; } = new();
    public List<string> Warnings { get; } = new();
    public int Objects { get; set; }
    public int UnclassifiedObjects { get; set; }
    public double Seconds { get; set; }

    public Dictionary<string, int> CountByLayer() =>
        Lines.GroupBy(l => l.Layer).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count());
}

/// <summary>
/// JohoSection 하나에서 2D 도면을 뽑는다.
/// 1) 절단면: 개체와 평면의 교선 → 같은 분류끼리 합친 영역 → 절단선과 채움.
/// 2) 보이는 선: Rhino의 은선 제거(HiddenLineDrawing)에서 보이는 선만. 분류마다 한 레이어로 간다.
/// 3) 외곽선(켰을 때): 배경이 아닌 것을 모두 합친 덩어리의 바깥선. 보이는 선 가운데 그 위에 놓인 부분이 외곽선 레이어로 간다.
/// 4) 반대편(켰을 때): 절단면 앞쪽 범위의 윤곽선.
/// 모든 선은 단면 사각형 안쪽만 남긴다. 추정은 없고, 분류 표와 규칙대로만 레이어를 정한다.
/// </summary>
public static class DrawingEngine
{
    /// <summary>
    /// 은선 계산을 여러 스레드로 돌릴지. 돌리지 않는다: 여러 스레드로 돌리면 같은 모델에서도 결과가 계산할 때마다 달라진다.
    /// 확인(E2E 루프 12의 도면 14장을 여덟 번씩 다시 만들기): 열 장에서 선을 끊는 자리가 달라졌고(같은 도면의 선이 413~419개),
    /// 두 개체가 겹친 모서리가 어느 개체의 선이 될지, 외곽선의 어느 부분이 굵은 선이 될지도 달라졌다.
    /// 한 스레드로는 280번 모두 선의 수와 레이어별 길이가 같았고, 걸린 시간은 같았다(112번에 101초 ↔ 104초).
    /// </summary>
    private const bool Threads = false;

    /// <summary>수직면 분류의 곡선이 위아래로 뻗는 것으로 보는 거리(모델 단위).</summary>
    private const double VerticalReach = 1e7;

    // ---- 문서에서 개체 모으기 (UI 스레드)

    private static readonly Dictionary<uint, ulong> ObjectKeys = new();

    /// <summary>개체의 id와 형상에서 낸 값. 형상이 바뀐 개체는 RuntimeSerialNumber가 새것이므로 켜 있는 동안은 한 번만 낸다.</summary>
    private static ulong ObjectKey(RhinoObject obj)
    {
        if (ObjectKeys.TryGetValue(obj.RuntimeSerialNumber, out var known)) return known;
        var key = EngineInput.Mix(14695981039346656037UL, obj.Id.ToByteArray());
        if (obj is InstanceObject instance)
        {
            var xform = instance.InstanceXform;
            for (var i = 0; i < 16; i++) key = EngineInput.Mix(key, (ulong)BitConverter.DoubleToInt64Bits(xform[i / 4, i % 4] + 0.0));
        }
        else key = EngineInput.Mix(key, obj.Geometry.DataCRC(0));
        return ObjectKeys[obj.RuntimeSerialNumber] = key;
    }

    private static ulong ClassKey(ClassDef? cls) => cls is null ? 0 : EngineInput.Mix(0, System.Text.Encoding.UTF8.GetBytes(cls.Id));

    /// <param name="materialize">false면 형상을 복사하지 않는다(Signature만 볼 때). 계산 전에 Materialize를 부른다.</param>
    public static EngineInput Collect(RhinoDoc doc, SectionFrame frame, bool cutOnly = false, bool materialize = true)
    {
        var std = JohoDoc.GetStandard(doc);
        var settings = JohoDoc.GetSettings(doc);
        var input = new EngineInput
        {
            Frame = frame, Standard = std, Mode = settings.Unclassified,
            Tolerance = Math.Max(doc.ModelAbsoluteTolerance, 1e-4), CutOnly = cutOnly,
        };
        // 빈 도면에는 자르는 면이 없다. 모델에서 모을 것이 없다.
        if (frame.Blank) return input;
        var classes = JohoDoc.ClassByLayerIndex(doc, std);
        var johoLayers = doc.Layers.Where(l => l is { IsDeleted: false } && JohoDoc.IsJohoLayer(doc, l)).Select(l => l.Index).ToHashSet();
        var tol = input.Tolerance;
        var toFrame = frame.ToDrawing;

        void Add(GeometryBase geometry, int layerIndex, Transform xform, bool isIdentity, ulong key)
        {
            if (johoLayers.Contains(layerIndex)) return;
            var cls = classes.GetValueOrDefault(layerIndex);
            if (cls is { Exclude: true }) return;
            // 느슨한 상자(모델 좌표 상자의 여덟 모서리)로 먼저 거른다. 빠르고, 걸러지지 않아야 할 것은 걸러지지 않는다.
            var world = geometry.GetBoundingBox(false);
            if (!world.IsValid) return;
            if (cls is { Vertical: true })
            {
                // 수직면 분류: 곡선만 쓴다. 위아래로 끝없는 면이므로 높이로는 거르지 않는다.
                if (geometry is not Curve) { input.NotCurveObjects++; return; }
                var tall = new BoundingBox(world.GetCorners(), isIdentity ? Transform.Identity : xform);
                tall = new BoundingBox(new Point3d(tall.Min.X, tall.Min.Y, -VerticalReach), new Point3d(tall.Max.X, tall.Max.Y, VerticalReach));
                if (!frame.Touches(new BoundingBox(tall.GetCorners(), toFrame), tol)) return;
                input.Mix(key);
                input.Mix(ClassKey(cls));
                input.Items.Add(new EngineItem { Source = geometry, Xform = xform, Transformed = !isIdentity, Class = cls });
                return;
            }
            var box = new BoundingBox(world.GetCorners(), isIdentity ? toFrame : toFrame * xform);
            if (!frame.Touches(box, tol)) return;
            if (geometry is not (Extrusion or SubD or Surface or Brep or Mesh or Curve)) { input.SkippedObjects++; return; }
            if (cls is null)
            {
                input.UnclassifiedObjects++;
                if (input.Mode == UnclassifiedMode.Exclude) return;
            }
            // 절단면만 볼 때는 평면과 만나는 것만 있으면 된다.
            if (cutOnly && (box.Min.Z > tol || box.Max.Z < -tol)) return;
            input.Mix(key);
            input.Mix(ClassKey(cls));
            input.Items.Add(new EngineItem { Source = geometry, Xform = xform, Transformed = !isIdentity, Class = cls });
        }

        void AddObject(RhinoObject obj, Transform xform, bool isIdentity, int depth, ulong key)
        {
            key = EngineInput.Mix(key, ObjectKey(obj));
            if (obj is InstanceObject instance)
            {
                if (depth > 8) return;
                var definition = instance.InstanceDefinition;
                if (definition is null) return;
                var total = isIdentity ? instance.InstanceXform : xform * instance.InstanceXform;
                foreach (var member in definition.GetObjects())
                {
                    // 블록 안의 개체는 각자의 레이어에 연결된 분류를 따른다.
                    var layer = doc.Layers[member.Attributes.LayerIndex];
                    if (layer is null || layer.IsDeleted || !layer.IsVisible) continue;
                    AddObject(member, total, false, depth + 1, key);
                }
                return;
            }
            Add(obj.Geometry, obj.Attributes.LayerIndex, xform, isIdentity, key);
        }

        var enumerate = new ObjectEnumeratorSettings
        {
            NormalObjects = true, LockedObjects = true, HiddenObjects = false, DeletedObjects = false,
            IncludeLights = false, IncludeGrips = false, VisibleFilter = true, ActiveObjects = true, ReferenceObjects = true,
        };
        // 은선 계산은 개체의 차례에 따라 같은 선을 다르게 나눈다. 문서가 주는 차례는 파일을 다시 열면 바뀌므로 id 순으로 모은다
        // (다시 열어 만든 도면이 전과 같아야 뒤처진 도면과 내보낸 뒤 달라진 장을 안다).
        foreach (var obj in doc.Objects.GetObjectList(enumerate).OrderBy(o => o.Id))
        {
            if (obj.ObjectType is ObjectType.ClipPlane or ObjectType.Annotation or ObjectType.Hatch or ObjectType.Point
                or ObjectType.PointSet or ObjectType.TextDot or ObjectType.Detail or ObjectType.Light or ObjectType.Grip) continue;
            if (johoLayers.Contains(obj.Attributes.LayerIndex)) continue;
            // 레이아웃(종이 공간)에 그린 것은 모델이 아니다.
            if (obj.Attributes.Space != ActiveSpace.ModelSpace) continue;
            AddObject(obj, Transform.Identity, true, 0, 0);
        }
        if (materialize) input.Materialize();
        return input;
    }

    // ---- 계산 (Rhino 문서를 건드리지 않는다)

    public static EngineOutput Compute(EngineInput input)
    {
        var watch = Stopwatch.StartNew();
        var output = new EngineOutput { Objects = input.Items.Count, UnclassifiedObjects = input.UnclassifiedObjects };
        var frame = input.Frame;
        if (frame.Blank) return output;
        var rect = new Rectangle3d(Plane.WorldXY, new Interval(0, frame.Width), new Interval(0, frame.Height)).ToNurbsCurve();
        input.Materialize();
        foreach (var item in input.Items) item.Box = item.Geometry.GetBoundingBox(frame.Plane);
        ComputeCut(input, output, rect);
        if (!input.CutOnly)
        {
            var mask = new RegionMask(output.Regions, input.Tolerance);
            ComputeSeen(input, output, rect, mask);
            if (frame.Opposite) ComputeOpposite(input, output, rect, mask);
        }
        // 선은 직선·호·폴리라인으로 정리한다(CAD에서 스플라인이 아니라 LINE·ARC·LWPOLYLINE이 되게).
        for (var i = 0; i < output.Lines.Count; i++)
            output.Lines[i] = output.Lines[i] with { Curve = Simplify(output.Lines[i].Curve, input.Tolerance) };
        if (input.SkippedObjects > 0) output.Warnings.Add($"도면화할 수 없는 종류의 개체 {input.SkippedObjects}개를 건너뛰었습니다.");
        if (input.NotCurveObjects > 0)
            output.Warnings.Add($"수직면으로 보는 분류(대지경계선)에 곡선이 아닌 개체 {input.NotCurveObjects}개가 있어 그리지 않았습니다. 경계는 곡선으로 그려 주세요.");
        output.Seconds = watch.Elapsed.TotalSeconds;
        return output;
    }

    /// <summary>
    /// 같은 모양을 가장 단순한 종류의 곡선으로 바꾼다: 직선, 원·호, 폴리라인, 그리고 이들의 이음.
    /// 어느 것도 아니면(자유 곡선) 그대로 둔다.
    /// </summary>
    public static Curve Simplify(Curve curve, double tolerance)
    {
        var simple = SimplifyOne(curve, tolerance);
        if (simple is not null) return simple;
        // 여러 조각이 이어진 곡선은 조각마다 정리해 다시 잇는다.
        var pieces = curve.DuplicateSegments();
        if (pieces is null || pieces.Length < 2) return curve;
        var joined = new PolyCurve();
        foreach (var piece in pieces)
            if (!joined.AppendSegment(SimplifyOne(piece, tolerance) ?? piece)) return curve;
        return joined.IsValid ? joined : curve;
    }

    private static Curve? SimplifyOne(Curve curve, double tolerance)
    {
        if (curve is LineCurve or ArcCurve or PolylineCurve) return curve;
        if (!curve.IsClosed && curve.IsLinear(tolerance)) return new LineCurve(curve.PointAtStart, curve.PointAtEnd);
        if (curve.TryGetPolyline(out var polyline) && polyline.Count >= 2)
        {
            polyline.MergeColinearSegments(RhinoMath.ToRadians(0.01), true);
            return polyline.Count == 2 ? new LineCurve(polyline[0], polyline[1]) : new PolylineCurve(polyline);
        }
        if (curve.IsClosed && curve.TryGetCircle(out var circle, tolerance)) return new ArcCurve(circle);
        if (!curve.IsClosed && curve.TryGetArc(out var arc, tolerance)) return new ArcCurve(arc);
        return null;
    }

    // 분류가 없으면 빈 글을 열쇠로 쓴다.
    private static string Key(ClassDef? cls) => cls?.Id ?? "";

    private static void ComputeCut(EngineInput input, EngineOutput output, Curve rect)
    {
        var frame = input.Frame;
        var tol = input.Tolerance;
        var toDrawing = frame.ToDrawing;
        var flatten = Transform.PlanarProjection(Plane.WorldXY);
        var regions = new Dictionary<string, List<Brep>>();
        var classes = new Dictionary<string, ClassDef?>();
        var failed = 0;
        // 자르는 면에 개체의 면이 놓여 있으면(창의 옆면이나 창대, 슬래브의 윗면에 꼭 맞춘 자리) 그 자리의 단면은 정해지지 않는다.
        // 단면은 자르는 면의 바로 뒤(보는 쪽)에 있는 것을 그린다: 그 개체는 허용오차의 열 배만큼 들어간 자리에서 자른다.
        var behind = frame.Plane;
        behind.Origin += frame.ViewDir * tol * 10;
        var onPlane = new SortedSet<string>();
        var onPlaneCount = 0;

        foreach (var item in input.Items)
        {
            if (item.Class is { Vertical: true })
            {
                CutVertical(input, output, rect, item);
                continue;
            }
            var box = item.Box;
            if (box.Min.Z > tol || box.Max.Z < -tol) continue;
            Curve[]? cuts = null;
            switch (item.Geometry)
            {
                case Brep brep:
                    var plane = frame.Plane;
                    if (HasFaceOn(brep, plane, tol))
                    {
                        plane = behind;
                        onPlaneCount++;
                        onPlane.Add(item.Class?.Name ?? "미분류");
                    }
                    if (!Intersection.BrepPlane(brep, plane, tol, out cuts, out _)) cuts = null;
                    break;
                case Mesh mesh:
                    cuts = Intersection.MeshPlane(mesh, frame.Plane)?.Select(p => (Curve)p.ToPolylineCurve()).ToArray();
                    break;
            }
            if (cuts is null || cuts.Length == 0) continue;
            var joined = Curve.JoinCurves(cuts, tol * 2);
            var closed = new List<Curve>();
            // 잘린 면을 그리는 분류: '계단 채움'을 켠 도면에서 계단은 구조체처럼 그려지고 슬래브와 한 덩어리가 된다.
            var cutClass = DrawingRules.CutClass(input.Standard, item.Class, frame.Data.StairFill);
            var layer = DrawingRules.LayerFor(input.Standard, cutClass, LineKind.Cut, input.Mode);
            foreach (var curve in joined)
            {
                curve.Transform(toDrawing);
                curve.Transform(flatten);
                if (item.Solid && curve.IsClosed) closed.Add(curve);
                else if (layer is not null) AddClipped(output, curve, rect, frame, tol, layer, LineKind.Cut);
            }
            if (closed.Count == 0) continue;
            var planar = Brep.CreatePlanarBreps(closed, tol);
            if (planar is null || planar.Length == 0)
            {
                // 영역을 만들지 못하면 선만 그린다.
                failed++;
                if (layer is not null) foreach (var curve in closed) AddClipped(output, curve, rect, frame, tol, layer, LineKind.Cut);
                continue;
            }
            var key = Key(cutClass);
            classes[key] = cutClass;
            if (!regions.TryGetValue(key, out var list)) regions[key] = list = new List<Brep>();
            list.AddRange(planar);
        }
        if (failed > 0) output.Warnings.Add($"절단면 영역을 만들지 못한 개체 {failed}개는 선만 그렸습니다.");
        if (onPlaneCount > 0)
            output.Warnings.Add($"자르는 면이 개체 {onPlaneCount}개의 면과 겹칩니다({string.Join(", ", onPlane)}). 그 개체는 자르는 면의 바로 뒤(보는 쪽)에서 잘랐습니다. " +
                "다른 쪽이 그려져야 하면 자르는 자리를 조금 옮기세요(joho_section_update).");

        var rectBrep = Brep.CreatePlanarBreps(rect, tol)?.FirstOrDefault();
        foreach (var (key, list) in regions)
        {
            var cls = classes[key];
            var layer = DrawingRules.LayerFor(input.Standard, cls, LineKind.Cut, input.Mode);
            // 맞닿은 개체(같은 분류)는 하나로 합쳐 사이의 선을 없앤다.
            var merged = list;
            if (list.Count > 1)
            {
                Brep[]? union = null;
                try { union = Brep.CreatePlanarUnion(list, Plane.WorldXY, tol); }
                catch (Exception) { union = null; }
                if (union is { Length: > 0 }) merged = union.ToList();
                else output.Warnings.Add($"'{cls?.Name ?? "미분류"}' 절단면을 합치지 못해 개체별로 그렸습니다.");
            }
            foreach (var region in merged)
            {
                foreach (var face in region.Faces)
                {
                    var outer = face.OuterLoop?.To3dCurve();
                    if (outer is null) continue;
                    var holes = face.Loops.Where(l => l.LoopType == BrepLoopType.Inner).Select(l => l.To3dCurve()).Where(c => c is not null).ToList();
                    if (layer is not null)
                    {
                        AddClipped(output, outer, rect, frame, tol, layer, LineKind.Cut);
                        foreach (var hole in holes) AddClipped(output, hole, rect, frame, tol, layer, LineKind.Cut);
                    }
                }
                // 채움·미리보기용 영역은 사각형으로 잘라 둔다.
                foreach (var clipped in ClipRegion(region, rectBrep, frame, tol))
                {
                    foreach (var face in clipped.Faces)
                    {
                        var outer = face.OuterLoop?.To3dCurve();
                        if (outer is null) continue;
                        var holes = face.Loops.Where(l => l.LoopType == BrepLoopType.Inner).Select(l => l.To3dCurve()).Where(c => c is not null).ToList();
                        output.Regions.Add(new DrawRegion(outer, holes, cls));
                    }
                }
            }
        }
    }

    /// <summary>
    /// 수직면 분류(대지경계선)의 곡선: 곡선을 위아래로 세운 면이 절단면에 잘린 선을 그린다.
    /// 평면에서는 곡선 그대로, 단면·입면에서는 절단면이 곡선을 지나는 자리의 수직선이 된다.
    /// </summary>
    /// <summary>개체의 평평한 면 가운데 자르는 면 위에 놓인 것이 있는가.</summary>
    private static bool HasFaceOn(Brep brep, Plane cut, double tol)
    {
        foreach (var face in brep.Faces)
        {
            if (!face.TryGetPlane(out var plane, tol)) continue;
            if (Math.Abs(Math.Abs(plane.Normal * cut.Normal) - 1) > 1e-9) continue;
            if (Math.Abs(cut.DistanceTo(plane.Origin)) <= tol) return true;
        }
        return false;
    }

    private static void CutVertical(EngineInput input, EngineOutput output, Curve rect, EngineItem item)
    {
        if (item.Geometry is not Curve curve) return;
        var frame = input.Frame;
        var tol = input.Tolerance;
        var layer = DrawingRules.LayerFor(input.Standard, item.Class, LineKind.Cut, input.Mode);
        if (layer is null) return;
        // 단면 사각형이 걸친 높이를 넉넉히 덮는 만큼만 세운다.
        var heights = new[] { frame.Plane.PointAt(0, 0).Z, frame.Plane.PointAt(frame.Width, 0).Z, frame.Plane.PointAt(0, frame.Height).Z, frame.Plane.PointAt(frame.Width, frame.Height).Z };
        double low = heights.Min() - 1000, high = heights.Max() + 1000;
        var foot = curve.DuplicateCurve();
        foot.Transform(Transform.PlanarProjection(new Plane(new Point3d(0, 0, low), Vector3d.ZAxis)));
        var wall = Surface.CreateExtrusion(foot, new Vector3d(0, 0, high - low))?.ToBrep();
        if (wall is null) return;
        if (!Intersection.BrepPlane(wall, frame.Plane, tol, out var cuts, out _) || cuts is null) return;
        var toDrawing = frame.ToDrawing;
        var flatten = Transform.PlanarProjection(Plane.WorldXY);
        foreach (var cut in Curve.JoinCurves(cuts, tol * 2))
        {
            cut.Transform(toDrawing);
            cut.Transform(flatten);
            AddClipped(output, cut, rect, frame, tol, layer, LineKind.Cut);
        }
    }

    private static IEnumerable<Brep> ClipRegion(Brep region, Brep? rectBrep, SectionFrame frame, double tol)
    {
        var box = region.GetBoundingBox(true);
        if (box.Max.X < -tol || box.Min.X > frame.Width + tol || box.Max.Y < -tol || box.Min.Y > frame.Height + tol) yield break;
        var inside = box.Min.X >= -tol && box.Max.X <= frame.Width + tol && box.Min.Y >= -tol && box.Max.Y <= frame.Height + tol;
        if (inside || rectBrep is null) { yield return region; yield break; }
        Brep[]? clipped = null;
        try { clipped = Brep.CreatePlanarIntersection(region, rectBrep, Plane.WorldXY, tol); }
        catch (Exception) { clipped = null; }
        if (clipped is null) yield break;
        foreach (var brep in clipped) yield return brep;
    }

    private static HiddenLineDrawingParameters Parameters(EngineInput input)
    {
        var frame = input.Frame;
        // 결과는 카메라 좌표로 나온다. 카메라 축이 단면 원점을 지나고 위 방향이 단면 Y면, 결과 XY가 곧 도면 좌표다.
        var distance = Math.Max(frame.Opposite ? frame.Data.OppositeDepth : 0, 1000) * 2 + 10_000;
        var viewport = new ViewportInfo { IsParallelProjection = true };
        viewport.SetCameraLocation(frame.Plane.Origin + frame.Plane.ZAxis * distance);
        viewport.SetCameraDirection(frame.ViewDir);
        viewport.SetCameraUp(frame.Plane.YAxis);
        var half = Math.Max(frame.Width, frame.Height) * 4 + 10_000;
        viewport.SetFrustum(-half, half, -half, half, 1, distance + frame.Depth + 10_000);
        var parameters = new HiddenLineDrawingParameters
        {
            AbsoluteTolerance = input.Tolerance,
            Flatten = true,
            IncludeHiddenCurves = false,
            IncludeTangentEdges = false,
            IncludeTangentSeams = false,
        };
        parameters.SetViewport(viewport);
        return parameters;
    }

    private static void ComputeSeen(EngineInput input, EngineOutput output, Curve rect, RegionMask mask)
    {
        var frame = input.Frame;
        var tol = input.Tolerance;
        var parameters = Parameters(input);
        // 은선 제거의 클리핑 평면은 법선 반대쪽을 남긴다. 절단면 뒤(보는 방향 쪽)만 남긴다.
        parameters.AddClippingPlane(frame.Plane);
        if (frame.Depth < SectionFrame.UnlimitedDepth)
            parameters.AddClippingPlane(new Plane(frame.Plane.Origin + frame.ViewDir * frame.Depth, -frame.Plane.XAxis, frame.Plane.YAxis));
        var count = 0;
        for (var i = 0; i < input.Items.Count; i++)
        {
            if (input.Items[i].Class is { Vertical: true }) continue;
            var box = input.Items[i].Box;
            if (box.Min.Z > tol || box.Max.Z < -frame.Depth - tol) continue;
            if (parameters.AddGeometry(input.Items[i].Geometry, Transform.Identity, i)) count++;
        }
        if (count == 0) return;
        var drawing = HiddenLineDrawing.Compute(parameters, Threads);
        if (drawing is null) { output.Warnings.Add("보이는 선을 계산하지 못했습니다."); return; }
        var first = output.Lines.Count;
        // 보이는 선마다 그 선이 나온 개체(Items의 번호). 외곽선으로 바꿀 때 본다.
        var owners = new List<int>();
        foreach (var segment in drawing.Segments)
        {
            if (segment.SegmentVisibility != HiddenLineDrawingSegment.Visibility.Visible) continue;
            var parent = segment.ParentCurve;
            if (parent is null || parent.SilhouetteType == SilhouetteType.SectionCut) continue;
            if (parent.SourceObject?.Tag is not int index) continue;
            var layer = DrawingRules.LayerFor(input.Standard, input.Items[index].Class, LineKind.Seen, input.Mode);
            if (layer is null) continue;
            var curve = segment.CurveGeometry?.DuplicateCurve();
            if (curve is null) continue;
            var before = output.Lines.Count;
            AddClipped(output, curve, rect, frame, tol, layer, LineKind.Seen, mask);
            for (var n = before; n < output.Lines.Count; n++) owners.Add(index);
        }
        if (frame.Data.Outline) ApplyOutline(input, output, rect, first, owners);
    }

    /// <summary>
    /// 외곽선. 배경이 아니고 이 도면에 선이 그려진 것(면이 있는 것)에서 도면에 들어오는 부분만 남겨 은선 제거를 한 번 더 하고,
    /// 그 덩어리(잘린 면 포함)를 밖에서 감싸는 선을 얻는다. 이미 그려진 보이는 선 가운데 그 선 위에 놓인 부분을
    /// 외곽선 레이어로 보낸다(선을 더 그리지 않는다. 겹친 선이 생기지 않는다).
    /// 덩어리 안쪽에 뚫린 곳(깊이 끝에서 비어 보이는 방 안, 관통한 구멍)의 테두리는 외곽선이 아니다.
    /// 배경에 가려진 곳과 절단면 안은 보이는 선이 없으므로 외곽선도 없다.
    /// </summary>
    private static void ApplyOutline(EngineInput input, EngineOutput output, Curve rect, int first, List<int> owners)
    {
        var frame = input.Frame;
        var tol = input.Tolerance;
        // Rhino가 알려 주는 '장면의 윤곽'은 클리핑 평면으로 잘라 내기 전의 장면에서 정해진다.
        // 그래서 여기서는 클리핑 평면을 쓰지 않고, 자르는 면과 깊이 끝에 걸친 개체를 미리 잘라서 넣는다.
        var parameters = Parameters(input);
        // 덩어리에 드는 것은 이 도면에 선이 그려진 것뿐이다. 배경에 다 가려진 것(땅속의 기초)까지 넣으면
        // 배경을 빼고 보는 이 계산에서는 그것이 드러나 덩어리가 넓어지고, 건물의 선이 테두리에서 벗어난다.
        var drawn = new HashSet<int>(owners);
        var count = 0;
        for (var i = 0; i < input.Items.Count; i++)
        {
            var item = input.Items[i];
            if (item.Class is { Backdrop: true } || !drawn.Contains(i)) continue;
            foreach (var part in Within(item, frame, tol))
                if (parameters.AddGeometry(part, Transform.Identity, 0)) count++;
        }
        if (count == 0) return;
        var drawing = HiddenLineDrawing.Compute(parameters, Threads);
        if (drawing is null) { output.Warnings.Add("외곽선을 계산하지 못했습니다."); return; }
        // 두 번의 은선 제거에서 같은 모서리는 같은 자리에 나온다. 계산 오차만큼만 여유를 둔다.
        var near = tol * 10;
        // 덩어리의 테두리: 장면의 윤곽과 잘린 면의 테두리.
        var bounds = new List<Curve>();
        foreach (var segment in drawing.Segments)
        {
            if (!segment.IsSceneSilhouette || segment.SegmentVisibility != HiddenLineDrawingSegment.Visibility.Visible) continue;
            if (segment.CurveGeometry?.DuplicateCurve() is { } curve) bounds.Add(curve);
        }
        foreach (var region in output.Regions)
            if (region.Class is not { Backdrop: true }) bounds.Add(region.Outer);
        if (bounds.Count == 0) return;
        // 테두리들이 둘러싼 곳을 모두 합치면 안쪽 구멍이 메워지고 밖에서 감싸는 선만 남는다.
        CurveBooleanRegions? merged = null;
        try { merged = Curve.CreateBooleanRegions(bounds, Plane.WorldXY, true, near); }
        catch (Exception) { merged = null; }
        var edges = new List<(Curve Curve, BoundingBox Box)>();
        for (var r = 0; r < (merged?.RegionCount ?? 0); r++)
        {
            var loops = merged!.RegionCurves(r);
            if (loops is null || loops.Length == 0) continue;
            // 한 조각의 테두리가 여럿이면 가장 큰 것이 바깥 테두리다.
            var outer = loops.OrderByDescending(c => c.GetBoundingBox(true).Diagonal.Length).First();
            foreach (var piece in ClipToRect(outer, rect, frame.Width, frame.Height, tol)) edges.Add((piece, piece.GetBoundingBox(true)));
        }
        if (edges.Count == 0) { output.Warnings.Add("외곽선을 계산하지 못했습니다(덩어리의 테두리가 닫히지 않습니다)."); return; }
        bool OnEdge(Point3d point)
        {
            foreach (var (curve, box) in edges)
            {
                if (point.X < box.Min.X - near || point.X > box.Max.X + near || point.Y < box.Min.Y - near || point.Y > box.Max.Y + near) continue;
                if (curve.ClosestPoint(point, out _, near)) return true;
            }
            return false;
        }
        var total = output.Lines.Count;
        for (var i = first; i < total; i++)
        {
            var cls = input.Items[owners[i - first]].Class;
            if (cls is { Backdrop: true }) continue;
            var line = output.Lines[i];
            var layer = DrawingRules.LayerFor(input.Standard, cls, LineKind.Outline, input.Mode);
            if (layer is null || layer.Equals(line.Layer, StringComparison.OrdinalIgnoreCase)) continue;
            var box = line.Curve.GetBoundingBox(true);
            var cuts = new List<double>();
            var touches = false;
            foreach (var (curve, edgeBox) in edges)
            {
                if (box.Max.X < edgeBox.Min.X - near || box.Min.X > edgeBox.Max.X + near || box.Max.Y < edgeBox.Min.Y - near || box.Min.Y > edgeBox.Max.Y + near) continue;
                var events = Intersection.CurveCurve(line.Curve, curve, near, near);
                if (events is null) continue;
                foreach (var e in events)
                {
                    touches = true;
                    cuts.Add(e.ParameterA);
                    if (e.IsOverlap) cuts.Add(e.OverlapA.T1);
                }
            }
            if (!touches) continue;
            var pieces = line.Curve.Split(cuts);
            if (pieces is null || pieces.Length == 0) pieces = new[] { line.Curve };
            var kept = false;
            foreach (var piece in pieces)
            {
                if (piece.GetLength() < tol * 2) continue;
                var on = OnEdge(piece.PointAtNormalizedLength(0.25)) && OnEdge(piece.PointAtNormalizedLength(0.5)) && OnEdge(piece.PointAtNormalizedLength(0.75));
                var part = on ? new DrawLine(piece, layer, LineKind.Outline) : line with { Curve = piece };
                if (kept) output.Lines.Add(part);
                else { output.Lines[i] = part; kept = true; }
            }
        }
    }

    /// <summary>
    /// 개체에서 도면에 들어오는 부분(자르는 면 뒤, 깊이 안쪽). 걸친 것은 잘라서 돌려준다. 곡선은 덩어리가 아니므로 없다.
    /// </summary>
    private static IEnumerable<GeometryBase> Within(EngineItem item, SectionFrame frame, double tol)
    {
        if (item.Geometry is not (Brep or Mesh)) return Array.Empty<GeometryBase>();
        IEnumerable<GeometryBase> parts = new[] { item.Geometry };
        // 평면의 법선 반대쪽을 남긴다. 자르는 면의 법선은 보는 사람 쪽, 깊이 끝의 법선은 보는 방향이다.
        parts = parts.SelectMany(g => Keep(g, frame.Plane, tol));
        if (frame.Depth < SectionFrame.UnlimitedDepth)
        {
            var far = new Plane(frame.Plane.Origin + frame.ViewDir * frame.Depth, frame.ViewDir);
            parts = parts.SelectMany(g => Keep(g, far, tol));
        }
        return parts.ToList();
    }

    /// <summary>
    /// 형상에서 평면의 법선 반대쪽에 있는 부분. 평면에 걸쳤으면 자른다.
    /// 걸쳤는지는 형상에 꼭 맞는 상자로 본다. 느슨한 상자(면을 이루는 곡면 전체의 상자)는 구멍을 뚫거나 잘라 만든
    /// 형상에서 실제보다 커서, 평면에 닿지 않는 것을 걸친 것으로 보게 된다(그러면 자를 것이 없어 통째로 빠진다).
    /// </summary>
    private static IEnumerable<GeometryBase> Keep(GeometryBase geometry, Plane cutter, double tol)
    {
        var box = geometry.GetBoundingBox(true);
        if (!box.IsValid) return Array.Empty<GeometryBase>();
        double min = double.MaxValue, max = double.MinValue;
        foreach (var corner in box.GetCorners())
        {
            var d = cutter.DistanceTo(corner);
            min = Math.Min(min, d);
            max = Math.Max(max, d);
        }
        if (min >= -tol) return Array.Empty<GeometryBase>();
        if (max <= tol) return new[] { geometry };
        GeometryBase[]? kept = null;
        try
        {
            kept = geometry switch
            {
                Brep brep => brep.Trim(cutter, tol),
                Mesh mesh => (mesh.Split(cutter) ?? Array.Empty<Mesh>()).Where(m => cutter.DistanceTo(m.GetBoundingBox(true).Center) < 0).ToArray(),
                _ => null,
            };
        }
        catch (Exception) { kept = null; }
        if (kept is { Length: > 0 }) return kept;
        // 잘리지 않았다. 덩어리에서 빼지 않고, 남길 쪽에 더 많이 있으면 통째로 둔다.
        return cutter.DistanceTo(box.Center) < 0 ? new[] { geometry } : Array.Empty<GeometryBase>();
    }

    private static void ComputeOpposite(EngineInput input, EngineOutput output, Curve rect, RegionMask mask)
    {
        var frame = input.Frame;
        var tol = input.Tolerance;
        var depth = frame.Data.OppositeDepth;
        var parameters = Parameters(input);
        // 절단면 앞쪽(보는 사람 쪽)으로 depth까지만 남긴다. 먼 쪽 평면이 0번, 절단면이 1번이다.
        const int farPlane = 0;
        parameters.AddClippingPlane(new Plane(frame.Plane.Origin + frame.Plane.ZAxis * depth, frame.Plane.XAxis, frame.Plane.YAxis));
        parameters.AddClippingPlane(new Plane(frame.Plane.Origin, -frame.Plane.XAxis, frame.Plane.YAxis));
        var count = 0;
        for (var i = 0; i < input.Items.Count; i++)
        {
            if (input.Items[i].Class is { Vertical: true }) continue;
            var box = input.Items[i].Box;
            if (box.Max.Z < -tol || box.Min.Z > depth + tol) continue;
            if (parameters.AddGeometry(input.Items[i].Geometry, Transform.Identity, i)) count++;
        }
        if (count == 0) return;
        var drawing = HiddenLineDrawing.Compute(parameters, Threads);
        if (drawing is null) { output.Warnings.Add("반대편 선을 계산하지 못했습니다."); return; }
        foreach (var segment in drawing.Segments)
        {
            if (segment.SegmentVisibility != HiddenLineDrawingSegment.Visibility.Visible) continue;
            var parent = segment.ParentCurve;
            if (parent is null) continue;
            if (parent.SilhouetteType == SilhouetteType.SectionCut)
            {
                // 절단면에서 잘린 선은 이미 절단선으로 그렸다. 반대편 범위의 끝에서 잘린 꼴은 윤곽으로 그린다
                // (범위가 개체 중간에서 끝나도 그 개체의 테두리가 빠지지 않게).
                if (parent.ClippingPlaneIndex != farPlane) continue;
            }
            // 반대편은 개체의 윤곽만 그린다(안쪽 모서리까지 그리면 도면이 어지럽다).
            else if (!segment.IsSceneSilhouette && !IsOutline(parent.SilhouetteType)) continue;
            if (parent.SourceObject?.Tag is not int index) continue;
            var layer = DrawingRules.LayerFor(input.Standard, input.Items[index].Class, LineKind.Opposite, input.Mode);
            if (layer is null) continue;
            var curve = segment.CurveGeometry?.DuplicateCurve();
            if (curve is null) continue;
            AddClipped(output, curve, rect, frame, tol, layer, LineKind.Opposite, mask);
        }
    }

    /// <summary>개체의 윤곽을 이루는 선인가(안쪽 모서리가 아닌가).</summary>
    private static bool IsOutline(SilhouetteType type) => type is SilhouetteType.Projecting or SilhouetteType.TangentProjects
        or SilhouetteType.Tangent or SilhouetteType.Crease or SilhouetteType.Boundary;

    // ---- 사각형으로 자르기

    private static void AddClipped(EngineOutput output, Curve curve, Curve rect, SectionFrame frame, double tol, string layer, LineKind kind, RegionMask? mask = null)
    {
        foreach (var inRect in ClipToRect(curve, rect, frame.Width, frame.Height, tol))
        {
            foreach (var piece in mask is null ? new[] { inRect } : mask.Outside(inRect))
            {
                if (piece.GetLength() < tol * 2) continue;
                output.Lines.Add(new DrawLine(piece, layer, kind));
            }
        }
    }

    /// <summary>곡선에서 사각형 [0,w]×[0,h] 안쪽 부분만 남긴다. 곡선은 XY 평면에 있어야 한다.</summary>
    public static IEnumerable<Curve> ClipToRect(Curve curve, Curve rect, double width, double height, double tol)
    {
        var box = curve.GetBoundingBox(true);
        if (!box.IsValid) yield break;
        if (box.Max.X < -tol || box.Min.X > width + tol || box.Max.Y < -tol || box.Min.Y > height + tol) yield break;
        if (box.Min.X >= -tol && box.Max.X <= width + tol && box.Min.Y >= -tol && box.Max.Y <= height + tol)
        {
            yield return curve;
            yield break;
        }
        var events = Intersection.CurveCurve(curve, rect, tol, tol);
        var parameters = new List<double>();
        if (events is not null)
        {
            foreach (var e in events)
            {
                parameters.Add(e.ParameterA);
                if (e.IsOverlap) parameters.Add(e.OverlapA.T1);
            }
        }
        var pieces = parameters.Count == 0 ? new[] { curve } : curve.Split(parameters);
        if (pieces is null || pieces.Length == 0) pieces = new[] { curve };
        foreach (var piece in pieces)
        {
            var mid = piece.PointAtNormalizedLength(0.5);
            if (mid.X >= -tol && mid.X <= width + tol && mid.Y >= -tol && mid.Y <= height + tol) yield return piece;
        }
    }
}

/// <summary>
/// 절단면은 불투명하다. 절단면 영역 안(과 그 테두리 위)에 놓이는 보이는 선·반대편 선을 지운다.
/// 겹쳐 모델링된 개체가 절단면 너머로 비쳐 보이거나, 절단선 밑에 가는 선이 겹쳐 그려지는 것을 막는다.
/// </summary>
internal sealed class RegionMask
{
    private readonly List<(Curve Outer, IReadOnlyList<Curve> Holes, BoundingBox Box)> regions = new();
    private readonly double tol;

    public RegionMask(IEnumerable<DrawRegion> source, double tolerance)
    {
        tol = tolerance;
        foreach (var region in source) regions.Add((region.Outer, region.Holes, region.Outer.GetBoundingBox(true)));
    }

    public IEnumerable<Curve> Outside(Curve curve)
    {
        if (regions.Count == 0) return new[] { curve };
        var pieces = new List<Curve> { curve };
        var box = curve.GetBoundingBox(true);
        foreach (var region in regions)
        {
            if (box.Max.X < region.Box.Min.X - tol || box.Min.X > region.Box.Max.X + tol ||
                box.Max.Y < region.Box.Min.Y - tol || box.Min.Y > region.Box.Max.Y + tol) continue;
            var next = new List<Curve>();
            foreach (var piece in pieces)
            {
                var parameters = new List<double>();
                Cut(piece, region.Outer, parameters);
                foreach (var hole in region.Holes) Cut(piece, hole, parameters);
                var parts = parameters.Count == 0 ? null : piece.Split(parameters);
                if (parts is null || parts.Length == 0) parts = new[] { piece };
                foreach (var part in parts)
                    if (!Covers(region, part.PointAtNormalizedLength(0.5))) next.Add(part);
            }
            pieces = next;
            if (pieces.Count == 0) break;
        }
        return pieces;
    }

    private void Cut(Curve curve, Curve boundary, List<double> parameters)
    {
        var events = Intersection.CurveCurve(curve, boundary, tol, tol);
        if (events is null) return;
        foreach (var e in events)
        {
            parameters.Add(e.ParameterA);
            if (e.IsOverlap) parameters.Add(e.OverlapA.T1);
        }
    }

    private bool Covers((Curve Outer, IReadOnlyList<Curve> Holes, BoundingBox Box) region, Point3d point)
    {
        if (region.Outer.Contains(point, Plane.WorldXY, tol) == PointContainment.Outside) return false;
        foreach (var hole in region.Holes)
            if (hole.Contains(point, Plane.WorldXY, tol) == PointContainment.Inside) return false;
        return true;
    }
}
