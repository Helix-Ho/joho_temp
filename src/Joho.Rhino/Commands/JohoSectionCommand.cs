using Joho.Drawing;
using Joho.Services;
using Rhino;
using Rhino.Commands;
using Rhino.Geometry;
using Rhino.Input;
using Rhino.Input.Custom;

namespace Joho.Commands;

/// <summary>
/// JohoSection: 도면이 될 사각형(절단면이자 보는 방향)과 깊이를 만든다.
/// 수평이면 평면도, 수직이면 단면도, 건물 밖에 두면 입면도다.
/// </summary>
public sealed class JohoSectionCommand : Command
{
    public override string EnglishName => "JohoSection";

    private enum Mode { Horizontal, Vertical, ThreePoint }

    private static Mode mode = Mode.Horizontal;
    private static double cutHeight = 1200;
    private static double planDepth = SectionService.DefaultPlanDepth;
    private static bool lookUp;
    private static bool flip;

    protected override Result RunCommand(RhinoDoc doc, RunMode runMode)
    {
        SectionFrame? frame;
        while (true)
        {
            var result = mode switch
            {
                Mode.Horizontal => Horizontal(doc, out frame),
                Mode.Vertical => Vertical(doc, out frame),
                _ => ThreePoint(doc, out frame),
            };
            if (result == Result.Nothing) continue; // 방식을 바꿨다
            if (result != Result.Success || frame is null) return result;
            break;
        }

        // 원근 뷰에서 만들었으면 바로 미리보기를 켠다.
        var viewport = doc.Views.ActiveView?.ActiveViewport;
        if (viewport is { IsPerspectiveProjection: true }) SectionStore.SetPreview(doc, frame, viewport);
        doc.Objects.UnselectAll();
        doc.Objects.Select(frame.ObjectId);
        Rhino.UI.Panels.OpenPanel(UI.JohoPanel.PanelId);
        UI.JohoPanel.RequestSelect(doc, frame.Data.Id);
        RhinoApp.WriteLine($"JOHO: '{frame.Data.Name}' ({frame.Orientation}, {frame.Width:0}×{frame.Height:0}mm, 깊이 {frame.Depth:0}mm, {PaperFit.ScaleText(frame.Data.Scale)}) 을 만들었습니다. 패널의 도면 탭에서 도면을 만드세요.");
        doc.Views.Redraw();
        return Result.Success;
    }

    private static void AddModeOptions(GetPoint get)
    {
        if (mode != Mode.Horizontal) get.AddOption("Horizontal");
        if (mode != Mode.Vertical) get.AddOption("Vertical");
        if (mode != Mode.ThreePoint) get.AddOption("ThreePoint");
    }

    private static bool PickMode(GetPoint get)
    {
        switch (get.Option()?.EnglishName)
        {
            case "Horizontal": mode = Mode.Horizontal; return true;
            case "Vertical": mode = Mode.Vertical; return true;
            case "ThreePoint": mode = Mode.ThreePoint; return true;
            default: return false;
        }
    }

    // 수평: 두 모서리. 절단 높이는 첫 점의 Z + Height.
    private static Result Horizontal(RhinoDoc doc, out SectionFrame? frame)
    {
        frame = null;
        var height = new OptionDouble(cutHeight);
        var depth = new OptionDouble(planDepth, 1, 1e7);
        var up = new OptionToggle(lookUp, "Down", "Up");
        Point3d first;
        while (true)
        {
            var get = new GetPoint();
            get.SetCommandPrompt("수평 단면(평면도) 범위의 첫 모서리");
            get.AddOptionDouble("Height", ref height, "첫 점에서 절단면까지의 높이");
            get.AddOptionDouble("Depth", ref depth, "절단면에서 보는 방향으로의 깊이");
            get.AddOptionToggle("Look", ref up);
            AddModeOptions(get);
            var got = get.Get();
            if (got == GetResult.Option) { if (PickMode(get)) return Result.Nothing; continue; }
            if (got != GetResult.Point) return Result.Cancel;
            first = get.Point();
            break;
        }
        cutHeight = height.CurrentValue;
        planDepth = depth.CurrentValue;
        lookUp = up.CurrentValue;
        var z = first.Z + cutHeight;

        var second = new GetPoint();
        second.SetCommandPrompt("반대쪽 모서리");
        second.SetBasePoint(first, false);
        second.ConstrainToConstructionPlane(false);
        second.DynamicDraw += (_, e) =>
        {
            var p = e.CurrentPoint;
            var corners = new[]
            {
                new Point3d(first.X, first.Y, z), new Point3d(p.X, first.Y, z), new Point3d(p.X, p.Y, z), new Point3d(first.X, p.Y, z), new Point3d(first.X, first.Y, z),
            };
            e.Display.DrawPolyline(corners, System.Drawing.Color.FromArgb(220, 60, 40), 2);
        };
        if (second.Get() != GetResult.Point) return Result.Cancel;
        var other = second.Point();
        try
        {
            frame = SectionService.CreateHorizontal(doc, new Point2d(first.X, first.Y), new Point2d(other.X, other.Y), z, !lookUp, planDepth, new SectionData());
        }
        catch (ArgumentException error) { RhinoApp.WriteLine("JOHO: " + error.Message); return Result.Failure; }
        return Result.Success;
    }

    // 수직: 단면선의 두 점. 선의 왼쪽을 본다. 높이 범위는 모델 전체.
    private static Result Vertical(RhinoDoc doc, out SectionFrame? frame)
    {
        frame = null;
        var flipped = new OptionToggle(flip, "Left", "Right");
        Point3d first;
        while (true)
        {
            var get = new GetPoint();
            get.SetCommandPrompt("수직 단면(단면도·입면도) 선의 시작점");
            get.AddOptionToggle("LookSide", ref flipped);
            AddModeOptions(get);
            var got = get.Get();
            if (got == GetResult.Option) { if (PickMode(get)) return Result.Nothing; continue; }
            if (got != GetResult.Point) return Result.Cancel;
            first = get.Point();
            break;
        }
        flip = flipped.CurrentValue;
        var second = new GetPoint();
        second.SetCommandPrompt("단면선의 끝점 (선의 " + (flip ? "오른쪽" : "왼쪽") + "을 봅니다)");
        second.SetBasePoint(first, true);
        second.DrawLineFromPoint(first, true);
        if (second.Get() != GetResult.Point) return Result.Cancel;
        var other = second.Point();

        var bounds = SectionService.ModelBounds(doc);
        var bottom = bounds.IsValid ? Math.Floor((bounds.Min.Z - 500) / 100) * 100 : Math.Min(first.Z, other.Z) - 500;
        var top = bounds.IsValid ? Math.Ceiling((bounds.Max.Z + 500) / 100) * 100 : Math.Max(first.Z, other.Z) + 3500;
        try
        {
            frame = SectionService.CreateVertical(doc, new Point2d(first.X, first.Y), new Point2d(other.X, other.Y), bottom, top, flip, null, new SectionData());
        }
        catch (ArgumentException error) { RhinoApp.WriteLine("JOHO: " + error.Message); return Result.Failure; }
        return Result.Success;
    }

    // 세 점: 왼쪽 아래, 오른쪽 아래, 위. 어떤 방향의 평면이든 된다.
    private static Result ThreePoint(RhinoDoc doc, out SectionFrame? frame)
    {
        frame = null;
        Point3d origin;
        while (true)
        {
            var get = new GetPoint();
            get.SetCommandPrompt("단면 사각형의 왼쪽 아래 모서리 (도면에서의 왼쪽 아래)");
            AddModeOptions(get);
            var got = get.Get();
            if (got == GetResult.Option) { if (PickMode(get)) return Result.Nothing; continue; }
            if (got != GetResult.Point) return Result.Cancel;
            origin = get.Point();
            break;
        }
        var second = new GetPoint();
        second.SetCommandPrompt("오른쪽 아래 모서리");
        second.SetBasePoint(origin, true);
        second.DrawLineFromPoint(origin, true);
        if (second.Get() != GetResult.Point) return Result.Cancel;
        var right = second.Point();
        var x = right - origin;
        var width = x.Length;
        if (width < SectionStore.MinSize) { RhinoApp.WriteLine("JOHO: 두 점이 너무 가깝습니다."); return Result.Failure; }

        var third = new GetPoint();
        third.SetCommandPrompt("위쪽 높이를 정하는 점");
        third.SetBasePoint(origin, true);
        third.DynamicDraw += (_, e) =>
        {
            if (!TryUp(origin, x, e.CurrentPoint, out var y, out var h)) return;
            var corners = new[] { origin, right, right + y * h, origin + y * h, origin };
            e.Display.DrawPolyline(corners, System.Drawing.Color.FromArgb(220, 60, 40), 2);
        };
        if (third.Get() != GetResult.Point) return Result.Cancel;
        if (!TryUp(origin, x, third.Point(), out var up, out var height) || height < SectionStore.MinSize)
        {
            RhinoApp.WriteLine("JOHO: 세 점이 한 줄에 있습니다.");
            return Result.Failure;
        }
        try
        {
            frame = SectionService.CreateOnPlane(doc, origin, x, up, width, height, null, new SectionData());
        }
        catch (ArgumentException error) { RhinoApp.WriteLine("JOHO: " + error.Message); return Result.Failure; }
        return Result.Success;
    }

    // 셋째 점에서 X에 수직인 성분만 위 방향으로 쓴다.
    private static bool TryUp(Point3d origin, Vector3d x, Point3d point, out Vector3d up, out double height)
    {
        var unit = x;
        unit.Unitize();
        var v = point - origin;
        up = v - unit * (v * unit);
        height = up.Length;
        return up.Unitize();
    }
}
