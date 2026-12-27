using Rhino;
using Rhino.DocObjects;

namespace Joho.Data;

/// <summary>
/// 3dm 안의 JOHO 데이터를 읽고 쓴다. 저장 위치는 문서 사용자 텍스트와 레이어 사용자 문자열뿐이다.
/// 모델 개체에는 아무것도 쓰지 않는다.
/// </summary>
public static class JohoDoc
{
    /// <summary>JOHO 데이터가 바뀌었을 때(패널과 미리보기가 다시 그린다).</summary>
    public static event Action<RhinoDoc, JohoChange>? Changed;

    public static void RaiseChanged(RhinoDoc doc, JohoChange change) => Changed?.Invoke(doc, change);

    // ---- 문서 사용자 텍스트

    private static string? Read(RhinoDoc doc, string entry)
    {
        var value = doc.Strings.GetValue(JohoKeys.DocSection, entry);
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static void Write(RhinoDoc doc, string entry, string? value)
    {
        if (string.IsNullOrEmpty(value)) doc.Strings.Delete(JohoKeys.DocSection, entry);
        else doc.Strings.SetString(JohoKeys.DocSection, entry, value);
        doc.Strings.SetString(JohoKeys.DocSection, JohoKeys.Schema, JohoInfo.SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
        doc.Modified = true;
    }

    // ---- 표준

    private static readonly Lazy<Standard> BuiltIn = new(Standard.LoadBuiltIn);

    /// <summary>플러그인에 든 사내 표준(고치지 않은 것). 읽기만 한다.</summary>
    public static Standard BuiltInStandard => BuiltIn.Value;
    private static readonly Dictionary<uint, (string Json, Standard Standard)> StandardCache = new();

    /// <summary>이 파일에 적용되는 표준. 파일에 고친 사본이 있으면 그것, 없으면 내장 표준.</summary>
    public static Standard GetStandard(RhinoDoc doc)
    {
        var json = Read(doc, JohoKeys.Standard);
        if (json is null) return BuiltIn.Value;
        lock (StandardCache)
        {
            if (StandardCache.TryGetValue(doc.RuntimeSerialNumber, out var cached) && cached.Json == json) return cached.Standard;
            Standard std;
            try { std = Standard.Parse(json); }
            catch (System.Text.Json.JsonException) { return BuiltIn.Value; }
            StandardCache[doc.RuntimeSerialNumber] = (json, std);
            return std;
        }
    }

    public static bool HasCustomStandard(RhinoDoc doc) => Read(doc, JohoKeys.Standard) is not null;

    /// <summary>고친 표준을 이 파일에 저장한다. null이면 내장 표준으로 되돌린다.</summary>
    public static void SetStandard(RhinoDoc doc, Standard? standard)
    {
        if (standard is not null)
        {
            var problems = standard.Validate();
            if (problems.Count > 0) throw new InvalidOperationException("표준이 맞지 않습니다: " + string.Join("; ", problems.Take(5)));
        }
        // 사내 표준과 똑같아졌으면 사본을 두지 않는다(나중에 사내 표준이 바뀌면 따라가게).
        var json = standard?.ToJson();
        if (json is not null && json == BuiltIn.Value.ToJson()) json = null;
        Write(doc, JohoKeys.Standard, json);
        RaiseChanged(doc, JohoChange.Standard);
    }

    // ---- 설정, 프로젝트

    public static JohoSettings GetSettings(RhinoDoc doc) => JohoSettings.Parse(Read(doc, JohoKeys.Settings));

    public static void SetSettings(RhinoDoc doc, JohoSettings settings)
    {
        Write(doc, JohoKeys.Settings, settings.ToJson());
        RaiseChanged(doc, JohoChange.Settings);
    }

    public static ProjectInfo GetProject(RhinoDoc doc) => ProjectInfo.Parse(Read(doc, JohoKeys.Project));

    public static void SetProject(RhinoDoc doc, ProjectInfo project)
    {
        Write(doc, JohoKeys.Project, project.ToJson());
        RaiseChanged(doc, JohoChange.Project);
    }

    // ---- 빈 도면(단면 없는 도면)
    //
    // 단면은 3D에 놓인 클리핑 평면 개체가 데이터를 지닌다. 빈 도면에는 자르는 면이 없으므로 지닐 개체도 없다.
    // 그래서 문서 사용자 텍스트에 목록으로 둔다(3D에 뜻 없는 개체를 두지 않는다).
    // 문서 사용자 텍스트는 Rhino의 실행 취소에 들지 않으므로, 실행 취소 기록이 열려 있을 때는 되돌리는 일을 함께 적어 둔다.

    public static List<SectionData> GetBlankSheets(RhinoDoc doc) => SectionData.ParseList(Read(doc, JohoKeys.Sheets));

    /// <summary>빈 도면 하나를 적는다(같은 id가 있으면 바꾼다). data가 null이면 지운다.</summary>
    public static void SetBlankSheet(RhinoDoc doc, string id, SectionData? data)
    {
        var sheets = GetBlankSheets(doc);
        var before = sheets.FirstOrDefault(d => d.Id == id)?.ToJson();
        var after = data?.ToJson();
        if (before == after) return;
        WriteBlankSheet(doc, sheets, id, data);
        if (doc.UndoRecordingEnabled) doc.AddCustomUndoEvent("JOHO 빈 도면", UndoBlankSheet, new SheetUndo(id, before));
    }

    private sealed record SheetUndo(string Id, string? Json);

    private static void WriteBlankSheet(RhinoDoc doc, List<SectionData> sheets, string id, SectionData? data)
    {
        var at = sheets.FindIndex(d => d.Id == id);
        if (at >= 0) sheets.RemoveAt(at);
        if (data is not null) sheets.Insert(at >= 0 ? at : sheets.Count, data);
        Write(doc, JohoKeys.Sheets, SectionData.FormatList(sheets));
    }

    // 되돌리기와 다시 실행: 그 도면 하나만 앞의 상태로 바꾸고, 반대 방향의 일을 다시 적어 둔다.
    private static void UndoBlankSheet(object? sender, Rhino.Commands.CustomUndoEventArgs e)
    {
        if (e.Tag is not SheetUndo undo) return;
        var doc = e.Document;
        var sheets = GetBlankSheets(doc);
        var now = sheets.FirstOrDefault(d => d.Id == undo.Id)?.ToJson();
        WriteBlankSheet(doc, sheets, undo.Id, SectionData.Parse(undo.Json));
        doc.AddCustomUndoEvent("JOHO 빈 도면", UndoBlankSheet, new SheetUndo(undo.Id, now));
        RaiseChanged(doc, JohoChange.Sections);
    }

    // ---- 대지의 기록

    public static List<System.Text.Json.Nodes.JsonObject> GetSites(RhinoDoc doc) => Site.SiteRecords.Parse(Read(doc, JohoKeys.Site));

    /// <summary>대지의 기록 하나를 뒤에 붙인다. record가 null이면 그 id의 기록을 지운다. 되돌리기에 함께 들어간다.</summary>
    public static void SetSite(RhinoDoc doc, string id, System.Text.Json.Nodes.JsonObject? record)
    {
        var sites = GetSites(doc);
        var at = sites.FindIndex(s => Site.SiteRecords.Text(s, "id") == id);
        var before = at >= 0 ? sites[at] : null;
        if (at >= 0) sites.RemoveAt(at);
        if (record is not null) sites.Insert(at >= 0 ? at : sites.Count, record);
        Write(doc, JohoKeys.Site, Site.SiteRecords.Format(sites));
        if (doc.UndoRecordingEnabled) doc.AddCustomUndoEvent("JOHO 대지", UndoSite, new SiteUndo(id, before));
    }

    private sealed record SiteUndo(string Id, System.Text.Json.Nodes.JsonObject? Record);

    private static void UndoSite(object? sender, Rhino.Commands.CustomUndoEventArgs e)
    {
        if (e.Tag is not SiteUndo undo) return;
        SetSite(e.Document, undo.Id, undo.Record);
        RaiseChanged(e.Document, JohoChange.Site);
    }

    // ---- 일조 분석의 기록

    public static List<System.Text.Json.Nodes.JsonObject> GetSunHours(RhinoDoc doc) => Sun.SunRecords.Parse(Read(doc, JohoKeys.Sun));

    /// <summary>일조 분석의 기록 하나를 뒤에 붙인다. record가 null이면 그 id의 기록을 지운다. 되돌리기에 함께 들어간다.</summary>
    public static void SetSunHours(RhinoDoc doc, string id, System.Text.Json.Nodes.JsonObject? record)
    {
        var records = GetSunHours(doc);
        var at = records.FindIndex(r => Sun.SunRecords.Text(r, "id") == id);
        var before = at >= 0 ? records[at] : null;
        if (at >= 0) records.RemoveAt(at);
        if (record is not null) records.Insert(at >= 0 ? at : records.Count, record);
        Write(doc, JohoKeys.Sun, Sun.SunRecords.Format(records));
        if (doc.UndoRecordingEnabled) doc.AddCustomUndoEvent("JOHO 일조 분석", UndoSunHours, new SunHoursUndo(id, before));
    }

    private sealed record SunHoursUndo(string Id, System.Text.Json.Nodes.JsonObject? Record);

    private static void UndoSunHours(object? sender, Rhino.Commands.CustomUndoEventArgs e)
    {
        if (e.Tag is SunHoursUndo undo) SetSunHours(e.Document, undo.Id, undo.Record);
    }

    // ---- 장마다의 지문 (JohoKeys.Drawings = 만든 때, JohoKeys.Exports = 마지막으로 내보낸 때)

    public static Dictionary<string, string> GetPrints(RhinoDoc doc, string entry)
    {
        try { return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(Read(doc, entry) ?? "{}") ?? new(); }
        catch (System.Text.Json.JsonException) { return new(); }
    }

    /// <summary>장 하나의 지문을 적는다. null이면 지운다.</summary>
    public static void SetPrint(RhinoDoc doc, string entry, string sectionId, string? print)
    {
        var prints = GetPrints(doc, entry);
        if (prints.GetValueOrDefault(sectionId) == print) return;
        if (print is null) prints.Remove(sectionId);
        else prints[sectionId] = print;
        Write(doc, entry, prints.Count == 0 ? null : System.Text.Json.JsonSerializer.Serialize(prints));
    }

    // ---- 표제란의 회사 연락처

    private static FieldDef? ContactField(RhinoDoc doc) =>
        GetStandard(doc).DefaultPaper.Fields.TryGetValue(TitleLines.Contact, out var field) ? field : null;

    /// <summary>표제란에 쓸 회사 연락처(위에서 아래로): 이 파일에 저장된 값 → 이 컴퓨터가 기억한 값 → 표준 기본값.</summary>
    public static string[] GetContact(RhinoDoc doc) =>
        TitleLines.Resolve(GetProject(doc).Contact, MachineSettings.Contact, ContactField(doc));

    /// <summary>회사 연락처를 고친다. 이 파일에 저장하고, 이 컴퓨터도 기억해서 다음 새 파일의 기본값이 된다.</summary>
    public static void SetContact(RhinoDoc doc, IEnumerable<string?> lines, bool remember = true)
    {
        var cleaned = TitleLines.Clean(lines);
        var project = GetProject(doc);
        project.Contact = cleaned.ToList();
        if (remember) MachineSettings.Contact = cleaned;
        SetProject(doc, project);
    }

    /// <summary>회사 연락처를 표준 기본값으로 되돌리고, 이 컴퓨터가 기억한 값도 지운다.</summary>
    public static void ResetContact(RhinoDoc doc)
    {
        MachineSettings.Contact = null;
        var project = GetProject(doc);
        project.Contact = (ContactField(doc)?.DefaultLines ?? Array.Empty<string>()).ToList();
        SetProject(doc, project);
    }

    /// <summary>
    /// 이 파일에 연락처가 아직 적혀 있지 않으면 지금 쓰는 값을 적어 둔다(도면을 처음 만들 때).
    /// 그래야 다른 컴퓨터에서 열어도 같은 도면이 나온다.
    /// </summary>
    public static void PinContact(RhinoDoc doc)
    {
        var project = GetProject(doc);
        if (project.Contact is not null) return;
        project.Contact = GetContact(doc).ToList();
        SetProject(doc, project);
    }

    // ---- 레이어

    /// <summary>JOHO가 만든 레이어(JOHO 아래)인가.</summary>
    public static bool IsJohoLayer(RhinoDoc doc, Layer layer)
    {
        var current = layer;
        for (var depth = 0; depth < 64; depth++)
        {
            if (current.ParentLayerId == Guid.Empty) return current.Name == JohoKeys.RootLayer;
            var parent = doc.Layers.FindId(current.ParentLayerId);
            if (parent is null) return false;
            current = parent;
        }
        return false;
    }

    /// <summary>사용자의 모델 레이어(JOHO 레이어와 지워진 레이어 제외)를 레이어 창 순서대로.</summary>
    public static IEnumerable<Layer> ModelLayers(RhinoDoc doc)
    {
        var layers = doc.Layers.Where(l => l is { IsDeleted: false } && !l.IsReference).ToList();
        var children = layers.ToLookup(l => l.ParentLayerId);
        var result = new List<Layer>();
        void Walk(Guid parent)
        {
            foreach (var layer in children[parent].OrderBy(l => l.SortIndex).ThenBy(l => l.Index))
            {
                if (parent == Guid.Empty && layer.Name == JohoKeys.RootLayer) continue;
                result.Add(layer);
                Walk(layer.Id);
            }
        }
        Walk(Guid.Empty);
        return result;
    }

    public static string? OwnClass(Layer layer)
    {
        var id = layer.GetUserString(JohoKeys.LayerClass);
        return string.IsNullOrWhiteSpace(id) ? null : id.Trim();
    }

    public static string Note(Layer layer) => layer.GetUserString(JohoKeys.LayerNote) ?? "";

    /// <summary>레이어에 적용되는 분류(없으면 가장 가까운 상위 레이어의 분류).</summary>
    public static LayerLink Link(RhinoDoc doc, Layer layer) =>
        ClassLinks.Resolve(layer.Id,
            id => doc.Layers.FindId(id) is { } l ? OwnClass(l) : null,
            id => doc.Layers.FindId(id)?.ParentLayerId ?? Guid.Empty);

    /// <summary>레이어 → 분류 표를 한 번에 만든다(도면 추출용). 키는 레이어 색인.</summary>
    public static Dictionary<int, ClassDef?> ClassByLayerIndex(RhinoDoc doc, Standard std)
    {
        var map = new Dictionary<int, ClassDef?>();
        foreach (var layer in doc.Layers)
        {
            if (layer is null || layer.IsDeleted) continue;
            map[layer.Index] = std.FindClass(Link(doc, layer).ClassId);
        }
        return map;
    }

    /// <summary>레이어에 분류를 연결한다. classId가 null이면 연결을 지운다.</summary>
    public static void SetClass(RhinoDoc doc, Layer layer, string? classId)
    {
        var table = doc.Layers[layer.Index];
        if (string.IsNullOrWhiteSpace(classId)) table.DeleteUserString(JohoKeys.LayerClass);
        else table.SetUserString(JohoKeys.LayerClass, classId.Trim());
        doc.Modified = true;
    }

    public static void SetNote(RhinoDoc doc, Layer layer, string? note)
    {
        var table = doc.Layers[layer.Index];
        if (string.IsNullOrWhiteSpace(note)) table.DeleteUserString(JohoKeys.LayerNote);
        else table.SetUserString(JohoKeys.LayerNote, note.Trim());
        doc.Modified = true;
    }
}

[Flags]
public enum JohoChange
{
    None = 0,
    Standard = 1,
    Settings = 2,
    Project = 4,
    Links = 8,
    Sections = 16,
    Drawings = 32,
    /// <summary>미리보기를 켜거나 껐다. 도면을 다시 만들 일은 아니다.</summary>
    Preview = 64,
    /// <summary>대지의 기록이 바뀌었다.</summary>
    Site = 128,
}
