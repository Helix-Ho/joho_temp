using Joho.Data;
using Rhino;

namespace Joho.Services;

/// <summary>
/// CTB 탭과 MCP가 함께 쓰는 선두께표(CTB) 고치기. 고친 것은 이 3dm의 표준 사본에 저장된다.
/// 다른 파일이나 AutoCAD로는 .ctb 파일로 내보내고 불러와서 옮긴다.
/// </summary>
public static class PresetService
{
    /// <summary>지금 도면에 쓰는 선두께표.</summary>
    public static PenPreset Current(RhinoDoc doc)
    {
        var std = JohoDoc.GetStandard(doc);
        return std.FindPreset(JohoDoc.GetSettings(doc).Preset) ?? std.DefaultPreset;
    }

    public static PenPreset Find(RhinoDoc doc, string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return Current(doc);
        var std = JohoDoc.GetStandard(doc);
        return std.FindPreset(id) ?? std.Presets.FirstOrDefault(p => p.Name.Equals(id, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"없는 선두께표입니다: {id}. 쓸 수 있는 것: {string.Join(", ", std.Presets.Select(p => p.Id))}");
    }

    public static bool IsBuiltIn(string id) => JohoDoc.BuiltInStandard.FindPreset(id) is not null;

    public static bool IsEdited(PenPreset preset) => PresetEdit.IsEdited(JohoDoc.BuiltInStandard, preset);

    /// <summary>이 선두께표로 도면을 그리게 한다.</summary>
    public static void Use(RhinoDoc doc, string id)
    {
        var preset = Find(doc, id);
        var settings = JohoDoc.GetSettings(doc);
        if (settings.Preset.Equals(preset.Id, StringComparison.OrdinalIgnoreCase)) return;
        settings.Preset = preset.Id;
        JohoDoc.SetSettings(doc, settings);
    }

    /// <summary>색 번호별 펜을 바꾼다. 실제로 바뀐 색의 수를 돌려준다.</summary>
    public static int SetPens(RhinoDoc doc, string id, IEnumerable<(int Aci, Pen Pen)> pens)
    {
        var std = JohoDoc.GetStandard(doc).Clone();
        var preset = std.FindPreset(Find(doc, id).Id)!;
        var changed = 0;
        foreach (var (aci, pen) in pens)
        {
            if (!Aci.IsValid(aci)) throw new ArgumentException($"색 번호 {aci} (1~255)");
            if (PenPreset.Same(preset.PenFor(aci), pen)) continue;
            preset.Set(aci, pen);
            changed++;
        }
        if (changed > 0) JohoDoc.SetStandard(doc, std);
        return changed;
    }

    public static void Rename(RhinoDoc doc, string id, string name)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("이름이 비어 있습니다.");
        var std = JohoDoc.GetStandard(doc).Clone();
        var preset = std.FindPreset(Find(doc, id).Id)!;
        if (preset.Name == name) return;
        if (std.Presets.Any(p => p != preset && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"'{name}'이라는 선두께표가 이미 있습니다.");
        preset.Name = name;
        JohoDoc.SetStandard(doc, std);
    }

    /// <summary>.ctb 파일을 읽어 선두께표로 넣는다.</summary>
    public static PenPreset Import(RhinoDoc doc, string path, string? name = null, bool use = true)
    {
        if (!File.Exists(path)) throw new FileNotFoundException($"파일이 없습니다: {path}");
        var std = JohoDoc.GetStandard(doc).Clone();
        var preset = PresetEdit.Import(std, JohoDoc.BuiltInStandard, File.ReadAllBytes(path), path, name);
        JohoDoc.SetStandard(doc, std);
        if (use) Use(doc, preset.Id);
        return preset;
    }

    /// <summary>선두께표를 AutoCAD의 .ctb 파일로 쓴다. 쓴 경로를 돌려준다.</summary>
    public static string Export(RhinoDoc doc, string? id, string path)
    {
        var preset = Find(doc, id);
        if (Directory.Exists(path)) path = Path.Combine(path, FileName(preset));
        if (!path.EndsWith(".ctb", StringComparison.OrdinalIgnoreCase)) path += ".ctb";
        var folder = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        File.WriteAllBytes(path, CtbFile.Write(preset));
        return Path.GetFullPath(path);
    }

    /// <summary>내보낼 때의 기본 파일 이름. 내장 표를 고치지 않았으면 회사 CTB의 이름 그대로.</summary>
    public static string FileName(PenPreset preset)
    {
        var name = preset.Source.EndsWith(".ctb", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(preset.Source) : preset.Name;
        foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
        return name + ".ctb";
    }

    public static PenPreset Duplicate(RhinoDoc doc, string? id, string? name = null, bool use = true)
    {
        var std = JohoDoc.GetStandard(doc).Clone();
        var copy = PresetEdit.Duplicate(std, Find(doc, id).Id, name);
        JohoDoc.SetStandard(doc, std);
        if (use) Use(doc, copy.Id);
        return copy;
    }

    /// <summary>불러오거나 복제한 표를 지운다. 쓰고 있던 표면 기본 표로 바꾼다.</summary>
    public static void Remove(RhinoDoc doc, string id)
    {
        var std = JohoDoc.GetStandard(doc).Clone();
        var target = Find(doc, id).Id;
        PresetEdit.Remove(std, JohoDoc.BuiltInStandard, target);
        var settings = JohoDoc.GetSettings(doc);
        JohoDoc.SetStandard(doc, std);
        if (settings.Preset.Equals(target, StringComparison.OrdinalIgnoreCase)) Use(doc, std.DefaultPreset.Id);
    }

    /// <summary>사내 표준 선두께표를 처음 값으로 되돌린다.</summary>
    public static void Restore(RhinoDoc doc, string id)
    {
        var std = JohoDoc.GetStandard(doc).Clone();
        PresetEdit.Restore(std, JohoDoc.BuiltInStandard, Find(doc, id).Id);
        JohoDoc.SetStandard(doc, std);
    }

    /// <summary>색 번호 → 그 색을 쓰는 J 레이어들(표준의 순서).</summary>
    public static Dictionary<int, List<LayerDef>> LayersByAci(Standard std) =>
        std.Layers.GroupBy(l => l.Aci).ToDictionary(g => g.Key, g => g.ToList());
}
