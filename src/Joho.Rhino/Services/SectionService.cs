using Joho.Data;
using Joho.Drawing;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace Joho.Services;

/// <summary>그릴 단면 하나: 도면 좌표계(원점 = 왼쪽 아래, X 오른쪽, Y 위, Z 보는 사람 쪽)와 크기.</summary>
public readonly record struct SectionRect(Plane Plane, double Width, double Height)
{
    public bool IsValid => Plane.IsValid && Width >= SectionStore.MinSize && Height >= SectionStore.MinSize;
}

/// <summary>
/// JohoSection을 만드는 방법들. 명령과 MCP가 같은 함수를 쓴다: 점 · 2점 · 3점.
/// 단면이 수평인지 수직인지는 따지지 않는다. 사각형과 보는 방향은 준 점과 기준 평면에서만 나오고,
/// 띄우기·깊이·반대편은 어떤 방향의 단면이든 똑같이 적용된다.
/// </summary>
public static class SectionService
{
    public static readonly string[] PlaneNames = { "xy", "yz", "zx" };

    /// <summary>
    /// 기준 평면(명령에서는 작업 평면, MCP에서는 세계 좌표)의 어느 면에 사각형을 둘지.
    /// xy = 기준 평면을 +Z 쪽에서 본다, zx = −Y 쪽에서 본다(위는 Z), yz = +X 쪽에서 본다(위는 Z).
    /// </summary>
    public static (Vector3d X, Vector3d Y) Axes(Plane basis, string plane) => plane.ToLowerInvariant() switch
    {
        "xy" => (basis.XAxis, basis.YAxis),
        "yz" => (basis.YAxis, basis.ZAxis),
        "zx" => (basis.XAxis, basis.ZAxis),
        _ => throw new ArgumentException("plane은 xy, yz, zx 가운데 하나입니다."),
    };

    /// <summary>점: 그 점이 중심인 사각형.</summary>
    public static SectionRect AtPoint(Point3d center, Plane basis, string plane, double width, double height)
    {
        var (x, y) = Axes(basis, plane);
        return new SectionRect(new Plane(center - x * (width / 2) - y * (height / 2), x, y), width, height);
    }

    /// <summary>2점: 첫 점을 지나고 기준 평면의 그 면과 나란한 평면 위에서, 두 점이 대각 모서리인 사각형.</summary>
    public static SectionRect ByTwoPoints(Point3d first, Point3d second, Plane basis, string plane)
    {
        var (x, y) = Axes(basis, plane);
        var through = new Plane(first, x, y);
        through.ClosestParameter(second, out var u, out var v);
        return new SectionRect(new Plane(through.PointAt(Math.Min(0, u), Math.Min(0, v)), x, y), Math.Abs(u), Math.Abs(v));
    }

    /// <summary>
    /// 3점: 왼쪽 아래 → 오른쪽 아래 → 높이를 정하는 점(밑변에 수직인 성분만 쓴다). 준 그대로다:
    /// 도면의 오른쪽은 첫 점에서 둘째 점으로, 도면의 위는 밑변에서 셋째 점 쪽이다. 세 점이 한 줄이면 null.
    /// </summary>
    public static SectionRect? ByThreePoints(Point3d origin, Point3d right, Point3d up)
    {
        var x = right - origin;
        var width = x.Length;
        if (!x.Unitize()) return null;
        var v = up - origin;
        var y = v - x * (v * x);
        var height = y.Length;
        if (!y.Unitize()) return null;
        return new SectionRect(new Plane(origin, x, y), width, height);
    }

    /// <summary>
    /// 뒤집기와 띄우기. 뒤집기는 같은 사각형을 반대쪽에서 본다(도면의 위는 그대로, 좌우가 바뀐다).
    /// 띄우기는 (뒤집은 뒤의) 보는 사람 쪽으로 절단면을 옮긴다. 평면도라면 바닥을 찍고 절단 높이만큼 올리는 데 쓴다.
    /// </summary>
    public static SectionRect Finish(SectionRect rect, bool flip, double offset)
    {
        var plane = rect.Plane;
        if (flip) plane = new Plane(plane.PointAt(rect.Width, 0), -plane.XAxis, plane.YAxis);
        if (offset != 0) plane.Origin += plane.ZAxis * offset;
        return rect with { Plane = plane };
    }

    /// <summary>
    /// 단면을 만든다. 깊이를 주지 않았거나 0 이하면 보는 방향으로 모델 끝까지다. 반대편은 주지 않으면 끈다.
    /// </summary>
    public static SectionFrame Create(RhinoDoc doc, SectionRect rect, double? depth, bool? opposite, SectionData data)
    {
        if (!rect.Plane.IsValid) throw new ArgumentException("세 점이 한 줄에 있거나 두 점이 같아서 평면을 정할 수 없습니다.");
        data.Opposite = opposite ?? false;
        var reach = depth is > 0 ? depth.Value : DepthToEnd(ModelBounds(doc), rect.Plane);
        return SectionStore.Create(doc, rect.Plane, rect.Width, rect.Height, reach, data);
    }

    /// <summary>
    /// 빈 도면(단면 없는 도면)을 만들고 그 장을 바로 놓는다. 자르는 면이 없으므로 따로 '도면 만들기'를 할 것이 없다:
    /// 도곽과 표제란이 곧 그 도면이다. 패널, 명령, MCP가 모두 이것을 부른다.
    /// </summary>
    public static SectionFrame CreateBlank(RhinoDoc doc, SectionData data)
    {
        var frame = SectionStore.CreateBlank(doc, data);
        DrawingService.Update(doc, frame);
        return SectionStore.Find(doc, frame.Data.Id);
    }

    /// <summary>모델의 범위(JOHO 레이어 제외).</summary>
    public static BoundingBox ModelBounds(RhinoDoc doc)
    {
        var box = BoundingBox.Empty;
        foreach (var obj in doc.Objects.GetObjectList(new ObjectEnumeratorSettings { NormalObjects = true, LockedObjects = true, HiddenObjects = false, IncludeLights = false, IncludeGrips = false }))
        {
            if (obj.ObjectType is ObjectType.ClipPlane or ObjectType.Detail || obj.Attributes.Space != ActiveSpace.ModelSpace) continue;
            if (doc.Layers[obj.Attributes.LayerIndex] is { } layer && JohoDoc.IsJohoLayer(doc, layer)) continue;
            box.Union(obj.Geometry.GetBoundingBox(false));
        }
        return box;
    }

    /// <summary>보는 방향으로 모델(의 범위 상자) 끝까지의 깊이. 100mm 단위로 올린다. 모델이 비었으면 5000.</summary>
    public static double DepthToEnd(BoundingBox model, Plane drawing)
    {
        if (!model.IsValid) return 5000;
        // 도면 좌표의 Z는 보는 사람 쪽이므로, 보는 방향의 끝은 Z가 가장 작은 곳이다.
        var far = model.GetCorners().Min(corner => (corner - drawing.Origin) * drawing.ZAxis);
        return Math.Max(1000, Math.Ceiling((-far + 100) / 100) * 100);
    }
}
