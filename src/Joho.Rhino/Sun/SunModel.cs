using Joho.Data;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace Joho.Sun;

/// <summary>고른 것: 개체의 id와 레이어(전체 경로, 겹치지 않는 이름, id). 레이어는 그 아래의 레이어까지다.</summary>
public sealed record SunPick(IReadOnlyList<string> Objects, IReadOnlyList<string> Layers)
{
    public static readonly SunPick None = new(Array.Empty<string>(), Array.Empty<string>());
    public bool IsEmpty => Objects.Count == 0 && Layers.Count == 0;
}

/// <summary>모양 하나와 놓인 자리. 문서에서 떼어 낸 것이라 다른 스레드에서 써도 된다.</summary>
internal sealed record SunPiece(GeometryBase Geometry, Transform Place);

/// <summary>
/// 일조 분석이 보는 모델: 모델 공간에서 보이는 개체 가운데 JOHO 레이어 아래의 것과 앞선 분석의 결과를 뺀 것.
/// 분석할 면도 가리는 것도 여기서 고른다. 문서를 읽기만 하고, UI 스레드에서 부른다.
/// </summary>
internal sealed class SunModel
{
    private readonly RhinoDoc doc;
    private readonly List<RhinoObject> all = new();

    public SunModel(RhinoDoc doc)
    {
        this.doc = doc;
        var joho = doc.Layers.Where(l => l is { IsDeleted: false } && JohoDoc.IsJohoLayer(doc, l)).Select(l => l.Index).ToHashSet();
        var results = JohoDoc.GetSunHours(doc).Select(r => Layer(doc, r)).OfType<Layer>().SelectMany(Branch).ToHashSet();
        var visible = new ObjectEnumeratorSettings
        {
            NormalObjects = true, LockedObjects = true, HiddenObjects = false, DeletedObjects = false,
            IncludeLights = false, IncludeGrips = false, VisibleFilter = true, ActiveObjects = true, ReferenceObjects = true,
        };
        foreach (var obj in doc.Objects.GetObjectList(visible).OrderBy(o => o.Id))
        {
            if (obj.Attributes.Space != ActiveSpace.ModelSpace) continue;
            if (joho.Contains(obj.Attributes.LayerIndex)) Joho++;
            else if (results.Contains(obj.Attributes.LayerIndex)) Results++;
            else all.Add(obj);
        }
    }

    public IReadOnlyList<RhinoObject> All => all;
    /// <summary>뺀 것의 수: JOHO 레이어 아래, 앞선 분석의 결과.</summary>
    public int Joho { get; }
    public int Results { get; }

    /// <summary>기록이 가리키는 분석 레이어. 지워졌으면 null.</summary>
    public static Layer? Layer(RhinoDoc doc, System.Text.Json.Nodes.JsonObject record) =>
        Guid.TryParse(SunRecords.Text(record, "layer_id"), out var id) && doc.Layers.FindId(id) is { IsDeleted: false } layer ? layer : null;

    /// <summary>고른 것들. 찾지 못했거나 보이지 않는 것은 missing에 적는다(오류가 아니다).</summary>
    public List<RhinoObject> Find(SunPick pick, List<string> missing)
    {
        var ids = new HashSet<Guid>();
        foreach (var text in pick.Objects)
            if (Guid.TryParse(text, out var id) && all.Any(o => o.Id == id)) ids.Add(id);
            else missing.Add("개체 " + text);
        var layers = new HashSet<int>();
        foreach (var text in pick.Layers)
            if (FindLayer(text) is { } layer) layers.UnionWith(Branch(layer));
            else missing.Add($"레이어 '{text}'");
        return all.Where(o => ids.Contains(o.Id) || layers.Contains(o.Attributes.LayerIndex)).ToList();
    }

    private Layer? FindLayer(string text)
    {
        var layers = doc.Layers.Where(l => l is { IsDeleted: false }).ToList();
        if (Guid.TryParse(text, out var id) && layers.FirstOrDefault(l => l.Id == id) is { } byId) return byId;
        if (layers.FirstOrDefault(l => l.FullPath == text) is { } byPath) return byPath;
        var named = layers.Where(l => l.Name == text).ToList();
        return named.Count == 1 ? named[0] : null;
    }

    private IEnumerable<int> Branch(Layer top)
    {
        var children = doc.Layers.Where(l => l is { IsDeleted: false }).ToLookup(l => l.ParentLayerId);
        var rest = new Stack<Layer>();
        rest.Push(top);
        while (rest.TryPop(out var layer))
        {
            yield return layer.Index;
            foreach (var child in children[layer.Id]) rest.Push(child);
        }
    }

    /// <summary>개체의 면. 블록이면 그 안의 보이는 것들이다. 곡선, 점, 글자처럼 면이 없는 것이면 비어 있다.</summary>
    public List<SunPiece> Pieces(RhinoObject obj)
    {
        var pieces = new List<SunPiece>();
        Collect(obj, Transform.Identity, 0, pieces);
        return pieces;
    }

    private void Collect(RhinoObject obj, Transform place, int depth, List<SunPiece> pieces)
    {
        if (obj is InstanceObject instance)
        {
            if (depth > 16 || instance.InstanceDefinition is not { } definition) return;
            foreach (var member in definition.GetObjects())
                if (doc.Layers[member.Attributes.LayerIndex] is { IsDeleted: false, IsVisible: true }) Collect(member, place * instance.InstanceXform, depth + 1, pieces);
        }
        // 클리핑 평면도 Surface이지만 모델의 면이 아니다.
        else if (obj.ObjectType != ObjectType.ClipPlane && obj.Geometry is Mesh or Brep or Extrusion or SubD or Surface) pieces.Add(new(obj.Geometry.Duplicate(), place));
    }
}

/// <summary>모양을 메시로 바꾼다. 문서를 건드리지 않는다.</summary>
internal static class SunMeshes
{
    /// <summary>분석할 면의 격자: 가장 긴 모서리만 정하고 나머지는 Rhino의 기본값이다. 네모난 면은 네모난 칸으로 나뉜다.</summary>
    /// <remarks>
    /// Rhino는 면 하나의 칸이 많아지면 부탁한 것보다 잘게 나눈다(100 m 바닥에서 200×200은 그대로, 400×400은 632×632가 된다). 그래서 넓이가 area인 모양을
    /// MeshCells보다 많은 칸으로 나눌 때는 격자의 정수배로 부탁하고, 나머지는 SunCells가 똑같이 나눈다. 그늘을 만드는 세모도 그만큼 적다.
    /// </remarks>
    public static MeshingParameters Grid(double grid, double area) => Longest(grid * Math.Max(1, Math.Ceiling(Math.Sqrt(area / MeshCells) / grid - 1e-9)));

    private const double MeshCells = 40000;

    private static MeshingParameters Longest(double length) => new() { MaximumEdgeLength = length, RefineGrid = false, JaggedSeams = true };

    /// <summary>모양 하나의 메시들. move는 계산하는 자리(원점 가까이)로 옮기는 것이다. 만들지 못하면 비어 있다.</summary>
    public static IEnumerable<(V3[] Points, int[] Faces)> Of(SunPiece piece, MeshingParameters parameters, Transform move)
    {
        var place = move * piece.Place;
        if (piece.Geometry is Mesh own)
        {
            using var mesh = own.DuplicateMesh();
            // 원점에서 먼 모델도 옮긴 뒤에 자릿수를 잃지 않게 한다.
            mesh.Vertices.UseDoublePrecisionVertices = true;
            if (mesh.Transform(place) && mesh.Faces.Count > 0) yield return Arrays(mesh);
            yield break;
        }
        using var brep = piece.Geometry switch
        {
            Brep b => b.DuplicateBrep(), Extrusion e => e.ToBrep(), SubD s => s.ToBrep(), Surface s => s.ToBrep(), _ => null,
        };
        if (brep is null || !brep.Transform(place)) yield break;
        foreach (var mesh in Mesh.CreateFromBrep(brep, parameters) ?? Array.Empty<Mesh>())
            using (mesh)
                if (mesh.Faces.Count > 0) yield return Arrays(mesh);
    }

    private static (V3[], int[]) Arrays(Mesh mesh) =>
        (Array.ConvertAll(mesh.Vertices.ToPoint3dArray(), p => new V3(p.X, p.Y, p.Z)), mesh.Faces.ToIntArray(false));

    public static double Area((V3[] Points, int[] Faces) mesh)
    {
        var area = 0.0;
        var (p, f) = mesh;
        for (var i = 0; i + 3 < f.Length; i += 4)
            area += (V3.Cross(p[f[i + 1]] - p[f[i]], p[f[i + 2]] - p[f[i]]).Length + V3.Cross(p[f[i + 2]] - p[f[i]], p[f[i + 3]] - p[f[i]]).Length) / 2;
        return area;
    }
}
