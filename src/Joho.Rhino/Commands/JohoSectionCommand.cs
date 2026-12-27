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
/// JohoSection: 도면이 될 사각형(절단면이자 보는 방향)을 그린다. 그리는 방식은 셋이다.
/// - 점(기본): 찍은 점을 중심으로, 그 축척에서 A3에 축선·치수 자리까지 남기고 담기는 크기의 사각형.
/// - 2점: 사각형의 대각 두 모서리.
/// - 3점: 왼쪽 아래, 오른쪽 아래, 높이. 어떤 기울기든 되고 찍은 그대로다.
/// 점과 2점은 작업 평면(CPlane)의 XY·YZ·ZX 가운데 고른 면에 놓인다.
/// 옵션은 어떤 방향의 단면에도 똑같이 적용된다(수평·수직을 따지지 않는다):
/// Offset = 찍은 자리에서 보는 사람 쪽으로 띄우기, Depth = 보는 방향으로 읽는 거리(0 = 모델 끝까지),
/// Above = 반대편(보는 사람 쪽)으로 읽는 거리(0 = 끔), Outline = 외곽선(배경이 아닌 것을 합친 덩어리의 바깥선)을 그린다,
/// StairFill = 잘린 계단을 구조체처럼 채운다(계단을 자르는 단면도에서 켠다).
/// 그리는 동안의 미리보기는 완성된 단면과 같은 모습이다.
/// Blank = 단면 없는 빈 도면(도곽과 표제란만 있는 장. 표·범례·주기를 놓는다). 점을 찍지 않고 이름만 묻는다.
/// </summary>
public sealed class JohoSectionCommand : Command
{
    public override string EnglishName => "JohoSection";

    private enum Mode { Point, TwoPoint, ThreePoint }

    private static readonly string[] ModeNames = { "Point", "TwoPoint", "ThreePoint" };
    private static readonly string[] PlaneNames = { "XY", "YZ", "ZX" };
    private const string BlankName = "Blank";

    // 마지막으로 쓴 값(Rhino를 끌 때까지 기억한다)
    private static Mode mode = Mode.Point;
    private static int scale = PaperFit.DefaultScale;
    private static double depth;      // 0 = 모델 끝까지
    private static double offset;
    private static double above;      // 0 = 반대편을 그리지 않는다
    private static bool flip;
    private static bool outline;      // 외곽선을 그린다
    private static bool stairFill;    // 잘린 계단을 채운다
    private static int planeIndex;    // PlaneNames의 색인

    /// <summary>이번 실행의 옵션. 점을 받는 동안 사용자가 바꾸면 미리보기에 바로 반영된다.</summary>
    private sealed class Options
    {
        public OptionInteger Scale = new(scale, 1, 100_000);
        public OptionDouble Offset = new(offset);
        public OptionDouble Depth = new(depth, 0, 1e7);
        public OptionDouble Above = new(above, 0, 1e7);
        public OptionToggle Flip = new(flip, "No", "Yes");
        public OptionToggle Outline = new(outline, "No", "Yes");
        public OptionToggle StairFill = new(stairFill, "No", "Yes");
        private int planeOption = -1;
        /// <summary>빈 도면을 골랐다(점을 받지 않는다).</summary>
        public bool Blank;

        public void AddTo(GetPoint get)
        {
            planeOption = -1;
            foreach (var name in ModeNames)
                if (name != ModeNames[(int)mode]) get.AddOption(name);
            get.AddOptionInteger("Scale", ref Scale, "축척의 분모 (200 = 1/200)");
            if (mode != Mode.ThreePoint) planeOption = get.AddOptionList("Plane", PlaneNames, planeIndex);
            get.AddOptionToggle("Flip", ref Flip);
            get.AddOptionDouble("Offset", ref Offset, "찍은 자리에서 보는 사람 쪽으로 절단면을 띄우는 거리 mm (평면도라면 바닥에서 절단 높이)");
            get.AddOptionDouble("Depth", ref Depth, "절단면에서 보는 방향으로 읽는 거리 mm (0 = 모델 끝까지)");
            get.AddOptionDouble("Above", ref Above, "절단면 반대편(보는 사람 쪽. 평면도라면 위쪽)으로 읽는 거리 mm (0 = 끔)");
            get.AddOptionToggle("Outline", ref Outline);
            get.AddOptionToggle("StairFill", ref StairFill);
            get.AddOption(BlankName);
        }

        /// <summary>옵션을 골랐을 때. 그리기 방식이 바뀌었으면 true.</summary>
        public bool Picked(GetPoint get)
        {
            var option = get.Option();
            if (option is null) return false;
            if (option.Index == planeOption) planeIndex = option.CurrentListOptionIndex;
            if (option.EnglishName == BlankName) { Blank = true; return true; }
            var chosen = Array.IndexOf(ModeNames, option.EnglishName);
            if (chosen < 0) return false;
            mode = (Mode)chosen;
            return true;
        }

        public void Remember()
        {
            scale = Scale.CurrentValue;
            offset = Offset.CurrentValue;
            depth = Depth.CurrentValue;
            above = Above.CurrentValue;
            flip = Flip.CurrentValue;
            outline = Outline.CurrentValue;
            stairFill = StairFill.CurrentValue;
        }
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

        SectionRect rect;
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
                if (options.Blank) return CreateBlank();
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
            var data = new SectionData { Scale = scale, Outline = outline, StairFill = stairFill };
            if (above > 0) data.OppositeDepth = above;
            frame = SectionService.Create(doc, rect, depth, above > 0, data);
        }
        catch (ArgumentException error) { RhinoApp.WriteLine("JOHO: " + error.Message); return Result.Failure; }

        // 원근 뷰에서 만들었으면 바로 미리보기를 켠다.
        var viewport = doc.Views.ActiveView?.ActiveViewport;
        if (viewport is { IsPerspectiveProjection: true }) SectionStore.SetPreview(doc, frame, viewport);
        doc.Objects.UnselectAll();
        doc.Objects.Select(frame.ObjectId);
        Rhino.UI.Panels.OpenPanel(UI.JohoPanel.PanelId);
        UI.JohoPanel.RequestSelect(doc, frame.Data.Id);
        RhinoApp.WriteLine($"JOHO: '{frame.Data.Name}' ({frame.Width:0}×{frame.Height:0}mm, 깊이 {frame.Depth:0}mm{(frame.Opposite ? $", 반대편 {frame.Data.OppositeDepth:0}mm" : "")}{(frame.Data.Outline ? ", 외곽선" : "")}{(frame.Data.StairFill ? ", 계단 채움" : "")}, {PaperFit.ScaleText(frame.Data.Scale)}) 을 만들었습니다. 패널의 도면 탭에서 도면을 만드세요.");
        doc.Views.Redraw();
        return Result.Success;
    }

    // ---- 빈 도면: 자르는 면이 없다. 이름만 묻고 그 장을 바로 놓는다(MCP의 kind=blank와 같다).

    private Result CreateBlank()
    {
        var blankScale = new OptionInteger(0, 0, 100_000);
        string name;
        while (true)
        {
            var ask = new GetString();
            ask.SetCommandPrompt("빈 도면의 이름 (Enter = 자동)");
            ask.AcceptNothing(true);
            ask.AddOptionInteger("Scale", ref blankScale, "축척의 분모 (0 = 축척 없음: 표제란의 SCALE 칸에 NONE. 축척대로 그린 것을 놓는 장에만 준다)");
            var got = ask.GetLiteralString();
            if (got == GetResult.Option) continue;
            if (got is not (GetResult.String or GetResult.Nothing)) return Result.Cancel;
            name = got == GetResult.String ? ask.StringResult().Trim() : "";
            break;
        }
        SectionFrame frame;
        try { frame = SectionService.CreateBlank(doc, new SectionData { Name = name, Scale = blankScale.CurrentValue }); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { RhinoApp.WriteLine("JOHO: " + error.Message); return Result.Failure; }
        Rhino.UI.Panels.OpenPanel(UI.JohoPanel.PanelId);
        UI.JohoPanel.RequestSelect(doc, frame.Data.Id);
        DrawingService.ZoomToSheet(doc, frame);
        RhinoApp.WriteLine($"JOHO: 빈 도면 '{frame.Data.Name}' (축척 {frame.Data.ScaleLabel}). 표와 기호는 JohoTable, JohoSymbol 등으로 이 장의 도곽 안에 놓습니다.");
        return Result.Success;
    }

    // ---- 점을 받는 공통 부분

    /// <summary>점 하나를 받는다. 옵션을 바꾸면 다시 묻는다. 방식이 바뀌면 Nothing.</summary>
    private Result Get(string prompt, Action<GetPoint>? setup, Func<Point3d, RhinoViewport?, SectionRect?> preview, out Point3d point, out RhinoViewport? viewport)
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

    private void Draw(DisplayPipeline display, SectionRect rect) =>
        SectionGlyph.Draw(display, Shape(rect), color, GlyphParts.All & ~GlyphParts.Label, paper);

    // 미리보기는 만들어질 단면과 같은 값을 쓴다: 깊이 0은 모델 끝까지, 반대편 0은 끔.
    private GlyphShape Shape(SectionRect rect)
    {
        var reach = options.Depth.CurrentValue > 0 ? options.Depth.CurrentValue : SectionService.DepthToEnd(model, rect.Plane);
        return new GlyphShape(rect.Plane, rect.Width, rect.Height, reach, options.Above.CurrentValue, options.Scale.CurrentValue, null);
    }

    private SectionRect Finish(SectionRect rect) => SectionService.Finish(rect, options.Flip.CurrentValue, options.Offset.CurrentValue);

    private static Plane CPlane(RhinoViewport? viewport) => viewport?.ConstructionPlane() ?? Plane.WorldXY;

    private static string PlaneName => PlaneNames[planeIndex];

    // ---- 점: 중심점 하나. 크기는 이 축척에서 A3에 담기는 크기(축선과 치수 자리를 남긴다).

    private Result ByPoint(out SectionRect rect)
    {
        rect = default;
        SectionRect? At(Point3d center, RhinoViewport? viewport)
        {
            var (width, height) = PaperFit.FitSize(paper, options.Scale.CurrentValue);
            return SectionService.AtPoint(center, CPlane(viewport), PlaneName, width, height);
        }
        var result = Get("단면의 중심점", null, At, out var center, out var viewport);
        if (result != Result.Success) return result;
        rect = Finish(At(center, viewport)!.Value);
        return Result.Success;
    }

    // ---- 2점: 작업 평면의 고른 면과 나란한 사각형의 대각 모서리

    private Result ByTwoPoints(out SectionRect rect)
    {
        rect = default;
        var result = Get("단면 사각형의 첫 모서리", null, (_, _) => null, out var first, out var viewport);
        if (result != Result.Success) return result;
        var basis = CPlane(viewport);
        SectionRect? Corner(Point3d p, RhinoViewport? _) => SectionService.ByTwoPoints(first, p, basis, PlaneName);
        result = Get("반대쪽 모서리", get =>
        {
            var (x, y) = SectionService.Axes(basis, PlaneName);
            get.SetBasePoint(first, false);
            get.Constrain(new Plane(first, x, y), false);
        }, Corner, out var second, out _);
        if (result == Result.Nothing) return Result.Nothing;
        if (result != Result.Success) return result;
        if (Corner(second, null) is not { IsValid: true } made) { RhinoApp.WriteLine("JOHO: 두 점이 너무 가깝습니다."); return Result.Failure; }
        rect = Finish(made);
        return Result.Success;
    }

    // ---- 3점: 왼쪽 아래, 오른쪽 아래, 높이. 찍은 그대로다.

    private Result ByThreePoints(out SectionRect rect)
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

        SectionRect? Up(Point3d p, RhinoViewport? _) => SectionService.ByThreePoints(origin, right, p);
        result = Get("높이를 정하는 점 (도면에서의 위쪽)", get => get.SetBasePoint(origin, false), Up, out var third, out _);
        if (result != Result.Success) return result;
        if (Up(third, null) is not { IsValid: true } made) { RhinoApp.WriteLine("JOHO: 세 점이 한 줄에 있습니다."); return Result.Failure; }
        rect = Finish(made);
        return Result.Success;
    }
}
