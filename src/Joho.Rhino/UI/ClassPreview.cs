using Eto.Drawing;
using Eto.Forms;
using Joho.Drawing;

namespace Joho.UI;

// Joho.Pen(선두께표의 펜)과 이름이 겹친다. 여기서는 그리는 펜이다.
using Pen = Eto.Drawing.Pen;

/// <summary>
/// 분류 하나가 도면에서 어떻게 그려지는지 보여 주는 그림. 지금 고른 CTB로 인쇄한 모습이다
/// (검정·회색, 실제 선두께 비율, 선종류, 절단면 채움). 종이를 확대해서 본 것으로, 무늬 간격은 1/100 도면 기준이다.
/// </summary>
internal sealed class ClassPreview : Drawable
{
    /// <summary>종이 1mm를 몇 px로 그리는가.</summary>
    private const float Zoom = 8f;
    /// <summary>무늬 간격을 계산할 때 가정하는 도면 축척.</summary>
    private const double PatternScale = 100;

    private ClassLook? look;
    private Standard? standard;

    public ClassPreview(bool compact = false)
    {
        Compact = compact;
        Size = compact ? new Size(112, 46) : new Size(260, 108);
        Paint += (_, e) => Render(e.Graphics, new RectangleF(0, 0, Width, Height), standard, look, Compact);
    }

    public bool Compact { get; }

    public void Set(Standard? std, ClassLook? value)
    {
        standard = std;
        look = value;
        Invalidate();
    }

    private static readonly Color Paper = Colors.White;
    private static readonly Color Ink = Color.FromArgb(70, 70, 70);

    public static void Render(Graphics g, RectangleF box, Standard? std, ClassLook? look, bool compact)
    {
        // 보여 줄 분류가 없으면 종이도 그리지 않는다.
        if (std is null || look is null) return;
        g.AntiAlias = true;
        g.FillRectangle(Paper, box);
        g.DrawRectangle(new Pen(Color.FromArgb(128, 128, 128, 160), 1f), new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1, box.Height - 1));
        var font = SystemFonts.Default(compact ? 8 : 9);
        if (look.Hidden)
        {
            var text = "도면에 그리지 않음";
            var size = g.MeasureString(font, text);
            g.DrawText(font, Ink, box.X + (box.Width - size.Width) / 2, box.Y + (box.Height - size.Height) / 2, text);
            return;
        }

        var captionHeight = compact ? 0f : 30f;
        var pad = compact ? 5f : 10f;
        var cellWidth = (box.Width - pad * 3) / 2;
        var cellHeight = box.Height - pad * 2 - captionHeight;
        var cutBox = new RectangleF(box.X + pad, box.Y + pad, cellWidth, cellHeight);
        var seenBox = new RectangleF(cutBox.Right + pad, box.Y + pad, cellWidth, cellHeight);

        // 절단: 채움 위에 절단선
        if (look.Fill is not null && look.FillLayer is not null) DrawFill(g, cutBox, look.Fill, look.FillLayer);
        if (look.Cut is not null) Stroke(g, std, look.Cut, Corners(cutBox), closed: true);

        // 보이는 선: 바깥 = 도면 전체의 윤곽, 안의 상자 = 개체의 윤곽, 가는 선 = 안쪽 모서리
        if (look.SceneOutline is not null) Stroke(g, std, look.SceneOutline, Corners(seenBox), closed: true);
        if (look.Seen is not null)
        {
            var inner = new RectangleF(seenBox.X + seenBox.Width * 0.18f, seenBox.Y + seenBox.Height * 0.32f, seenBox.Width * 0.5f, seenBox.Height * 0.68f);
            Stroke(g, std, look.Seen, new[] { new PointF(inner.Left, inner.Bottom), new PointF(inner.Left, inner.Top), new PointF(inner.Right, inner.Top), new PointF(inner.Right, inner.Bottom) }, closed: false);
            if (look.InnerEdge is not null)
            {
                var x = inner.Left + inner.Width * 0.5f;
                Stroke(g, std, look.InnerEdge, new[] { new PointF(x, inner.Top), new PointF(x, inner.Bottom) }, closed: false);
                var y = seenBox.Y + seenBox.Height * 0.16f;
                Stroke(g, std, look.InnerEdge, new[] { new PointF(seenBox.Left, y), new PointF(seenBox.Right, y) }, closed: false);
            }
        }

        if (compact) return;
        var top = cutBox.Bottom + 5;
        g.DrawText(font, Ink, cutBox.Left, top, "절단 " + Mm(look.Cut));
        if (look.Fill is not null)
            g.DrawText(font, Ink, cutBox.Left, top + 13, look.Fill.IsSolid ? "채움" : "무늬 " + look.Fill.Pattern);
        g.DrawText(font, Ink, seenBox.Left, top, "보이는 선");
        g.DrawText(font, Ink, seenBox.Left, top + 13, look.SeenByRule
            ? $"{Mm(look.SceneOutline)} / {Mm(look.Seen)} / {Mm(look.InnerEdge)}"
            : Mm(look.Seen));
    }

    private static string Mm(LineLook? line) => line is null ? "—" : line.Mm.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    private static PointF[] Corners(RectangleF r) => new[] { r.TopLeft, r.TopRight, r.BottomRight, r.BottomLeft };

    /// <summary>인쇄 두께(mm)를 화면 굵기로. 너무 가는 선은 보이는 만큼만 남긴다.</summary>
    private static float Thickness(double mm) => (float)Math.Max(mm * Zoom, 0.45);

    /// <summary>선 하나를 인쇄 색·두께·선종류로 긋는다. 선종류 무늬는 종이 위 mm다.</summary>
    private static void Stroke(Graphics g, Standard std, LineLook line, IReadOnlyList<PointF> points, bool closed)
    {
        var color = ClassGlyph.Rgb(line.PrintRgb);
        var pen = new Pen(color, Thickness(line.Mm)) { LineJoin = PenLineJoin.Miter };
        var pattern = line.IsContinuous ? null : std.FindLinetype(line.Linetype)?.Pattern;
        var list = points.ToList();
        if (closed) list.Add(points[0]);
        if (pattern is null || pattern.Length == 0)
        {
            var path = GraphicsPath.Create();
            path.AddLines(list);
            g.DrawPath(pen, path);
            return;
        }
        // 꺾인 곳을 지나도 무늬가 이어지게 한 번에 걷는다.
        var index = 0;
        var left = Math.Abs(pattern[0]) * Zoom;
        for (var i = 0; i + 1 < list.Count; i++)
        {
            var a = list[i];
            var b = list[i + 1];
            var length = a.Distance(b);
            if (length < 1e-3) continue;
            var ux = (b.X - a.X) / length;
            var uy = (b.Y - a.Y) / length;
            var at = 0.0;
            var guard = 0;
            while (at < length - 1e-6 && guard++ < 2000)
            {
                var step = Math.Min(left, length - at);
                var value = pattern[index];
                var from = new PointF((float)(a.X + ux * at), (float)(a.Y + uy * at));
                if (value > 0 && step > 0)
                    g.DrawLine(pen, from, new PointF((float)(a.X + ux * (at + step)), (float)(a.Y + uy * (at + step))));
                else if (value == 0)
                {
                    var d = Math.Max(pen.Thickness, 1.2f);
                    g.FillEllipse(color, from.X - d / 2, from.Y - d / 2, d, d);
                }
                at += step;
                left -= step;
                if (left <= 1e-6)
                {
                    index = (index + 1) % pattern.Length;
                    left = Math.Abs(pattern[index]) * Zoom;
                    // 점(0)만 이어지는 무늬에서 멈추지 않게
                    if (left <= 1e-6 && pattern.All(v => v == 0)) break;
                }
            }
        }
    }

    private static void DrawFill(Graphics g, RectangleF box, FillDef fill, LineLook layer)
    {
        var color = ClassGlyph.Rgb(layer.PrintRgb);
        if (fill.IsSolid)
        {
            g.FillRectangle(color, box);
            return;
        }
        var lines = DrawingLayers.HatchLines(fill.Pattern);
        if (lines.Count == 0) return;
        // 무늬 단위(모델 mm) → 종이 mm(1/100) → px
        var unit = fill.Scale / PatternScale * Zoom;
        var pen = new Pen(color, Thickness(layer.Mm));
        var rotation = fill.Rotation * Math.PI / 180;
        var center = box.Center;
        var reach = Math.Sqrt(box.Width * box.Width + box.Height * box.Height) / 2 + 2;
        g.SaveTransform();
        g.SetClip(box);
        try
        {
            foreach (var line in lines)
            {
                var angle = line.Angle + rotation;
                // 화면은 y가 아래로 자란다.
                var dx = Math.Cos(angle);
                var dy = -Math.Sin(angle);
                var nx = -Math.Sin(angle);
                var ny = -Math.Cos(angle);
                var spacing = Math.Abs(line.OffsetY) * unit;
                if (spacing < 1.5) spacing = 1.5;
                var shift = line.OffsetX * unit;
                var dashes = line.Dashes.Select(d => d * unit).ToArray();
                var period = dashes.Sum(Math.Abs);
                var count = (int)Math.Ceiling(reach / spacing);
                if (count > 400) continue;
                for (var k = -count; k <= count; k++)
                {
                    var ox = center.X + nx * spacing * k + dx * shift * k;
                    var oy = center.Y + ny * spacing * k + dy * shift * k;
                    if (dashes.Length == 0 || period < 1.0)
                    {
                        g.DrawLine(pen, (float)(ox - dx * reach * 2), (float)(oy - dy * reach * 2), (float)(ox + dx * reach * 2), (float)(oy + dy * reach * 2));
                        continue;
                    }
                    var start = -Math.Ceiling(reach * 2 / period) * period;
                    var t = start;
                    var i = 0;
                    var guard = 0;
                    while (t < reach * 2 && guard++ < 4000)
                    {
                        var d = dashes[i % dashes.Length];
                        var len = Math.Abs(d);
                        if (d > 0)
                            g.DrawLine(pen, (float)(ox + dx * t), (float)(oy + dy * t), (float)(ox + dx * (t + len)), (float)(oy + dy * (t + len)));
                        else if (d == 0)
                            g.FillEllipse(color, (float)(ox + dx * t) - 0.6f, (float)(oy + dy * t) - 0.6f, 1.2f, 1.2f);
                        t += Math.Max(len, d == 0 ? 0.0 : 1e-3);
                        i++;
                        if (len == 0 && dashes.All(v => v == 0)) break;
                    }
                }
            }
        }
        finally
        {
            g.ResetClip();
            g.RestoreTransform();
        }
    }
}
