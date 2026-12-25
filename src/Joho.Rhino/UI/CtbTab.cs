using System.Globalization;
using Eto.Drawing;
using Eto.Forms;
using Joho.Data;
using Joho.Services;
using Rhino;

namespace Joho.UI;

/// <summary>
/// CTB 탭: 색 번호별 선두께 · 인쇄 색 · 농도를 보고 고친다. 고친 것은 이 3dm에 저장되고,
/// .ctb 파일로 내보내거나 불러와서 AutoCAD·다른 파일과 주고받는다. MCP의 joho_preset_update · joho_ctb_import · joho_ctb_export와 같은 일을 한다.
/// </summary>
internal sealed class CtbTab : Panel
{
    private const int MmColumn = 2, ColorColumn = 4, ScreenColumn = 5;
    private const string ObjectKey = "object";
    private const string OtherKey = "other";
    private const string ObjectText = "개체";

    private readonly uint docSerial;
    private readonly DropDown presetPicker = new();
    private readonly TextBox nameBox = new();
    private readonly Label note = new() { Wrap = WrapMode.Word, TextColor = SystemColors.DisabledText };
    private readonly CheckBox allBox = new() { Text = "쓰지 않는 색도 보기 (전체 255)" };
    private readonly GridView grid = new() { ShowHeader = true, AllowMultipleSelection = true, Height = 220 };
    private readonly ComboBoxCell colorCell = new(ColorColumn);
    private readonly Button importButton = new() { Text = "불러오기…" };
    private readonly Button exportButton = new() { Text = "내보내기…" };
    private readonly Button copyButton = new() { Text = "복제" };
    private readonly Button removeButton = new() { Text = "삭제" };
    private readonly Label status = new() { Wrap = WrapMode.Word, TextColor = SystemColors.DisabledText };
    private readonly Dictionary<string, Image> images = new();
    private List<PenPreset> presets = new();
    private List<GridItem> items = new();
    private string colorKeys = "";
    private string? shownId;
    private bool filling;

    public CtbTab(uint documentSerialNumber)
    {
        docSerial = documentSerialNumber;
        grid.Columns.Add(new GridColumn { HeaderText = "색", DataCell = new ImageViewCell(0), Width = 30, Resizable = false });
        grid.Columns.Add(new GridColumn { HeaderText = "번호", DataCell = new TextBoxCell(1) { TextAlignment = TextAlignment.Right }, Width = 40 });
        grid.Columns.Add(new GridColumn { HeaderText = "선두께 mm", DataCell = new TextBoxCell(MmColumn) { TextAlignment = TextAlignment.Right }, Width = 72, Editable = true });
        grid.Columns.Add(new GridColumn { HeaderText = "인쇄", DataCell = new ImageViewCell(3), Width = 52, Resizable = false });
        grid.Columns.Add(new GridColumn { HeaderText = "인쇄 색", DataCell = colorCell, Width = 104, Editable = true });
        grid.Columns.Add(new GridColumn { HeaderText = "농도 %", DataCell = new TextBoxCell(ScreenColumn) { TextAlignment = TextAlignment.Right }, Width = 56, Editable = true });
        grid.Columns.Add(new GridColumn { HeaderText = "이 색을 쓰는 레이어", DataCell = new TextBoxCell(6), Width = 260 });
        grid.CellEdited += OnCellEdited;
        grid.SelectionChanged += (_, _) => ShowSelection();

        presetPicker.SelectedIndexChanged += (_, _) =>
        {
            if (filling || Doc is not { } doc || presetPicker.SelectedIndex < 0 || presetPicker.SelectedIndex >= presets.Count) return;
            Try(() => PresetService.Use(doc, presets[presetPicker.SelectedIndex].Id));
        };
        nameBox.LostFocus += (_, _) => Rename();
        nameBox.KeyDown += (_, e) => { if (e.Key == Keys.Enter) { Rename(); e.Handled = true; } };
        allBox.CheckedChanged += (_, _) => { if (!filling) Reload(); };
        importButton.Click += (_, _) => PickImport();
        exportButton.Click += (_, _) => PickExport();
        copyButton.Click += (_, _) => { if (Doc is { } doc) Try(() => PresetService.Duplicate(doc, null)); };
        removeButton.Click += (_, _) => RemoveOrRestore(true);

        Content = new TableLayout
        {
            Padding = 8,
            Spacing = new Size(0, 6),
            Rows =
            {
                new TableRow(new TableLayout { Spacing = new Size(6, 0), Rows = { new TableRow(new Label { Text = "선두께표", Width = 56, VerticalAlignment = VerticalAlignment.Center }, new TableCell(presetPicker, true)) } }),
                new TableRow(new TableLayout { Spacing = new Size(6, 0), Rows = { new TableRow(new Label { Text = "이름", Width = 56, VerticalAlignment = VerticalAlignment.Center }, new TableCell(nameBox, true)) } }),
                new TableRow(note),
                new TableRow(new TableLayout { Spacing = new Size(6, 0), Rows = { new TableRow(importButton, exportButton, copyButton, removeButton, null) } }),
                new TableRow(grid) { ScaleHeight = true },
                new TableRow(allBox),
                new TableRow(status),
            },
        };
        Reload();
    }

    private RhinoDoc? Doc => RhinoDoc.FromRuntimeSerialNumber(docSerial);

    /// <summary>문서에서 다시 읽어 채운다. 줄 구성이 같으면 값만 바꿔 스크롤과 선택을 지킨다.</summary>
    public void Reload()
    {
        var doc = Doc;
        if (doc is null) return;
        filling = true;
        try
        {
            var std = JohoDoc.GetStandard(doc);
            var preset = PresetService.Current(doc);
            if (!presets.Select(p => p.Id + "\n" + p.Name).SequenceEqual(std.Presets.Select(p => p.Id + "\n" + p.Name)))
            {
                presets = std.Presets.ToList();
                presetPicker.Items.Clear();
                foreach (var p in presets) presetPicker.Items.Add(p.Name);
            }
            presetPicker.SelectedIndex = presets.FindIndex(p => p.Id == preset.Id);
            if (!nameBox.HasFocus) nameBox.Text = preset.Name;

            var builtIn = PresetService.IsBuiltIn(preset.Id);
            var edited = builtIn && PresetService.IsEdited(preset);
            removeButton.Text = builtIn ? "원래대로" : "삭제";
            removeButton.Enabled = !builtIn || edited;
            note.Text = (builtIn ? $"사내 표준 ({preset.Source})" + (edited ? " · 이 파일에서 고침" : "") : $"원본 {preset.Source}")
                + " · 고친 내용은 이 3dm에 저장됩니다. 모든 도면에 한꺼번에 적용됩니다.";

            // 인쇄 색 칸의 항목: 개체 색, 검정, 이 표가 쓰는 색들, 다른 색…
            var colors = Enumerable.Range(1, 255).Select(a => preset.PenFor(a).Color).OfType<string>()
                .Select(c => c.ToLowerInvariant()).Where(c => c != "#000000").Distinct().OrderBy(c => c).ToList();
            var keys = string.Join(",", colors);
            if (keys != colorKeys || colorCell.DataStore is null)
            {
                colorKeys = keys;
                var list = new List<ListItem> { new() { Key = ObjectKey, Text = "개체 색" }, new() { Key = "#000000", Text = "검정" } };
                list.AddRange(colors.Select(c => new ListItem { Key = c, Text = ColorName(c) }));
                list.Add(new ListItem { Key = OtherKey, Text = "다른 색…" });
                colorCell.DataStore = list;
            }

            var layers = PresetService.LayersByAci(std);
            var showAll = allBox.Checked == true;
            var rows = Enumerable.Range(1, 255).Where(a => showAll || layers.ContainsKey(a)).ToList();
            var same = shownId == preset.Id && items.Count == rows.Count && items.Select(i => (int)i.Tag).SequenceEqual(rows);
            if (!same) items = rows.Select(a => new GridItem(null, "", "", null, "", "", "") { Tag = a }).ToList();
            foreach (var item in items)
            {
                var aci = (int)item.Tag;
                var pen = preset.PenFor(aci);
                var (rgb, mm) = preset.Resolve(aci);
                item.Values[0] = ScreenImage(aci);
                item.Values[1] = aci.ToString(CultureInfo.InvariantCulture);
                item.Values[MmColumn] = MmText(pen.Mm);
                item.Values[3] = PrintImage(rgb, mm);
                item.Values[ColorColumn] = pen.Color?.ToLowerInvariant() ?? ObjectKey;
                item.Values[ScreenColumn] = pen.Screen.ToString(CultureInfo.InvariantCulture);
                item.Values[6] = layers.TryGetValue(aci, out var used) ? string.Join(", ", used.Select(l => l.ShortName)) : "";
            }
            if (same) grid.ReloadData(new Eto.Forms.Range<int>(0, Math.Max(0, items.Count - 1)));
            else grid.DataStore = items;
            shownId = preset.Id;
        }
        finally { filling = false; }
        ShowSelection();
    }

    private static string MmText(double? mm) => mm is null ? ObjectText : mm.Value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string ColorName(string hex)
    {
        var (r, g, b) = Aci.Split(Aci.ParseHex(hex));
        if (hex == "#ffffff") return "흰색";
        return r == g && g == b ? $"회색 {Math.Round(100 - r / 2.55):0}%  {hex}" : hex;
    }

    private void ShowSelection()
    {
        if (status.TextColor == Colors.Red) return;
        var count = grid.SelectedRows.Count();
        status.Text = count > 1 ? $"색 {count}개 선택 — 한 줄을 고치면 모두에 적용됩니다." : "선두께·농도는 칸을 두 번 눌러 고칩니다. 선두께 '개체'는 개체의 선두께를 따른다는 뜻입니다.";
    }

    private void Say(string text, bool error = false)
    {
        status.TextColor = error ? Colors.Red : SystemColors.DisabledText;
        status.Text = text;
    }

    private bool Try(Action action)
    {
        try
        {
            action();
            Say("");
            return true;
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Say(error.Message, true);
            return false;
        }
    }

    // ---- 표 고치기

    private void OnCellEdited(object? sender, GridViewCellEventArgs e)
    {
        if (filling || Doc is not { } doc || e.Item is not GridItem item) return;
        var aci = (int)item.Tag;
        var selected = grid.SelectedItems.OfType<GridItem>().Select(i => (int)i.Tag).ToList();
        var targets = selected.Count > 1 && selected.Contains(aci) ? selected : new List<int> { aci };
        var text = (item.Values[e.Column] as string ?? "").Trim();
        Func<Pen, Pen>? change = null;
        if (e.Column == MmColumn)
        {
            if (text.Length == 0 || text == ObjectText) change = p => new Pen { Mm = null, Color = p.Color, Screen = p.Screen };
            else if (double.TryParse(text.Replace(',', '.').Replace("mm", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var mm) && mm is >= 0 and <= PenPreset.MaxMm)
                change = p => new Pen { Mm = Math.Round(mm, 2), Color = p.Color, Screen = p.Screen };
            else Say($"선두께는 0~{PenPreset.MaxMm:0} 사이의 숫자(mm)이거나 '{ObjectText}'입니다.", true);
        }
        else if (e.Column == ScreenColumn)
        {
            if (int.TryParse(text.TrimEnd('%').Trim(), out var screen) && screen is >= 0 and <= 100)
                change = p => new Pen { Mm = p.Mm, Color = p.Color, Screen = screen };
            else Say("농도는 0~100 사이의 정수입니다.", true);
        }
        else if (e.Column == ColorColumn)
        {
            var color = text == ObjectKey ? null : text;
            if (text == OtherKey)
            {
                var current = PresetService.Current(doc).PenFor(aci).Color;
                var dialog = new ColorDialog { Color = current is null ? Colors.Black : ClassGlyph.Rgb(Aci.ParseHex(current)) };
                color = dialog.ShowDialog(this) == DialogResult.Ok
                    ? Aci.ToHex(Aci.Join((int)Math.Round(dialog.Color.R * 255), (int)Math.Round(dialog.Color.G * 255), (int)Math.Round(dialog.Color.B * 255)))
                    : OtherKey;
            }
            if (color != OtherKey) change = p => new Pen { Mm = p.Mm, Color = color, Screen = p.Screen };
        }
        if (change is null || !Edit(targets, change)) Reload();
    }

    /// <summary>색 번호들의 펜을 바꾼다(표를 고친 것과 같다).</summary>
    public bool Edit(IReadOnlyList<int> acis, Func<Pen, Pen> change)
    {
        var doc = Doc;
        if (doc is null) return false;
        var preset = PresetService.Current(doc);
        var done = Try(() => PresetService.SetPens(doc, preset.Id, acis.Select(a => (a, change(preset.PenFor(a))))));
        // 저장하면 JohoDoc이 변경을 알리고 패널이 한가할 때 다시 채운다. 바로 보이게 여기서도 채운다.
        if (done) Reload();
        return done;
    }

    private void Rename()
    {
        if (filling || Doc is not { } doc) return;
        var name = (nameBox.Text ?? "").Trim();
        var preset = PresetService.Current(doc);
        if (name.Length == 0 || name == preset.Name) return;
        Try(() => PresetService.Rename(doc, preset.Id, name));
    }

    // ---- 파일

    private void PickImport()
    {
        if (Doc is not { } doc) return;
        var dialog = new OpenFileDialog { Title = "CTB 불러오기", Filters = { new FileFilter("AutoCAD 플롯 스타일 (*.ctb)", ".ctb") } };
        if (dialog.ShowDialog(this) != DialogResult.Ok) return;
        ImportFile(dialog.FileName);
    }

    /// <summary>.ctb 파일을 불러와 그 표를 쓴다.</summary>
    public bool ImportFile(string path)
    {
        if (Doc is not { } doc) return false;
        PenPreset? preset = null;
        if (!Try(() => preset = PresetService.Import(doc, path))) return false;
        Reload();
        Say($"'{preset!.Name}'을 불러와 이 파일의 선두께표로 넣었습니다.");
        return true;
    }

    private void PickExport()
    {
        if (Doc is not { } doc) return;
        var preset = PresetService.Current(doc);
        var dialog = new SaveFileDialog { Title = "CTB 내보내기", FileName = PresetService.FileName(preset), Filters = { new FileFilter("AutoCAD 플롯 스타일 (*.ctb)", ".ctb") } };
        if (dialog.ShowDialog(this) != DialogResult.Ok) return;
        ExportFile(dialog.FileName);
    }

    /// <summary>지금 쓰는 표를 .ctb 파일로 쓴다.</summary>
    public bool ExportFile(string path)
    {
        if (Doc is not { } doc) return false;
        var written = "";
        if (!Try(() => written = PresetService.Export(doc, null, path))) return false;
        Say($"내보냈습니다: {written}");
        return true;
    }

    /// <summary>사내 표준 표는 처음 값으로 되돌리고, 불러오거나 복제한 표는 지운다.</summary>
    public bool RemoveOrRestore(bool ask)
    {
        if (Doc is not { } doc) return false;
        var preset = PresetService.Current(doc);
        var builtIn = PresetService.IsBuiltIn(preset.Id);
        if (ask)
        {
            var text = builtIn ? $"'{preset.Name}'에서 고친 값을 버리고 사내 표준 값으로 되돌릴까요?" : $"'{preset.Name}'을 이 파일에서 지울까요?";
            if (MessageBox.Show(this, text, "JOHO", MessageBoxButtons.OKCancel, MessageBoxType.Question) != DialogResult.Ok) return false;
        }
        var done = Try(() =>
        {
            if (builtIn) PresetService.Restore(doc, preset.Id);
            else PresetService.Remove(doc, preset.Id);
        });
        if (done) Reload();
        return done;
    }

    // ---- 작은 그림

    private Image ScreenImage(int aci)
    {
        var key = $"s{aci}{ClassGlyph.DarkUi}";
        if (images.TryGetValue(key, out var image)) return image;
        var bitmap = new Bitmap(28, 28, PixelFormat.Format32bppRgba);
        using (var g = new Graphics(bitmap))
        {
            g.ScaleTransform(2);
            ClassGlyph.Align(g);
            var box = new RectangleF(1.5f, 1.5f, 11, 11);
            g.FillRectangle(ClassGlyph.Screen(aci), box);
            g.DrawRectangle(ClassGlyph.Outline, box);
        }
        return images[key] = new Icon(2f, bitmap);
    }

    // 흰 종이 위에 인쇄 색과 두께로 그은 선 (8 px = 1 mm)
    private Image PrintImage(int rgb, double mm)
    {
        var key = $"p{rgb:x6}{mm:0.00}";
        if (images.TryGetValue(key, out var image)) return image;
        var bitmap = new Bitmap(88, 28, PixelFormat.Format32bppRgba);
        using (var g = new Graphics(bitmap))
        {
            g.ScaleTransform(2);
            g.FillRectangle(Colors.White, new RectangleF(0, 1, 44, 12));
            var width = (float)Math.Max(0.35, mm * 8);
            g.FillRectangle(ClassGlyph.Rgb(rgb), new RectangleF(4, 7 - width / 2, 36, width));
        }
        return images[key] = new Icon(2f, bitmap);
    }
}
