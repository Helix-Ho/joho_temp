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
        RhinoApp.Idle += OnIdle;
        Enabled = true;
    }

    private void Invalidate(RhinoDoc doc, bool cut)
    {
        if (!caches.TryGetValue(doc.RuntimeSerialNumber, out var cache)) return;
        cache.Stale = true;
        if (cut) cache.CutStale = true;
    }

    // 절단면 채움은 그리는 도중이 아니라 Rhino가 한가할 때 계산하고, 끝나면 다시 그리게 한다.
    private void OnIdle(object? sender, EventArgs e)
    {
        foreach (var (serial, cache) in caches.ToList())
        {
            if (!cache.Stale && !cache.CutStale) continue;
            var doc = RhinoDoc.FromRuntimeSerialNumber(serial);
            if (doc is null) { caches.Remove(serial); continue; }
            if (Refresh(doc)) doc.Views.Redraw();
        }
    }

    /// <summary>미리보기에 쓰는 것을 지금 다시 계산한다. 바뀐 것이 있었으면 true.</summary>
    public bool Refresh(RhinoDoc doc)
    {
        var cache = Get(doc);
        var changed = false;
        if (cache.Stale)
        {
            cache.Frames = SectionStore.All(doc);
            var previewed = cache.Frames.FirstOrDefault(f => f.PreviewViewports.Length > 0);
            if (previewed?.Data.Id != cache.PreviewId) cache.CutStale = true;
            cache.PreviewId = previewed?.Data.Id;
            cache.Stale = false;
            changed = true;
        }
        if (cache.CutStale)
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
            changed = true;
        }
        return changed;
    }

    private Cache Get(RhinoDoc doc)
    {
        if (!caches.TryGetValue(doc.RuntimeSerialNumber, out var cache)) caches[doc.RuntimeSerialNumber] = cache = new Cache();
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
        // 사각형의 위치는 싸게 읽을 수 있으니 그릴 때 맞춘다(검볼로 옮기는 즉시 따라온다). 채움은 Idle에서 다시 계산한다.
        if (cache.Stale && !e.Display.IsDynamicDisplay)
        {
            cache.Frames = SectionStore.All(doc);
            var previewed = cache.Frames.FirstOrDefault(f => f.PreviewViewports.Length > 0);
            if (previewed?.Data.Id != cache.PreviewId) { cache.CutStale = true; cache.Fills = new(); cache.Cuts = new(); }
            cache.PreviewId = previewed?.Data.Id;
            cache.Stale = false;
        }
        if (cache.Frames.Count == 0) return;
        // 레이아웃(종이)에는 그리지 않는다.
        if (e.Viewport.ViewportType == ViewportType.PageViewMainViewport) return;

        // 틀과 채움은 잘리지 않게 그린다.
        e.Display.EnableClippingPlanes(false);
        try
        {
            foreach (var frame in cache.Frames)
            {
                var corners = frame.Corners();
                // 사각형 자체는 Rhino가 클리핑 평면 개체로 그린다. 이름과 축척만 덧붙인다.
                e.Display.Draw2dText($"{frame.Data.Name}  {PaperFit.ScaleText(frame.Data.Scale)}", FrameColor, corners[3], false, 13);
                if (!frame.PreviewViewports.Contains(e.Viewport.Id)) continue;
                DrawPreview(e, doc, frame, cache);
                e.Display.DrawPolyline(corners.Append(corners[0]).ToArray(), FrameColor, 3);
                // 보는 방향: 아래 변 가운데에서 보는 쪽으로
                var mid = frame.Plane.PointAt(frame.Width / 2, 0);
                e.Display.DrawArrow(new Line(mid, mid + frame.ViewDir * Math.Min(frame.Width, frame.Height) * 0.06), FrameColor);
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
                // 조명에 따라 밝기가 달라지지 않게 자체 발광색으로만 칠한다.
                e.Display.DrawMeshShaded(mesh, new DisplayMaterial(Color.Black) { Emission = color, Specular = Color.Black, Shine = 0 });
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
