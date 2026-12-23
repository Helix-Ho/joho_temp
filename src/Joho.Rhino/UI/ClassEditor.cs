using Eto.Drawing;
using Eto.Forms;
using Joho.Data;
using Rhino;

namespace Joho.UI;

/// <summary>
/// 도면 분류 편집 창. 고친 내용은 이 3dm 파일에만 저장된다(내장 표준은 그대로).
/// MCP의 joho_standard_update와 같은 일을 한다.
/// </summary>
internal sealed class ClassEditor : Dialog<bool>
{
    private const string Auto = "(자동: 윤곽 규칙)";
    private const string NoFill = "(채우지 않음)";

    private readonly RhinoDoc doc;
    private readonly Standard standard;
    private readonly ListBox list = new() { Width = 150, Height = 330 };
    private readonly TextBox idBox = new();
    private readonly TextBox nameBox = new();
    private readonly TextBox noteBox = new();
    private readonly TextBox ifcBox = new();
    private readonly DropDown cutPicker = new();
    private readonly DropDown seenPicker = new();
    private readonly DropDown fillPicker = new();
    private readonly CheckBox excludeBox = new() { Text = "도면에 그리지 않음" };
    private readonly CheckBox backdropBox = new() { Text = "배경(지형·주변 건물)" };
    private readonly Label status = new() { Wrap = WrapMode.Word, TextColor = Colors.Gray };
    private readonly List<FillDef> fills = new();
    private readonly HashSet<ClassDef> added = new();
    private ClassDef? current;
    private bool filling;

    public ClassEditor(RhinoDoc document)
    {
        doc = document;
        standard = JohoDoc.GetStandard(doc).Clone();
        Title = "도면 분류 편집";
        Padding = 12;
        Resizable = false;

        var layers = standard.Layers.Select(l => l.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var name in layers) cutPicker.Items.Add(name);
        seenPicker.Items.Add(Auto);
        foreach (var name in layers) seenPicker.Items.Add(name);
        // 채움은 표준에 이미 있는 조합 가운데서 고른다(새 무늬는 만들지 않는다).
        fillPicker.Items.Add(NoFill);
        foreach (var fill in Standard.LoadBuiltIn().Classes.Concat(standard.Classes).Select(c => c.Fill).OfType<FillDef>())
        {
            if (fills.Any(f => Same(f, fill))) continue;
            fills.Add(fill);
            fillPicker.Items.Add(FillText(fill));
        }

        list.SelectedIndexChanged += (_, _) => { if (!filling) Show(list.SelectedIndex); };
        foreach (var box in new[] { idBox, nameBox, noteBox, ifcBox }) box.TextChanged += (_, _) => Store();
        foreach (var picker in new[] { cutPicker, seenPicker, fillPicker }) picker.SelectedIndexChanged += (_, _) => Store();
        excludeBox.CheckedChanged += (_, _) => Store();
        backdropBox.CheckedChanged += (_, _) => Store();

        var addButton = new Button { Text = "추가" };
        addButton.Click += (_, _) => Add();
        var removeButton = new Button { Text = "삭제" };
        removeButton.Click += (_, _) => Remove();
        var resetButton = new Button { Text = "표준으로 되돌리기" };
        resetButton.Click += (_, _) => Reset();
        var cancel = new Button { Text = "취소" };
        cancel.Click += (_, _) => Close(false);
        var save = new Button { Text = "저장" };
        save.Click += (_, _) => Save();
        AbortButton = cancel;
        DefaultButton = save;

        Control Row(string label, Control control) => new TableLayout
        {
            Spacing = new Size(8, 0),
            Rows = { new TableRow(new Label { Text = label, Width = 86, VerticalAlignment = VerticalAlignment.Center }, new TableCell(control, true)) },
        };
        var detail = new TableLayout
        {
            Spacing = new Size(0, 6),
            Width = 360,
            Rows =
            {
                Row("이름", nameBox),
                Row("id", idBox),
                Row("메모", noteBox),
                Row("IFC", ifcBox),
                Row("절단선", cutPicker),
                Row("보이는 선", seenPicker),
                Row("절단면 채움", fillPicker),
                Row("", excludeBox),
                Row("", backdropBox),
                new TableRow(status),
                null,
            },
        };
        Content = new TableLayout
        {
            Spacing = new Size(0, 10),
            Rows =
            {
                new TableRow(new TableLayout
                {
                    Spacing = new Size(12, 0),
                    Rows =
                    {
                        new TableRow(
                            new TableLayout { Spacing = new Size(6, 6), Rows = { new TableRow(list) { ScaleHeight = true }, new TableRow(new TableLayout { Spacing = new Size(6, 0), Rows = { new TableRow(addButton, removeButton, null) } }) } },
                            new TableCell(detail, true)),
                    },
                }),
                new TableRow(new TableLayout { Spacing = new Size(6, 0), Rows = { new TableRow(resetButton, null, cancel, save) } }),
            },
        };
        Fill(0);
    }

    private static bool Same(FillDef a, FillDef b) =>
        a.Layer.Equals(b.Layer, StringComparison.OrdinalIgnoreCase) && a.Pattern.Equals(b.Pattern, StringComparison.OrdinalIgnoreCase)
        && Math.Abs(a.Scale - b.Scale) < 1e-9 && Math.Abs(a.Rotation - b.Rotation) < 1e-9;

    private static string FillText(FillDef fill) => (fill.IsSolid ? "채움" : "무늬 " + fill.Pattern) + " · " + fill.Layer;

    private void Fill(int select)
    {
        filling = true;
        list.Items.Clear();
        foreach (var cls in standard.Classes) list.Items.Add(cls.Name);
        filling = false;
        if (standard.Classes.Count == 0) { Show(-1); return; }
        list.SelectedIndex = Math.Clamp(select, 0, standard.Classes.Count - 1);
        Show(list.SelectedIndex);
    }

    private void Show(int index)
    {
        current = index >= 0 && index < standard.Classes.Count ? standard.Classes[index] : null;
        filling = true;
        try
        {
            var cls = current;
            foreach (Control control in new Control[] { idBox, nameBox, noteBox, ifcBox, cutPicker, seenPicker, fillPicker, excludeBox, backdropBox })
                control.Enabled = cls is not null;
            idBox.Text = cls?.Id ?? "";
            // 이미 레이어가 물려 있을 수 있는 id는 바꾸지 않는다. 새로 추가한 것만 고칠 수 있다.
            idBox.ReadOnly = cls is null || !added.Contains(cls);
            nameBox.Text = cls?.Name ?? "";
            noteBox.Text = cls?.Note ?? "";
            ifcBox.Text = cls?.Ifc ?? "";
            cutPicker.SelectedIndex = cls?.Cut is { } cut ? IndexOf(cutPicker, cut) : -1;
            seenPicker.SelectedIndex = cls?.Seen is { } seen ? Math.Max(IndexOf(seenPicker, seen), 0) : 0;
            fillPicker.SelectedIndex = cls?.Fill is { } fill ? fills.FindIndex(f => Same(f, fill)) + 1 : 0;
            excludeBox.Checked = cls?.Exclude ?? false;
            backdropBox.Checked = cls?.Backdrop ?? false;
            status.Text = cls is null ? "" : LinkedText(cls);
        }
        finally { filling = false; }
    }

    private static int IndexOf(DropDown picker, string text)
    {
        for (var i = 0; i < picker.Items.Count; i++)
            if (string.Equals(picker.Items[i].Text, text, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private int Linked(ClassDef cls) =>
        JohoDoc.ModelLayers(doc).Count(l => cls.Id.Equals(JohoDoc.OwnClass(l), StringComparison.OrdinalIgnoreCase));

    private string LinkedText(ClassDef cls) => Linked(cls) is var n and > 0 ? $"이 분류에 연결된 레이어 {n}개" : "연결된 레이어 없음";

    // 화면의 값을 지금 고른 분류에 옮긴다.
    private void Store()
    {
        if (filling || current is null) return;
        var cls = current;
        if (added.Contains(cls)) cls.Id = (idBox.Text ?? "").Trim();
        cls.Name = (nameBox.Text ?? "").Trim();
        cls.Note = (noteBox.Text ?? "").Trim();
        cls.Ifc = (ifcBox.Text ?? "").Trim();
        cls.Cut = cutPicker.SelectedIndex >= 0 ? cutPicker.Items[cutPicker.SelectedIndex].Text : null;
        cls.Seen = seenPicker.SelectedIndex > 0 ? seenPicker.Items[seenPicker.SelectedIndex].Text : null;
        cls.Fill = fillPicker.SelectedIndex > 0 ? Copy(fills[fillPicker.SelectedIndex - 1]) : null;
        cls.Exclude = excludeBox.Checked == true;
        cls.Backdrop = backdropBox.Checked == true;
        var index = standard.Classes.IndexOf(cls);
        if (index >= 0 && index < list.Items.Count && list.Items[index].Text != cls.Name)
        {
            filling = true;
            list.Items[index].Text = cls.Name;
            list.Invalidate();
            filling = false;
        }
    }

    private static FillDef Copy(FillDef f) => new() { Layer = f.Layer, Pattern = f.Pattern, Scale = f.Scale, Rotation = f.Rotation };

    private void Add()
    {
        var number = 1;
        while (standard.FindClass("custom-" + number) is not null) number++;
        var cls = new ClassDef { Id = "custom-" + number, Name = "새 분류 " + number, Cut = standard.Rules.Unclassified };
        added.Add(cls);
        standard.Classes.Add(cls);
        Fill(standard.Classes.Count - 1);
        nameBox.Focus();
    }

    private void Remove()
    {
        if (current is null) return;
        var linked = Linked(current);
        if (linked > 0)
        {
            var answer = MessageBox.Show(this, $"'{current.Name}'에 연결된 레이어 {linked}개는 미분류가 됩니다. 지울까요?", "JOHO", MessageBoxButtons.OKCancel, MessageBoxType.Question);
            if (answer != DialogResult.Ok) return;
        }
        var index = standard.Classes.IndexOf(current);
        standard.Classes.Remove(current);
        Fill(index);
    }

    private void Reset()
    {
        var answer = MessageBox.Show(this, "이 파일에서 고친 분류·레이어 표를 버리고 사내 표준으로 되돌립니다.", "JOHO", MessageBoxButtons.OKCancel, MessageBoxType.Question);
        if (answer != DialogResult.Ok) return;
        try
        {
            JohoDoc.SetStandard(doc, null);
            Close(true);
        }
        catch (Exception error) { MessageBox.Show(this, error.Message, "JOHO", MessageBoxType.Error); }
    }

    private void Save()
    {
        Store();
        var problems = standard.Validate();
        if (problems.Count > 0)
        {
            MessageBox.Show(this, "저장할 수 없습니다.\n\n" + string.Join("\n", problems.Take(6)), "JOHO", MessageBoxType.Warning);
            return;
        }
        try
        {
            JohoDoc.SetStandard(doc, standard);
            Close(true);
        }
        catch (Exception error) { MessageBox.Show(this, error.Message, "JOHO", MessageBoxType.Error); }
    }
}
