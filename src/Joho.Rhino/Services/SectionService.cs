using Joho.Data;
using Joho.Drawing;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace Joho.Services;

/// <summary>JohoSection을 만드는 세 가지 방법. 명령과 MCP가 함께 쓴다.</summary>
public static class SectionService
{
    public const double DefaultPlanDepth = 2000;

    /// <summary>수평 단면(평면도). 모델의 XY 사각형을 cutZ 높이에서 자른다.</summary>
    /// <param name="lookDown">true면 아래를 본다(보통의 평면도). false면 위를 본다(천장도).</param>
    public static SectionFrame CreateHorizontal(RhinoDoc doc, Point2d a, Point2d b, double cutZ, bool lookDown, double? depth, SectionData data)
    {
        double x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X, b.X), y0 = Math.Min(a.Y, b.Y), y1 = Math.Max(a.Y, b.Y);
        // 아래를 볼 때는 X가 오른쪽·Y가 위. 위를 볼 때는 좌우가 뒤집힌다(북쪽은 그대로 위).
        var plane = lookDown
            ? new Plane(new Point3d(x0, y0, cutZ), Vector3d.XAxis, Vector3d.YAxis)
            : new Plane(new Point3d(x1, y0, cutZ), -Vector3d.XAxis, Vector3d.YAxis);
        return SectionStore.Create(doc, plane, x1 - x0, y1 - y0, depth ?? DefaultPlanDepth, data);
    }

    /// <summary>수직 단면(단면도·입면도). from→to 선을 따라 자르고, 그 선의 왼쪽을 본다.</summary>
    /// <param name="flip">true면 선의 오른쪽을 본다.</param>
    public static SectionFrame CreateVertical(RhinoDoc doc, Point2d from, Point2d to, double bottom, double top, bool flip, double? depth, SectionData data)
    {
        var direction = new Vector3d(to.X - from.X, to.Y - from.Y, 0);
        var width = direction.Length;
        if (width < SectionStore.MinSize) throw new ArgumentException("단면선이 너무 짧습니다.");
        if (top - bottom < SectionStore.MinSize) throw new ArgumentException("단면의 위쪽 높이가 아래쪽보다 높아야 합니다.");
        direction.Unitize();
        var plane = flip
            ? new Plane(new Point3d(to.X, to.Y, bottom), -direction, Vector3d.ZAxis)
            : new Plane(new Point3d(from.X, from.Y, bottom), direction, Vector3d.ZAxis);
        return SectionStore.Create(doc, plane, width, top - bottom, depth ?? SuggestDepth(doc, plane), data);
    }

    /// <summary>임의 평면의 단면. 대각선이나 기울어진 도면도 만들 수 있다.</summary>
    public static SectionFrame CreateOnPlane(RhinoDoc doc, Point3d origin, Vector3d xAxis, Vector3d yAxis, double width, double height, double? depth, SectionData data)
    {
        var plane = new Plane(origin, xAxis, yAxis);
        if (!plane.IsValid) throw new ArgumentException("x_axis와 y_axis가 평면을 이루지 못합니다.");
        return SectionStore.Create(doc, plane, width, height, depth ?? SuggestDepth(doc, plane), data);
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
