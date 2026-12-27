using System.Drawing;
using Joho.Data;
using Rhino;
using Rhino.Display;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace Joho.Drawing;

/// <summary>
/// 3D 뷰에 JohoSection을 그린다. 단면의 실체는 Rhino의 클리핑 평면 개체지만, Rhino가 그리는 클리핑 평면의 모습은 숨기고
/// JOHO의 모습(<see cref="SectionGlyph"/>)으로 대신 그린다. 색은 그 개체의 색(보통 'JOHO::단면' 레이어 색)을 따른다.
/// - 모든 단면: 굵은 사각형, 꼭짓점 화살표, 이름.
/// - 고른 단면과 미리보기 중인 단면: 깊이 상자, 반대편 상자, A3 안내선.
/// - 미리보기 중인 단면(그 뷰포트에서만): 사각형 안의 절단면 채움과 절단선.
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
    private static readonly Color PaperColor = Color.FromArgb(250, 250, 248);

    private PreviewConduit() { }

    /// <summary>JohoSection 명령으로 그리는 중인 단면(아직 문서에 없다). 뷰가 그 범위를 알게 하려고 둔다.</summary>
    public GlyphShape? Pending { get; set; }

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
            cache.Frames = SectionStore.All(doc).Where(f => !f.Blank).ToList();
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

    // 그리는 것 전부의 범위를 Rhino에 알린다. 빠진 것이 있으면 뷰를 움직일 때 화면의 앞·뒤 자르기 면에 걸려 잘린다.
    protected override void CalculateBoundingBox(CalculateBoundingBoxEventArgs e)
    {
        if (e.RhinoDoc is null) return;
        var paper = JohoDoc.GetStandard(e.RhinoDoc).DefaultPaper;
        if (Pending is { } pending) e.IncludeBoundingBox(SectionGlyph.Bounds(pending, GlyphParts.All, paper));
        if (!caches.TryGetValue(e.RhinoDoc.RuntimeSerialNumber, out var cache)) return;
        foreach (var frame in cache.Frames)
            e.IncludeBoundingBox(SectionGlyph.Bounds(GlyphShape.Of(frame), GlyphParts.All, paper));
    }

    private static bool IsSection(RhinoObject? obj) =>
        obj is ClippingPlaneObject && !string.IsNullOrEmpty(obj.Attributes.GetUserString(JohoKeys.Section));

    // 모델 뷰에만 그린다. 레이아웃(종이)과 인쇄에는 그리지 않는다.
    private static bool DrawsIn(DrawEventArgs e) =>
        e.Viewport is { ViewportType: ViewportType.StandardModelingViewport } && !e.Display.IsPrinting;

    /// <summary>
    /// Rhino가 JOHO 단면(클리핑 평면 개체)을 그리려 할 때: Rhino의 모습은 그리지 않게 한다.
    /// 검볼로 끌고 있는 동안에는(모델 변환이 걸려 있다) 그 자리에서 JOHO의 모습을 그려, 움직이는 것이 보이게 한다.
    /// </summary>
    protected override void PreDrawObject(DrawObjectEventArgs e)
    {
        if (!IsSection(e.RhinoObject)) return;
        e.DrawObject = false;
        if (e.Display.ModelTransformIsIdentity || e.RhinoDoc is null || !DrawsIn(e)) return;
        if (SectionFrame.From(e.RhinoObject) is not { } frame) return;
        var paper = JohoDoc.GetStandard(e.RhinoDoc).DefaultPaper;
        e.Display.EnableClippingPlanes(false);
        try { SectionGlyph.Draw(e.Display, GlyphShape.Of(frame), Rhino.ApplicationSettings.AppearanceSettings.SelectedObjectColor, GlyphParts.All & ~GlyphParts.Label, paper); }
        finally { e.Display.EnableClippingPlanes(true); }
    }

    /// <summary>단면의 색: 고르면 Rhino의 선택 색, 잠기면 잠금 색, 아니면 개체의 색(보통 레이어 색).</summary>
    private static Color ColorOf(RhinoDoc doc, RhinoObject obj, Guid viewportId)
    {
        if (obj.IsSelected(false) > 0) return Rhino.ApplicationSettings.AppearanceSettings.SelectedObjectColor;
        if (obj.IsLocked) return Rhino.ApplicationSettings.AppearanceSettings.LockedObjectColor;
        return obj.Attributes.DrawColor(doc, viewportId);
    }

    protected override void PostDrawObjects(DrawEventArgs e)
    {
        var doc = e.RhinoDoc;
        if (doc is null || e.Viewport is null) return;
        var cache = Get(doc);
        // 사각형의 위치는 싸게 읽을 수 있으니 그릴 때 맞춘다(검볼로 옮기는 즉시 따라온다). 채움은 Idle에서 다시 계산한다.
        if (cache.Stale && !e.Display.IsDynamicDisplay)
        {
            cache.Frames = SectionStore.All(doc).Where(f => !f.Blank).ToList();
            var previewed = cache.Frames.FirstOrDefault(f => f.PreviewViewports.Length > 0);
            if (previewed?.Data.Id != cache.PreviewId) { cache.CutStale = true; cache.Fills = new(); cache.Cuts = new(); }
            cache.PreviewId = previewed?.Data.Id;
            cache.Stale = false;
        }
        if (cache.Frames.Count == 0 || !DrawsIn(e)) return;

        var paper = JohoDoc.GetStandard(doc).DefaultPaper;
        // 틀과 채움은 잘리지 않게 그린다.
        e.Display.EnableClippingPlanes(false);
        try
        {
            foreach (var frame in cache.Frames)
            {
                var previewed = frame.PreviewViewports.Contains(e.Viewport.Id);
                if (previewed) DrawPreview(e, doc, cache);
                // 숨겼거나 레이어를 끈 단면은 그리지 않는다(미리보기의 절단면은 남는다).
                if (doc.Objects.FindId(frame.ObjectId) is not { } obj || obj.IsHidden || doc.Layers[obj.Attributes.LayerIndex] is not { IsVisible: true }) continue;
                var selected = obj.IsSelected(false) > 0;
                SectionGlyph.Draw(e.Display, GlyphShape.Of(frame), ColorOf(doc, obj, e.Viewport.Id), selected || previewed ? GlyphParts.All : GlyphParts.Basic, paper);
            }
        }
        finally { e.Display.EnableClippingPlanes(true); }
    }

    // 사각형 안의 절단면: 분류별 채움과 절단선. 도면이 되는 곳만 그려진다.
    private static void DrawPreview(DrawEventArgs e, RhinoDoc doc, Cache cache)
    {
        var frame = cache.Frames.FirstOrDefault(f => f.Data.Id == cache.PreviewId);
        if (frame is null) return;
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
    }
}
