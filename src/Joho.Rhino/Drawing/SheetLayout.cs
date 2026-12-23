using Joho.Data;
using Rhino;
using Rhino.Display;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace Joho.Drawing;

/// <summary>
/// 도면 한 장의 레이아웃(종이). A3 한 장에, 모델 공간의 도곽 범위를 1:축척으로 보는 디테일 하나를 둔다.
/// 인쇄와 그림·PDF·SVG 내보내기는 이 종이로 한다.
/// </summary>
public static class SheetLayout
{
    private const string DetailName = "JOHO 도면";

    public static RhinoPageView? Find(RhinoDoc doc, SectionFrame frame) =>
        Guid.TryParse(frame.Data.Layout, out var id) ? doc.Views.GetPageViews().FirstOrDefault(p => p.MainViewport.Id == id) : null;

    /// <summary>이 단면의 종이를 만들거나 지금의 자리·축척·이름에 맞춘다.</summary>
    public static RhinoPageView Ensure(RhinoDoc doc, SectionFrame frame, SheetPlace place)
    {
        var paper = place.Paper;
        var active = doc.Views.ActiveView;
        // 종이 단위가 mm가 아닐 수 있다.
        var mm = RhinoMath.UnitScale(UnitSystem.Millimeters, doc.PageUnitSystem);
        var width = paper.Width * mm;
        var height = paper.Height * mm;
        using var quiet = DrawingWriter.Quiet();
        var page = Find(doc, frame);
        var created = page is null;
        page ??= doc.Views.AddPageView(frame.Data.Name, width, height)
            ?? throw new InvalidOperationException("레이아웃을 만들지 못했습니다.");
        try
        {
            if (page.PageName != frame.Data.Name) page.PageName = frame.Data.Name;
            if (Math.Abs(page.PageWidth - width) > 1e-6) page.PageWidth = width;
            if (Math.Abs(page.PageHeight - height) > 1e-6) page.PageHeight = height;

            var detail = page.GetDetailViews().FirstOrDefault(d => d.Attributes.Name == DetailName);
            if (detail is null)
            {
                detail = page.AddDetailView(DetailName, new Point2d(0, 0), new Point2d(width, height), DefinedViewportProjection.Top)
                    ?? throw new InvalidOperationException("레이아웃의 디테일을 만들지 못했습니다.");
                // 디테일의 테두리는 인쇄하지 않는다: 인쇄하지 않는 레이어에 둔다.
                var layerIndex = DrawingLayers.Parent(doc);
                var layer = doc.Layers[layerIndex];
                if (layer.PlotWeight >= 0) layer.PlotWeight = -1;
                detail.Attributes.LayerIndex = layerIndex;
                detail.Attributes.Name = DetailName;
                detail.CommitChanges();
            }

            // 이미 맞으면 건드리지 않는다.
            var center = place.Bounds.Center;
            var viewport = detail.Viewport;
            var target = viewport.CameraTarget;
            var ratio = detail.DetailGeometry.PageToModelRatio;
            var wanted = mm / place.Scale;
            var aligned = viewport.IsParallelProjection && viewport.CameraDirection.IsParallelTo(-Vector3d.ZAxis, 1e-9) == 1
                && Math.Abs(target.X - center.X) < 1e-6 && Math.Abs(target.Y - center.Y) < 1e-6
                && Math.Abs(ratio - wanted) < wanted * 1e-9;
            if (!aligned)
            {
                detail.DetailGeometry.IsProjectionLocked = false;
                detail.CommitChanges();
                viewport.SetProjection(DefinedViewportProjection.Top, null, false);
                viewport.SetCameraLocations(center, center + Vector3d.ZAxis * 100_000);
                detail.CommitViewportChanges();
                // 모델의 '축척' 길이가 종이의 1mm.
                detail.DetailGeometry.SetScale(place.Scale, doc.ModelUnitSystem, mm, doc.PageUnitSystem);
                detail.DetailGeometry.IsProjectionLocked = true;
                detail.CommitChanges();
            }
        }
        finally
        {
            // 종이를 새로 만들면 Rhino가 그 종이로 화면을 바꾼다. 하던 화면으로 돌려놓는다.
            if (created && active is not null && doc.Views.ActiveView?.ActiveViewportID != active.ActiveViewportID) doc.Views.ActiveView = active;
        }
        return page;
    }

    /// <summary>이 단면의 종이를 지운다.</summary>
    public static void Delete(RhinoDoc doc, SectionFrame frame)
    {
        using var quiet = DrawingWriter.Quiet();
        Find(doc, frame)?.Close();
    }

    /// <summary>이 단면의 종이를 화면에 연다.</summary>
    public static bool Show(RhinoDoc doc, SectionFrame frame)
    {
        var page = Find(doc, frame);
        if (page is null) return false;
        doc.Views.ActiveView = page;
        return true;
    }
}
