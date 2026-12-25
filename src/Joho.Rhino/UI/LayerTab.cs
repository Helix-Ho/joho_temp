using Eto.Drawing;
using Eto.Forms;
using Joho.Data;
using Joho.Services;
using Rhino;

namespace Joho.UI;

/// <summary>
/// 레이어 탭: Rhino 레이어를 도면 분류에 연결하고 메모를 단다.
/// 줄마다 분류 드롭다운이 있고, 정렬(레이어 순서 · 분류 · 이름)은 보는 방법만 바꾼다. Rhino의 레이어 순서는 건드리지 않는다.
/// </summary>
internal sealed class LayerTab : Panel
{
    private const int NameColumn = 0;
    private const int IconColumn = 1;
    private const int ClassColumn = 2;
    private const int NoteColumn = 3;
    private const string NoClassKey = "";

    /// <summary>분류 정렬에서 분류마다 놓이는 구분 줄.</summary>
    private sealed record GroupTag(string? ClassId);

    private readonly uint docSerial;
    private readonly TreeGridView grid = new() { AllowMultipleSelection = true, ShowHeader = true };
    private readonly ComboBoxCell classCell = new(ClassColumn);
    private readonly Label summary = new() { Wrap = WrapMode.Word };
    private readonly SegmentedButton sortButtons = new() { SelectionMode = SegmentedSelectionMode.Single };
    private readonly Label pathLabel = new() { Wrap = WrapMode.None };
    private readonly Swatch cutSwatch = new(SwatchShape.Square);
    private readonly Label cutLabel = new();
    private readonly Swatch seenSwatch = new(SwatchShape.Circle);
    private readonly Label seenLabel = new();
    private readonly ClassPreview preview = new(compact: true);
    private readonly DropDown modePicker = new();
    private readonly HashSet<Guid> collapsedLayers = new();
    private readonly HashSet<string> collapsedClasses = new(StringComparer.OrdinalIgnoreCase);
    private LayerSort sort = MachineSettings.LayerSort;
    private LayerSort builtSort;
    private string classItemsKey = "";
    private bool filling;

    private static readonly (LayerSort Sort, string Text)[] Sorts =
    {
        (LayerSort.Tree, "레이어 순서"),
        (LayerSort.Class, "분류"),
        (LayerSort.Name, "이름"),
    };

    private const string ModeTip = "분류에 연결되지 않은 레이어의 개체를 도면에 어떻게 그릴지.\n가는선: 가는 중립선으로 그린다\n강조선: 한 가지 강조색으로 그려 눈에 띄게 한다\n무시: 그리지 않는다";

    private static readonly (UnclassifiedMode Mode, string Text)[] Modes =
    {
        (UnclassifiedMode.Thin, "가는선"),
        (UnclassifiedMode.Highlight, "강조선"),
        (UnclassifiedMode.Exclude, "무시"),
    };

    public LayerTab(uint documentSerialNumber)
    {
        docSerial = documentSerialNumber;
        builtSort = sort;

        grid.Columns.Add(new GridColumn { HeaderText = "Rhino 레이어", DataCell = new TextBoxCell(NameColumn), Width = 150, Editable = false });
        grid.Columns.Add(new GridColumn { HeaderText = "", DataCell = new ImageViewCell(IconColumn), Width = ClassGlyph.Width + ClassGlyph.InheritWidth + 10, Editable = false, Resizable = false });
        grid.Columns.Add(new GridColumn { HeaderText = "도면 분류", DataCell = classCell, Width = 118, Editable = true });
        grid.Columns.Add(new GridColumn { HeaderText = "메모", DataCell = new TextBoxCell(NoteColumn), Width = 110, Editable = true });
        grid.Columns.Add(new GridColumn { HeaderText = "개체", DataCell = new TextBoxCell(4) { TextAlignment = TextAlignment.Right }, Width = 44, Editable = false });
        grid.CellEdited += OnCellEdited;
        grid.SelectionChanged += (_, _) => UpdateInfo();

        foreach (var (_, text) in Sorts) sortButtons.Items.Add(new ButtonSegmentedItem { Text = text });
        sortButtons.SelectedIndex = Array.FindIndex(Sorts, s => s.Sort == sort);
        sortButtons.SelectedIndexChanged += (_, _) =>
        {
            if (filling || sortButtons.SelectedIndex < 0) return;
            SetSort(Sorts[sortButtons.SelectedIndex].Sort);
        };

        foreach (var (_, text) in Modes) modePicker.Items.Add(text);
        modePicker.ToolTip = ModeTip;
        modePicker.SelectedIndexChanged += OnModeChanged;

        var small = SystemFonts.Default(SystemFonts.Default().Size - 1);
        foreach (var label in new[] { pathLabel, cutLabel, seenLabel }) label.Font = small;
        var infoText = new TableLayout
        {
            Spacing = new Size(4, 2),
            Rows =
            {
                new TableRow(new TableCell(pathLabel, true)),
                new TableRow(new TableLayout { Spacing = new Size(4, 0), Rows = { new TableRow(cutSwatch, new TableCell(cutLabel, true)) } }),
                new TableRow(new TableLayout { Spacing = new Size(4, 0), Rows = { new TableRow(seenSwatch, new TableCell(seenLabel, true)) } }),
            },
        };
        var info = new TableLayout
        {
            Spacing = new Size(8, 0),
            Rows = { new TableRow(new TableCell(infoText, true), new TableCell(preview)) },
        };
        var sortRow = new TableLayout
        {
            Spacing = new Size(6, 0),
            Rows =
            {
                new TableRow(
                    new Label { Text = "정렬", VerticalAlignment = VerticalAlignment.Center }, sortButtons, null,
                    new Label { Text = "미분류", VerticalAlignment = VerticalAlignment.Center, ToolTip = ModeTip }, modePicker),
            },
        };
        Content = new TableLayout
        {
            Padding = 8,
            Spacing = new Size(0, 6),
            Rows =
            {
                new TableRow(summary),
                new TableRow(sortRow),
                new TableRow(grid) { ScaleHeight = true },
                new TableRow(info),
            },
        };
        Reload();
    }

    private RhinoDoc? Doc => RhinoDoc.FromRuntimeSerialNumber(docSerial);

    /// <summary>지금의 정렬 방식.</summary>
    public LayerSort Sort => sort;

    /// <summary>정렬 방식을 바꾼다(이 컴퓨터에 기억). Rhino의 레이어 순서는 그대로다.</summary>
    public void SetSort(LayerSort value)
    {
        if (sort == value) return;
        Harvest();
        sort = value;
        MachineSettings.LayerSort = value;
        Reload();
    }

    /// <summary>분류 정렬에서 그 분류의 묶음을 접거나 편다. classId가 null이면 미분류 묶음.</summary>
    public void SetCollapsed(string? classId, bool collapsed)
    {
        Harvest();
        if (collapsed) collapsedClasses.Add(classId ?? NoClassKey);
        else collapsedClasses.Remove(classId ?? NoClassKey);
        Reload(harvest: false);
    }

    // 사용자가 접고 편 상태를 표에서 읽어 둔다.
    private void Harvest()
    {
        foreach (var item in Flatten(grid.DataStore as TreeGridItemCollection))
        {
            if (item.Children.Count == 0) continue;
            switch (item.Tag)
            {
                case LayerService.Row row when builtSort == LayerSort.Tree:
                    if (item.Expanded) collapsedLayers.Remove(row.Id); else collapsedLayers.Add(row.Id);
                    break;
                case GroupTag group:
                    if (item.Expanded) collapsedClasses.Remove(group.ClassId ?? NoClassKey); else collapsedClasses.Add(group.ClassId ?? NoClassKey);
                    break;
            }
        }
    }

    /// <summary>문서에서 다시 읽어 채운다. 선택과 접힘은 유지한다.</summary>
    public void Reload() => Reload(harvest: true);

    private void Reload(bool harvest)
    {
        var doc = Doc;
        if (doc is null) return;
        filling = true;
        try
        {
            var std = JohoDoc.GetStandard(doc);
            var settings = JohoDoc.GetSettings(doc);
            var preset = std.FindPreset(settings.Preset) ?? std.DefaultPreset;
            var selectedIds = SelectedRows().Select(r => r.Id).ToHashSet();
            if (harvest) Harvest();

            var rows = LayerService.Read(doc);
            FillClassItems(std, rows);

            var looks = new Dictionary<string, ClassLook>(StringComparer.OrdinalIgnoreCase);
            ClassLook Look(string? classId)
            {
                var key = classId ?? NoClassKey;
                if (!looks.TryGetValue(key, out var look))
                    looks[key] = look = ClassLook.Resolve(std, std.FindClass(classId), preset, settings.Unclassified);
                return look;
            }
            TreeGridItem LayerItem(LayerService.Row row) =>
                new(row.Name, ClassGlyph.Icon(Look(row.ClassName is null ? null : row.ClassId), row.Inherited && row.ClassName is not null),
                    row.ClassId ?? NoClassKey, row.Note, row.Objects > 0 ? row.Objects.ToString() : "")
                { Tag = row };

            var root = new TreeGridItemCollection();
            switch (sort)
            {
                case LayerSort.Tree:
                    var stack = new List<TreeGridItem>();
                    foreach (var row in rows)
                    {
                        var item = LayerItem(row);
                        item.Expanded = !collapsedLayers.Contains(row.Id);
                        if (stack.Count > row.Depth) stack.RemoveRange(row.Depth, stack.Count - row.Depth);
                        if (row.Depth == 0 || stack.Count == 0) root.Add(item);
                        else stack[^1].Children.Add(item);
                        stack.Add(item);
                    }
                    break;
                case LayerSort.Class:
                    var groups = LayerOrder.ByClass(rows, r => r.ClassName is null ? null : r.ClassId, std.Classes.Select(c => c.Id).ToList());
                    foreach (var (classId, members) in groups)
                    {
                        var name = classId is null ? "미분류" : std.FindClass(classId)!.Name;
                        var header = new TreeGridItem($"{name}  ·  {members.Count}", ClassGlyph.Icon(Look(classId)), classId ?? NoClassKey, "", "")
                        {
                            Tag = new GroupTag(classId),
                            Expanded = !collapsedClasses.Contains(classId ?? NoClassKey),
                        };
                        foreach (var row in members) header.Children.Add(LayerItem(row));
                        root.Add(header);
                    }
                    break;
                default:
                    foreach (var row in LayerOrder.ByName(rows, r => r.Name)) root.Add(LayerItem(row));
                    break;
            }
            builtSort = sort;
            grid.DataStore = root;

            // 선택은 보이는 줄 번호로 되살린다(접힌 줄 안의 줄은 번호가 없다).
            var visibleRow = 0;
            var selected = new List<int>();
            void Walk(IEnumerable<TreeGridItem> items)
            {
                foreach (var item in items)
                {
                    if (item.Tag is LayerService.Row row && selectedIds.Contains(row.Id)) selected.Add(visibleRow);
                    visibleRow++;
                    if (item.Expanded) Walk(item.Children.OfType<TreeGridItem>());
                }
            }
            Walk(root.OfType<TreeGridItem>());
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

            modePicker.SelectedIndex = Array.FindIndex(Modes, m => m.Mode == settings.Unclassified);
            sortButtons.SelectedIndex = Array.FindIndex(Sorts, x => x.Sort == sort);
        }
        finally { filling = false; }
        UpdateInfo();
    }

    // 드롭다운의 항목: 해제 + 표준의 분류. 표준에 없는 분류에 물린 레이어가 있으면 그 id도 보이게 넣는다.
    private void FillClassItems(Standard std, IEnumerable<LayerService.Row> rows)
    {
        var unknown = rows.Where(r => r.UnknownClass && r.ClassId is not null).Select(r => r.ClassId!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var key = string.Join("\n", std.Classes.Select(c => c.Id + "\t" + c.Name).Concat(unknown));
        if (key == classItemsKey) return;
        classItemsKey = key;
        var items = new ListItemCollection { new ListItem { Key = NoClassKey, Text = "— 해제" } };
        foreach (var cls in std.Classes) items.Add(new ListItem { Key = cls.Id, Text = cls.Name });
        foreach (var id in unknown) items.Add(new ListItem { Key = id, Text = "? " + id });
        classCell.DataStore = items;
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

    private List<LayerService.Row> SelectedRows() =>
        grid.SelectedItems.OfType<TreeGridItem>().Select(i => i.Tag).OfType<LayerService.Row>().ToList();

    // ---- 정보란

    private void UpdateInfo()
    {
        var doc = Doc;
        var items = grid.SelectedItems.OfType<TreeGridItem>().ToList();
        if (doc is null || items.Count != 1)
        {
            var count = items.Count(i => i.Tag is LayerService.Row);
            ShowInfo(count > 1 ? $"레이어 {count}개 선택 — 한 줄의 분류를 바꾸면 모두에 적용됩니다." : "레이어를 고르면 여기에 위계와 선이 보입니다.", null, null);
            return;
        }
        var std = JohoDoc.GetStandard(doc);
        var settings = JohoDoc.GetSettings(doc);
        var preset = std.FindPreset(settings.Preset) ?? std.DefaultPreset;
        switch (items[0].Tag)
        {
            case LayerService.Row row:
                var cls = std.FindClass(row.ClassId);
                var where = row.Path.Replace("::", " › ");
                var link = cls is null ? "미분류" : row.Inherited ? cls.Name + " (위 레이어를 따름)" : cls.Name;
                ShowInfo($"{where}  —  {link}", std, ClassLook.Resolve(std, cls, preset, settings.Unclassified));
                break;
            case GroupTag group:
                var groupClass = std.FindClass(group.ClassId);
                ShowInfo(groupClass is null ? "미분류 — 분류가 연결되지 않은 레이어" : $"분류: {groupClass.Name}" + (groupClass.Note.Length > 0 ? "  —  " + groupClass.Note : ""),
                    std, ClassLook.Resolve(std, groupClass, preset, settings.Unclassified));
                break;
            default:
                ShowInfo("", null, null);
                break;
        }
    }

    private void ShowInfo(string path, Standard? std, ClassLook? look)
    {
        pathLabel.Text = path;
        pathLabel.ToolTip = path;
        if (look is null)
        {
            cutSwatch.Clear();
            seenSwatch.Clear();
        }
        else
        {
            cutSwatch.Set(look.Hidden ? null : look.Cut);
            seenSwatch.Set(look.Hidden ? null : look.Seen, !look.Hidden && look.SeenByRule);
        }
        cutLabel.Text = look is null ? "" : InfoText.Cut(look);
        seenLabel.Text = look is null ? "" : InfoText.Seen(look);
        preview.Set(std, look);
    }

    // ---- 고치기

    private void OnCellEdited(object? sender, GridViewCellEventArgs e)
    {
        if (filling || e.Item is not TreeGridItem item) return;
        var doc = Doc;
        if (doc is null) return;
        if (item.Tag is GroupTag group)
        {
            // 구분 줄의 분류를 바꾸면 그 묶음을 통째로 옮긴다. 여러 레이어가 바뀌므로 먼저 묻는다.
            var to = e.Column == ClassColumn ? item.GetValue(ClassColumn) as string ?? NoClassKey : group.ClassId ?? NoClassKey;
            var target = to.Length == 0 ? null : to;
            var members = GroupMembers(doc, group.ClassId);
            var std = JohoDoc.GetStandard(doc);
            if (members.Count > 0 && !string.Equals(target, group.ClassId, StringComparison.OrdinalIgnoreCase))
            {
                var from = group.ClassId is null ? "미분류" : std.FindClass(group.ClassId)?.Name ?? group.ClassId;
                var text = target is null
                    ? $"'{from}'에 연결된 레이어 {members.Count}개의 연결을 지울까요?"
                    : $"'{from}'의 레이어 {members.Count}개를 '{std.FindClass(target)?.Name ?? target}'(으)로 옮길까요?";
                if (MessageBox.Show(this, text, "JOHO", MessageBoxButtons.OKCancel, MessageBoxType.Question) == DialogResult.Ok)
                {
                    MoveGroup(group.ClassId, target);
                    return;
                }
            }
            JohoDoc.RaiseChanged(doc, JohoChange.Links);
            return;
        }
        if (item.Tag is not LayerService.Row row) return;
        if (e.Column == NoteColumn)
        {
            var layer = doc.Layers.FindId(row.Id);
            var note = item.GetValue(NoteColumn) as string ?? "";
            if (layer is null || note == row.Note) return;
            LayerService.Assign(doc, new[] { layer }, null, false, note);
            return;
        }
        if (e.Column != ClassColumn) return;
        var key = item.GetValue(ClassColumn) as string ?? NoClassKey;
        Assign(doc, row, key.Length == 0 ? null : key);
    }

    /// <summary>
    /// 한 줄의 분류를 바꾼다. 그 줄이 여러 줄 선택에 들어 있으면 선택한 줄 전부에 적용한다.
    /// classId가 null이면 연결을 지운다(위 레이어에 분류가 있으면 그것을 따르게 된다).
    /// </summary>
    private void Assign(RhinoDoc doc, LayerService.Row row, string? classId)
    {
        var selected = SelectedRows();
        var targets = selected.Count > 1 && selected.Any(r => r.Id == row.Id) ? selected : new List<LayerService.Row> { row };
        var layers = targets.Select(r => doc.Layers.FindId(r.Id)).Where(l => l is not null).ToList();
        try
        {
            if (layers.Count > 0) LayerService.Assign(doc, layers!, classId, true);
        }
        catch (ArgumentException error)
        {
            MessageBox.Show(this, error.Message, "JOHO", MessageBoxType.Warning);
            JohoDoc.RaiseChanged(doc, JohoChange.Links);
        }
    }

    // 묶음을 옮길 때 바뀌는 레이어: 그 분류에 직접 연결된 것(상속받은 것은 위 레이어를 따라온다). 미분류 묶음은 전부.
    private static List<LayerService.Row> GroupMembers(RhinoDoc doc, string? classId) =>
        LayerService.Read(doc).Where(r => classId is null
            ? r.ClassName is null
            : r.ClassName is not null && string.Equals(r.OwnClass, classId, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>분류 묶음 하나를 다른 분류로 옮긴다(실행 취소 한 단위). 바뀐 레이어 수를 돌려준다.</summary>
    public int MoveGroup(string? fromClass, string? toClass)
    {
        var doc = Doc;
        if (doc is null) return 0;
        var layers = GroupMembers(doc, fromClass).Select(r => doc.Layers.FindId(r.Id)).Where(l => l is not null).ToList();
        return layers.Count == 0 ? 0 : LayerService.Assign(doc, layers!, toClass, true);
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

/// <summary>분류가 쓰는 선을 한 줄 글로.</summary>
internal static class InfoText
{
    public static string Cut(ClassLook look) =>
        look.Hidden ? "도면에 그리지 않음" : look.Cut is null ? "" : $"절단선  {look.Cut.ShortName} · {look.Cut.PenText}";

    public static string Seen(ClassLook look)
    {
        if (look.Hidden || look.Seen is null) return "";
        return look.SeenByRule
            ? $"보이는 선  윤곽 규칙 · 색 {look.SceneOutline?.Aci}/{look.Seen.Aci}/{look.InnerEdge?.Aci}"
            : $"보이는 선  {look.Seen.ShortName} · {look.Seen.PenText}";
    }
}
