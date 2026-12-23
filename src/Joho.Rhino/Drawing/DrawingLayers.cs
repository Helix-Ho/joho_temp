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
        // 7번은 AutoCAD에서 바탕에 따라 흰색 또는 검정이다. Rhino의 밝은 바탕에서는 검정으로 보인다.
        var (r, g, b) = aci == 7 ? ((byte)0, (byte)0, (byte)0) : Aci.ToBytes(aci);
        // 미분류 강조 모드에서는 강조색의 펜으로 인쇄한다.
        var (printRgb, mm) = preset.Resolve(aci);
        var (pr, pg, pb) = Aci.Split(printRgb);
        layer.Color = Color.FromArgb(r, g, b);
        layer.PlotColor = Color.FromArgb(pr, pg, pb);
        layer.PlotWeight = def.Plot ? mm : -1;
        layer.LinetypeIndex = def.IsContinuous ? -1 : EnsureLinetype(doc, std, def.Linetype);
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

    public static int EnsureLinetype(RhinoDoc doc, Standard std, string name)
    {
        // FindName은 없는 이름에 Continuous를 돌려준다. 색인으로 찾는다.
        var found = doc.Linetypes.Find(name);
        if (found >= 0) return found;
        var def = std.FindLinetype(name) ?? throw new InvalidOperationException($"표준에 없는 선종류: {name}");
        var linetype = new Linetype { Name = def.Name };
        foreach (var segment in def.Pattern)
            linetype.AppendSegment(Math.Abs(segment), segment >= 0);
        var index = doc.Linetypes.Add(linetype);
        return index >= 0 ? index : throw new InvalidOperationException($"선종류를 만들지 못했습니다: {name}");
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

    /// <summary>도곽 블록 정의의 색인. 없으면 내장 자산에서 가져온다.</summary>
    public static int EnsureTitleBlock(RhinoDoc doc, Standard std, JohoSettings settings, PaperDef paper)
    {
        var existing = doc.InstanceDefinitions.Find(paper.TitleBlock);
        if (existing is { IsDeleted: false }) return existing.Index;
        var file = Assets();
        var definition = file.AllInstanceDefinitions.FirstOrDefault(d => d.Name == paper.TitleBlock)
            ?? throw new InvalidOperationException($"도곽 블록이 없습니다: {paper.TitleBlock}");
        var geometry = new List<GeometryBase>();
        var attributes = new List<ObjectAttributes>();
        var solid = doc.HatchPatterns.FindName("Solid")?.Index ?? 0;
        foreach (var id in definition.GetObjectIds())
        {
            var member = file.Objects.FindId(id);
            if (member is null) continue;
            var sourceLayer = file.AllLayers.FindIndex(member.Attributes.LayerIndex)?.Name ?? std.Rules.Frame;
            var layer = std.FindLayer(sourceLayer) is null ? "J-BORD-FORM" : sourceLayer;
            var g = member.Geometry.Duplicate();
            switch (g)
            {
                case TextEntity text:
                    // 글자는 이 문서의 주석 스타일로 다시 만든다(다른 문서의 스타일에 묶인 글자는 옮겨지지 않는다).
                    var copy = TextEntity.Create(text.PlainText, text.Plane, doc.DimStyles.Current, false, 0, 0);
                    copy.Font = text.Font;
                    copy.TextHeight = text.TextHeight;
                    copy.Justification = text.Justification;
                    copy.DimensionScale = 1.0;
                    g = copy;
                    break;
                case Hatch hatch:
                    hatch.PatternIndex = solid;
                    break;
            }
            geometry.Add(g);
            attributes.Add(new ObjectAttributes { LayerIndex = Ensure(doc, std, settings, layer) });
        }
        var index = doc.InstanceDefinitions.Add(paper.TitleBlock, "JOHO 도곽", Point3d.Origin, geometry, attributes);
        return index >= 0 ? index : throw new InvalidOperationException("도곽 블록을 만들지 못했습니다.");
    }
}
