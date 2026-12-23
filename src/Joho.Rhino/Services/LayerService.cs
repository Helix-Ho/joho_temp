using Joho.Data;
using Rhino;
using Rhino.DocObjects;

namespace Joho.Services;

/// <summary>레이어 탭과 MCP가 함께 쓰는, Rhino 레이어 ↔ 도면 분류 연결.</summary>
public static class LayerService
{
    /// <summary>모델 레이어 한 줄.</summary>
    public sealed record Row(
        Guid Id, int Index, string Name, string Path, int Depth, bool HasChildren,
        string? OwnClass, string? ClassId, string? ClassName, bool Inherited, bool UnknownClass,
        string Note, int Objects, int Color);

    public sealed record Summary(int Layers, int Linked, int Inherited, int Unclassified, int UnclassifiedObjects);

    public static List<Row> Read(RhinoDoc doc)
    {
        var std = JohoDoc.GetStandard(doc);
        var counts = new Dictionary<int, int>();
        foreach (var obj in doc.Objects.GetObjectList(new ObjectEnumeratorSettings { NormalObjects = true, LockedObjects = true, HiddenObjects = true, IncludeLights = false, IncludeGrips = false }))
            counts[obj.Attributes.LayerIndex] = counts.GetValueOrDefault(obj.Attributes.LayerIndex) + 1;

        var layers = JohoDoc.ModelLayers(doc).ToList();
        var parents = layers.Select(l => l.ParentLayerId).ToHashSet();
        var rows = new List<Row>();
        foreach (var layer in layers)
        {
            var link = JohoDoc.Link(doc, layer);
            var cls = std.FindClass(link.ClassId);
            var depth = layer.FullPath.Split(new[] { "::" }, StringSplitOptions.None).Length - 1;
            rows.Add(new Row(layer.Id, layer.Index, layer.Name, layer.FullPath, depth, parents.Contains(layer.Id),
                JohoDoc.OwnClass(layer), link.ClassId, cls?.Name, link.Inherited, link.ClassId is not null && cls is null,
                JohoDoc.Note(layer), counts.GetValueOrDefault(layer.Index),
                Aci.Join(layer.Color.R, layer.Color.G, layer.Color.B)));
        }
        return rows;
    }

    public static Summary Summarize(IReadOnlyCollection<Row> rows)
    {
        // 분류가 없거나, 표준에 없는 분류에 연결된 레이어는 미분류로 센다.
        bool Unclassified(Row r) => r.ClassName is null;
        return new Summary(
            rows.Count,
            rows.Count(r => !Unclassified(r) && !r.Inherited),
            rows.Count(r => !Unclassified(r) && r.Inherited),
            rows.Count(Unclassified),
            rows.Where(Unclassified).Sum(r => r.Objects));
    }

    /// <summary>레이어를 이름·전체 경로·id로 찾는다. 이름이 겹치면 오류.</summary>
    public static Layer Find(RhinoDoc doc, string key)
    {
        if (Guid.TryParse(key, out var id) && doc.Layers.FindId(id) is { IsDeleted: false } byId) return Check(doc, byId);
        var model = JohoDoc.ModelLayers(doc).ToList();
        var byPath = model.Where(l => l.FullPath == key).ToList();
        if (byPath.Count == 1) return byPath[0];
        var byName = model.Where(l => l.Name == key).ToList();
        return byName.Count switch
        {
            1 => byName[0],
            0 => throw new ArgumentException($"레이어를 찾을 수 없습니다: {key}"),
            _ => throw new ArgumentException($"이름이 '{key}'인 레이어가 {byName.Count}개 있습니다. 전체 경로(상위::하위)나 id를 쓰세요."),
        };
    }

    private static Layer Check(RhinoDoc doc, Layer layer) =>
        JohoDoc.IsJohoLayer(doc, layer) ? throw new ArgumentException("JOHO가 만든 레이어에는 분류를 연결할 수 없습니다.") : layer;

    /// <summary>
    /// 레이어 여러 개에 분류를 연결한다(실행 취소 한 단위).
    /// classId가 null이면 연결을 지운다. note가 null이면 메모는 그대로 둔다.
    /// </summary>
    public static int Assign(RhinoDoc doc, IEnumerable<Layer> layers, string? classId, bool setClass, string? note = null)
    {
        var std = JohoDoc.GetStandard(doc);
        if (setClass && classId is not null && std.FindClass(classId) is null)
            throw new ArgumentException($"없는 분류입니다: {classId}. 쓸 수 있는 분류: {string.Join(", ", std.Classes.Select(c => c.Id))}");
        var canonical = classId is null ? null : std.FindClass(classId)!.Id;
        var undo = doc.BeginUndoRecord("JOHO 레이어 연결");
        var count = 0;
        try
        {
            foreach (var layer in layers)
            {
                Check(doc, layer);
                if (setClass) JohoDoc.SetClass(doc, layer, canonical);
                if (note is not null) JohoDoc.SetNote(doc, layer, note);
                count++;
            }
        }
        finally { doc.EndUndoRecord(undo); }
        if (count > 0) JohoDoc.RaiseChanged(doc, JohoChange.Links);
        return count;
    }
}
