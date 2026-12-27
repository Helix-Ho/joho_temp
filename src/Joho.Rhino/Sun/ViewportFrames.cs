using System.Drawing;
using Rhino.Display;

namespace Joho.Sun;

/// <summary>
/// 뷰를 그림으로 받는다. 원본은 화면에 다 그려진 버퍼(DisplayPipeline.FrameBuffer)를 읽었다. Mac에서 그 버퍼는 뷰마다 따로가 아니어서
/// 다른 뷰나 앞의 그림이 나올 때가 있고, 창이 가려져 있으면 낡은 화면이다. 그래서 ViewCapture로 그 자리에서 그린다(docs/SUN.md의 실험).
/// </summary>
public static class ViewportFrames
{
    private const int Largest = 8192;

    /// <summary>찍은 그림이 어느 표시 모드로 그려졌는지 적어 둔다. 뷰의 모드를 바꿔도 다음 그림은 앞의 모드로 그려질 수 있다.</summary>
    private sealed class Witness : DisplayConduit
    {
        public Guid Mode;
        protected override void DrawForeground(DrawEventArgs e)
        {
            if (e.Display.IsInViewCapture) Mode = e.Display.DisplayPipelineAttributes.Id;
        }
    }

    /// <summary>뷰의 픽셀에서 그림의 픽셀로 가는 배율. 원본처럼 뷰와 비율이 다르면 한 축만 가운데로 자른다.</summary>
    public static double Scale(Size view, int width, int height, bool viewportRatio) =>
        width / (double)Math.Max(1, OutputGeometry.Frame(Math.Max(1, view.Width), Math.Max(1, view.Height), width, height, viewportRatio).Width);

    /// <param name="expected">이 표시 모드로 그려져야 한다. 아니면 null을 준다. 비어 있으면 보지 않는다.</param>
    public static Bitmap? Read(RhinoView view, int width, int height, bool viewportRatio, Guid expected)
    {
        var size = view.ActiveViewport.Size;
        if (size.Width < 1 || size.Height < 1) throw new InvalidOperationException("뷰포트 화면을 읽지 못했습니다. 뷰의 크기가 0입니다.");
        int w = width, h = height;
        if (!viewportRatio)
        {
            var scale = Scale(size, width, height, false);
            w = Math.Max(width, (int)Math.Round(size.Width * scale));
            h = Math.Max(height, (int)Math.Round(size.Height * scale));
            var reduce = Math.Min(1, Largest / (double)Math.Max(w, h));
            w = Math.Max(1, (int)Math.Round(w * reduce));
            h = Math.Max(1, (int)Math.Round(h * reduce));
        }
        var viewport = view.ActiveViewport;
        var capture = new ViewCapture
        {
            Width = w, Height = h, ScaleScreenItems = false, TransparentBackground = false,
            DrawGrid = viewport.ConstructionGridVisible, DrawGridAxes = viewport.ConstructionAxesVisible, DrawAxes = viewport.WorldAxesVisible,
        };
        var witness = new Witness { Enabled = expected != Guid.Empty };
        Bitmap? pixels;
        try { pixels = capture.CaptureToBitmap(view); }
        finally { witness.Enabled = false; }
        if (pixels is null || pixels.Width < 1) throw new InvalidOperationException("뷰포트 화면을 읽지 못했습니다.");
        if (expected != Guid.Empty && witness.Mode != expected) { pixels.Dispose(); return null; }
        if (pixels.Width == width && pixels.Height == height) return pixels;
        using (pixels) return FrameCrop.Resize(pixels, width, height, false);
    }
}
