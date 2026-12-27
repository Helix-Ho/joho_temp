using System.Drawing;
using Joho.Data;
using Rhino;
using Rhino.Display;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace Joho.Drawing;

/// <summary>
/// JohoSection을 문서에 만들고 읽고 고친다. 실체는 'JOHO::단면' 레이어의 Rhino 클리핑 평면 개체이고,
/// JOHO 데이터는 그 개체의 사용자 문자열 하나다. 플러그인이 없으면 보통의 클리핑 평면으로 보인다.
/// </summary>
public static class SectionStore
{
    public const double MinSize = 10;

    // ---- 레이어

    public static int EnsureLayer(RhinoDoc doc, string child, Color color)
    {
        var root = doc.Layers.FindByFullPath(JohoKeys.RootLayer, -1);
        if (root < 0) root = doc.Layers.Add(new Layer { Name = JohoKeys.RootLayer, Color = Color.Black });
        var path = JohoKeys.RootLayer + "::" + child;
        var index = doc.Layers.FindByFullPath(path, -1);
        if (index >= 0) return index;
        return doc.Layers.Add(new Layer { Name = child, ParentLayerId = doc.Layers[root].Id, Color = color });
    }

    /// <summary>예전 판이 단면 레이어에 주던 기본색(빨강).</summary>
    private static readonly Color OldSectionColor = Color.FromArgb(220, 60, 40);

    /// <summary>단면 레이어의 처음 색: 먹색. 뷰 바탕이 어두우면 밝은 회색. 단면은 이 레이어의 색으로 그려지고, 색을 바꾸면 따라간다.</summary>
    public static Color DefaultSectionColor => DrawingLayers.DarkViewport ? Color.FromArgb(235, 235, 235) : Color.FromArgb(34, 34, 34);

    public static int SectionLayer(RhinoDoc doc) => EnsureLayer(doc, JohoKeys.SectionLayer, DefaultSectionColor);

    /// <summary>예전 판이 만든 단면 레이어가 그때의 기본색 그대로면 지금의 기본색으로 바꾼다. 사용자가 고른 색은 두고, 바꿨으면 true.</summary>
    public static bool RefreshSectionLayerColor(RhinoDoc doc)
    {
        var index = doc.Layers.FindByFullPath(JohoKeys.RootLayer + "::" + JohoKeys.SectionLayer, -1);
        if (index < 0 || doc.Layers[index].Color.ToArgb() != OldSectionColor.ToArgb()) return false;
        doc.Layers[index].Color = DefaultSectionColor;
        return true;
    }

    // ---- 읽기

    public static List<SectionFrame> All(RhinoDoc doc)
    {
        var list = new List<SectionFrame>();
        foreach (var obj in doc.Objects.GetObjectList(new ObjectEnumeratorSettings
                 {
                     ObjectTypeFilter = ObjectType.ClipPlane, NormalObjects = true, LockedObjects = true, HiddenObjects = true,
                     DeletedObjects = false, IncludeLights = false, IncludeGrips = false,
                 }))
        {
            if (SectionFrame.From(obj) is { } frame) list.Add(frame);
        }
        // 빈 도면은 개체가 아니라 문서에 적혀 있다. 같은 id의 단면이 있으면 단면이 이긴다(있을 수 없는 일이지만 둘로 세지 않는다).
        var ids = list.Select(f => f.Data.Id).ToHashSet();
        foreach (var data in JohoDoc.GetBlankSheets(doc))
            if (data.Blank && ids.Add(data.Id)) list.Add(SectionFrame.OfBlank(data));
        return list.OrderBy(f => f.Data.Name, StringComparer.CurrentCulture).ThenBy(f => f.Data.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>id 또는 이름으로 찾는다.</summary>
    public static SectionFrame Find(RhinoDoc doc, string key)
    {
        var all = All(doc);
        var byId = all.FirstOrDefault(f => f.Data.Id == key);
        if (byId is not null) return byId;
        var byName = all.Where(f => f.Data.Name == key).ToList();
        return byName.Count switch
        {
            1 => byName[0],
            0 => throw new ArgumentException($"단면을 찾을 수 없습니다: {key}"),
            _ => throw new ArgumentException($"이름이 '{key}'인 단면이 {byName.Count}개 있습니다. id를 쓰세요."),
        };
    }

    public static SectionFrame? TryFind(RhinoDoc doc, string? id) =>
        id is null ? null : All(doc).FirstOrDefault(f => f.Data.Id == id);

    public static string NextName(RhinoDoc doc)
    {
        var names = All(doc).Select(f => f.Data.Name).ToHashSet();
        for (var i = 1; ; i++)
        {
            var name = $"도면 {i}";
            if (!names.Contains(name)) return name;
        }
    }

    // ---- 만들기

    /// <param name="drawing">도면 좌표계(원점 = 사각형 왼쪽 아래, X 오른쪽, Y 위, Z 보는 사람 쪽).</param>
    public static SectionFrame Create(RhinoDoc doc, Plane drawing, double width, double height, double depth, SectionData data)
    {
        if (!drawing.IsValid) throw new ArgumentException("단면 평면이 올바르지 않습니다.");
        if (width < MinSize || height < MinSize) throw new ArgumentException($"단면 범위는 가로·세로 {MinSize}mm 이상이어야 합니다.");
        if (depth <= 0) throw new ArgumentException("깊이는 0보다 커야 합니다.");
        if (string.IsNullOrWhiteSpace(data.Id)) data.Id = SectionData.NewId();
        if (string.IsNullOrWhiteSpace(data.Name)) data.Name = NextName(doc);
        if (data.Scale <= 0) data.Scale = PaperFit.SuggestScale(JohoDoc.GetStandard(doc).DefaultPaper, width, height);

        var undo = doc.BeginUndoRecord("JohoSection");
        try
        {
            var layer = SectionLayer(doc);
            // Rhino는 자를 뷰포트 없이는 클리핑 평면을 만들지 못한다. 하나를 주고 만든 뒤 바로 뺀다.
            // 그래서 만든 직후에는 어느 뷰도 잘리지 않는다. 자르는 것은 미리보기를 켤 때다.
            var seed = doc.Views.ActiveView?.ActiveViewportID ?? Guid.Empty;
            var id = doc.Objects.AddClippingPlane(SectionFrame.NativePlane(drawing, width), width, height, new[] { seed },
                new ObjectAttributes { LayerIndex = layer, Name = data.Name });
            if (id == Guid.Empty || doc.Objects.FindId(id) is not ClippingPlaneObject clip)
                throw new InvalidOperationException("클리핑 평면을 만들지 못했습니다.");
            clip.ClippingPlaneGeometry.RemoveClipViewportId(seed);
            clip.ClippingPlaneGeometry.PlaneDepthEnabled = true;
            clip.ClippingPlaneGeometry.PlaneDepth = depth;
            clip.Attributes.SetUserString(JohoKeys.Section, data.ToJson());
            clip.CommitChanges();
        }
        finally { doc.EndUndoRecord(undo); }
        JohoDoc.RaiseChanged(doc, JohoChange.Sections);
        return Find(doc, data.Id);
    }

    /// <summary>빈 도면에 없는 것(자르는 면)을 고치려 할 때의 말.</summary>
    public const string NoPlane = "빈 도면에는 자르는 면이 없습니다";

    /// <summary>빈 도면(단면 없는 도면)을 만든다. 도곽과 표제란만 있는 장이다.</summary>
    public static SectionFrame CreateBlank(RhinoDoc doc, SectionData data)
    {
        data.Blank = true;
        if (string.IsNullOrWhiteSpace(data.Id)) data.Id = SectionData.NewId();
        if (string.IsNullOrWhiteSpace(data.Name)) data.Name = NextName(doc);
        // 축척을 주지 않은 빈 도면은 축척 없는 장이다(SCALE 칸에 NONE).
        data.NoScale = data.Scale <= 0;
        if (data.NoScale) data.Scale = PaperFit.BlankScale;
        var undo = doc.BeginUndoRecord("JohoSheet");
        try { JohoDoc.SetBlankSheet(doc, data.Id, data); }
        finally { doc.EndUndoRecord(undo); }
        JohoDoc.RaiseChanged(doc, JohoChange.Sections);
        return Find(doc, data.Id);
    }

    // ---- 고치기

    private static ClippingPlaneObject Object(RhinoDoc doc, SectionFrame frame) =>
        doc.Objects.FindId(frame.ObjectId) as ClippingPlaneObject ?? throw new InvalidOperationException("단면 개체가 없습니다(지워졌을 수 있습니다).");

    /// <summary>데이터(도면명, 축척, 반대편, 표제란 항목 등)를 고친다.</summary>
    public static SectionFrame SetData(RhinoDoc doc, SectionFrame frame, Action<SectionData> edit, bool raise = true)
    {
        if (frame.Blank)
        {
            var sheet = JohoDoc.GetBlankSheets(doc).FirstOrDefault(d => d.Id == frame.Data.Id) ?? throw new InvalidOperationException("빈 도면이 없습니다(지워졌을 수 있습니다).");
            edit(sheet);
            if (sheet.Scale <= 0) throw new ArgumentException("축척은 1 이상이어야 합니다.");
            sheet.Blank = true;
            JohoDoc.SetBlankSheet(doc, sheet.Id, sheet);
            if (raise) JohoDoc.RaiseChanged(doc, JohoChange.Sections);
            return Find(doc, sheet.Id);
        }
        var clip = Object(doc, frame);
        var data = SectionData.Parse(clip.Attributes.GetUserString(JohoKeys.Section)) ?? frame.Data;
        edit(data);
        if (data.Scale <= 0) throw new ArgumentException("축척은 1 이상이어야 합니다.");
        if (data.OppositeDepth < 0) throw new ArgumentException("반대편 깊이는 0 이상이어야 합니다.");
        clip.Attributes.SetUserString(JohoKeys.Section, data.ToJson());
        clip.Attributes.Name = data.Name;
        clip.CommitChanges();
        if (raise) JohoDoc.RaiseChanged(doc, JohoChange.Sections);
        return Find(doc, data.Id);
    }

    /// <summary>사각형 크기와 깊이를 고친다. 왼쪽 아래 모서리는 그대로 둔다. null은 그대로.</summary>
    public static SectionFrame SetSize(RhinoDoc doc, SectionFrame frame, double? width, double? height, double? depth)
    {
        if (frame.Blank) throw new ArgumentException(NoPlane + ": 크기와 깊이를 정할 수 없습니다.");
        var clip = Object(doc, frame);
        var surface = clip.ClippingPlaneGeometry;
        if (width is { } w)
        {
            if (w < MinSize) throw new ArgumentException($"가로는 {MinSize}mm 이상이어야 합니다.");
            var u = surface.GetExtents(0);
            surface.SetExtents(0, new Interval(u.Max - w, u.Max), true);
        }
        if (height is { } h)
        {
            if (h < MinSize) throw new ArgumentException($"세로는 {MinSize}mm 이상이어야 합니다.");
            var v = surface.GetExtents(1);
            surface.SetExtents(1, new Interval(v.Min, v.Min + h), true);
        }
        if (depth is { } d)
        {
            if (d <= 0) throw new ArgumentException("깊이는 0보다 커야 합니다.");
            surface.PlaneDepthEnabled = true;
            surface.PlaneDepth = d;
        }
        clip.CommitChanges();
        JohoDoc.RaiseChanged(doc, JohoChange.Sections);
        return Find(doc, frame.Data.Id);
    }

    /// <summary>보는 방향을 뒤집는다(같은 사각형을 반대쪽에서 본다).</summary>
    public static SectionFrame Flip(RhinoDoc doc, SectionFrame frame)
    {
        if (frame.Blank) throw new ArgumentException(NoPlane + ": 뒤집을 수 없습니다.");
        var axis = frame.Plane.YAxis;
        var xform = Transform.Rotation(Math.PI, axis, frame.Center);
        doc.Objects.Transform(frame.ObjectId, xform, true);
        JohoDoc.RaiseChanged(doc, JohoChange.Sections);
        return Find(doc, frame.Data.Id);
    }

    /// <summary>단면을 지울 때 함께 지워지는 것: 주기 묶음(이름 → 개체 수)과, 도곽 안에 손으로 덧그린 것의 수.</summary>
    public sealed record Removed(Dictionary<string, int> Sets, int Drawn);

    /// <summary>
    /// 이 단면을 지우면 도면과 함께 사라질 것. 이 도면의 주기 묶음(개체의 표식으로 안다. 도곽 밖에 있어도 이 도면의 것이다)과,
    /// 표식 없이 손으로 덧그린 것 가운데 이 도곽 안에 있는 것(DrawingWriter.AdditionsIn: 옮길 때·내보낼 때와 같은 판정).
    /// </summary>
    public static (Removed Summary, List<RhinoObject> Objects) Belongings(RhinoDoc doc, SectionFrame frame)
    {
        var objects = Annotator.Objects(doc, frame.Data.Id).ToList();
        var seen = objects.Select(o => o.Id).ToHashSet();
        var drawn = 0;
        if (DrawingService.HasDrawing(frame))
        {
            foreach (var obj in DrawingWriter.AdditionsIn(doc, DrawingWriter.Place(doc, frame, allocate: false).Bounds))
            {
                if (!seen.Add(obj.Id)) continue;
                objects.Add(obj);
                drawn++;
            }
        }
        return (new Removed(Annotator.Sets(doc, frame.Data.Id), drawn), objects);
    }

    /// <summary>
    /// 단면을 지운다. deleteDrawing이면 그 도면의 것을 모두 함께 지운다: 만든 선, 주기 묶음, 도곽 안에 손으로 덧그린 것(Belongings).
    /// 남겨 두면 다음에 그 자리에 놓이는 도면에 섞인다. 도곽 밖에 그린 것과 도면 레이어가 아닌 레이어의 개체는 건드리지 않는다.
    /// 한 번의 실행 취소로 단면과 주기, 덧그린 것이 돌아온다(도면의 선은 실행 취소 기록에 없다. 도면을 갱신하면 다시 만들어진다).
    /// </summary>
    public static Removed Delete(RhinoDoc doc, SectionFrame frame, bool deleteDrawing)
    {
        var removed = new Removed(new Dictionary<string, int>(), 0);
        var undo = doc.BeginUndoRecord("JohoSection 삭제");
        try
        {
            // 실행 취소로 돌아오면 도면을 다시 만들어야 한다(만든 선은 실행 취소 기록에 없다). 같은 도면이라고 건너뛰지 않게 잊는다.
            DrawingService.Forget(doc, frame.Data.Id);
            if (deleteDrawing)
            {
                (removed, var objects) = Belongings(doc, frame);
                DrawingWriter.DeleteGenerated(doc, frame.Data.Id);
                using var quiet = DrawingWriter.Quiet();
                // 잠겼거나 숨긴 것도 이 도면의 것이다.
                foreach (var obj in objects) doc.Objects.Delete(obj, true, true);
            }
            SheetLayout.Delete(doc, frame);
            if (frame.Blank) JohoDoc.SetBlankSheet(doc, frame.Data.Id, null);
            else doc.Objects.Delete(frame.ObjectId, true);
        }
        finally { doc.EndUndoRecord(undo); }
        JohoDoc.RaiseChanged(doc, JohoChange.Sections | JohoChange.Drawings);
        doc.Views.Redraw();
        return removed;
    }

    // ---- 미리보기: 한 번에 한 단면, 한 뷰포트

    /// <summary>지금 미리보기 중인 단면(없으면 null).</summary>
    public static SectionFrame? Previewed(RhinoDoc doc) => All(doc).FirstOrDefault(f => f.PreviewViewports.Length > 0);

    /// <summary>
    /// 미리보기를 켜거나 끈다. 켜면 그 뷰포트의 3D 개체가 이 단면으로 잘려 보이고, 다른 단면의 미리보기는 꺼진다.
    /// </summary>
    public static void SetPreview(RhinoDoc doc, SectionFrame? frame, RhinoViewport? viewport)
    {
        using (DrawingWriter.Quiet()) ApplyPreview(doc, frame, viewport);
        JohoDoc.RaiseChanged(doc, JohoChange.Preview);
        doc.Views.Redraw();
    }

    private static void ApplyPreview(RhinoDoc doc, SectionFrame? frame, RhinoViewport? viewport)
    {
        foreach (var other in All(doc))
        {
            if (other.PreviewViewports.Length == 0) continue;
            if (doc.Objects.FindId(other.ObjectId) is not ClippingPlaneObject clip) continue;
            foreach (var view in doc.Views.GetViewList(ViewTypeFilter.Model | ViewTypeFilter.Page))
            {
                var viewports = view is RhinoPageView page ? page.GetDetailViews().Select(d => d.Viewport).Append(page.MainViewport) : new[] { view.MainViewport };
                foreach (var vp in viewports)
                    if (other.PreviewViewports.Contains(vp.Id)) clip.RemoveClipViewport(vp, true);
            }
            // 닫힌 뷰의 id가 남아 있으면 통째로 비운다.
            if (doc.Objects.FindId(other.ObjectId) is ClippingPlaneObject left && left.ClippingPlaneGeometry.ViewportIds().Length > 0)
            {
                foreach (var id in left.ClippingPlaneGeometry.ViewportIds()) left.ClippingPlaneGeometry.RemoveClipViewportId(id);
                left.CommitChanges();
            }
        }
        if (frame is not null && viewport is not null && doc.Objects.FindId(frame.ObjectId) is ClippingPlaneObject target)
            target.AddClipViewport(viewport, true);
    }
}
