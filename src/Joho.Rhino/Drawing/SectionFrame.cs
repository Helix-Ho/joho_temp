using Rhino.DocObjects;
using Rhino.Geometry;

namespace Joho.Drawing;

/// <summary>
/// JohoSection 하나의 형상. 절단면이자 보는 방향인 사각형과 깊이.
/// 도면 좌표계: 원점 = 사각형 왼쪽 아래, X = 도면 오른쪽, Y = 도면 위, Z = 보는 사람 쪽.
/// 수평이면 평면도, 수직이면 단면도, 건물 밖이면 입면도가 된다. 구분은 없다.
/// </summary>
public sealed class SectionFrame
{
    /// <summary>깊이를 정하지 않은 클리핑 평면을 읽을 때 쓰는 값(mm).</summary>
    public const double UnlimitedDepth = 1_000_000;

    public Guid ObjectId { get; init; }
    public SectionData Data { get; init; } = new();
    public Plane Plane { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }
    /// <summary>절단면에서 보는 방향으로 그리는 깊이.</summary>
    public double Depth { get; init; }
    /// <summary>미리보기로 자르고 있는 뷰포트들.</summary>
    public Guid[] PreviewViewports { get; init; } = Array.Empty<Guid>();

    /// <summary>빈 도면인가(SectionData.Blank). 자르는 면이 없다.</summary>
    public bool Blank => Data.Blank;
    public Vector3d ViewDir => -Plane.ZAxis;
    public bool Opposite => Data.Opposite && Data.OppositeDepth > 0;
    public Point3d Center => Plane.PointAt(Width / 2, Height / 2);

    /// <summary>모델 좌표 → 도면 좌표(XY 평면, 원점 = 사각형 왼쪽 아래).</summary>
    public Transform ToDrawing => Transform.PlaneToPlane(Plane, Plane.WorldXY);
    public Transform ToModel => Transform.PlaneToPlane(Plane.WorldXY, Plane);

    /// <summary>사각형의 네 모서리(왼쪽 아래부터 반시계).</summary>
    public Point3d[] Corners(double offsetTowardViewer = 0) => new[]
    {
        Plane.PointAt(0, 0, offsetTowardViewer), Plane.PointAt(Width, 0, offsetTowardViewer),
        Plane.PointAt(Width, Height, offsetTowardViewer), Plane.PointAt(0, Height, offsetTowardViewer),
    };


    // ---- Rhino의 클리핑 평면과 맞추기
    //
    // 클리핑 평면은 법선 쪽을 남기고, 깊이도 법선 쪽으로 잰다. 그래서 법선 = 보는 방향이다.
    // 도면 좌표계는 (X, Y, 보는 사람 쪽)이 오른손 좌표계여야 하므로 X = −(평면 X), Y = 평면 Y 이고,
    // 도면의 왼쪽 아래는 평면 좌표로 (u 최대, v 최소)다.

    /// <summary>
    /// 빈 도면(단면 없는 도면). 자르는 면도 3D의 개체도 없다: 사각형의 크기는 0이고 ObjectId는 비어 있다.
    /// 도면 목록, 도곽·표제란, 주기, 내보내기, 지우기는 단면이 있는 도면과 같은 길을 간다.
    /// </summary>
    public static SectionFrame OfBlank(SectionData data) =>
        new() { ObjectId = Guid.Empty, Data = data, Plane = Plane.WorldXY, Width = 0, Height = 0, Depth = UnlimitedDepth };

    public static SectionFrame? From(RhinoObject? obj)
    {
        if (obj is not ClippingPlaneObject clip) return null;
        var data = SectionData.Parse(obj.Attributes.GetUserString(JohoKeys.Section));
        if (data is null) return null;
        var surface = clip.ClippingPlaneGeometry;
        var native = surface.Plane;
        var u = surface.GetExtents(0);
        var v = surface.GetExtents(1);
        var origin = native.PointAt(u.Max, v.Min);
        return new SectionFrame
        {
            ObjectId = obj.Id,
            Data = data,
            Plane = new Plane(origin, -native.XAxis, native.YAxis),
            Width = Math.Abs(u.Length),
            Height = Math.Abs(v.Length),
            Depth = surface.PlaneDepthEnabled && surface.PlaneDepth > 0 ? surface.PlaneDepth : UnlimitedDepth,
            PreviewViewports = surface.ViewportIds().Where(id => id != Guid.Empty).ToArray(),
        };
    }

    /// <summary>도면 좌표계에 해당하는 클리핑 평면(크기는 u 0~width, v 0~height).</summary>
    public static Plane NativePlane(Plane drawing, double width) =>
        new(drawing.PointAt(width, 0), -drawing.XAxis, drawing.YAxis);

    /// <summary>개체의 경계 상자(도면 좌표계)가 그리는 부피와 겹치는가.</summary>
    public bool Touches(BoundingBox inFrame, double tolerance)
    {
        if (!inFrame.IsValid) return false;
        if (inFrame.Max.X < -tolerance || inFrame.Min.X > Width + tolerance) return false;
        if (inFrame.Max.Y < -tolerance || inFrame.Min.Y > Height + tolerance) return false;
        var near = Opposite ? Data.OppositeDepth : 0;
        return inFrame.Max.Z >= -Depth - tolerance && inFrame.Min.Z <= near + tolerance;
    }
}
