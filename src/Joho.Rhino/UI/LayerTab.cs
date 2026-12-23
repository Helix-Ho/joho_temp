using Eto.Drawing;
using Eto.Forms;
using Joho.Data;
using Joho.Services;
using Rhino;

namespace Joho.UI;

/// <summary>레이어 탭: Rhino 레이어를 도면 분류에 연결하고 메모를 단다.</summary>
internal sealed class LayerTab : Panel
{
    private readonly uint docSerial;
    private readonly TreeGridView grid = new() { AllowMultipleSelection = true, ShowHeader = true };
    private readonly Label summary = new() { Wrap = WrapMode.Word };
    private readonly DropDown classPicker = new();
    private readonly DropDown modePicker = new();
    private readonly Button linkButton = new() { Text = "연결" };
    private readonly Button unlinkButton = new() { Text = "해제" };
    private readonly Button classesButton = new() { Text = "분류 편집…" };
    private bool filling;

    private static readonly (UnclassifiedMode Mode, string Text)[] Modes =
    {
        (UnclassifiedMode.Thin, "가는 선으로 그리기"),
        (UnclassifiedMode.Exclude, "그리지 않기"),
        (UnclassifiedMode.Highlight, "강조색으로 그리기"),
    };

    public LayerTab(uint documentSerialNumber)
    {
        docSerial = documentSerialNumber;

        grid.Columns.Add(new GridColumn { HeaderText = "Rhino 레이어", DataCell = new TextBoxCell(0), Width = 170, Editable = false });
        grid.Columns.Add(new GridColumn { HeaderText = "도면 분류", DataCell = new TextBoxCell(1), Width = 110, Editable = false });
        grid.Columns.Add(new GridColumn { HeaderText = "메모", DataCell = new TextBoxCell(2), Width = 130, Editable = true });
        grid.Columns.Add(new GridColumn { HeaderText = "개체", DataCell = new TextBoxCell(3) { TextAlignment = TextAlignment.Right }, Width = 44, Editable = false });
        grid.CellEdited += OnCellEdited;
        grid.SelectionChanged += (_, _) => UpdateButtons();

        foreach (var (_, text) in Modes) modePicker.Items.Add(text);
        modePicker.SelectedIndexChanged += OnModeChanged;
        linkButton.Click += (_, _) => AssignSelected(SelectedClassId(), true);
        unlinkButton.Click += (_, _) => AssignSelected(null, true);
        classesButton.Click += (_, _) =>
        {
            if (Doc is not { } doc) return;
            // 저장하면 JohoDoc이 표준 변경을 알리고, 패널이 탭들을 다시 채운다.
            new ClassEditor(doc).ShowModal(this);
        };

        var assign = new TableLayout
        {
            Spacing = new Size(6, 0),
            Rows = { new TableRow(new TableCell(classPicker, true), linkButton, unlinkButton) },
        };
        var mode = new TableLayout
        {
            Spacing = new Size(6, 0),
            Rows = { new TableRow(new Label { Text = "미분류 레이어", VerticalAlignment = VerticalAlignment.Center }, new TableCell(modePicker, true), classesButton) },
        };
        Content = new TableLayout
        {
            Padding = 8,
            Spacing = new Size(0, 6),
            Rows =
            {
                new TableRow(summary),
                new TableRow(grid) { ScaleHeight = true },
                new TableRow(assign),
                new TableRow(mode),
            },
        };
        Reload();
    }

    private RhinoDoc? Doc => RhinoDoc.FromRuntimeSerialNumber(docSerial);

    /// <summary>문서에서 다시 읽어 채운다. 선택은 유지한다.</summary>
    public void Reload()
    {
        var doc = Doc;
        if (doc is null) return;
        filling = true;
        try
        {
            var std = JohoDoc.GetStandard(doc);
            var selectedIds = grid.SelectedItems.OfType<TreeGridItem>().Select(i => ((LayerService.Row)i.Tag).Id).ToHashSet();
            var collapsed = Flatten(grid.DataStore as TreeGridItemCollection).Where(i => !i.Expanded && i.Children.Count > 0)
                .Select(i => ((LayerService.Row)i.Tag).Id).ToHashSet();

            var pickedClass = SelectedClassId();
            classPicker.Items.Clear();
            foreach (var cls in std.Classes) classPicker.Items.Add(new ListItem { Text = cls.Name, Key = cls.Id });
            classPicker.SelectedKey = pickedClass ?? std.Classes.FirstOrDefault()?.Id;

            var rows = LayerService.Read(doc);
            var root = new TreeGridItemCollection();
            var stack = new List<TreeGridItem>();
            // 선택은 보이는 줄 번호로 되살린다(접힌 레이어 안의 줄은 번호가 없다).
            var selected = new List<int>();
            var visible = new List<bool>();
            var visibleRow = 0;
            foreach (var row in rows)
            {
                var item = new TreeGridItem(row.Name, ClassText(row), row.Note, row.Objects > 0 ? row.Objects.ToString() : "")
                {
                    Tag = row,
                    Expanded = !collapsed.Contains(row.Id),
                };
                if (stack.Count > row.Depth)
                {
                    stack.RemoveRange(row.Depth, stack.Count - row.Depth);
                    visible.RemoveRange(row.Depth, visible.Count - row.Depth);
                }
                var shown = stack.Count == 0 || (visible[^1] && stack[^1].Expanded);
                if (row.Depth == 0 || stack.Count == 0) root.Add(item);
                else stack[^1].Children.Add(item);
                stack.Add(item);
                visible.Add(shown);
                if (shown)
                {
                    if (selectedIds.Contains(row.Id)) selected.Add(visibleRow);
                    visibleRow++;
                }
            }
            grid.DataStore = root;
            try
            {
                foreach (var index in selected) grid.SelectRow(index);
            }
            catch (Exception error) when (error is NotSupportedException or NotImplementedException or InvalidOperationException or ArgumentException) { }

            var s = LayerService.Summarize(rows);
            summary.Text = s.Layers == 0
                ? "레이어가 없습니다."
                : $"레이어 {s.Layers}개 · 연결 {s.Linked}개 · 상속 {s.Inherited}개 · 미분류 {s.Unclassified}개(개체 {s.UnclassifiedObjects}개)"
                  + (JohoDoc.HasCustomStandard(doc) ? " · 이 파일의 표준 사용" : "");

            var settings = JohoDoc.GetSettings(doc);
            modePicker.SelectedIndex = Array.FindIndex(Modes, m => m.Mode == settings.Unclassified);
        }
        finally { filling = false; }
        UpdateButtons();
    }

    private static IEnumerable<TreeGridItem> Flatten(TreeGridItemCollection? items)
    {
        if (items is null) yield break;
        foreach (var item in items.OfType<TreeGridItem>())
        {
            yield return item;
            foreach (var child in Flatten(item.Children)) yield return child;
        }
    }

    private static string ClassText(LayerService.Row row)
    {
        if (row.ClassId is null) return "—";
        var name = row.ClassName ?? $"? {row.ClassId}";
        return row.Inherited ? "↳ " + name : name;
    }

    private string? SelectedClassId() => string.IsNullOrEmpty(classPicker.SelectedKey) ? null : classPicker.SelectedKey;

    private List<LayerService.Row> SelectedRows() =>
        grid.SelectedItems.OfType<TreeGridItem>().Select(i => (LayerService.Row)i.Tag).ToList();

    private void UpdateButtons()
    {
        var rows = SelectedRows();
        linkButton.Enabled = rows.Count > 0 && SelectedClassId() is not null;
        unlinkButton.Enabled = rows.Any(r => r.OwnClass is not null);
    }

    private void AssignSelected(string? classId, bool setClass)
    {
        var doc = Doc;
        if (doc is null) return;
        var layers = SelectedRows().Select(r => doc.Layers.FindId(r.Id)).Where(l => l is not null).ToList();
        if (layers.Count == 0) return;
        try { LayerService.Assign(doc, layers!, classId, setClass); }
        catch (ArgumentException error) { MessageBox.Show(this, error.Message, "JOHO", MessageBoxType.Warning); }
    }

    private void OnCellEdited(object? sender, GridViewCellEventArgs e)
    {
        if (filling || e.Item is not TreeGridItem item || e.Column != 2) return;
        var doc = Doc;
        var row = (LayerService.Row)item.Tag;
        var layer = doc?.Layers.FindId(row.Id);
        if (doc is null || layer is null) return;
        var note = item.GetValue(2) as string ?? "";
        if (note == row.Note) return;
        LayerService.Assign(doc, new[] { layer }, null, false, note);
    }

    private void OnModeChanged(object? sender, EventArgs e)
    {
        if (filling || modePicker.SelectedIndex < 0) return;
        var doc = Doc;
        if (doc is null) return;
        var settings = JohoDoc.GetSettings(doc);
        var mode = Modes[modePicker.SelectedIndex].Mode;
        if (settings.Unclassified == mode) return;
        settings.Unclassified = mode;
        JohoDoc.SetSettings(doc, settings);
    }
}
