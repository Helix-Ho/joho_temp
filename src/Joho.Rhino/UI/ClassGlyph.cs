using Eto.Drawing;
using Eto.Forms;

namespace Joho.UI;

// Joho.Pen(선두께표의 펜)과 이름이 겹친다. 여기서는 그리는 펜이다.
using Pen = Eto.Drawing.Pen;

/// <summary>
/// 도면 분류의 기호: 네모 = 절단선의 CTB 색, 반원(또는 원) = 보이는 선의 CTB 색.
/// 합친 기호는 정사각형 틀 하나에 들어간다: 왼쪽 절반은 세로로 긴 직사각형, 작은 틈, 오른쪽 절반은 반원.
/// 색은 화면용 색 번호(ACI)의 색이다. 인쇄 모습은 <see cref="ClassPreview"/>가 보여 준다.
/// </summary>
internal static class ClassGlyph
{
    /// <summary>기호가 들어가는 정사각형 틀의 한 변.</summary>
    public const int Frame = 13;
    private const float Gap = 1.6f;
    /// <summary>상속 표시(꺾인 화살표)가 차지하는 너비.</summary>
    public const int InheritWidth = 8;
    public const int Width = Frame + 2;
    public const int Height = Frame + 2;

    /// <summary>패널 바탕이 어두운가.</summary>
    public static bool DarkUi
    {
        get
        {
            var c = SystemColors.ControlBackground;
            return 0.299 * c.R + 0.587 * c.G + 0.114 * c.B < 0.5;
        }
    }

    /// <summary>색 번호의 화면 색. 7번은 AutoCAD처럼 바탕에 따라 흰색 또는 검정.</summary>
    public static Color Screen(int aci)
    {
        if (aci == 7) return DarkUi ? Colors.White : Colors.Black;
        var (r, g, b) = Aci.ToBytes(aci);
        return Color.FromArgb(r, g, b);
    }

    public static Color Outline => DarkUi ? Color.FromArgb(255, 255, 255, 120) : Color.FromArgb(0, 0, 0, 120);

    public static Color Rgb(int rgb)
    {
        var (r, g, b) = Aci.Split(rgb);
        return Color.FromArgb(r, g, b);
    }

    /// <summary>세로 직사각형 + 틈 + 반원(정사각형 틀 안). inherited면 왼쪽에 작은 꺾인 화살표.</summary>
    public static void Draw(Graphics g, RectangleF box, ClassLook look, bool inherited = false)
    {
        Align(g);
        var h = Math.Min(box.Height - 2, (float)Frame);
        // 반 픽셀 자리에 두어 1픽셀 선이 또렷하게 나오게 한다.
        var top = (float)Math.Floor(box.Top + (box.Height - h) / 2) + 0.5f;
        var x = (float)Math.Floor(box.Left) + 1.5f;
        if (inherited)
        {
            var pen = new Pen(Outline, 1.2f);
            var y = top + h * 0.62f;
            g.DrawLine(pen, x + 1, top + 1, x + 1, y);
            g.DrawLine(pen, x + 1, y, x + 6, y);
            g.DrawLine(pen, x + 4, y - 2, x + 6, y);
            g.DrawLine(pen, x + 4, y + 2, x + 6, y);
            x += InheritWidth;
        }
        // 정사각형을 세로로 반 자른 왼쪽, 원을 반 자른 오른쪽
        var square = new RectangleF(x, top, h / 2 - Gap / 2, h);
        var circle = new RectangleF(x + Gap / 2, top, h - Gap / 2, h);
        var hollow = look.Hidden || look.Class is null;
        DrawSquare(g, square, hollow ? null : look.Cut);
        DrawCircle(g, circle, hollow ? null : look.Seen, look.SeenByRule, halfOnly: true);
        if (look.Hidden)
            g.DrawLine(new Pen(Outline, 1.2f), x - 1, top + h + 1, x + h + 1, top - 1);
    }

    /// <summary>
    /// 채움과 선이 같은 자리에 그려지게 한다. Eto는 기본값(PixelOffsetMode.None)에서 선만 반 픽셀 오른쪽 아래로 밀어 그려서,
    /// 채운 도형 위에 테두리나 안쪽 고리를 그리면 한쪽으로 치우쳐 보인다.
    /// </summary>
    public static void Align(Graphics g) => g.PixelOffsetMode = PixelOffsetMode.Half;

    /// <summary>절단선의 네모. line이 null이면 빈 테두리.</summary>
    public static void DrawSquare(Graphics g, RectangleF box, LineLook? line)
    {
        Align(g);
        if (line is not null) g.FillRectangle(Screen(line.Aci), box);
        g.DrawRectangle(new Pen(Outline, 1f), box);
    }

    /// <summary>
    /// 보이는 선의 원. byRule이면(윤곽 규칙) 안쪽에 테두리를 한 번 더 그린다.
    /// halfOnly면 box의 오른쪽 절반만(반원).
    /// </summary>
    public static void DrawCircle(Graphics g, RectangleF box, LineLook? line, bool byRule, bool halfOnly = false)
    {
        Align(g);
        IGraphicsPath Shape(RectangleF r, bool closed = true)
        {
            var path = GraphicsPath.Create();
            if (halfOnly)
            {
                path.AddArc(r, -90, 180);
                if (closed) path.CloseFigure();
            }
            else path.AddEllipse(r);
            return path;
        }
        var outer = Shape(box);
        if (line is not null) g.FillPath(Screen(line.Aci), outer);
        g.DrawPath(new Pen(Outline, 1f), outer);
        if (byRule && line is not null)
        {
            // 같은 중심의 작은 원(반원이면 같은 중심의 호)
            const float inset = 2.8f;
            var inner = new RectangleF(box.X + inset, box.Y + inset, box.Width - inset * 2, box.Height - inset * 2);
            // 채운 색과 구분되는 쪽으로
            var c = Screen(line.Aci);
            var bright = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B > 0.55;
            g.DrawPath(new Pen(bright ? Color.FromArgb(0, 0, 0, 200) : Color.FromArgb(255, 255, 255, 220), 1f), Shape(inner, closed: false));
        }
    }

    private static readonly Dictionary<string, Image> Icons = new();

    /// <summary>표의 칸에 넣는 작은 그림. 같은 모양은 한 번만 만든다.</summary>
    public static Image Icon(ClassLook look, bool inherited = false)
    {
        var hollow = look.Hidden || look.Class is null;
        var key = string.Join("|", hollow ? 0 : look.Cut?.Aci ?? 0, hollow ? 0 : look.Seen?.Aci ?? 0, look.SeenByRule, look.Hidden, inherited, DarkUi);
        lock (Icons)
        {
            if (Icons.TryGetValue(key, out var cached)) return cached;
            const int scale = 2;
            var width = Width + (inherited ? InheritWidth : 0);
            var bitmap = new Bitmap(width * scale, Height * scale, PixelFormat.Format32bppRgba);
            using (var g = new Graphics(bitmap))
            {
                g.AntiAlias = true;
                g.ScaleTransform(scale);
                Draw(g, new RectangleF(0, 0, width, Height), look, inherited);
            }
            Image icon = new Icon(scale, bitmap);
            return Icons[key] = icon;
        }
    }
}

internal enum SwatchShape { Glyph, Square, Circle }

/// <summary>기호를 그리는 작은 컨트롤(선택 칸 옆, 정보란).</summary>
internal sealed class Swatch : Drawable
{
    private ClassLook? look;
    private LineLook? line;
    private bool byRule;
    private bool inherited;
    private bool blank = true;

    public Swatch(SwatchShape shape)
    {
        Shape = shape;
        Size = shape == SwatchShape.Glyph ? new Size(ClassGlyph.Width + ClassGlyph.InheritWidth, ClassGlyph.Height + 2) : new Size(16, 18);
        Paint += (_, e) =>
        {
            if (blank) return;
            var g = e.Graphics;
            g.AntiAlias = true;
            var box = new RectangleF(0, 0, Width, Height);
            switch (Shape)
            {
                case SwatchShape.Glyph:
                    if (look is not null) ClassGlyph.Draw(g, box, look, inherited);
                    break;
                case SwatchShape.Square:
                    ClassGlyph.DrawSquare(g, new RectangleF(2.5f, (float)Math.Floor((Height - 11) / 2f) + 0.5f, 11, 11), line);
                    break;
                case SwatchShape.Circle:
                    ClassGlyph.DrawCircle(g, new RectangleF(2.5f, (float)Math.Floor((Height - 12) / 2f) + 0.5f, 11, 11), line, byRule);
                    break;
            }
        };
    }

    public SwatchShape Shape { get; }

    public void Set(ClassLook? value, bool isInherited = false)
    {
        look = value;
        inherited = isInherited;
        blank = value is null;
        Invalidate();
    }

    /// <summary>아무것도 그리지 않는다.</summary>
    public void Clear()
    {
        blank = true;
        Invalidate();
    }

    public void Set(LineLook? value, bool rule = false)
    {
        line = value;
        byRule = rule;
        blank = false;
        Invalidate();
    }
}
