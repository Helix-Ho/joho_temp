using Joho.Data;
using Joho.Drawing;
using Joho.Services;
using Rhino;
using Rhino.Commands;
using Rhino.Display;
using Rhino.Geometry;
using Rhino.Input;
using Rhino.Input.Custom;

namespace Joho.Commands;

/// <summary>
/// JohoSection: 도면이 될 사각형(절단면이자 보는 방향)을 그린다. 수평이면 평면도, 수직이면 단면도, 건물 밖에 두면 입면도다.
/// 그리는 방식은 셋이다.
/// - 점(기본): 찍은 점을 중심으로, 그 축척에서 A3에 축선·치수 자리까지 남기고 담기는 크기의 사각형.
///   방향은 작업 평면(CPlane)의 XY·YZ·ZX 가운데 고른다.
/// - 2점: 작업 평면과 나란한 사각형의 대각 두 모서리.
/// - 3점: 밑변 두 점과 높이. 어떤 기울기든 된다.
/// 그리는 동안의 미리보기는 완성된 단면과 같은 모습이다.
/// 절단면에서 보는 방향으로 Depth, 반대편(보는 사람 쪽)으로 Above만큼 읽는다. Above는 기본 0(끔)이고 방향과 상관없이 적용된다.
/// 수평 단면(평면도)은 찍은 자리(바닥)에서 CutHeight만큼 위에서 자른다.
/// </summary>
public sealed class JohoSectionCommand : Command
{
    public override string EnglishName => "JohoSection";

    private enum Mode { Point, TwoPoint, ThreePoint }

    private static readonly string[] ModeNames = { "Point", "TwoPoint", "ThreePoint" };
    private static readonly string[] PlaneNames = { "XY", "YZ", "ZX" };

    // 마지막으로 쓴 값(Rhino를 끌 때까지 기억한다)
    private static Mode mode = Mode.Point;
    private static int scale = PaperFit.DefaultScale;
    private static double depth;      // 0 = 자동
    private static double cutHeight = SectionDefaults.CutHeight;
    private static double above;      // 0 = 반대편을 그리지 않는다
    private static bool flip;
    private static int planeIndex;    // PlaneNames의 색인

    /// <summary>이번 실행의 옵션. 점을 받는 동안 사용자가 바꾸면 미리보기에 바로 반영된다.</summary>
    private sealed class Options
    {
        public OptionInteger Scale = new(scale, 1, 100_000);
        public OptionDouble Depth = new(depth, 0, 1e7);
        public OptionDouble CutHeight = new(cutHeight);
        public OptionDouble Above = new(above, 0, 1e7);
        public OptionToggle Flip = new(flip, "No", "Yes");
        private int planeOption = -1;

        public void AddTo(GetPoint get)
        {
            planeOption = -1;
            foreach (var name in ModeNames)
                if (name != ModeNames[(int)mode]) get.AddOption(name);
            get.AddOptionInteger("Scale", ref Scale, "축척의 분모 (200 = 1/200)");
            if (mode == Mode.Point) planeOption = get.AddOptionList("Plane", PlaneNames, planeIndex);
            get.AddOptionToggle("Flip", ref Flip);
            get.AddOptionDouble("CutHeight", ref CutHeight, "평면도의 절단 높이: 찍은 자리(바닥)에서 위로 mm");
            get.AddOptionDouble("Depth", ref Depth, "절단면에서 보는 방향으로 읽는 거리 mm (0 = 자동: 평면도 3000, 그 밖에는 모델 끝까지)");
            get.AddOptionDouble("Above", ref Above, "절단면 반대편(보는 사람 쪽. 평면도라면 위쪽)으로 읽는 거리 mm (0 = 끔)");
        }

        /// <summary>옵션을 골랐을 때. 그리기 방식이 바뀌었으면 true.</summary>
        public bool Picked(GetPoint get)
        {
            var option = get.Option();
            if (option is null) return false;
            if (option.Index == planeOption) planeIndex = option.CurrentListOptionIndex;
            var chosen = Array.IndexOf(ModeNames, option.EnglishName);
            if (chosen < 0) return false;
            mode = (Mode)chosen;
            return true;
        }

        public void Remember()
        {
            scale = Scale.CurrentValue;
            depth = Depth.CurrentValue;
            cutHeight = CutHeight.CurrentValue;
            above = Above.CurrentValue;
            flip = Flip.CurrentValue;
        }
    }

    /// <summary>그릴 단면 하나: 도면 좌표계와 크기.</summary>
    private readonly record struct Rect(Plane Plane, double Width, double Height)
    {
        public bool IsValid => Plane.IsValid && Width >= SectionStore.MinSize && Height >= SectionStore.MinSize;
    }

    private RhinoDoc doc = null!;
    private Options options = null!;
    private PaperDef paper = null!;
    private BoundingBox model;
    private System.Drawing.Color color;

    protected override Result RunCommand(RhinoDoc document, RunMode runMode)
    {
        doc = document;
        options = new Options();
        paper = JohoDoc.GetStandard(doc).DefaultPaper;
        model = SectionService.ModelBounds(doc);
        var layer = doc.Layers.FindByFullPath(JohoKeys.RootLayer + "::" + JohoKeys.SectionLayer, -1);
        color = layer >= 0 ? doc.Layers[layer].Color : SectionStore.DefaultSectionColor;

        Rect rect;
        try
        {
            while (true)
            {
                var result = mode switch
                {
                    Mode.Point => ByPoint(out rect),
                    Mode.TwoPoint => ByTwoPoints(out rect),
                    _ => ByThreePoints(out rect),
                };
                if (result == Result.Nothing) continue; // 방식을 바꿨다
                options.Remember();
                if (result != Result.Success) return result;
                break;
            }
        }
        finally { PreviewConduit.Instance.Pending = null; }

        SectionFrame frame;
        try
        {
            var up = AboveFor(rect);
            var data = new SectionData { Scale = scale };
            if (up > 0) data.OppositeDepth = up;
            frame = SectionService.CreateOnPlane(doc, rect.Plane.Origin, rect.Plane.XAxis, rect.Plane.YAxis, rect.Width, rect.Height,
                DepthFor(rect), up > 0, data);
        }
        catch (ArgumentException error) { RhinoApp.WriteLine("JOHO: " + error.Message); return Result.Failure; }

        // 원근 뷰에서 만들었으면 바로 미리보기를 켠다.
        var viewport = doc.Views.ActiveView?.ActiveViewport;
        if (viewport is { IsPerspectiveProjection: true }) SectionStore.SetPreview(doc, frame, viewport);
        doc.Objects.UnselectAll();
        doc.Objects.Select(frame.ObjectId);
        Rhino.UI.Panels.OpenPanel(UI.JohoPanel.PanelId);
        UI.JohoPanel.RequestSelect(doc, frame.Data.Id);
        RhinoApp.WriteLine($"JOHO: '{frame.Data.Name}' ({frame.Orientation}, {frame.Width:0}×{frame.Height:0}mm, 깊이 {frame.Depth:0}mm{(frame.Opposite ? $", 반대편 {frame.Data.OppositeDepth:0}mm" : "")}, {PaperFit.ScaleText(frame.Data.Scale)}) 을 만들었습니다. 패널의 도면 탭에서 도면을 만드세요.");
        doc.Views.Redraw();
        return Result.Success;
    }

    // ---- 점을 받는 공통 부분

    /// <summary>점 하나를 받는다. 옵션을 바꾸면 다시 묻는다. 방식이 바뀌면 Nothing.</summary>
    private Result Get(string prompt, Action<GetPoint>? setup, Func<Point3d, RhinoViewport?, Rect?> preview, out Point3d point, out RhinoViewport? viewport)
    {
        point = Point3d.Unset;
        viewport = null;
        while (true)
        {
            var get = new GetPoint();
            get.SetCommandPrompt(prompt);
            options.AddTo(get);
            setup?.Invoke(get);
            get.DynamicDraw += (_, e) =>
            {
                if (preview(e.CurrentPoint, e.Viewport) is { IsValid: true } rect) Draw(e.Display, Finish(rect));
            };
            get.MouseMove += (_, e) =>
            {
                // 뷰가 미리보기의 범위를 알아야 화면 앞뒤에서 잘리지 않는다.
                PreviewConduit.Instance.Pending = preview(e.Point, e.Viewport) is { IsValid: true } rect ? Shape(Finish(rect)) : null;
            };
            var got = get.Get();
            if (got == GetResult.Option)
            {
                if (options.Picked(get)) return Result.Nothing;
                continue;
            }
            if (got != GetResult.Point) return Result.Cancel;
            point = get.Point();
            viewport = get.View()?.ActiveViewport ?? doc.Views.ActiveView?.ActiveViewport;
            return Result.Success;
        }
    }

    private void Draw(DisplayPipeline display, Rect rect) =>
        SectionGlyph.Draw(display, Shape(rect), color, GlyphParts.All & ~GlyphParts.Label, paper);

    private GlyphShape Shape(Rect rect) => new(rect.Plane, rect.Width, rect.Height, DepthFor(rect), AboveFor(rect), options.Scale.CurrentValue, null);

    private static bool IsHorizontal(Rect rect) => SectionService.IsHorizontal(rect.Plane);

    /// <summary>뒤집기와 절단 높이를 적용한다. 절단 높이는 수평 단면에만: 보는 방향과 상관없이 세계의 위쪽으로 올린다.</summary>
    private Rect Finish(Rect rect)
    {
        var plane = rect.Plane;
        if (options.Flip.CurrentValue)
            // 같은 사각형을 반대쪽에서 본다: 도면의 위는 그대로, 좌우가 바뀐다.
            plane = new Plane(plane.PointAt(rect.Width, 0), -plane.XAxis, plane.YAxis);
        if (IsHorizontal(rect))
            plane.Origin += Vector3d.ZAxis * options.CutHeight.CurrentValue;
        return rect with { Plane = plane };
    }

    /// <summary>보는 깊이. 옵션이 0이면 자동: 수평이면 평면도의 기본 깊이, 아니면 모델의 끝까지.</summary>
    private double DepthFor(Rect rect)
    {
        if (options.Depth.CurrentValue > 0) return options.Depth.CurrentValue;
        if (IsHorizontal(rect)) return SectionService.DefaultPlanDepth;
        if (!model.IsValid) return 5000;
        // 도면 좌표의 Z는 보는 사람 쪽이므로, 보는 방향의 끝은 Z가 가장 작은 곳이다.
        var far = model.GetCorners().Min(corner => (corner - rect.Plane.Origin) * rect.Plane.ZAxis);
        return Math.Max(1000, Math.Ceiling((-far + 100) / 100) * 100);
    }

    /// <summary>반대편(보는 사람 쪽. 평면도라면 위쪽)으로 읽는 거리. 단면의 방향과 상관없이 적은 값 그대로다. 0이면 끈다.</summary>
    private double AboveFor(Rect rect) => options.Above.CurrentValue;

    private static Plane CPlane(RhinoViewport? viewport) => viewport?.ConstructionPlane() ?? Plane.WorldXY;

    // ---- 점: 중심점 하나

    private Result ByPoint(out Rect rect)
    {
        rect = default;
        var result = Get("단면의 중심점", null, AtPoint, out var center, out var viewport);
        if (result != Result.Success) return result;
        rect = Finish(AtPoint(center, viewport)!.Value);
        return Result.Success;
    }

    /// <summary>
    /// 작업 평면 기준의 방향: XY = 위에서 내려다본다(Top), ZX = Front처럼, YZ = Right처럼.
    /// 크기는 이 축척에서 A3에 담기는 크기(축선과 치수 자리를 남긴다).
    /// </summary>
    private Rect? AtPoint(Point3d center, RhinoViewport? viewport)
    {
        var c = CPlane(viewport);
        var (x, y) = planeIndex switch
        {
            1 => (c.YAxis, c.ZAxis),
            2 => (c.XAxis, c.ZAxis),
            _ => (c.XAxis, c.YAxis),
        };
        var (width, height) = PaperFit.FitSize(paper, options.Scale.CurrentValue);
        return new Rect(new Plane(center - x * (width / 2) - y * (height / 2), x, y), width, height);
    }

    // ---- 2점: 작업 평면과 나란한 사각형의 대각 모서리

    private Result ByTwoPoints(out Rect rect)
    {
        rect = default;
        var result = Get("단면 사각형의 첫 모서리", null, (_, _) => null, out var first, out var viewport);
        if (result != Result.Success) return result;
        var c = CPlane(viewport);
        var plane = new Plane(first, c.XAxis, c.YAxis);
        Rect? Corner(Point3d p, RhinoViewport? _)
        {
            plane.ClosestParameter(p, out var u, out var v);
            return new Rect(new Plane(plane.PointAt(Math.Min(0, u), Math.Min(0, v)), plane.XAxis, plane.YAxis), Math.Abs(u), Math.Abs(v));
        }
        result = Get("반대쪽 모서리", get =>
        {
            get.SetBasePoint(first, false);
            get.Constrain(plane, false);
        }, Corner, out var second, out _);
        if (result == Result.Nothing) return Result.Nothing;
        if (result != Result.Success) return result;
        if (Corner(second, null) is not { IsValid: true } made) { RhinoApp.WriteLine("JOHO: 두 점이 너무 가깝습니다."); return Result.Failure; }
        rect = Finish(made);
        return Result.Success;
    }

    // ---- 3점: 밑변 두 점과 높이

    private Result ByThreePoints(out Rect rect)
    {
        rect = default;
        var result = Get("단면 사각형 밑변의 시작점 (도면에서의 왼쪽 아래)", null, (_, _) => null, out var origin, out _);
        if (result != Result.Success) return result;
        result = Get("밑변의 끝점 (도면에서의 오른쪽 아래)", get =>
        {
            get.SetBasePoint(origin, true);
            get.DrawLineFromPoint(origin, true);
        }, (_, _) => null, out var right, out _);
        if (result != Result.Success) return result;
        if (right.DistanceTo(origin) < SectionStore.MinSize) { RhinoApp.WriteLine("JOHO: 두 점이 너무 가깝습니다."); return Result.Failure; }

        Rect? Up(Point3d p, RhinoViewport? _) => FromThree(origin, right, p);
        result = Get("높이를 정하는 점", get => get.SetBasePoint(origin, false), Up, out var third, out _);
        if (result != Result.Success) return result;
        if (Up(third, null) is not { IsValid: true } made) { RhinoApp.WriteLine("JOHO: 세 점이 한 줄에 있습니다."); return Result.Failure; }
        rect = Finish(made);
        return Result.Success;
    }

    /// <summary>
    /// 밑변과 셋째 점(밑변에 수직인 성분만 쓴다)으로 사각형을 정한다.
    /// 수평이 아닌 사각형은 도면의 위가 세계의 위쪽이 되게 맞춘다(보는 방향은 그대로).
    /// </summary>
    private static Rect? FromThree(Point3d origin, Point3d right, Point3d third)
    {
        var x = right - origin;
        var width = x.Length;
        if (!x.Unitize()) return null;
        var v = third - origin;
        var y = v - x * (v * x);
        var height = y.Length;
        if (!y.Unitize()) return null;
        var plane = new Plane(origin, x, y);
        var horizontal = Math.Abs(plane.ZAxis * Vector3d.ZAxis) > 0.999;
        if (!horizontal && y * Vector3d.ZAxis < -1e-9)
            plane = new Plane(plane.PointAt(width, height), -x, -y);
        return new Rect(plane, width, height);
    }
}
