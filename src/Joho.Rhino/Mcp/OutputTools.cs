using System.Text.Json.Nodes;
using Joho.Data;
using Joho.Drawing;
using Joho.Export;
using Rhino;
using static Joho.Mcp.McpTool;

namespace Joho.Mcp;

/// <summary>설정, 표제란, 내보내기 도구. 패널의 출력 탭과 같은 서비스를 쓴다.</summary>
internal static class OutputTools
{
    private static readonly string[] Formats = System.Enum.GetValues<ExportFormat>().Select(Exporter.Extension).ToArray();

    public static void Register()
    {
        McpHost.Add("joho_settings_update",
            "Change this file's drawing settings (saved in the 3dm). preset = lineweight preset applied to every drawing at once " +
            "(ids from joho_standard_read part=presets; 'standard' is the company default). unclassified = how layers without a class are drawn. " +
            "Existing drawings follow the change.",
            new()
            {
                ["document_id"] = CoreTools.DocProp(),
                ["preset"] = Prop("string", "Lineweight preset id: standard, thin or thick."),
                ["auto_update"] = Prop("boolean", "Regenerate drawings automatically when the model changes."),
                ["unclassified"] = McpTool.Enum("thin = thin neutral lines (default), exclude = not drawn, highlight = one distinct colour.", "thin", "exclude", "highlight"),
                ["show_additions"] = Prop("boolean", "Show or hide what the user drew on top of the drawings."),
            }, [], readOnly: false, SettingsUpdate);

        McpHost.Add("joho_sheet_update",
            "Fill in the title block. project1..3 are the three project-name lines shared by every sheet of this file. With 'section', also sets that " +
            "sheet's own fields. The scale and the date (yyyy.MM, when 'date' is empty) are filled in automatically. 'contact' replaces the company contact lines " +
            "under the company name (the name itself is fixed); it is saved in the file and also remembered on this computer as the default for new files.",
            new()
            {
                ["document_id"] = CoreTools.DocProp(),
                ["project1"] = Prop("string", "Project name, line 1. Empty string clears it."),
                ["project2"] = Prop("string", "Project name, line 2."),
                ["project3"] = Prop("string", "Project name, line 3."),
                ["contact"] = ArrayOf(Prop("string", "One line."), "Company contact lines, top to bottom (address, website, e-mail, phone …), at most 5. They are right-aligned and stack upward from the bottom-right corner. An empty array restores the company default."),
                ["section"] = Prop("string", "Section id or name whose sheet fields to set."),
                ["title"] = Prop("string", "DRAWING TITLE (also the section's name)."),
                ["number"] = Prop("string", "DWG NO."),
                ["file_number"] = Prop("string", "DWG FILE NO."),
                ["date"] = Prop("string", "DATE. Empty string = automatic."),
            }, [], readOnly: false, SheetUpdate);

        McpHost.Add("joho_export",
            "Export drawings to files, one file per drawing and format, named '<DWG NO.> <title>.<ext>'; existing files with the same name are overwritten. " +
            "pdf/png/jpg/svg = the A3 sheet with title block, printed with the preset's lineweights. dxf/dwg = the 1:1 drawing plus the title block scaled " +
            "by the drawing scale in model space, flat layer names J-…, ACI colours, everything ByLayer (for the company CTB); each is read back and compared " +
            "(check.ok). Drawings that are missing or out of date are regenerated first.",
            new()
            {
                ["document_id"] = CoreTools.DocProp(),
                ["folder"] = Prop("string", "Absolute path of the folder to write to (created if missing). Ask the user where to save if they have not said."),
                ["formats"] = ArrayOf(McpTool.Enum("File format.", Formats), "One or more formats."),
                ["sections"] = ArrayOf(Prop("string", "Section id or name."), "Which drawings. Default: every section that has a drawing."),
                ["dpi"] = Prop("integer", "Resolution for png/jpg, 50–1200. Default 300."),
            }, ["folder", "formats"], readOnly: false, Export, destructive: true);

        McpHost.Add("joho_drawing_image",
            "Look at a drawing: returns the A3 sheet as a PNG image (printed colours and lineweights), without writing any file. " +
            "Use it to check the result after joho_drawing_update.",
            new()
            {
                ["document_id"] = CoreTools.DocProp(),
                ["section"] = Prop("string", "Section id or name."),
                ["dpi"] = Prop("integer", "50–300. Default 110 (about 1800 px wide)."),
            }, ["section"], readOnly: true, DrawingImage);
    }

    private static JsonNode SettingsUpdate(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var settings = JohoDoc.GetSettings(doc);
        var std = JohoDoc.GetStandard(doc);
        if (args.Str("preset") is { } preset)
        {
            var found = std.FindPreset(preset)
                ?? throw new ArgumentException($"없는 프리셋입니다: {preset}. 쓸 수 있는 것: {string.Join(", ", std.Presets.Select(p => p.Id))}");
            settings.Preset = found.Id;
        }
        if (args.Bool("auto_update") is { } auto) settings.AutoUpdate = auto;
        if (args.Str("unclassified") is { } mode)
            settings.Unclassified = System.Enum.TryParse<UnclassifiedMode>(mode, true, out var parsed) ? parsed : throw new ArgumentException("unclassified: thin, exclude or highlight.");
        if (args.Bool("show_additions") is { } show) settings.ShowAdditions = show;
        JohoDoc.SetSettings(doc, settings);
        return new JsonObject { ["settings"] = CoreTools.ToNode(settings) };
    }

    private static JsonNode SheetUpdate(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var sectionFields = new[] { "title", "number", "file_number", "date" }.Where(args.ContainsKey).ToList();
        if (sectionFields.Count > 0 && args.Str("section") is null)
            throw new ArgumentException($"'{sectionFields[0]}' belongs to one sheet. Give 'section'.");
        var undo = doc.BeginUndoRecord("JOHO 표제란");
        try
        {
            var project = JohoDoc.GetProject(doc);
            var changed = false;
            if (args.Str("project1") is { } p1) { project.Project1 = p1.Trim(); changed = true; }
            if (args.Str("project2") is { } p2) { project.Project2 = p2.Trim(); changed = true; }
            if (args.Str("project3") is { } p3) { project.Project3 = p3.Trim(); changed = true; }
            if (changed) JohoDoc.SetProject(doc, project);
            if (args.StrList("contact") is { } contact)
            {
                if (contact.Count > TitleLines.MaxLines) throw new ArgumentException($"'contact' takes at most {TitleLines.MaxLines} lines.");
                if (contact.Count == 0) JohoDoc.ResetContact(doc);
                else JohoDoc.SetContact(doc, contact);
            }
            if (args.Str("section") is { } key && sectionFields.Count > 0)
            {
                var frame = SectionStore.Find(doc, key);
                if (args.Str("title") is { } title && string.IsNullOrWhiteSpace(title)) throw new ArgumentException("'title' must not be empty.");
                SectionStore.SetData(doc, frame, d =>
                {
                    if (args.Str("title") is { } t) d.Name = t.Trim();
                    if (args.Str("number") is { } number) d.Number = number.Trim();
                    if (args.Str("file_number") is { } fileNumber) d.FileNumber = fileNumber.Trim();
                    if (args.Str("date") is { } date) d.Date = date.Trim();
                });
            }
        }
        finally { doc.EndUndoRecord(undo); }
        var saved = JohoDoc.GetProject(doc);
        var result = new JsonObject
        {
            ["project"] = new JsonObject { ["project1"] = saved.Project1, ["project2"] = saved.Project2, ["project3"] = saved.Project3 },
            ["contact"] = new JsonArray(JohoDoc.GetContact(doc).Select(l => (JsonNode?)JsonValue.Create(l)).ToArray()),
        };
        if (args.Str("section") is { } shown) result["sheet"] = SectionTools.Describe(doc, SectionStore.Find(doc, shown));
        return result;
    }

    private static JsonNode Export(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var formats = new List<ExportFormat>();
        foreach (var text in args.StrList("formats") ?? new())
            formats.Add(Exporter.TryParseFormat(text, out var format) ? format : throw new ArgumentException($"Unknown format '{text}'. Use: {string.Join(", ", Formats)}."));
        var keys = args.StrList("sections");
        var frames = keys is null
            ? SectionStore.All(doc).Where(DrawingService.HasDrawing).ToList()
            : keys.Select(k => SectionStore.Find(doc, k)).ToList();
        if (frames.Count == 0) throw new InvalidOperationException("도면이 있는 단면이 없습니다. joho_drawing_update로 먼저 도면을 만드세요.");
        var results = Exporter.Export(doc, frames, formats, args.NeedStr("folder"), args.Int("dpi") ?? Exporter.DefaultDpi);
        var files = new JsonArray();
        foreach (var r in results)
        {
            var item = new JsonObject { ["section"] = r.Section, ["format"] = r.Format, ["path"] = r.Path, ["bytes"] = r.Bytes };
            if (r.Check is { } check)
            {
                item["check"] = new JsonObject
                {
                    ["ok"] = check.Ok, ["layers_written"] = check.LayersWritten, ["layers_read"] = check.LayersRead,
                    ["objects_written"] = check.ObjectsWritten, ["objects_read"] = check.ObjectsRead,
                };
            }
            if (r.Warnings.Count > 0) item["warnings"] = new JsonArray(r.Warnings.Distinct().Select(w => (JsonNode?)JsonValue.Create(w)).ToArray());
            files.Add(item);
        }
        return new JsonObject { ["files"] = files };
    }

    private static JsonNode DrawingImage(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var frame = SectionStore.Find(doc, args.NeedStr("section"));
        var dpi = args.Int("dpi") ?? 110;
        if (dpi is < 50 or > 300) throw new ArgumentException("dpi: 50–300.");
        var png = Exporter.Image(doc, frame, dpi, out var warnings);
        var result = new JsonObject
        {
            ["section"] = frame.Data.Id, ["name"] = frame.Data.Name, ["scale"] = PaperFit.ScaleText(frame.Data.Scale), ["paper"] = PaperDef.DefaultId,
            [McpProtocol.ImageKey] = Convert.ToBase64String(png),
        };
        if (warnings.Count > 0) result["warnings"] = new JsonArray(warnings.Distinct().Select(w => (JsonNode?)JsonValue.Create(w)).ToArray());
        return result;
    }
}
