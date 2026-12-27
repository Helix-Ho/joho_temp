using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Joho.Data;
using Joho.Drawing;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace Joho.Export;

/// <summary>
/// 마지막으로 내보낸 장의 지문. 내보낼 때 이 3dm에 적어 두고, 지금의 내용과 견주어 그 뒤로 달라진 장을 안다.
/// 지문은 장에 놓인 선과 주기에서 낸다. 도곽과 표제란의 글자는 넣지 않는다(DATE 칸은 달이 바뀌면 저절로 바뀐다).
/// </summary>
public static class ExportLog
{
    /// <summary>이 장의 지금 내용을 내보낸 것으로 적는다.</summary>
    public static void Record(RhinoDoc doc, SectionFrame frame) => JohoDoc.SetPrint(doc, JohoKeys.Exports, frame.Data.Id, Fingerprint(doc, frame));

    /// <summary>
    /// 내보내는 것(만든 선과, 보이는 덧그린 것)의 지문. 자리는 도곽의 왼쪽 아래에서 0.01까지 재고, 개체의 차례와 선의 방향은 보지 않는다:
    /// 도면을 옮기거나 같은 내용으로 다시 만들어도 지문은 같다.
    /// </summary>
    public static string Fingerprint(RhinoDoc doc, SectionFrame frame)
    {
        var place = DrawingWriter.Place(doc, frame, allocate: false);
        var fields = place.Paper.FieldLayer;
        var objects = DrawingWriter.Generated(doc, frame.Data.Id)
            .Where(o => o.Attributes.GetUserString(JohoKeys.Part) is not (JohoKeys.PartTitle or JohoKeys.PartTitleMark)
                && !doc.Layers[o.Attributes.LayerIndex].Name.Equals(fields, StringComparison.OrdinalIgnoreCase)).ToList();
        if (JohoDoc.GetSettings(doc).ShowAdditions) objects.AddRange(DrawingWriter.AdditionsIn(doc, place.Bounds).Where(o => !o.IsHidden));
        var lines = objects.Select(o => doc.Layers[o.Attributes.LayerIndex].Name + "|" + Describe(o.Geometry, place.Origin)).OrderBy(l => l, StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines))))[..32].ToLowerInvariant();
    }

    private static string Describe(GeometryBase geometry, Point3d origin)
    {
        // 0을 더해 -0을 0으로 적는다.
        static string N(double v) => (Math.Round(v, 2) + 0.0).ToString("0.##", CultureInfo.InvariantCulture);
        string P(Point3d p) => N(p.X - origin.X) + "," + N(p.Y - origin.Y);
        string Ps(IEnumerable<Point3d> points) => string.Join(" ", points.Select(P));
        // 같은 모델을 다시 열어 만들면 같은 선이 반대 방향이나 다른 시작점으로 나오기도 한다. 마디로 나누어, 방향과 차례를 보지 않고 적는다.
        string C(Curve curve)
        {
            var pieces = curve.DuplicateSegments();
            return string.Join(";", (pieces is { Length: > 0 } ? pieces : new[] { curve }).Select(Piece).OrderBy(t => t, StringComparer.Ordinal));
        }
        string Piece(Curve piece)
        {
            string Ends() => string.Join(" ", new[] { P(piece.PointAtStart), P(piece.PointAtEnd) }.OrderBy(t => t, StringComparer.Ordinal));
            if (piece.IsLinear()) return Ends();
            if (piece.TryGetCircle(out var circle)) return $"o {P(circle.Center)} {N(circle.Radius)}";
            if (piece.TryGetArc(out var arc)) return $"a {P(arc.MidPoint)} {Ends()}";
            var points = piece.ToNurbsCurve()?.Points.Select(p => p.Location).ToList() ?? new List<Point3d>();
            string ahead = Ps(points), back = Ps(Enumerable.Reverse(points));
            return string.CompareOrdinal(ahead, back) <= 0 ? ahead : back;
        }
        string Box(GeometryBase g)
        {
            var box = g.GetBoundingBox(true);
            return Ps(new[] { box.Min, box.Max });
        }
        var shape = geometry switch
        {
            Curve curve => C(curve),
            Hatch hatch => $"{hatch.PatternIndex} " + string.Join(";", hatch.Get3dCurves(true).Concat(hatch.Get3dCurves(false)).Select(C)),
            TextEntity text => $"{P(text.Plane.Origin)} {N(text.TextHeight * text.DimensionScale)} {N(text.TextRotationRadians)} {text.Justification} {text.PlainText}",
            LinearDimension dim when dim.Get3dPoints(out var e1, out var e2, out var a1, out var a2, out _, out _) =>
                $"{Ps(new[] { e1, e2, a1, a2, dim.Plane.PointAt(dim.TextPosition.X, dim.TextPosition.Y) })} {dim.PlainText}",
            Leader leader => $"{Ps(leader.Points3D)} {leader.PlainText}",
            AnnotationBase annotation => $"{Box(annotation)} {annotation.PlainText}",
            _ => Box(geometry),
        };
        return geometry.ObjectType + " " + shape;
    }
}
