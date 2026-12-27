using System.Drawing;
using System.Text.Json.Nodes;
using Joho.Data;
using Joho.Services;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;
using Rhino.Geometry.Intersect;

namespace Joho.Drawing;

/// <summary>축선: 평면에서 본 선 하나(높이 방향으로 선 면). 이름으로 구분한다.</summary>
public sealed record GridRef(string Name, Point3d From, Point3d To);

/// <summary>레벨: 높이 하나. 이름으로 구분한다.</summary>
public sealed record LevelRef(string Name, double Z);

/// <summary>
/// 축선과 레벨: 프로젝트의 기준. 'JOHO::축선', 'JOHO::레벨' 레이어의 평범한 Rhino 개체(선, 사각형)와 사용자 문자열이다.
/// 3D에서 옮기면 그 자리가 곧 기준이고, 모든 도면이 따라온다. 모델 개체와는 연결하지 않는다.
/// </summary>
public static class RefStore
{
    public static int GridLayer(RhinoDoc doc) => SectionStore.EnsureLayer(doc, JohoKeys.GridLayer, Color.FromArgb(200, 70, 60));
    public static int LevelLayer(RhinoDoc doc) => SectionStore.EnsureLayer(doc, JohoKeys.LevelLayer, Color.FromArgb(60, 110, 200));

    private static List<RhinoObject> Tagged(RhinoDoc doc, string child, string key)
    {
        var found = new List<RhinoObject>();
        var index = doc.Layers.FindByFullPath(JohoKeys.RootLayer + "::" + child, -1);
        if (index < 0) return found;
        var settings = new ObjectEnumeratorSettings
        {
            LayerIndexFilter = index, HiddenObjects = true, LockedObjects = true, NormalObjects = true, DeletedObjects = false, IncludeLights = false,
        };
        foreach (var obj in doc.Objects.GetObjectList(settings))
            if (!string.IsNullOrEmpty(obj.Attributes.GetUserString(key))) found.Add(obj);
        return found;
    }

    /// <summary>기준 개체인가(자동 갱신이 그 변화를 알아야 한다).</summary>
    public static bool IsRef(RhinoObject obj) =>
        !string.IsNullOrEmpty(obj.Attributes.GetUserString(JohoKeys.Grid)) || !string.IsNullOrEmpty(obj.Attributes.GetUserString(JohoKeys.Level));

    public static List<GridRef> Grids(RhinoDoc doc)
    {
        var grids = new Dictionary<string, GridRef>(StringComparer.Ordinal);
        foreach (var obj in Tagged(doc, JohoKeys.GridLayer, JohoKeys.Grid))
        {
            if (obj.Geometry is not Curve curve) continue;
            Point3d a = curve.PointAtStart, b = curve.PointAtEnd;
            a.Z = 0;
            b.Z = 0;
            if (a.DistanceTo(b) < 1e-6) continue;
            var name = obj.Attributes.GetUserString(JohoKeys.Grid);
            grids.TryAdd(name, new GridRef(name, a, b));
        }
        return grids.Values.OrderBy(g => g.Name, Natural).ToList();
    }

    public static List<LevelRef> Levels(RhinoDoc doc)
    {
        var levels = new Dictionary<string, LevelRef>(StringComparer.Ordinal);
        foreach (var obj in Tagged(doc, JohoKeys.LevelLayer, JohoKeys.Level))
        {
            if (obj.Geometry is not Curve curve) continue;
            var name = obj.Attributes.GetUserString(JohoKeys.Level);
            levels.TryAdd(name, new LevelRef(name, curve.GetBoundingBox(true).Min.Z));
        }
        return levels.Values.OrderBy(l => l.Z).ThenBy(l => l.Name, Natural).ToList();
    }

    /// <summary>이름 속의 숫자를 숫자로 견준다(X2 다음이 X10).</summary>
    private static readonly IComparer<string> Natural = Comparer<string>.Create((x, y) =>
    {
        static string Key(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"\d+", m => m.Value.PadLeft(8, '0'));
        return string.CompareOrdinal(Key(x), Key(y));
    });

    private static int Group(RhinoDoc doc) => doc.Groups.Add();

    private static void Delete(RhinoDoc doc, string child, string key, string name)
    {
        foreach (var obj in Tagged(doc, child, key))
            if (obj.Attributes.GetUserString(key) == name) doc.Objects.Delete(obj.Id, true);
    }

    /// <summary>축선을 만들거나(이름이 새것) 옮긴다. 평면 좌표 두 점.</summary>
    public static void SetGrid(RhinoDoc doc, string name, Point3d from, Point3d to)
    {
        name = Clean(name, "축선");
        from.Z = 0;
        to.Z = 0;
        if (from.DistanceTo(to) < 1) throw new ArgumentException($"축선 '{name}': 두 점이 같습니다.");
        Delete(doc, JohoKeys.GridLayer, JohoKeys.Grid, name);
        var attributes = new ObjectAttributes { LayerIndex = GridLayer(doc), Name = name };
        attributes.SetUserString(JohoKeys.Grid, name);
        attributes.AddToGroup(Group(doc));
        doc.Objects.AddLine(from, to, attributes);
        // 이름표: 3D에서 보이기만 한다. 읽을 때는 선만 본다.
        doc.Objects.AddTextDot(new TextDot(name, from), attributes);
    }

    /// <summary>레벨을 만들거나 옮긴다. 3D에서는 모델을 두르는 사각형으로 보인다.</summary>
    public static void SetLevel(RhinoDoc doc, string name, double z)
    {
        name = Clean(name, "레벨");
        if (!RhinoMath.IsValidDouble(z)) throw new ArgumentException($"레벨 '{name}': 높이가 숫자가 아닙니다.");
        Delete(doc, JohoKeys.LevelLayer, JohoKeys.Level, name);
        var box = SectionService.ModelBounds(doc);
        if (!box.IsValid) box = new BoundingBox(-5000, -5000, 0, 5000, 5000, 0);
        const double margin = 1000;
        double x0 = box.Min.X - margin, y0 = box.Min.Y - margin, x1 = box.Max.X + margin, y1 = box.Max.Y + margin;
        var outline = new Polyline
        {
            new Point3d(x0, y0, z), new Point3d(x1, y0, z), new Point3d(x1, y1, z), new Point3d(x0, y1, z), new Point3d(x0, y0, z),
        };
        var attributes = new ObjectAttributes { LayerIndex = LevelLayer(doc), Name = name };
        attributes.SetUserString(JohoKeys.Level, name);
        attributes.AddToGroup(Group(doc));
        doc.Objects.AddPolyline(outline, attributes);
        doc.Objects.AddTextDot(new TextDot(name, new Point3d(x0, y0, z)), attributes);
    }

    public static bool RemoveGrid(RhinoDoc doc, string name)
    {
        var had = Grids(doc).Any(g => g.Name == name);
        Delete(doc, JohoKeys.GridLayer, JohoKeys.Grid, name);
        return had;
    }

    public static bool RemoveLevel(RhinoDoc doc, string name)
    {
        var had = Levels(doc).Any(l => l.Name == name);
        Delete(doc, JohoKeys.LevelLayer, JohoKeys.Level, name);
        return had;
    }

    /// <summary>
    /// 기준의 이름을 바꾼다. 그 이름을 점으로 쓴 주기 묶음도 새 이름으로 고쳐 다시 놓는다(끊기지 않게).
    /// </summary>
    public static List<string> Rename(RhinoDoc doc, string from, string to)
    {
        var warnings = new List<string>();
        to = Clean(to, "새 이름");
        if (from == to) return warnings;
        var renamed = 0;
        foreach (var (child, key) in new[] { (JohoKeys.GridLayer, JohoKeys.Grid), (JohoKeys.LevelLayer, JohoKeys.Level) })
        {
            foreach (var obj in Tagged(doc, child, key))
            {
                if (obj.Attributes.GetUserString(key) != from) continue;
                var attributes = obj.Attributes.Duplicate();
                attributes.SetUserString(key, to);
                attributes.Name = to;
                doc.Objects.ModifyAttributes(obj, attributes, true);
                if (obj.Geometry is TextDot dot) doc.Objects.Replace(obj.Id, new TextDot(to, dot.Point));
                renamed++;
            }
        }
        if (renamed == 0) throw new ArgumentException($"'{from}'이라는 축선이나 레벨이 없습니다.");
        foreach (var frame in SectionStore.All(doc))
        {
            if (!DrawingService.HasDrawing(frame)) continue;
            foreach (var set in Annotator.Sets(doc, frame.Data.Id).Keys.ToList())
            {
                if (set == Annotator.RefSet) continue;
                var (items, around, _) = Annotator.Items(doc, frame.Data.Id, set);
                var changed = false;
                foreach (var item in items) changed |= RenameIn(item, from, to);
                if (!changed) continue;
                try { Annotator.Apply(doc, frame, set, true, items, around); }
                catch (ArgumentException error) { warnings.Add($"{frame.Data.Name}: '{set}' 묶음의 이름을 바꾸지 못했습니다: {error.Message}"); }
            }
        }
        return warnings;
    }

    private static readonly string[] PointKeys = { "at", "from", "to", "center", "through", "position" };

    /// <summary>항목에서 점 자리에 쓰인 이름을 바꾼다(글자 내용은 건드리지 않는다).</summary>
    private static bool RenameIn(JsonObject item, string from, string to)
    {
        var changed = false;
        foreach (var key in PointKeys)
        {
            if (item[key] is JsonValue value && value.TryGetValue<string>(out var name) && name.Trim() == from)
            {
                item[key] = to;
                changed = true;
            }
        }
        if (item["points"] is JsonArray points)
        {
            for (var i = 0; i < points.Count; i++)
            {
                if (points[i] is JsonValue value && value.TryGetValue<string>(out var name) && name.Trim() == from)
                {
                    points[i] = to;
                    changed = true;
                }
            }
        }
        return changed;
    }

    private static string Clean(string? name, string what)
    {
        name = name?.Trim() ?? "";
        if (name.Length == 0) throw new ArgumentException($"{what}의 이름이 비어 있습니다.");
        return name;
    }

    // ---- 도면에서

    /// <summary>축선(높이 방향으로 선 면)이 이 도면의 면과 만나는 선. 평행하면 null.</summary>
    public static Line? OnDrawing(GridRef grid, SectionFrame frame)
    {
        var along = grid.To - grid.From;
        if (!along.Unitize()) return null;
        return Meet(new Plane(grid.From, along, Vector3d.ZAxis), frame);
    }

    /// <summary>레벨(수평면)이 이 도면의 면과 만나는 선. 평행하면(평면도) null.</summary>
    public static Line? OnDrawing(LevelRef level, SectionFrame frame) =>
        Meet(new Plane(new Point3d(0, 0, level.Z), Vector3d.ZAxis), frame);

    private static Line? Meet(Plane datum, SectionFrame frame)
    {
        // 1도 안쪽으로 나란하면 만나지 않는 것으로 본다.
        if (Vector3d.CrossProduct(datum.Normal, frame.Plane.Normal).Length < 0.0175) return null;
        return Intersection.PlanePlane(datum, frame.Plane, out var line) ? line : null;
    }

    /// <summary>이름으로 준 기준이 이 도면의 면과 만나는 선(모델 좌표).</summary>
    public static Line LineOf(RhinoDoc doc, SectionFrame frame, string name)
    {
        name = name.Trim();
        if (frame.Blank) throw new ArgumentException($"{SectionStore.NoPlane}: 축선·레벨('{name}')과 만나지 않습니다. 점은 종이 위 mm [x, y]로 주세요.");
        var grid = Grids(doc).FirstOrDefault(g => g.Name == name);
        var level = Levels(doc).FirstOrDefault(l => l.Name == name);
        if (grid is not null && level is not null) throw new ArgumentException($"'{name}'은(는) 축선에도 레벨에도 있습니다. 이름을 다르게 하세요.");
        if (grid is null && level is null) throw new ArgumentException($"'{name}'이라는 축선이나 레벨이 없습니다(joho_refs_read).");
        var line = grid is not null ? OnDrawing(grid, frame) : OnDrawing(level!, frame);
        return line ?? throw new ArgumentException($"{(grid is not null ? "축선" : "레벨")} '{name}'은(는) 이 도면의 면과 나란해서 만나지 않습니다.");
    }

    /// <summary>이름으로 준 점: 그 선 위에서 단면 사각형의 가운데에 가장 가까운 점(모델 좌표).</summary>
    public static Point3d PointOf(RhinoDoc doc, SectionFrame frame, string name) =>
        LineOf(doc, frame, name).ClosestPoint(frame.Center, false);

    /// <summary>이 도면에 자동으로 놓을 축선·레벨을 joho_annotate의 항목으로.</summary>
    public static List<JsonObject> Items(RhinoDoc doc, SectionFrame frame)
    {
        var items = new List<JsonObject>();
        var show = frame.Data.Refs ?? new RefShow();
        // 빈 도면에는 자르는 면이 없으므로 축선·레벨이 나타날 곳이 없다.
        if (!show.Show || frame.Blank) return items;
        var plane = frame.Plane;
        static JsonArray P(Point3d p) => new(Math.Round(p.X, 3), Math.Round(p.Y, 3), Math.Round(p.Z, 3));
        foreach (var grid in Grids(doc))
        {
            if (OnDrawing(grid, frame) is not { } line) continue;
            plane.ClosestParameter(line.From, out var u0, out var v0);
            plane.ClosestParameter(line.To, out var u1, out var v1);
            // 단면 사각형 안을 지나는 부분만.
            if (!Clip(u0, v0, u1 - u0, v1 - v0, frame.Width, frame.Height, out var t0, out var t1)) continue;
            var from = plane.PointAt(u0 + (u1 - u0) * t0, v0 + (v1 - v0) * t0);
            var to = plane.PointAt(u0 + (u1 - u0) * t1, v0 + (v1 - v0) * t1);
            var vertical = Math.Abs(u1 - u0) <= Math.Abs(v1 - v0);
            items.Add(new JsonObject
            {
                ["type"] = "grid", ["name"] = grid.Name, ["at"] = P(from), ["to"] = P(to),
                ["bubble"] = vertical ? show.GridVertical : show.GridHorizontal,
            });
        }
        // 레벨 표시는 가로선이다: 단면 사각형의 아랫변이 수평일 때만 놓는다.
        if (Math.Abs(plane.XAxis.Z) < 1e-6 && Math.Abs(plane.YAxis.Z) > 1e-6)
        {
            foreach (var level in Levels(doc))
            {
                var v = (level.Z - plane.Origin.Z) / plane.YAxis.Z;
                if (v < -1e-6 || v > frame.Height + 1e-6) continue;
                items.Add(new JsonObject
                {
                    ["type"] = "level", ["name"] = level.Name, ["at"] = P(plane.PointAt(0, v)), ["value"] = Math.Round(level.Z, 3), ["side"] = show.Level,
                });
            }
        }
        return items;
    }

    /// <summary>점 (u, v)에서 (du, dv) 방향으로 뻗는 끝없는 선이 사각형 [0,w]×[0,h] 안에 있는 구간.</summary>
    private static bool Clip(double u, double v, double du, double dv, double w, double h, out double t0, out double t1)
    {
        t0 = double.NegativeInfinity;
        t1 = double.PositiveInfinity;
        foreach (var (start, step, max) in new[] { (u, du, w), (v, dv, h) })
        {
            if (Math.Abs(step) < 1e-12)
            {
                if (start < -1e-6 || start > max + 1e-6) return false;
                continue;
            }
            double a = -start / step, b = (max - start) / step;
            if (a > b) (a, b) = (b, a);
            t0 = Math.Max(t0, a);
            t1 = Math.Min(t1, b);
        }
        return t1 - t0 > 1e-9 && !double.IsInfinity(t0) && !double.IsInfinity(t1);
    }

    /// <summary>이 도면의 축선·레벨 묶음을 지금의 기준대로 다시 놓는다. 기준 이름을 점으로 쓴 다른 묶음도 다시 놓는다. 경고를 돌려준다.</summary>
    /// <param name="check">다시 놓은 묶음을 바로 검사하는가(Annotator.Apply의 check).</param>
    /// <param name="all">기준 이름을 쓰지 않은 묶음도 다시 놓는가(선이 종이에서 움직였을 때).</param>
    public static List<string> Apply(RhinoDoc doc, SectionFrame frame, bool check = true, bool all = false)
    {
        var warnings = new List<string>();
        if (!DrawingService.HasDrawing(frame)) return warnings;
        var items = Items(doc, frame);
        if (items.Count > 0)
            warnings.AddRange(Annotator.Apply(doc, frame, Annotator.RefSet, true, items, check: check).Warnings);
        else if (Annotator.Objects(doc, frame.Data.Id, Annotator.RefSet).Any())
            Annotator.Remove(doc, frame, Annotator.RefSet);
        foreach (var set in Annotator.Sets(doc, frame.Data.Id).Keys.ToList())
        {
            if (set == Annotator.RefSet) continue;
            var (sent, around, unknown) = Annotator.Items(doc, frame.Data.Id, set);
            // 보낸 내용이 남아 있지 않은 개체가 섞인 묶음은 다시 놓으면 그 개체가 사라진다. 옮겨진 자리에 그대로 둔다.
            if (!sent.Any(UsesNames) && !(all && sent.Count > 0 && unknown == 0)) continue;
            try { warnings.AddRange(Annotator.Apply(doc, frame, set, true, sent, around, check).Warnings); }
            catch (ArgumentException error) { warnings.Add($"'{set}' 묶음을 다시 놓지 못했습니다: {error.Message}"); }
        }
        return warnings;
    }

    /// <summary>북쪽의 방향(모델 +Y에서 시계 방향, 도). 프로젝트의 기준이다.</summary>
    public static double North(RhinoDoc doc) => JohoDoc.GetProject(doc).North;

    /// <summary>북쪽을 정한다. 도면의 방위 기호는 ApplyAll로 다시 놓는다.</summary>
    public static void SetNorth(RhinoDoc doc, double degrees)
    {
        if (double.IsNaN(degrees) || double.IsInfinity(degrees)) throw new ArgumentException("북쪽의 각도가 숫자가 아닙니다.");
        var project = JohoDoc.GetProject(doc);
        // 0 이상 360 미만으로 적는다.
        project.North = Math.Round(((degrees % 360) + 360) % 360, 6);
        JohoDoc.SetProject(doc, project);
    }

    /// <summary>도면이 있는 모든 단면에 Apply. 실행 취소 기록에는 남기지 않는다(기준을 되돌리면 다시 놓인다).</summary>
    public static int ApplyAll(RhinoDoc doc, List<string>? warnings = null)
    {
        var count = 0;
        var recording = doc.UndoRecordingEnabled;
        doc.UndoRecordingEnabled = false;
        try
        {
            foreach (var frame in SectionStore.All(doc))
            {
                if (!DrawingService.HasDrawing(frame)) continue;
                foreach (var warning in Apply(doc, frame)) warnings?.Add($"{frame.Data.Name}: {warning}");
                count++;
            }
        }
        finally { doc.UndoRecordingEnabled = recording; }
        AutoUpdater.ClearRefs(doc);
        return count;
    }

    /// <summary>점을 기준 이름으로 준 항목인가.</summary>
    private static bool UsesNames(JsonObject item)
    {
        static bool Named(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out _);
        // 방위 기호는 프로젝트의 북쪽을 쓴다. 북쪽을 바꾸면 축선·레벨의 이름을 쓴 것처럼 다시 놓는다.
        if (item["type"] is JsonValue kind && kind.TryGetValue<string>(out var type) && type == "north") return true;
        return PointKeys.Any(key => Named(item[key])) || item["points"] is JsonArray points && points.Any(Named);
    }
}
