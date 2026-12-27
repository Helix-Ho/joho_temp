using System.Drawing;
using Joho.Data;
using Rhino;
using Rhino.DocObjects;
using Rhino.FileIO;
using Rhino.Geometry;

namespace Joho.Drawing;

/// <summary>
/// 도면이 쓰는 J 레이어('JOHO::도면::J-…')와 선종류·해치 패턴·도곽 블록을 문서에 마련한다.
/// 레이어의 화면 색은 ACI 색, 인쇄 색과 인쇄 폭은 선두께 프리셋 값이다.
/// 그래서 Rhino에서 인쇄한 결과가 AutoCAD에서 같은 CTB로 출력한 결과와 같다.
/// </summary>
public static class DrawingLayers
{
    public static string Path(string name) => $"{JohoKeys.RootLayer}::{JohoKeys.DrawingLayer}::{name}";

    public static int Parent(RhinoDoc doc) => SectionStore.EnsureLayer(doc, JohoKeys.DrawingLayer, Color.Black);

    /// <summary>J 레이어의 색인. 없으면 표준대로 만든다.</summary>
    public static int Ensure(RhinoDoc doc, Standard std, JohoSettings settings, string name)
    {
        var index = doc.Layers.FindByFullPath(Path(name), -1);
        if (index >= 0) return index;
        var def = std.FindLayer(name) ?? throw new InvalidOperationException($"표준에 없는 레이어: {name}");
        var parent = Parent(doc);
        var layer = new Layer { Name = def.Name, ParentLayerId = doc.Layers[parent].Id };
        Apply(doc, std, settings, def, layer);
        return doc.Layers.Add(layer);
    }

    private static void Apply(RhinoDoc doc, Standard std, JohoSettings settings, LayerDef def, Layer layer)
    {
        var preset = std.FindPreset(settings.Preset) ?? std.DefaultPreset;
        var aci = DrawingRules.DisplayAci(std, def, settings.Unclassified);
        // 7번은 AutoCAD에서 바탕에 따라 흰색 또는 검정이다. Rhino에서도 뷰 바탕이 어두우면 흰색, 밝으면 검정으로 보인다.
        var (r, g, b) = aci == 7 ? (DarkViewport ? ((byte)255, (byte)255, (byte)255) : ((byte)0, (byte)0, (byte)0)) : Aci.ToBytes(aci);
        // 미분류 강조 모드에서는 강조색의 펜으로 인쇄한다.
        var (printRgb, mm) = preset.Resolve(aci);
        var (pr, pg, pb) = Aci.Split(printRgb);
        // 같은 값은 다시 쓰지 않는다(문서를 괜히 '수정됨'으로 만들지 않게).
        var color = Color.FromArgb(r, g, b);
        var plotColor = Color.FromArgb(pr, pg, pb);
        var plotWeight = def.Plot ? mm : -1;
        var linetype = def.IsContinuous ? -1 : EnsureLinetype(doc, std, def.Linetype);
        if (layer.Color.ToArgb() != color.ToArgb()) layer.Color = color;
        if (layer.PlotColor.ToArgb() != plotColor.ToArgb()) layer.PlotColor = plotColor;
        if (Math.Abs(layer.PlotWeight - plotWeight) > 1e-9) layer.PlotWeight = plotWeight;
        if (layer.LinetypeIndex != linetype) layer.LinetypeIndex = linetype;
    }

    /// <summary>모델 뷰의 바탕이 어두운가(Rhino의 화면 설정).</summary>
    public static bool DarkViewport
    {
        get
        {
            var c = Rhino.ApplicationSettings.AppearanceSettings.ViewportBackgroundColor;
            return 0.299 * c.R + 0.587 * c.G + 0.114 * c.B < 128;
        }
    }

    /// <summary>이미 있는 J 레이어 전부에 지금의 표준·프리셋·미분류 모드를 다시 입힌다.</summary>
    public static int Refresh(RhinoDoc doc)
    {
        var std = JohoDoc.GetStandard(doc);
        var settings = JohoDoc.GetSettings(doc);
        var parentIndex = doc.Layers.FindByFullPath($"{JohoKeys.RootLayer}::{JohoKeys.DrawingLayer}", -1);
        if (parentIndex < 0) return 0;
        var parentId = doc.Layers[parentIndex].Id;
        var count = 0;
        foreach (var layer in doc.Layers)
        {
            if (layer is null || layer.IsDeleted || layer.ParentLayerId != parentId) continue;
            var def = std.FindLayer(layer.Name);
            if (def is null) continue;
            Apply(doc, std, settings, def, layer);
            count++;
        }
        if (count > 0) doc.Views.Redraw();
        return count;
    }

    /// <summary>JOHO 도면 레이어(J-…)들의 색인 → 이름.</summary>
    public static Dictionary<int, string> Existing(RhinoDoc doc)
    {
        var result = new Dictionary<int, string>();
        var parentIndex = doc.Layers.FindByFullPath($"{JohoKeys.RootLayer}::{JohoKeys.DrawingLayer}", -1);
        if (parentIndex < 0) return result;
        var parentId = doc.Layers[parentIndex].Id;
        foreach (var layer in doc.Layers)
            if (layer is { IsDeleted: false } && layer.ParentLayerId == parentId) result[layer.Index] = layer.Name;
        return result;
    }

    // ---- 선종류

    /// <summary>
    /// 표준 선종류의 색인. 무늬 길이는 '항상 모델 길이'로 둔다: Rhino는 보통 레이아웃에서 무늬를 디테일 축척만큼 다시 키우는데,
    /// 그러면 축척이 다른 도면 여러 장이 한 모델 공간에 있을 때 종이에서 점선이 틀어진다.
    /// 같은 이름의 선종류가 이미 다른 방식으로 있으면(예: 가져온 DWG) 건드리지 않고 'JOHO_' 이름으로 따로 만든다.
    /// </summary>
    public static int EnsureLinetype(RhinoDoc doc, Standard std, string name)
    {
        var def = std.FindLinetype(name) ?? throw new InvalidOperationException($"표준에 없는 선종류: {name}");
        foreach (var candidate in new[] { def.Name, "JOHO_" + def.Name })
        {
            // FindName은 없는 이름에 Continuous를 돌려준다. 색인으로 찾는다.
            var found = doc.Linetypes.Find(candidate);
            if (found >= 0)
            {
                if (doc.Linetypes[found].AlwaysModelDistances) return found;
                continue;
            }
            var linetype = new Linetype { Name = candidate, AlwaysModelDistances = true };
            foreach (var segment in def.Pattern)
                linetype.AppendSegment(Math.Abs(segment), segment >= 0);
            var index = doc.Linetypes.Add(linetype);
            if (index >= 0) return index;
        }
        throw new InvalidOperationException($"선종류를 만들지 못했습니다: {name}");
    }

    // ---- 내장 자산(도곽 블록, 해치 패턴)

    private static File3dm? assets;

    private static File3dm Assets()
    {
        if (assets is not null) return assets;
        using var stream = typeof(DrawingLayers).Assembly.GetManifestResourceStream("Joho.Standard.assets.3dm")
            ?? throw new InvalidOperationException("내장 자산(assets.3dm)이 없습니다.");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        assets = File3dm.FromByteArray(memory.ToArray()) ?? throw new InvalidOperationException("내장 자산을 읽지 못했습니다.");
        return assets;
    }

    public static int EnsureHatchPattern(RhinoDoc doc, string name)
    {
        var existing = doc.HatchPatterns.FindName(name);
        if (existing is not null) return existing.Index;
        var source = Assets().AllHatchPatterns.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"해치 패턴이 없습니다: {name}");
        var index = doc.HatchPatterns.Add(source);
        return index >= 0 ? index : throw new InvalidOperationException($"해치 패턴을 만들지 못했습니다: {name}");
    }

    /// <summary>해치 무늬의 선 한 묶음. 길이는 무늬의 단위(모델 mm), 각도는 라디안.</summary>
    public sealed record PatternLine(double Angle, double BaseX, double BaseY, double OffsetX, double OffsetY, double[] Dashes);

    private static readonly Dictionary<string, IReadOnlyList<PatternLine>> PatternLines = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>내장 자산에 있는 해치 무늬의 선 정의(미리보기용). 문서는 건드리지 않는다. 없는 무늬면 빈 목록.</summary>
    public static IReadOnlyList<PatternLine> HatchLines(string name)
    {
        lock (PatternLines)
        {
            if (PatternLines.TryGetValue(name, out var cached)) return cached;
            var lines = new List<PatternLine>();
            try
            {
                var source = Assets().AllHatchPatterns.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (source is not null)
                    foreach (var line in source.HatchLines)
                        lines.Add(new PatternLine(line.Angle, line.BasePoint.X, line.BasePoint.Y, line.Offset.X, line.Offset.Y, line.GetDashes.ToArray()));
            }
            catch (Exception error) when (error is InvalidOperationException or NotSupportedException) { }
            return PatternLines[name] = lines;
        }
    }

    /// <summary>내장 자산에 있는 해치 무늬 이름.</summary>
    public static IReadOnlyList<string> HatchPatternNames() =>
        Assets().AllHatchPatterns.Select(p => p.Name).Where(n => !string.IsNullOrEmpty(n)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>도곽 블록의 구성 요소 하나. 좌표는 종이 위 mm(원점 = 도곽 왼쪽 아래).</summary>
    public sealed record TitleMember(GeometryBase Geometry, string Layer);

    private static readonly Dictionary<string, (List<TitleMember> Members, Dictionary<int, List<TitleMember>> Marks)> TitleBlocks = new();

    /// <summary>
    /// 표준 도곽 블록의 내용(내장 자산에서 읽는다). 표제란 칸이 대신 쓰는 글자(회사 이름, 연락처처럼 칸에 기본 글이 있는 것)는 뺀다.
    /// REVISION의 DATE 칸에 그어진 대각선(빈 칸 표시)도 뺀다: 도면마다 날짜가 없는 줄에만 긋는다(<see cref="RevisionMarks"/>).
    /// </summary>
    public static IReadOnlyList<TitleMember> TitleBlock(Standard std, PaperDef paper) => Title(std, paper).Members;

    /// <summary>REVISION의 줄(0 = 첫 줄)마다 DATE 칸에 긋는 빈 칸 표시. 도곽 블록에 그려진 그대로다.</summary>
    public static IReadOnlyDictionary<int, List<TitleMember>> RevisionMarks(Standard std, PaperDef paper) => Title(std, paper).Marks;

    private static (List<TitleMember> Members, Dictionary<int, List<TitleMember>> Marks) Title(Standard std, PaperDef paper)
    {
        var replaced = paper.Fields.Values.SelectMany(f => f.DefaultLines).Select(TitleLines.Normalize).Where(t => t.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var key = paper.TitleBlock + "\n" + (paper.Revision is { } r ? System.Text.Json.JsonSerializer.Serialize(r) : "") + "\n" + string.Join("\n", replaced.OrderBy(t => t, StringComparer.Ordinal));
        lock (TitleBlocks)
        {
            if (TitleBlocks.TryGetValue(key, out var cached)) return cached;
            var file = Assets();
            var definition = file.AllInstanceDefinitions.FirstOrDefault(d => d.Name == paper.TitleBlock)
                ?? throw new InvalidOperationException($"도곽 블록이 없습니다: {paper.TitleBlock}");
            var members = new List<TitleMember>();
            var marks = new Dictionary<int, List<TitleMember>>();
            foreach (var id in definition.GetObjectIds())
            {
                var member = file.Objects.FindId(id);
                if (member is null) continue;
                if (member.Geometry is TextEntity text && replaced.Contains(TitleLines.Normalize(text.PlainText))) continue;
                var sourceLayer = file.AllLayers.FindIndex(member.Attributes.LayerIndex)?.Name;
                var titleMember = new TitleMember(member.Geometry, std.FindLayer(sourceLayer) is null ? "J-BORD-FORM" : sourceLayer!);
                // DATE 칸 하나 안에 비스듬히 놓인 선이 빈 칸 표시다(칸의 선은 가로나 세로이고 칸 하나에 들지 않는다).
                if (paper.Revision is { } revision && member.Geometry is Curve)
                {
                    var box = member.Geometry.GetBoundingBox(true);
                    var row = revision.DateRowAt(box.Center.X, box.Center.Y);
                    if (row >= 0 && box.Max.X - box.Min.X > 0.5 && box.Max.Y - box.Min.Y > 0.5
                        && box.Min.X > revision.Date[0] - 0.01 && box.Max.X < revision.Date[1] + 0.01 && box.Max.Y - box.Min.Y < revision.RowHeight + 0.01)
                    {
                        if (!marks.TryGetValue(row, out var list)) marks[row] = list = new List<TitleMember>();
                        list.Add(titleMember);
                        continue;
                    }
                }
                members.Add(titleMember);
            }
            return TitleBlocks[key] = (members, marks);
        }
    }

    /// <summary>표제란 글자의 글꼴: 도곽의 고정 글자가 쓰는 글꼴(표준 글꼴). 이 컴퓨터에 없어도 이름은 유지된다.</summary>
    public static Rhino.DocObjects.Font? TitleFont(Standard std, PaperDef paper) =>
        TitleBlock(std, paper).Select(m => m.Geometry).OfType<TextEntity>().Select(t => t.Font).FirstOrDefault(f => f is not null);
}
