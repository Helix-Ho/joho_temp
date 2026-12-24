using Eto.Drawing;
using Eto.Forms;
using Joho.Data;
using Joho.Drawing;
using Rhino;

namespace Joho.UI;

/// <summary>
/// 선 하나를 고르는 두 칸: 표현(두께 · 선종류 · 색 번호) + 그 표현을 가진 J 레이어의 이름.
/// 저장되는 값은 레이어 이름 하나다. 표현이 같은 레이어가 여럿이면 이름 칸에서 고른다.
/// </summary>
internal sealed class LinePicker
{
    private const string AutoText = "윤곽 규칙 (자동)";
    private const string MoreText = "그 밖의 레이어…";

    private readonly bool allowAuto;
    private readonly Func<LayerDef, bool> basic;
    private Standard? standard;
    private PenPreset? preset;
    private List<LookGroup> groups = new();
    private string? layer;
    private bool showAll;
    private bool filling;

    /// <param name="shape">네모(절단선·채움) 또는 원(보이는 선).</param>
    /// <param name="allowAuto">첫 항목으로 "윤곽 규칙"을 둔다(값은 null).</param>
    /// <param name="basic">처음에 보여 줄 레이어. 나머지는 "그 밖의 레이어…"를 골라야 나온다.</param>
    public LinePicker(SwatchShape shape, bool allowAuto = false, Func<LayerDef, bool>? basic = null)
    {
        this.allowAuto = allowAuto;
        this.basic = basic ?? LayerLooks.IsModel;
        Swatch = new Swatch(shape);
        Look.SelectedIndexChanged += (_, _) => OnLook();
        Name.SelectedIndexChanged += (_, _) => OnName();
    }

    public Swatch Swatch { get; }
    public DropDown Look { get; } = new();
    public DropDown Name { get; } = new() { Width = 104 };

    /// <summary>고른 J 레이어의 이름. "윤곽 규칙"이면 null.</summary>
    public string? Layer => layer;

    /// <summary>사용자가 값을 바꿨다.</summary>
    public event Action? Changed;

    public bool Enabled
    {
        set
        {
            Look.Enabled = value;
            Name.Enabled = value && groups.FirstOrDefault(g => Has(g, layer))?.Layers.Count > 1;
        }
    }

    public void Fill(Standard std, PenPreset pen, string? current)
    {
        standard = std;
        preset = pen;
        layer = std.FindLayer(current)?.Name;
        Refill();
    }

    private static bool Has(LookGroup group, string? name) =>
        name is not null && group.Layers.Any(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private void Refill()
    {
        if (standard is null || preset is null) return;
        filling = true;
        try
        {
            var currentDef = standard.FindLayer(layer);
            if (currentDef is not null && !basic(currentDef)) showAll = true;
            groups = LayerLooks.Group(preset, standard.Layers.Where(l => showAll || basic(l)));

            Look.Items.Clear();
            if (allowAuto) Look.Items.Add(AutoText);
            foreach (var group in groups) Look.Items.Add(LayerLooks.Text(group, LayerLooks.LinetypeName));
            if (!showAll) Look.Items.Add(MoreText);
            var index = groups.FindIndex(g => Has(g, layer));
            Look.SelectedIndex = layer is null ? (allowAuto ? 0 : -1) : index + (allowAuto ? 1 : 0);

            Name.Items.Clear();
            var mine = index >= 0 ? groups[index] : null;
            if (mine is not null)
            {
                foreach (var def in mine.Layers) Name.Items.Add(def.ShortName + (def.Use.Length > 0 ? "  —  " + def.Use : ""));
                Name.SelectedIndex = mine.Layers.ToList().FindIndex(l => l.Name.Equals(layer, StringComparison.OrdinalIgnoreCase));
            }
            Name.Enabled = Look.Enabled && mine is { Layers.Count: > 1 };

            // 규칙이면 가장 많이 쓰이는 개체 윤곽의 색으로, 겹테두리와 함께
            var shown = layer ?? (allowAuto ? standard.Rules.ObjectOutline : null);
            Swatch.Set(LineLook.Of(standard, preset, shown), allowAuto && layer is null);
        }
        finally { filling = false; }
    }

    private void OnLook()
    {
        if (filling || standard is null) return;
        var index = Look.SelectedIndex;
        if (index < 0) return;
        if (allowAuto && index == 0)
        {
            layer = null;
        }
        else
        {
            var g = index - (allowAuto ? 1 : 0);
            if (g >= groups.Count)
            {
                // "그 밖의 레이어…": 값은 그대로 두고 목록만 넓힌다.
                showAll = true;
                Refill();
                return;
            }
            if (!Has(groups[g], layer)) layer = groups[g].Layers[0].Name;
        }
        Refill();
        Changed?.Invoke();
    }

    private void OnName()
    {
        if (filling) return;
        var mine = groups.FirstOrDefault(g => Has(g, layer));
        if (mine is null || Name.SelectedIndex < 0 || Name.SelectedIndex >= mine.Layers.Count) return;
        var picked = mine.Layers[Name.SelectedIndex].Name;
        if (picked.Equals(layer, StringComparison.OrdinalIgnoreCase)) return;
        layer = picked;
        Refill();
        Changed?.Invoke();
    }

    public TableRow Row(string label) => new(
        new Label { Text = label, Width = 66, VerticalAlignment = VerticalAlignment.Center },
        Swatch,
        new TableCell(Look, true),
        new Label { Text = LayerDef.Prefix, VerticalAlignment = VerticalAlignment.Center, TextColor = SystemColors.DisabledText },
        Name);
}

/// <summary>
/// 분류 탭: 도면 분류와, 분류가 쓰는 선(절단선 · 보이는 선 · 채움)을 고친다. 고친 내용은 바로 이 3dm에 저장된다
/// (내장 표준은 그대로). MCP의 joho_standard_update와 같은 일을 한다.
/// </summary>
internal sealed class ClassTab : Panel
{
    private const string NoFill = "없음";
    private const string SolidFill = "솔리드(채움)";

    private readonly uint docSerial;
    private readonly GridView list = new() { ShowHeader = true, AllowMultipleSelection = false, Height = 150 };
    private readonly TextBox nameBox = new();
    private readonly TextBox idBox = new();
    private readonly TextBox ifcBox = new();
    private readonly TextBox noteBox = new();
    private readonly LinePicker cutPicker = new(SwatchShape.Square);
    private readonly LinePicker seenPicker = new(SwatchShape.Circle, allowAuto: true);
    private readonly DropDown fillPattern = new();
    private readonly LinePicker fillPicker = new(SwatchShape.Square, basic: IsFillLayer);
    private readonly CheckBox excludeBox = new() { Text = "도면에 그리지 않음" };
    private readonly CheckBox backdropBox = new() { Text = "배경(지형·주변 건물)" };
    private readonly ClassPreview preview = new();
    private readonly Label status = new() { Wrap = WrapMode.Word, TextColor = SystemColors.DisabledText };
    private readonly Button removeButton = new() { Text = "삭제" };
    private readonly Button resetButton = new() { Text = "사내 표준으로" };
    private readonly Swatch[] ruleDots = Enumerable.Range(0, 5).Select(_ => new Swatch(SwatchShape.Circle)).ToArray();
    private readonly (string Label, LinePicker Picker, Func<RuleSet, string> Get, Action<RuleSet, string> Set)[] rules;
    private readonly List<string> patterns = new();
    private string? selectedId;
    private bool filling;

    // 채움에 쓰는 레이어: 채움 전용 묶음과, 내장 표준이 채움으로 쓰는 레이어.
    private static readonly HashSet<string> BuiltInFillLayers =
        Standard.LoadBuiltIn().Classes.Select(c => c.Fill?.Layer).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static bool IsFillLayer(LayerDef layer) => LayerLooks.IsFill(layer) || BuiltInFillLayers.Contains(layer.Name);

    // 공통 선에는 규칙이 쓰는 레이어(미분류 포함)도 처음부터 보이게 한다.
    private static readonly HashSet<string> BuiltInRuleLayers = new(StringComparer.OrdinalIgnoreCase)
    {
        Standard.LoadBuiltIn().Rules.Unclassified,
    };

    private static bool IsRuleLayer(LayerDef layer) => LayerLooks.IsModel(layer) || BuiltInRuleLayers.Contains(layer.Name);

    public ClassTab(uint documentSerialNumber)
    {
        docSerial = documentSerialNumber;
        rules = new (string, LinePicker, Func<RuleSet, string>, Action<RuleSet, string>)[]
        {
            ("전체 윤곽", new LinePicker(SwatchShape.Circle, basic: IsRuleLayer), r => r.SceneOutline, (r, v) => r.SceneOutline = v),
            ("개체 윤곽", new LinePicker(SwatchShape.Circle, basic: IsRuleLayer), r => r.ObjectOutline, (r, v) => r.ObjectOutline = v),
            ("안쪽 모서리", new LinePicker(SwatchShape.Circle, basic: IsRuleLayer), r => r.InnerEdge, (r, v) => r.InnerEdge = v),
            ("반대편 선", new LinePicker(SwatchShape.Circle, basic: IsRuleLayer), r => r.Opposite, (r, v) => r.Opposite = v),
            ("미분류", new LinePicker(SwatchShape.Circle, basic: IsRuleLayer), r => r.Unclassified, (r, v) => r.Unclassified = v),
        };

        list.Columns.Add(new GridColumn { HeaderText = "", DataCell = new ImageViewCell(0), Width = ClassGlyph.Width + 10, Resizable = false });
        list.Columns.Add(new GridColumn { HeaderText = "도면 분류", DataCell = new TextBoxCell(1), Width = 130 });
        list.Columns.Add(new GridColumn { HeaderText = "절단선", DataCell = new TextBoxCell(2), Width = 96 });
        list.Columns.Add(new GridColumn { HeaderText = "보이는 선", DataCell = new TextBoxCell(3), Width = 96 });
        list.Columns.Add(new GridColumn { HeaderText = "레이어", DataCell = new TextBoxCell(4) { TextAlignment = TextAlignment.Right }, Width = 48 });
        list.SelectionChanged += (_, _) =>
        {
            if (filling) return;
            selectedId = (list.SelectedItem as GridItem)?.Tag as string;
            ShowDetail();
        };

        // 글 칸은 한 글자마다가 아니라 칸을 떠나거나 Enter를 칠 때 저장한다.
        foreach (var box in new[] { nameBox, idBox, ifcBox, noteBox })
        {
            box.LostFocus += (_, _) => Store();
            box.KeyDown += (_, e) => { if (e.Key == Keys.Enter) { Store(); e.Handled = true; } };
        }
        cutPicker.Changed += Store;
        seenPicker.Changed += Store;
        fillPicker.Changed += Store;
        fillPattern.SelectedIndexChanged += (_, _) => Store();
        excludeBox.CheckedChanged += (_, _) => Store();
        backdropBox.CheckedChanged += (_, _) => Store();
        foreach (var rule in rules) rule.Picker.Changed += StoreRules;

        var addButton = new Button { Text = "추가" };
        addButton.Click += (_, _) => Add();
        removeButton.Click += (_, _) => Remove();
        resetButton.Click += (_, _) => Reset();

        var ruleRows = new TableLayout { Spacing = new Size(6, 4), Padding = new Padding(0, 6, 0, 2) };
        foreach (var rule in rules) ruleRows.Rows.Add(rule.Picker.Row(rule.Label));
        var ruleHeader = new TableLayout { Spacing = new Size(3, 0) };
        var headerRow = new TableRow(new Label { Text = "공통 선 (모든 분류가 함께 쓰는 규칙)  ", Font = SystemFonts.Bold(), VerticalAlignment = VerticalAlignment.Center });
        foreach (var dot in ruleDots) headerRow.Cells.Add(dot);
        headerRow.Cells.Add(null);
        ruleHeader.Rows.Add(headerRow);
        var rulesBox = new Expander { Header = ruleHeader, Content = ruleRows, Expanded = false };

        var detail = new TableLayout
        {
            Spacing = new Size(6, 5),
            Rows =
            {
                new TableRow(new Label { Text = "이름", Width = 66, VerticalAlignment = VerticalAlignment.Center }, new TableCell(nameBox, true)),
            },
        };
        var lines = new TableLayout { Spacing = new Size(6, 5) };
        lines.Rows.Add(cutPicker.Row("절단선"));
        lines.Rows.Add(seenPicker.Row("보이는 선"));
        var fill = new TableLayout
        {
            Spacing = new Size(6, 5),
            Rows =
            {
                new TableRow(
                    new Label { Text = "절단면 채움", Width = 66, VerticalAlignment = VerticalAlignment.Center },
                    new TableCell(fillPattern, true),
                    fillPicker.Swatch,
                    new Label { Text = LayerDef.Prefix, VerticalAlignment = VerticalAlignment.Center, TextColor = SystemColors.DisabledText },
                    fillPicker.Name),
            },
        };
        fillPicker.Name.Width = 150;
        var more = new Expander
        {
            Header = new Label { Text = "자세히 (id · IFC · 메모)" },
            Expanded = false,
            Content = new TableLayout
            {
                Spacing = new Size(6, 5),
                Padding = new Padding(0, 6, 0, 0),
                Rows =
                {
                    new TableRow(new Label { Text = "id", Width = 66, VerticalAlignment = VerticalAlignment.Center }, new TableCell(idBox, true)),
                    new TableRow(new Label { Text = "IFC", VerticalAlignment = VerticalAlignment.Center }, new TableCell(ifcBox, true)),
                    new TableRow(new Label { Text = "메모", VerticalAlignment = VerticalAlignment.Center }, new TableCell(noteBox, true)),
                },
            },
        };

        var body = new TableLayout
        {
            Padding = 8,
            Spacing = new Size(0, 6),
            Rows =
            {
                new TableRow(rulesBox),
                new TableRow(list) { ScaleHeight = true },
                new TableRow(new TableLayout { Spacing = new Size(6, 0), Rows = { new TableRow(addButton, removeButton, null, resetButton) } }),
                new TableRow(detail),
                new TableRow(lines),
                new TableRow(fill),
                new TableRow(new TableLayout { Spacing = new Size(12, 0), Rows = { new TableRow(preview, new TableLayout { Spacing = new Size(0, 6), Rows = { new TableRow(excludeBox), new TableRow(backdropBox), null } }, null) } }),
                new TableRow(more),
                new TableRow(status),
            },
        };
        Content = new Scrollable { Content = body, Border = BorderType.None, ExpandContentWidth = true, ExpandContentHeight = true };
        Reload();
    }

    private RhinoDoc? Doc => RhinoDoc.FromRuntimeSerialNumber(docSerial);

    private static PenPreset Preset(RhinoDoc doc, Standard std) => std.FindPreset(JohoDoc.GetSettings(doc).Preset) ?? std.DefaultPreset;

    /// <summary>지금 고른 분류의 id.</summary>
    public string? SelectedId => selectedId;

    /// <summary>분류를 고른다(목록과 아래 내용이 함께 바뀐다).</summary>
    public void Select(string? classId)
    {
        selectedId = classId;
        Reload();
    }

    /// <summary>문서에서 다시 읽어 채운다. 고른 분류와 치고 있던 글은 유지한다.</summary>
    public void Reload()
    {
        var doc = Doc;
        if (doc is null) return;
        filling = true;
        try
        {
            var std = JohoDoc.GetStandard(doc);
            var preset = Preset(doc, std);
            var mode = JohoDoc.GetSettings(doc).Unclassified;
            var linked = JohoDoc.ModelLayers(doc).Select(JohoDoc.OwnClass).OfType<string>()
                .GroupBy(id => id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            if (std.FindClass(selectedId) is null) selectedId = std.Classes.FirstOrDefault()?.Id;
            var items = new List<GridItem>();
            foreach (var cls in std.Classes)
            {
                var look = ClassLook.Resolve(std, cls, preset, mode);
                var cut = look.Hidden ? "—" : look.Cut?.ShortName ?? "";
                var seen = look.Hidden ? "—" : look.SeenByRule ? "윤곽 규칙" : look.Seen?.ShortName ?? "";
                items.Add(new GridItem(ClassGlyph.Icon(look), cls.Name, cut, seen, linked.TryGetValue(cls.Id, out var n) ? n.ToString() : "") { Tag = cls.Id });
            }
            list.DataStore = items;
            var index = std.Classes.FindIndex(c => c.Id.Equals(selectedId, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) list.SelectedRow = index;

            for (var i = 0; i < rules.Length; i++)
            {
                rules[i].Picker.Fill(std, preset, rules[i].Get(std.Rules));
                ruleDots[i].Set(LineLook.Of(std, preset, rules[i].Get(std.Rules), mode));
                ruleDots[i].ToolTip = rules[i].Label;
            }
            resetButton.Enabled = JohoDoc.HasCustomStandard(doc);
        }
        finally { filling = false; }
        ShowDetail();
    }

    private void ShowDetail()
    {
        var doc = Doc;
        if (doc is null) return;
        filling = true;
        try
        {
            var std = JohoDoc.GetStandard(doc);
            var preset = Preset(doc, std);
            var cls = std.FindClass(selectedId);
            var linked = cls is null ? 0 : Linked(doc, cls.Id);
            foreach (Control control in new Control[] { nameBox, idBox, ifcBox, noteBox, fillPattern, excludeBox, backdropBox, removeButton })
                control.Enabled = cls is not null;
            if (!nameBox.HasFocus) nameBox.Text = cls?.Name ?? "";
            if (!idBox.HasFocus) idBox.Text = cls?.Id ?? "";
            if (!ifcBox.HasFocus) ifcBox.Text = cls?.Ifc ?? "";
            if (!noteBox.HasFocus) noteBox.Text = cls?.Note ?? "";
            // 레이어가 물려 있는 id는 바꾸지 않는다(연결이 끊어진다).
            idBox.ReadOnly = cls is null || linked > 0;

            var drawn = cls is { Exclude: false };
            cutPicker.Fill(std, preset, cls?.Cut);
            seenPicker.Fill(std, preset, cls?.Seen);
            cutPicker.Enabled = drawn;
            seenPicker.Enabled = drawn;

            patterns.Clear();
            patterns.AddRange(DrawingLayers.HatchPatternNames());
            if (cls?.Fill is { IsSolid: false } custom && !patterns.Contains(custom.Pattern, StringComparer.OrdinalIgnoreCase)) patterns.Add(custom.Pattern);
            fillPattern.Items.Clear();
            fillPattern.Items.Add(NoFill);
            fillPattern.Items.Add(SolidFill);
            foreach (var pattern in patterns) fillPattern.Items.Add("무늬 " + pattern);
            fillPattern.SelectedIndex = cls?.Fill is not { } f ? 0 : f.IsSolid ? 1 : 2 + patterns.FindIndex(p => p.Equals(f.Pattern, StringComparison.OrdinalIgnoreCase));
            fillPattern.Enabled = drawn;
            fillPicker.Fill(std, preset, cls?.Fill?.Layer ?? DefaultFillLayer(std));
            fillPicker.Enabled = drawn && cls?.Fill is not null;
            if (cls?.Fill is null) fillPicker.Swatch.Clear();

            excludeBox.Checked = cls?.Exclude ?? false;
            backdropBox.Checked = cls?.Backdrop ?? false;
            backdropBox.Enabled = drawn;
            preview.Set(std, cls is null ? null : ClassLook.Resolve(std, cls, preset));
            if (cls is not null) status.Text = linked > 0 ? $"이 분류에 연결된 레이어 {linked}개" : "연결된 레이어 없음";
            else status.Text = "";
        }
        finally { filling = false; }
    }

    private static string DefaultFillLayer(Standard std) =>
        std.Layers.FirstOrDefault(IsFillLayer)?.Name ?? std.Rules.Unclassified;

    private static int Linked(RhinoDoc doc, string classId) =>
        JohoDoc.ModelLayers(doc).Count(l => classId.Equals(JohoDoc.OwnClass(l), StringComparison.OrdinalIgnoreCase));

    // ---- 고치기: 사본을 고쳐서 맞으면 저장한다. 맞지 않으면 저장하지 않고 이유를 보여 준다.

    private bool Save(RhinoDoc doc, Standard std)
    {
        var problems = std.Validate();
        if (problems.Count > 0)
        {
            status.Text = "저장하지 않았습니다: " + string.Join(" / ", problems.Take(3));
            status.TextColor = Colors.Red;
            return false;
        }
        status.TextColor = SystemColors.DisabledText;
        try
        {
            JohoDoc.SetStandard(doc, std);
            return true;
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            status.Text = error.Message;
            status.TextColor = Colors.Red;
            return false;
        }
    }

    /// <summary>화면의 값을 고른 분류에 옮겨 저장한다.</summary>
    private void Store()
    {
        if (filling) return;
        var doc = Doc;
        if (doc is null || selectedId is null) return;
        var std = JohoDoc.GetStandard(doc).Clone();
        var cls = std.FindClass(selectedId);
        if (cls is null) return;

        var name = (nameBox.Text ?? "").Trim();
        if (name.Length > 0) cls.Name = name;
        cls.Ifc = (ifcBox.Text ?? "").Trim();
        cls.Note = (noteBox.Text ?? "").Trim();
        var id = (idBox.Text ?? "").Trim();
        if (!idBox.ReadOnly && id.Length > 0 && !id.Equals(cls.Id, StringComparison.Ordinal)) cls.Id = id;

        cls.Exclude = excludeBox.Checked == true;
        cls.Backdrop = backdropBox.Checked == true;
        // 그리지 않는 분류였다가 다시 그리게 되면 절단선이 있어야 한다.
        cls.Cut = cutPicker.Layer ?? cls.Cut ?? std.Rules.Unclassified;
        cls.Seen = seenPicker.Layer;
        var pattern = fillPattern.SelectedIndex;
        if (pattern <= 0) cls.Fill = null;
        else
        {
            var patternName = pattern == 1 ? "Solid" : patterns[pattern - 2];
            var keep = cls.Fill is not null && cls.Fill.Pattern.Equals(patternName, StringComparison.OrdinalIgnoreCase);
            cls.Fill = new FillDef
            {
                Layer = fillPicker.Layer ?? cls.Fill?.Layer ?? DefaultFillLayer(std),
                Pattern = patternName,
                Scale = keep ? cls.Fill!.Scale : 1.0,
                Rotation = keep ? cls.Fill!.Rotation : 0,
            };
        }
        if (std.ToJson() == JohoDoc.GetStandard(doc).ToJson()) return;
        if (Save(doc, std)) selectedId = cls.Id;
        // 저장하면 JohoDoc이 변경을 알리고, 패널이 한가할 때 탭들을 다시 채운다.
    }

    private void StoreRules()
    {
        if (filling) return;
        var doc = Doc;
        if (doc is null) return;
        var std = JohoDoc.GetStandard(doc).Clone();
        foreach (var rule in rules)
            if (rule.Picker.Layer is { } layer) rule.Set(std.Rules, layer);
        if (std.ToJson() == JohoDoc.GetStandard(doc).ToJson()) return;
        Save(doc, std);
    }

    /// <summary>새 분류를 만들어 고른다. 만든 분류의 id를 돌려준다.</summary>
    public string? Add()
    {
        var doc = Doc;
        if (doc is null) return null;
        var std = JohoDoc.GetStandard(doc).Clone();
        var number = 1;
        while (std.FindClass("custom-" + number) is not null) number++;
        var cls = new ClassDef { Id = "custom-" + number, Name = "새 분류 " + number, Cut = std.Rules.Unclassified };
        std.Classes.Add(cls);
        if (!Save(doc, std)) return null;
        selectedId = cls.Id;
        Reload();
        nameBox.Focus();
        nameBox.SelectAll();
        return cls.Id;
    }

    private void Remove()
    {
        var doc = Doc;
        if (doc is null || selectedId is null) return;
        var cls = JohoDoc.GetStandard(doc).FindClass(selectedId);
        if (cls is null) return;
        var linked = Linked(doc, cls.Id);
        if (linked > 0)
        {
            var answer = MessageBox.Show(this, $"'{cls.Name}'에 연결된 레이어 {linked}개는 미분류가 됩니다. 지울까요?", "JOHO", MessageBoxButtons.OKCancel, MessageBoxType.Question);
            if (answer != DialogResult.Ok) return;
        }
        Delete(cls.Id);
    }

    /// <summary>분류를 지운다(묻지 않는다).</summary>
    public bool Delete(string classId)
    {
        var doc = Doc;
        if (doc is null) return false;
        var std = JohoDoc.GetStandard(doc).Clone();
        var index = std.Classes.FindIndex(c => c.Id.Equals(classId, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;
        std.Classes.RemoveAt(index);
        if (!Save(doc, std)) return false;
        selectedId = std.Classes.Count == 0 ? null : std.Classes[Math.Min(index, std.Classes.Count - 1)].Id;
        Reload();
        return true;
    }

    private void Reset()
    {
        var doc = Doc;
        if (doc is null) return;
        var answer = MessageBox.Show(this, "이 파일에서 고친 분류·규칙·선두께표를 버리고 사내 표준으로 되돌립니다.", "JOHO", MessageBoxButtons.OKCancel, MessageBoxType.Question);
        if (answer != DialogResult.Ok) return;
        try
        {
            JohoDoc.SetStandard(doc, null);
            Reload();
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            MessageBox.Show(this, error.Message, "JOHO", MessageBoxType.Error);
        }
    }
}
