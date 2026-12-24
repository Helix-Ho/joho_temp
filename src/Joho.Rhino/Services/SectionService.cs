using Joho.Data;
using Joho.Drawing;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace Joho.Services;

/// <summary>JohoSection을 만드는 방법들. 명령과 MCP가 함께 쓴다.</summary>
public static class SectionService
{
    public const double DefaultPlanDepth = SectionDefaults.PlanDepth;

    public static bool IsHorizontal(Plane plane) => Math.Abs(plane.ZAxis * Vector3d.ZAxis) > 0.999;

    /// <summary>
    /// 만들기의 공통 끝. 반대편을 정하지 않았으면(null) 수평 단면은 켜고(위쪽 선) 수직 단면은 끈다.
    /// 깊이를 정하지 않았으면 수평 단면은 기본 깊이, 수직 단면은 모델 끝까지다.
    /// </summary>
    private static SectionFrame Make(RhinoDoc doc, Plane plane, double width, double height, double? depth, bool? opposite, SectionData data)
    {
        var horizontal = IsHorizontal(plane);
        data.Opposite = opposite ?? horizontal;
        return SectionStore.Create(doc, plane, width, height, depth ?? (horizontal ? DefaultPlanDepth : SuggestDepth(doc, plane)), data);
    }

    /// <summary>수평 단면(평면도). 모델의 XY 사각형을 cutZ 높이에서 자른다.</summary>
    /// <param name="lookDown">true면 아래를 본다(보통의 평면도). false면 위를 본다(천장도).</param>
    public static SectionFrame CreateHorizontal(RhinoDoc doc, Point2d a, Point2d b, double cutZ, bool lookDown, double? depth, bool? opposite, SectionData data)
    {
        double x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X, b.X), y0 = Math.Min(a.Y, b.Y), y1 = Math.Max(a.Y, b.Y);
        // 아래를 볼 때는 X가 오른쪽·Y가 위. 위를 볼 때는 좌우가 뒤집힌다(북쪽은 그대로 위).
        var plane = lookDown
            ? new Plane(new Point3d(x0, y0, cutZ), Vector3d.XAxis, Vector3d.YAxis)
            : new Plane(new Point3d(x1, y0, cutZ), -Vector3d.XAxis, Vector3d.YAxis);
        return Make(doc, plane, x1 - x0, y1 - y0, depth, opposite, data);
    }

    /// <summary>수직 단면(단면도·입면도). from→to 선을 따라 자르고, 그 선의 왼쪽을 본다.</summary>
    /// <param name="flip">true면 선의 오른쪽을 본다.</param>
    public static SectionFrame CreateVertical(RhinoDoc doc, Point2d from, Point2d to, double bottom, double top, bool flip, double? depth, bool? opposite, SectionData data)
    {
        var direction = new Vector3d(to.X - from.X, to.Y - from.Y, 0);
        var width = direction.Length;
        if (width < SectionStore.MinSize) throw new ArgumentException("단면선이 너무 짧습니다.");
        if (top - bottom < SectionStore.MinSize) throw new ArgumentException("단면의 위쪽 높이가 아래쪽보다 높아야 합니다.");
        direction.Unitize();
        var plane = flip
            ? new Plane(new Point3d(to.X, to.Y, bottom), -direction, Vector3d.ZAxis)
            : new Plane(new Point3d(from.X, from.Y, bottom), direction, Vector3d.ZAxis);
        return Make(doc, plane, width, top - bottom, depth, opposite, data);
    }

    /// <summary>임의 평면의 단면. 대각선이나 기울어진 도면도 만들 수 있다.</summary>
    public static SectionFrame CreateOnPlane(RhinoDoc doc, Point3d origin, Vector3d xAxis, Vector3d yAxis, double width, double height, double? depth, bool? opposite, SectionData data)
    {
        var plane = new Plane(origin, xAxis, yAxis);
        if (!plane.IsValid) throw new ArgumentException("x_axis와 y_axis가 평면을 이루지 못합니다.");
        return Make(doc, plane, width, height, depth, opposite, data);
    }

    /// <summary>
    /// 점 하나로 만드는 단면. 그 점이 사각형의 중심이고, 크기는 그 축척에서 A3에 축선·치수 자리까지 남기고 담기는 크기다.
    /// </summary>
    /// <param name="basis">기준 평면(명령에서는 작업 평면, MCP에서는 세계 좌표).</param>
    /// <param name="plane">"xy" = 기준 평면을 위에서 내려다본다, "zx" = 앞에서(−Y 쪽에서), "yz" = 오른쪽에서(+X 쪽에서).</param>
    public static SectionFrame CreateAtPoint(RhinoDoc doc, Point3d center, Plane basis, string plane, bool flip, double? depth, bool? opposite, SectionData data)
    {
        if (data.Scale <= 0) data.Scale = PaperFit.DefaultScale;
        var (x, y) = plane.ToLowerInvariant() switch
        {
            "xy" => (basis.XAxis, basis.YAxis),
            "yz" => (basis.YAxis, basis.ZAxis),
            "zx" => (basis.XAxis, basis.ZAxis),
            _ => throw new ArgumentException("plane은 xy, yz, zx 가운데 하나입니다."),
        };
        var (width, height) = PaperFit.FitSize(JohoDoc.GetStandard(doc).DefaultPaper, data.Scale);
        var drawing = new Plane(center - x * (width / 2) - y * (height / 2), x, y);
        if (flip) drawing = new Plane(drawing.PointAt(width, 0), -drawing.XAxis, drawing.YAxis);
        return Make(doc, drawing, width, height, depth, opposite, data);
    }

    /// <summary>모델의 범위(JOHO 레이어 제외).</summary>
    public static BoundingBox ModelBounds(RhinoDoc doc, Plane? plane = null)
    {
        var box = BoundingBox.Empty;
        foreach (var obj in doc.Objects.GetObjectList(new ObjectEnumeratorSettings { NormalObjects = true, LockedObjects = true, HiddenObjects = false, IncludeLights = false, IncludeGrips = false }))
        {
            if (obj.ObjectType is ObjectType.ClipPlane or ObjectType.Detail || obj.Attributes.Space != ActiveSpace.ModelSpace) continue;
            if (doc.Layers[obj.Attributes.LayerIndex] is { } layer && JohoDoc.IsJohoLayer(doc, layer)) continue;
            box.Union(plane is { } p ? obj.Geometry.GetBoundingBox(p) : obj.Geometry.GetBoundingBox(false));
        }
        return box;
    }

    /// <summary>보는 방향으로 모델 끝까지 보이는 깊이.</summary>
    public static double SuggestDepth(RhinoDoc doc, Plane drawing)
    {
        var box = ModelBounds(doc, drawing);
        if (!box.IsValid) return 5000;
        // 도면 좌표의 Z는 보는 사람 쪽이므로, 보는 방향의 끝은 Z 최소다.
        return Math.Max(1000, Math.Ceiling((-box.Min.Z + 100) / 100) * 100);
    }
}
