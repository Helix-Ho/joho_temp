using System.Drawing;
using Rhino.Display;
using Rhino.Geometry;

namespace Joho.Drawing;

/// <summary>단면 하나의 모양(그리는 데 필요한 것만). 만들기 전의 미리보기에도 쓴다.</summary>
/// <param name="Plane">도면 좌표계: 원점 = 사각형 왼쪽 아래, X 오른쪽, Y 위, Z 보는 사람 쪽.</param>
/// <param name="Depth">보는 방향의 깊이. 정해지지 않았으면 <see cref="SectionFrame.UnlimitedDepth"/> 이상.</param>
/// <param name="OppositeDepth">반대편(보는 사람 쪽) 깊이. 0이면 반대편을 그리지 않는다.</param>
public readonly record struct GlyphShape(Plane Plane, double Width, double Height, double Depth, double OppositeDepth, int Scale, string? Label)
{
    public static GlyphShape Of(SectionFrame frame) =>
        new(frame.Plane, frame.Width, frame.Height, frame.Depth, frame.Opposite ? frame.Data.OppositeDepth : 0, frame.Data.Scale, frame.Data.Name);

    public Vector3d ViewDir => -Plane.ZAxis;
    public bool HasDepth => Depth > 0 && Depth < SectionFrame.UnlimitedDepth;

    /// <summary>사각형의 네 모서리(왼쪽 아래부터 반시계). offset은 보는 사람 쪽이 +.</summary>
    public Point3d[] Corners(double offsetTowardViewer = 0) => new[]
    {
        Plane.PointAt(0, 0, offsetTowardViewer), Plane.PointAt(Width, 0, offsetTowardViewer),
        Plane.PointAt(Width, Height, offsetTowardViewer), Plane.PointAt(0, Height, offsetTowardViewer),
    };

    /// <summary>꼭짓점 화살표의 길이: 짧은 변의 6%, 깊이의 절반을 넘지 않는다.</summary>
    public double ArrowLength
    {
        get
        {
            var length = Math.Min(Width, Height) * 0.06;
            return HasDepth ? Math.Min(length, Depth / 2) : length;
        }
    }

    /// <summary>이 축척에서 종이의 도면 칸이 담는 범위(사각형과 가운데를 맞춘다).</summary>
    public Point3d[] Guide(PaperDef paper)
    {
        var (w, h) = PaperFit.ModelSize(paper, Scale);
        var x0 = (Width - w) / 2;
        var y0 = (Height - h) / 2;
        return new[] { Plane.PointAt(x0, y0), Plane.PointAt(x0 + w, y0), Plane.PointAt(x0 + w, y0 + h), Plane.PointAt(x0, y0 + h) };
    }
}

[Flags]
public enum GlyphParts
{
    None = 0,
    /// <summary>굵은 사각형과 꼭짓점 화살표.</summary>
    Frame = 1,
    /// <summary>화살표 너머, 그리는 깊이까지의 점선 상자.</summary>
    Depth = 2,
    /// <summary>반대편(보는 사람 쪽) 점선 상자.</summary>
    Opposite = 4,
    /// <summary>A3 도면 칸 안내선.</summary>
    Guide = 8,
    /// <summary>이름과 축척.</summary>
    Label = 16,
    Basic = Frame | Label,
    All = Frame | Depth | Opposite | Guide | Label,
}

/// <summary>
/// JohoSection의 모습. 한 가지 색으로 그린다:
/// 굵은 사각형(절단면) → 네 꼭짓점의 짧은 화살표(보는 방향) → 그 너머 점선 상자(그리는 깊이) · 반대편 점선 상자 · A3 안내선.
/// 3D 뷰의 단면과, 명령으로 그리는 동안의 미리보기가 같은 함수를 쓴다.
/// </summary>
public static class SectionGlyph
{
    // 점선 한 토막의 길이와 화살촉의 가장 작은 크기(화면 픽셀).
    // Mac의 Rhino는 DrawPatternedLine의 무늬를 그리지 않고 실선으로 그린다(확인함). 그래서 토막을 직접 나눈다.
    private const double DashPixels = 7;
    private const double MinHeadPixels = 11;
    private const int MaxDashes = 300;

    private static double PixelsPerUnit(DisplayPipeline display, Point3d at) =>
        display.Viewport.GetWorldToScreenScale(at, out var scale) && scale > 1e-12 && !double.IsInfinity(scale) ? scale : 0;

    // 채운 세모 화살촉. 언제나 화면을 향하고, 멀리서도 방향이 읽히게 화면에서 일정 크기 아래로 작아지지 않는다.
    // (Rhino의 DrawArrowHead는 화면에서 너무 가늘게 나온다.)
    private static void Head(DisplayPipeline display, Point3d tip, Vector3d direction, double size, Color color)
    {
        var viewport = display.Viewport;
        var toward = viewport.IsPerspectiveProjection ? tip - viewport.CameraLocation : viewport.CameraDirection;
        var side = Vector3d.CrossProduct(direction, toward);
        // 화살표가 화면을 뚫고 들어가는 방향이면(평면도를 위에서 볼 때) 그릴 것이 없다.
        if (!side.Unitize()) return;
        var scale = PixelsPerUnit(display, tip);
        if (scale > 0) size = Math.Max(size, MinHeadPixels / scale);
        var back = tip - direction * size;
        display.DrawPolygon(new[] { tip, back + side * (size * 0.38), back - side * (size * 0.38) }, color, true);
    }

    // a에서 b까지의 점선. 양 끝은 언제나 선으로 끝나서 모서리가 비지 않는다.
    private static void Dashed(DisplayPipeline display, Point3d a, Point3d b, Color color)
    {
        var length = a.DistanceTo(b);
        if (length < 1e-6) return;
        var scale = PixelsPerUnit(display, (a + b) / 2);
        var dash = scale > 0 ? DashPixels / scale : length / 41;
        var count = Math.Clamp((int)Math.Round((length / dash + 1) / 2), 1, MaxDashes);
        var step = (b - a) / (2 * count - 1);
        var lines = new Line[count];
        for (var i = 0; i < count; i++) lines[i] = new Line(a + step * (2 * i), a + step * (2 * i + 1));
        display.DrawLines(lines, color, 1);
    }

    public static void Draw(DisplayPipeline display, GlyphShape shape, Color color, GlyphParts parts, PaperDef paper)
    {
        var front = shape.Corners();
        var arrow = shape.ArrowLength;
        var view = shape.ViewDir;

        if ((parts & GlyphParts.Frame) != 0)
        {
            display.DrawPolyline(front.Append(front[0]), color, 3);
            if (arrow > 0)
            {
                foreach (var corner in front)
                {
                    var tip = corner + view * arrow;
                    display.DrawLine(corner, tip, color, 2);
                    Head(display, tip, view, arrow * 0.35, color);
                }
            }
        }

        if ((parts & GlyphParts.Depth) != 0 && shape.HasDepth)
        {
            var back = shape.Corners(-shape.Depth);
            for (var i = 0; i < 4; i++)
            {
                // 화살표가 그려진 만큼은 건너뛰고 그 끝에서부터 잇는다.
                var start = (parts & GlyphParts.Frame) != 0 ? front[i] + view * arrow : front[i];
                Dashed(display, start, back[i], color);
                Dashed(display, back[i], back[(i + 1) % 4], color);
            }
        }

        if ((parts & GlyphParts.Opposite) != 0 && shape.OppositeDepth > 0)
        {
            var near = shape.Corners(shape.OppositeDepth);
            for (var i = 0; i < 4; i++)
            {
                Dashed(display, front[i], near[i], color);
                Dashed(display, near[i], near[(i + 1) % 4], color);
            }
        }

        if ((parts & GlyphParts.Guide) != 0 && shape.Scale > 0)
        {
            var guide = shape.Guide(paper);
            display.DrawDottedPolyline(guide, color, true);
            display.Draw2dText($"A3 {PaperFit.ScaleText(shape.Scale)}", color, guide[0], false, 11);
        }

        if ((parts & GlyphParts.Label) != 0 && !string.IsNullOrEmpty(shape.Label))
            display.Draw2dText($"{shape.Label}  {PaperFit.ScaleText(shape.Scale)}", color, front[3], false, 13);
    }

    /// <summary>Draw가 그리는 것 전부의 범위. 뷰가 이 범위를 알아야 화면 앞뒤에서 잘리지 않는다.</summary>
    public static BoundingBox Bounds(GlyphShape shape, GlyphParts parts, PaperDef paper)
    {
        var box = new BoundingBox(shape.Corners());
        if ((parts & GlyphParts.Frame) != 0) box.Union(new BoundingBox(shape.Corners(-shape.ArrowLength)));
        if ((parts & GlyphParts.Depth) != 0 && shape.HasDepth) box.Union(new BoundingBox(shape.Corners(-shape.Depth)));
        if ((parts & GlyphParts.Opposite) != 0 && shape.OppositeDepth > 0) box.Union(new BoundingBox(shape.Corners(shape.OppositeDepth)));
        if ((parts & GlyphParts.Guide) != 0 && shape.Scale > 0) box.Union(new BoundingBox(shape.Guide(paper)));
        return box;
    }
}
