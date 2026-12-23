using System.Drawing;
using Joho.Data;
using Rhino;
using Rhino.Display;
using Rhino.Geometry;

namespace Joho.Drawing;

/// <summary>
/// 3D 뷰에 JohoSection을 그린다.
/// - 모든 단면: 사각형 틀과 이름.
/// - 미리보기 중인 단면(그 뷰포트에서만): 깊이 상자, A3 안내선, 사각형 안의 절단면 채움과 절단선.
///   사각형 밖은 Rhino가 자르기만 하고 JOHO는 아무것도 그리지 않는다. 그래서 "도면이 되는 곳"이 구분된다.
/// Rhino 레이어의 단면 스타일은 건드리지 않는다.
/// </summary>
public sealed class PreviewConduit : DisplayConduit
{
    public static PreviewConduit Instance { get; } = new();

    private sealed class Cache
    {
        public List<SectionFrame> Frames = new();
        public string? PreviewId;
        public List<(Mesh Mesh, Color Color)> Fills = new();
        public List<(Curve Curve, int Thickness)> Cuts = new();
        public bool Stale = true;
        public bool CutStale = true;
    }

    private readonly Dictionary<uint, Cache> caches = new();
    private static readonly Color FrameColor = Color.FromArgb(220, 60, 40);
    private static readonly Color GuideColor = Color.FromArgb(40, 110, 220);
    private static readonly Color PaperColor = Color.FromArgb(250, 250, 248);

    private PreviewConduit() { }

    public void Start()
    {
        JohoDoc.Changed += (doc, change) => Invalidate(doc, cut: (change & ~(JohoChange.Drawings | JohoChange.Project)) != 0);
        AutoUpdater.ModelChanged += doc => Invalidate(doc, cut: true);
        RhinoDoc.CloseDocument += (_, e) => caches.Remove(e.Document.RuntimeSerialNumber);
        RhinoDoc.EndOpenDocument += (_, e) => Invalidate(e.Document, cut: true);
        Enabled = true;
    }

    private void Invalidate(RhinoDoc doc, bool cut)
    {
        if (!caches.TryGetValue(doc.RuntimeSerialNumber, out var cache)) return;
        cache.Stale = true;
        if (cut) cache.CutStale = true;
    }

    private Cache Get(RhinoDoc doc)
    {
        if (!caches.TryGetValue(doc.RuntimeSerialNumber, out var cache)) caches[doc.RuntimeSerialNumber] = cache = new Cache();
        if (cache.Stale)
        {
            cache.Frames = SectionStore.All(doc);
            var preview = cache.Frames.FirstOrDefault(f => f.PreviewViewports.Length > 0);
            if (preview?.Data.Id != cache.PreviewId) cache.CutStale = true;
            cache.PreviewId = preview?.Data.Id;
            cache.Stale = false;
        }
        // 그리는 도중(명령 실행 중의 동적 그리기 포함)에는 무거운 계산을 하지 않는다.
        if (cache.CutStale && !Rhino.Commands.Command.InCommand())
        {
            cache.Fills = new();
            cache.Cuts = new();
            var preview = cache.Frames.FirstOrDefault(f => f.Data.Id == cache.PreviewId);
            if (preview is not null)
            {
                try { BuildCut(doc, preview, cache); }
                catch (Exception error) { RhinoApp.WriteLine("JOHO 미리보기 오류: " + error.Message); }
            }
            cache.CutStale = false;
        }
        return cache;
    }

    private static void BuildCut(RhinoDoc doc, SectionFrame frame, Cache cache)
    {
        var std = JohoDoc.GetStandard(doc);
        var settings = JohoDoc.GetSettings(doc);
        var preset = std.FindPreset(settings.Preset) ?? std.DefaultPreset;
        var output = DrawingEngine.Compute(DrawingEngine.Collect(doc, frame, cutOnly: true));
        var toModel = frame.ToModel;
        var meshing = MeshingParameters.FastRenderMesh;
        foreach (var region in output.Regions)
        {
            var loops = new List<Curve> { region.Outer };
            loops.AddRange(region.Holes);
            var breps = Brep.CreatePlanarBreps(loops, doc.ModelAbsoluteTolerance);
            if (breps is null) continue;
            var fill = DrawingRules.FillFor(region.Class);
            // 솔리드 채움이 있는 분류는 그 회색으로, 나머지는 종이색으로 칠한다.
            var color = PaperColor;
            if (fill is { IsSolid: true } && std.FindLayer(fill.Layer) is { } fillLayer)
            {
                var (r, g, b) = Aci.Split(preset.Resolve(fillLayer.Aci).Rgb);
                color = Color.FromArgb(r, g, b);
            }
            foreach (var brep in breps)
            {
                var meshes = Mesh.CreateFromBrep(brep, meshing);
                if (meshes is null) continue;
                foreach (var mesh in meshes)
                {
                    mesh.Transform(toModel);
                    cache.Fills.Add((mesh, color));
                }
            }
        }
        foreach (var line in output.Lines)
        {
            var layer = std.FindLayer(line.Layer);
            var mm = layer is null ? 0.1 : preset.Resolve(DrawingRules.DisplayAci(std, layer, settings.Unclassified)).Mm;
            var curve = line.Curve.DuplicateCurve();
            curve.Transform(toModel);
            cache.Cuts.Add((curve, Math.Max(1, (int)Math.Round(mm * 14))));
        }
    }

    protected override void CalculateBoundingBox(CalculateBoundingBoxEventArgs e)
    {
        if (e.RhinoDoc is null || !caches.TryGetValue(e.RhinoDoc.RuntimeSerialNumber, out var cache)) return;
        foreach (var frame in cache.Frames)
        {
            foreach (var corner in frame.Corners()) e.IncludeBoundingBox(new BoundingBox(corner, corner));
            if (frame.Depth < SectionFrame.UnlimitedDepth)
                foreach (var corner in frame.Corners(-frame.Depth)) e.IncludeBoundingBox(new BoundingBox(corner, corner));
        }
    }

    protected override void PostDrawObjects(DrawEventArgs e)
    {
        var doc = e.RhinoDoc;
        if (doc is null || e.Viewport is null) return;
        var cache = Get(doc);
        if (cache.Frames.Count == 0) return;
        // 레이아웃(종이)에는 그리지 않는다.
        if (e.Viewport.ViewportType == ViewportType.PageViewMainViewport) return;

        // 틀과 채움은 잘리지 않게 그린다.
        e.Display.EnableClippingPlanes(false);
        try
        {
            foreach (var frame in cache.Frames)
            {
                var active = frame.PreviewViewports.Contains(e.Viewport.Id);
                var corners = frame.Corners();
                var loop = corners.Append(corners[0]).ToArray();
                if (active) DrawPreview(e, doc, frame, cache);
                e.Display.DrawPolyline(loop, FrameColor, active ? 3 : 1);
                // 보는 방향 표시: 아래 변 가운데에서 보는 쪽으로 짧은 선
                var mid = frame.Plane.PointAt(frame.Width / 2, 0);
                var arrow = Math.Min(frame.Width, frame.Height) * 0.06;
                e.Display.DrawArrow(new Line(mid, mid + frame.ViewDir * arrow), FrameColor);
                var label = $"{frame.Data.Name}  {PaperFit.ScaleText(frame.Data.Scale)}";
                e.Display.Draw2dText(label, FrameColor, corners[3], false, 14);
            }
        }
        finally { e.Display.EnableClippingPlanes(true); }
    }

    private static void DrawPreview(DrawEventArgs e, RhinoDoc doc, SectionFrame frame, Cache cache)
    {
        // 절단면 위에 살짝 띄워 그린다(같은 평면의 개체 단면과 겹쳐 깜빡이지 않게).
        var lift = Math.Max(doc.ModelAbsoluteTolerance * 20, 1.0);
        e.Display.PushModelTransform(Transform.Translation(frame.Plane.ZAxis * lift));
        try
        {
            foreach (var (mesh, color) in cache.Fills)
                e.Display.DrawMeshShaded(mesh, new DisplayMaterial(color) { Emission = color });
            foreach (var (curve, thickness) in cache.Cuts)
                e.Display.DrawCurve(curve, Color.Black, thickness);
        }
        finally { e.Display.PopModelTransform(); }

        // 깊이 상자
        if (frame.Depth < SectionFrame.UnlimitedDepth)
        {
            var front = frame.Corners();
            var back = frame.Corners(-frame.Depth);
            e.Display.DrawDottedPolyline(back, FrameColor, true);
            for (var i = 0; i < 4; i++) e.Display.DrawDottedLine(front[i], back[i], FrameColor);
        }
        // 반대편 상자
        if (frame.Opposite)
        {
            var front = frame.Corners();
            var near = frame.Corners(frame.Data.OppositeDepth);
            e.Display.DrawDottedPolyline(near, GuideColor, true);
            for (var i = 0; i < 4; i++) e.Display.DrawDottedLine(front[i], near[i], GuideColor);
        }
        // A3 안내선: 이 축척에서 종이의 도면 칸이 담는 범위(단면 사각형과 가운데를 맞춘다)
        var paper = JohoDoc.GetStandard(doc).DefaultPaper;
        var (w, h) = PaperFit.ModelSize(paper, frame.Data.Scale);
        var x0 = (frame.Width - w) / 2;
        var y0 = (frame.Height - h) / 2;
        var guide = new[]
        {
            frame.Plane.PointAt(x0, y0), frame.Plane.PointAt(x0 + w, y0), frame.Plane.PointAt(x0 + w, y0 + h), frame.Plane.PointAt(x0, y0 + h),
        };
        var fits = PaperFit.Fits(paper, frame.Data.Scale, frame.Width, frame.Height, 0.01);
        e.Display.DrawDottedPolyline(guide, fits ? GuideColor : Color.Red, true);
        e.Display.Draw2dText(fits ? $"A3 {PaperFit.ScaleText(frame.Data.Scale)}" : $"A3 {PaperFit.ScaleText(frame.Data.Scale)} 범위를 넘습니다",
            fits ? GuideColor : Color.Red, guide[0], false, 12);
    }
}
