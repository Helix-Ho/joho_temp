using Eto.Drawing;
using Eto.Forms;
using Joho.Data;
using Joho.Drawing;
using Joho.Export;
using Joho.Mcp;
using Joho.Services;
using Rhino;

namespace Joho.UI;

/// <summary>출력 탭: 선두께 프리셋, 내보내기, MCP 서버.</summary>
internal sealed class OutputTab : Panel
{
    private readonly uint docSerial;
    private readonly DropDown presetPicker = new();
    private readonly Label presetNote = new() { Wrap = WrapMode.Word, TextColor = SystemColors.DisabledText };
    private readonly CheckBoxList sectionList = new() { Orientation = Orientation.Vertical };
    private readonly Dictionary<ExportFormat, CheckBox> formatBoxes = new();
    private readonly TextBox folderBox = new() { ReadOnly = true };
    private readonly Button folderButton = new() { Text = "폴더…" };
    private readonly Button exportButton = new() { Text = "내보내기" };
    private readonly Label exportStatus = new() { Wrap = WrapMode.Word };
    private readonly Button checkButton = new() { Text = "검사" };
    private readonly Label checkStatus = new() { Wrap = WrapMode.Word };
    private readonly CheckBox combinedBox = new() { Text = "PDF 한 파일로도 묶기 (도면 번호 순)" };
    private readonly CheckBox mcpToggle = new() { Text = "MCP 서버 켜기 (이 컴퓨터 안에서만)" };
    private readonly Label mcpStatus = new() { Wrap = WrapMode.Word };
    private List<PenPreset> presets = new();
    private HashSet<string> unchecked_ = new();
    private string? folder;
    private bool filling;

    private RhinoDoc? Doc => RhinoDoc.FromRuntimeSerialNumber(docSerial);

    public OutputTab(uint documentSerialNumber)
    {
        docSerial = documentSerialNumber;

        presetPicker.SelectedIndexChanged += (_, _) =>
        {
            if (filling || Doc is not { } doc || presetPicker.SelectedIndex < 0 || presetPicker.SelectedIndex >= presets.Count) return;
            var settings = JohoDoc.GetSettings(doc);
            var id = presets[presetPicker.SelectedIndex].Id;
            if (settings.Preset == id) return;
            settings.Preset = id;
            JohoDoc.SetSettings(doc, settings);
        };

        foreach (var format in Enum.GetValues<ExportFormat>())
            formatBoxes[format] = new CheckBox { Text = Exporter.Extension(format).ToUpperInvariant(), Checked = format is ExportFormat.Pdf or ExportFormat.Dwg };
        sectionList.SelectedKeysChanged += (_, _) =>
        {
            if (filling) return;
            var chosen = sectionList.SelectedKeys.ToHashSet();
            unchecked_ = sectionList.Items.Select(i => i.Key).Where(k => !chosen.Contains(k)).ToHashSet();
        };
        folderButton.Click += (_, _) => PickFolder();
        exportButton.Click += (_, _) => RunExport();
        checkButton.Click += (_, _) => RunCheck();
        mcpToggle.CheckedChanged += (_, _) =>
        {
            if (filling) return;
            if (mcpToggle.Checked == true) McpHost.Start();
            else McpHost.Stop();
        };
        McpHost.StateChanged += OnMcpState;

        var formatRow1 = new StackLayout { Orientation = Orientation.Horizontal, Spacing = 10 };
        var formatRow2 = new StackLayout { Orientation = Orientation.Horizontal, Spacing = 10 };
        foreach (var format in new[] { ExportFormat.Pdf, ExportFormat.Png, ExportFormat.Jpg, ExportFormat.Svg }) formatRow1.Items.Add(formatBoxes[format]);
        foreach (var format in new[] { ExportFormat.Dwg, ExportFormat.Dxf }) formatRow2.Items.Add(formatBoxes[format]);

        var body = new StackLayout { Spacing = 8, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        body.Items.Add(new Label { Text = "선두께 (A3)", Font = SystemFonts.Bold() });
        body.Items.Add(presetPicker);
        body.Items.Add(presetNote);
        body.Items.Add(new Label { Text = "내보내기", Font = SystemFonts.Bold() });
        body.Items.Add(sectionList);
        body.Items.Add(new Label { Text = "종이(A3, 도곽 포함)" });
        body.Items.Add(formatRow1);
        body.Items.Add(combinedBox);
        body.Items.Add(new Label { Text = "CAD(1:1, 도곽은 축척배)" });
        body.Items.Add(formatRow2);
        body.Items.Add(new TableLayout { Spacing = new Size(6, 0), Rows = { new TableRow(new TableCell(folderBox, true), folderButton) } });
        body.Items.Add(exportButton);
        body.Items.Add(exportStatus);
        body.Items.Add(checkButton);
        body.Items.Add(checkStatus);
        body.Items.Add(new Label { Text = "AI 연결", Font = SystemFonts.Bold() });
        body.Items.Add(mcpToggle);
        body.Items.Add(mcpStatus);
        Content = new Scrollable { Border = BorderType.None, Padding = 8, Content = body };
        ShowMcpState();
        Reload();
    }

    public void Reload()
    {
        if (Doc is not { } doc) return;
        filling = true;
        try
        {
            var std = JohoDoc.GetStandard(doc);
            var settings = JohoDoc.GetSettings(doc);
            if (!presets.Select(p => p.Id + p.Name).SequenceEqual(std.Presets.Select(p => p.Id + p.Name)))
            {
                presets = std.Presets.ToList();
                presetPicker.Items.Clear();
                foreach (var preset in presets) presetPicker.Items.Add(preset.Name);
            }
            presetPicker.SelectedIndex = Math.Max(0, presets.FindIndex(p => p.Id.Equals(settings.Preset, StringComparison.OrdinalIgnoreCase)));
            var current = presets.Count > 0 ? presets[presetPicker.SelectedIndex] : null;
            presetNote.Text = current is null ? "" : $"{current.Source} · 모든 도면에 한꺼번에 적용됩니다.";

            var frames = SectionStore.All(doc).Where(DrawingService.HasDrawing).ToList();
            var keys = frames.Select(f => f.Data.Id + "\n" + f.Data.Name).ToList();
            if (!sectionList.Items.Select(i => i.Key + "\n" + i.Text).SequenceEqual(keys))
            {
                sectionList.Items.Clear();
                foreach (var frame in frames) sectionList.Items.Add(new ListItem { Key = frame.Data.Id, Text = frame.Data.Name });
            }
            sectionList.SelectedKeys = frames.Select(f => f.Data.Id).Where(id => !unchecked_.Contains(id)).ToList();
            exportButton.Enabled = frames.Count > 0;
            if (frames.Count == 0) exportStatus.Text = "도면 탭에서 도면을 먼저 만드세요.";
            else if ((exportStatus.Text ?? "").StartsWith("도면 탭", StringComparison.Ordinal)) exportStatus.Text = "";
            folder ??= Exporter.DefaultFolder(doc);
            folderBox.Text = folder;
        }
        finally { filling = false; }
    }

    private void PickFolder()
    {
        var dialog = new SelectFolderDialog { Title = "내보낼 폴더" };
        if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder)) dialog.Directory = folder;
        if (dialog.ShowDialog(this) != DialogResult.Ok || string.IsNullOrEmpty(dialog.Directory)) return;
        folder = dialog.Directory;
        folderBox.Text = folder;
    }

    private void RunExport()
    {
        if (Doc is not { } doc || string.IsNullOrEmpty(folder)) return;
        var formats = formatBoxes.Where(p => p.Value.Checked == true).Select(p => p.Key).ToList();
        var frames = sectionList.SelectedKeys.Select(id => SectionStore.TryFind(doc, id)).OfType<SectionFrame>().ToList();
        if (frames.Count == 0) { exportStatus.Text = "내보낼 도면을 고르세요."; return; }
        if (formats.Count == 0) { exportStatus.Text = "형식을 하나 이상 고르세요."; return; }
        exportButton.Enabled = false;
        exportStatus.Text = "내보내는 중…";
        // 글자가 먼저 바뀌어 보이도록 한 박자 뒤에 실행한다.
        Application.Instance.AsyncInvoke(() =>
        {
            try
            {
                // 합본의 이름은 3dm 파일 이름을 따른다(저장 전이면 '도면집').
                var combined = combinedBox.Checked == true
                    ? (string.IsNullOrEmpty(doc.Name) ? "도면집" : System.IO.Path.GetFileNameWithoutExtension(doc.Name) + " 도면집")
                    : null;
                var results = Exporter.Export(doc, frames, formats, folder, Exporter.DefaultDpi, combined);
                var warnings = results.SelectMany(r => r.Warnings).Distinct().ToList();
                var text = $"파일 {results.Count}개를 썼습니다.\n{folder}";
                var failed = results.Where(r => r.Check is { Ok: false }).ToList();
                if (failed.Count > 0) text += $"\n다시 읽기 검사에서 문제가 있는 파일 {failed.Count}개";
                if (warnings.Count > 0) text += "\n" + string.Join("\n", warnings.Take(4));
                exportStatus.Text = text;
            }
            catch (Exception error)
            {
                exportStatus.Text = "내보내지 못했습니다: " + error.Message;
            }
            finally { exportButton.Enabled = true; }
        });
    }

    private void RunCheck()
    {
        if (Doc is not { } doc) return;
        try { checkStatus.Text = CheckService.Run(doc).Text(); }
        catch (Exception error) { checkStatus.Text = "검사하지 못했습니다: " + error.Message; }
    }

    private void OnMcpState() => Application.Instance.AsyncInvoke(ShowMcpState);

    private void ShowMcpState()
    {
        filling = true;
        mcpToggle.Checked = McpHost.IsRunning;
        mcpStatus.Text = McpHost.IsRunning
            ? $"주소: {McpHost.Url}\n도구 {McpHost.Registry.Names.Count}개"
            : McpHost.LastError ?? "꺼져 있습니다.";
        filling = false;
    }
}
