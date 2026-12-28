using System.Text.Json.Nodes;
using Joho.Data;
using Joho.Drawing;
using Joho.Export;
using Joho.Services;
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
                ["preset"] = Prop("string", "Lineweight preset id: standard, thin, thick, or one imported/duplicated in this file."),
                ["auto_update"] = Prop("boolean", "Regenerate drawings automatically when the model changes."),
                ["unclassified"] = McpTool.Enum("thin = thin neutral lines (default), exclude = not drawn, highlight = one distinct colour.", "thin", "exclude", "highlight"),
                ["show_additions"] = Prop("boolean", "Show or hide what the user drew on top of the drawings."),
            }, [], readOnly: false, SettingsUpdate);

        McpHost.Add("joho_preset_update",
            "Edit a lineweight preset (the plugin's form of an AutoCAD CTB: per ACI colour number 1–255 a pen width in mm, a print colour and a screening %). " +
            "Saved only in this 3dm; use joho_ctb_export / joho_ctb_import to move it to AutoCAD or another file. Existing drawings follow the change. " +
            "action: edit (default) changes pens and/or the name; duplicate makes a copy (name = the copy's name) and returns its id; " +
            "delete removes an imported or duplicated preset; reset restores a built-in preset (standard, thin, thick) to the company values.",
            new()
            {
                ["document_id"] = CoreTools.DocProp(),
                ["preset"] = Prop("string", "Preset id from joho_standard_read part=presets. Omit for the preset in use."),
                ["action"] = McpTool.Enum("What to do. Default edit.", "edit", "duplicate", "delete", "reset"),
                ["name"] = Prop("string", "New display name (edit), or the name of the copy (duplicate)."),
                ["pens"] = ArrayOf(new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["aci"] = Prop("integer", "ACI colour number 1–255."),
                        ["mm"] = new JsonObject { ["type"] = new JsonArray("number", "null"), ["description"] = "Pen width in mm, 0–5 (0 = thinnest). null = use the object's own lineweight. Omit to keep." },
                        ["color"] = new JsonObject { ["type"] = new JsonArray("string", "null"), ["description"] = "Print colour \"#rrggbb\", or null = the object's (layer's) colour. Omit to keep." },
                        ["screen"] = Prop("integer", "Screening 0–100 % (100 = full ink). Omit to keep."),
                    },
                    ["required"] = new JsonArray("aci"),
                    ["additionalProperties"] = false,
                }, "Pens to change (action edit)."),
                ["use"] = Prop("boolean", "duplicate only: switch the drawings to the copy. Default true."),
            }, [], readOnly: false, PresetUpdate, destructive: true);

        McpHost.Add("joho_ctb_import",
            "Load an AutoCAD plot style file (.ctb) as a lineweight preset of this 3dm. Reads pen width, print colour and screening per colour number. " +
            "A file name imported before replaces that earlier import; built-in presets are never replaced.",
            new()
            {
                ["document_id"] = CoreTools.DocProp(),
                ["path"] = Prop("string", "Absolute path of the .ctb file."),
                ["name"] = Prop("string", "Display name. Default: the file name."),
                ["use"] = Prop("boolean", "Switch the drawings to this preset. Default true."),
            }, ["path"], readOnly: false, CtbImport);

        McpHost.Add("joho_ctb_export",
            "Write a lineweight preset as an AutoCAD plot style file (.ctb) so the exported DWG/DXF prints the same in AutoCAD. " +
            "An existing file at the path is overwritten. Everything except pen width, print colour and screening is written with the company CTB's values.",
            new()
            {
                ["document_id"] = CoreTools.DocProp(),
                ["preset"] = Prop("string", "Preset id. Omit for the preset in use."),
                ["path"] = Prop("string", "Absolute path of the file to write, or of a folder (the file is then named after the preset). Ask the user where to save if they have not said."),
            }, ["path"], readOnly: false, CtbExport, destructive: true);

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
                ["revisions"] = ArrayOf(new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["no"] = Prop("string", "NO."), ["note"] = Prop("string", "NOTE: what changed, short (the cell is 17 mm wide)."),
                        ["date"] = Prop("string", "DATE, as it should read. The office writes a two-digit year: 26.11.30."), ["app"] = Prop("string", "APP.: who approved."),
                    },
                }, "The sheet's REVISION rows, oldest first; replaces the whole list (an empty array clears it). The title block has 5 rows, filled from the top one down toward the " +
                   "NO./NOTE/DATE/APP. header; with more, only the last 5 are written. A row without a date keeps the diagonal stroke in its DATE cell, which marks the cell as empty."),
            }, [], readOnly: false, SheetUpdate);

        McpHost.Add("joho_export",
            "Export drawings to files, one file per drawing and format, named '<DWG NO.> <title>.<ext>'; existing files with the same name are overwritten. " +
            "combined_pdf adds one PDF with all the sheets (a drawing set). " +
            "pdf/png/jpg/svg = the A3 sheet with title block, printed with the preset's lineweights. dxf/dwg = the 1:1 drawing plus the title block scaled " +
            "by the drawing scale in model space, flat layer names J-…, ACI colours, everything ByLayer (for the company CTB); each is read back and compared " +
            "(check.ok; objects_read may be larger than objects_written, only fewer is reported as a problem). " +
            "Drawings that are missing or out of date are regenerated first. Each file's warnings are checked at the time of the export: " +
            "the drawing's own, plus the annotations as they are placed now (outside the drawing area, dimension numbers, overlapping text).",
            new()
            {
                ["document_id"] = CoreTools.DocProp(),
                ["folder"] = Prop("string", "Absolute path of the folder to write to (created if missing). Ask the user where to save if they have not said."),
                ["formats"] = ArrayOf(McpTool.Enum("File format.", Formats), "One or more formats."),
                ["sections"] = ArrayOf(Prop("string", "Section id or name."), "Which drawings. Default: every section that has a drawing."),
                ["dpi"] = Prop("integer", "Resolution for png/jpg, 50–1200. Default 300."),
                ["combined_pdf"] = Prop("string", "File name (no folder; '.pdf' optional) of one extra PDF that holds all the exported sheets as pages, ordered by DWG NO. Omit for none."),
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

        McpHost.Add("joho_drawing_check",
            "List facts worth knowing before an export; nothing is judged, changed or regenerated, and every list is empty when there is nothing to report. " +
            "unclassified: model layers that hold objects but are not linked to a class. " +
            "stale: drawings not regenerated since the model or a setting changed (reason 'changed'); 'unknown' = made by an older JOHO that left no record to compare. Blank sheets are never listed. " +
            "auto_update: this file's setting (joho_settings_update). While true, drawings are regenerated by themselves shortly after the model changes, so stale is normally empty and the sheets that changed show under not_exported. " +
            "not_exported: sheets whose content (linework and annotations; the title block is not compared) differs from the last export ('changed'), or that were never exported ('never'). " +
            "marks: section_mark and detail_mark items whose 'sheet' is not the DWG NO. of any drawing in this file.",
            new() { ["document_id"] = CoreTools.DocProp() }, [], readOnly: true, DrawingCheck);
    }

    private static JsonNode DrawingCheck(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var report = CheckService.Run(doc);
        static JsonArray List<T>(IEnumerable<T> rows, Func<T, JsonObject> node) => new(rows.Select(r => (JsonNode?)node(r)).ToArray());
        return new JsonObject
        {
            ["unclassified"] = List(report.Unclassified, r => new JsonObject { ["layer"] = r.Layer, ["objects"] = r.Objects }),
            ["auto_update"] = JohoDoc.GetSettings(doc).AutoUpdate,
            ["stale"] = List(report.Stale, r => new JsonObject { ["section"] = r.Id, ["sheet"] = r.Sheet, ["reason"] = r.Known ? "changed" : "unknown" }),
            ["not_exported"] = List(report.NotExported, r => new JsonObject { ["section"] = r.Id, ["sheet"] = r.Sheet, ["reason"] = r.Before ? "changed" : "never" }),
            ["marks"] = List(report.Marks, r => new JsonObject
            {
                ["section"] = r.Id, ["sheet"] = r.Sheet, ["set"] = r.Set, ["type"] = r.Type, ["name"] = r.Name, ["points_to"] = r.Number,
            }),
        };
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

    private static JsonNode PresetUpdate(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var preset = PresetService.Find(doc, args.Str("preset"));
        var result = new JsonObject();
        switch (args.Str("action") ?? "edit")
        {
            case "duplicate":
                preset = PresetService.Duplicate(doc, preset.Id, args.Str("name"), args.Bool("use") ?? true);
                break;
            case "delete":
                PresetService.Remove(doc, preset.Id);
                result["deleted"] = preset.Id;
                result["in_use"] = PresetService.Current(doc).Id;
                return result;
            case "reset":
                PresetService.Restore(doc, preset.Id);
                break;
            case "edit":
                if (args.Str("name") is { } name) PresetService.Rename(doc, preset.Id, name);
                if (args["pens"] is JsonArray pens)
                {
                    var changes = new List<(int, Pen)>();
                    foreach (var node in pens)
                    {
                        if (node is not JsonObject patch) throw new ArgumentException("Each pen must be an object.");
                        var aci = patch.Int("aci") ?? throw new ArgumentException("pens[].aci is required.");
                        if (!Aci.IsValid(aci)) throw new ArgumentException($"aci {aci}: 1–255.");
                        var pen = preset.PenFor(aci).Clone();
                        if (patch.ContainsKey("mm")) pen.Mm = patch["mm"] is null ? null : Math.Round(patch.Num("mm") ?? throw new ArgumentException("mm must be a number or null."), 2);
                        if (patch.ContainsKey("color")) pen.Color = patch["color"] is null ? null : patch.Str("color")?.ToLowerInvariant();
                        if (patch.Int("screen") is { } screen) pen.Screen = screen;
                        changes.Add((aci, pen));
                    }
                    result["changed"] = PresetService.SetPens(doc, preset.Id, changes);
                }
                break;
            default: throw new ArgumentException("action: edit, duplicate, delete or reset.");
        }
        result["preset"] = CoreTools.PresetNode(PresetService.Find(doc, preset.Id), full: true);
        result["in_use"] = PresetService.Current(doc).Id;
        return result;
    }

    private static JsonNode CtbImport(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var preset = PresetService.Import(doc, args.NeedStr("path"), args.Str("name"), args.Bool("use") ?? true);
        return new JsonObject { ["preset"] = CoreTools.PresetNode(preset, full: true), ["in_use"] = PresetService.Current(doc).Id };
    }

    private static JsonNode CtbExport(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var preset = PresetService.Find(doc, args.Str("preset"));
        var path = PresetService.Export(doc, preset.Id, args.NeedStr("path"));
        return new JsonObject { ["path"] = path, ["preset"] = preset.Id, ["bytes"] = new FileInfo(path).Length };
    }

    private static JsonNode SheetUpdate(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var sectionFields = new[] { "title", "number", "file_number", "date", "revisions" }.Where(args.ContainsKey).ToList();
        if (sectionFields.Count > 0 && args.Str("section") is null)
            throw new ArgumentException($"'{sectionFields[0]}' belongs to one sheet. Give 'section'.");
        // 도면명을 바꾸면 이름으로는 다시 찾을 수 없다. 처음에 찾아 id로 기억한다.
        var sheetId = args.Str("section") is { } sheetKey ? SectionStore.Find(doc, sheetKey).Data.Id : null;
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
            if (sheetId is not null && sectionFields.Count > 0)
            {
                var frame = SectionStore.Find(doc, sheetId);
                if (args.Str("title") is { } title && string.IsNullOrWhiteSpace(title)) throw new ArgumentException("'title' must not be empty.");
                List<RevisionRow>? revisions = null;
                if (args.ContainsKey("revisions"))
                {
                    if (args["revisions"] is not JsonArray list) throw new ArgumentException("'revisions' must be an array of {no, note, date, app}.");
                    revisions = new List<RevisionRow>();
                    foreach (var node in list)
                    {
                        if (node is not JsonObject row) throw new ArgumentException("'revisions': each row is an object {no, note, date, app}.");
                        foreach (var (key, _) in row)
                            if (key is not ("no" or "note" or "date" or "app")) throw new ArgumentException($"'revisions': a row has no '{key}'. Use no, note, date, app.");
                        string Cell(string key) => row[key] is JsonValue value ? (value.TryGetValue<string>(out var s) ? s : value.ToString()).Trim() : "";
                        var revision = new RevisionRow { No = Cell("no"), Note = Cell("note"), Date = Cell("date"), App = Cell("app") };
                        if (!revision.IsEmpty) revisions.Add(revision);
                    }
                }
                SectionStore.SetData(doc, frame, d =>
                {
                    if (args.Str("title") is { } t) d.Name = t.Trim();
                    if (args.Str("number") is { } number) d.Number = number.Trim();
                    if (args.Str("file_number") is { } fileNumber) d.FileNumber = fileNumber.Trim();
                    if (args.Str("date") is { } date) d.Date = date.Trim();
                    if (revisions is not null) d.Revisions = revisions;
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
        if (sheetId is not null) result["sheet"] = SectionTools.Describe(doc, SectionStore.Find(doc, sheetId));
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
        var results = Exporter.Export(doc, frames, formats, args.NeedStr("folder"), args.Int("dpi") ?? Exporter.DefaultDpi, args.Str("combined_pdf"));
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
            ["section"] = frame.Data.Id, ["name"] = frame.Data.Name, ["scale"] = frame.Data.ScaleLabel, ["paper"] = PaperDef.DefaultId,
            [McpProtocol.ImageKey] = Convert.ToBase64String(png),
        };
        if (warnings.Count > 0) result["warnings"] = new JsonArray(warnings.Distinct().Select(w => (JsonNode?)JsonValue.Create(w)).ToArray());
        return result;
    }
}
