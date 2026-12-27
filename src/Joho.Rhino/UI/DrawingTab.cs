using Eto.Drawing;
using Eto.Forms;
using Joho.Data;
using Joho.Drawing;
using Joho.Services;
using Rhino;

namespace Joho.UI;

/// <summary>도면 탭: JohoSection 목록, 미리보기, 도면 만들기, 표제란.</summary>
internal sealed class DrawingTab : Panel
{
    private sealed class Row
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        public string Scale { get; init; } = "";
        public string State { get; init; } = "";
    }

    private static readonly Dictionary<uint, string> PendingSelect = new();

    /// <summary>다음에 목록을 다시 그릴 때 이 단면을 고른다(명령으로 새로 만든 직후).</summary>
    public static void RequestSelect(uint docSerial, string sectionId) => PendingSelect[docSerial] = sectionId;

    private readonly uint docSerial;
    private readonly GridView grid = new() { ShowHeader = true, AllowMultipleSelection = false, Height = 130 };
    private readonly Button newButton = new() { Text = "새 단면…" };
    private readonly Button blankButton = new() { Text = "빈 도면", ToolTip = "단면 없는 도면: 도곽과 표제란만 있는 장을 만듭니다. 건축개요·면적표·도면 목록 같은 표나 범례, 주기를 놓습니다(JohoSection의 Blank 옵션과 같습니다)." };
    private readonly Button deleteButton = new() { Text = "삭제" };
    private readonly TextBox nameBox = new();
    private readonly ComboBox scaleBox = new();
    private readonly NumericStepper depthBox = new() { MinValue = 1, MaxValue = 1e7, Increment = 100, DecimalPlaces = 0 };
    private readonly CheckBox oppositeBox = new() { Text = "반대편도 그리기" };
    private readonly CheckBox outlineBox = new() { Text = "외곽선 그리기", ToolTip = "배경(지형·주변)이 아닌 것을 모두 합친 덩어리의 바깥선을 외곽선 레이어로 그립니다. 입면도와 배치도에 켭니다." };
    private readonly CheckBox stairFillBox = new() { Text = "계단 채움", ToolTip = "잘린 계단을 구조체처럼(굵은 절단선과 채움, 슬래브와 한 덩어리) 그립니다. 계단을 자르는 단면도에 켭니다. 계단 레이어를 '계단' 분류에 연결해 두어야 합니다." };
    private readonly NumericStepper oppositeDepthBox = new() { MinValue = 0, MaxValue = 1e7, Increment = 100, DecimalPlaces = 0 };
    private readonly NumericStepper offsetXBox = new() { MinValue = -500, MaxValue = 500, Increment = 5, DecimalPlaces = 1, ToolTip = "종이에서 도면을 오른쪽(+)·왼쪽(−)으로 옮기는 거리(mm). 0이면 가운데." };
    private readonly NumericStepper offsetYBox = new() { MinValue = -500, MaxValue = 500, Increment = 5, DecimalPlaces = 1, ToolTip = "종이에서 도면을 위(+)·아래(−)로 옮기는 거리(mm). 0이면 가운데." };
    private readonly Button flipButton = new() { Text = "보는 방향 뒤집기" };
    private readonly CheckBox previewBox = new() { Text = "3D 미리보기 (현재 뷰)" };
    private readonly Button updateButton = new() { Text = "도면 만들기" };
    private readonly Button zoomButton = new() { Text = "도면 보기" };
    private readonly Label info = new() { Wrap = WrapMode.Word };
    private readonly Label result = new() { Wrap = WrapMode.Word };
    private readonly TextBox numberBox = new();
    private readonly TextBox fileNumberBox = new();
    private readonly TextBox dateBox = new() { PlaceholderText = "비우면 자동" };
    private readonly TextArea revisionBox = new() { Height = 62, Wrap = false, AcceptsReturn = true, AcceptsTab = false, ToolTip = "표제란의 REVISION. 한 줄에 하나: 번호 | 내용 | 날짜 | 승인 (예: 1 | 창호 변경 | 26.11.30 | HJ). 오래된 것부터 적습니다. 맨 위 칸부터 채워집니다. 날짜가 없는 줄은 날짜 칸에 빈 칸 표시(대각선)가 남습니다." };
    private readonly TextBox project1Box = new();
    private readonly TextBox project2Box = new();
    private readonly TextBox project3Box = new();
    private readonly TextArea contactBox = new() { Height = 78, Wrap = false, AcceptsReturn = true, AcceptsTab = false };
    private readonly Button contactResetButton = new() { Text = "기본값으로" };
    private readonly CheckBox autoBox = new() { Text = "모델이 바뀌면 자동으로 갱신" };
    private readonly CheckBox additionsBox = new() { Text = "덧그린 것 보이기" };
    private readonly Button updateAllButton = new() { Text = "모든 도면 갱신" };
    private readonly Control detail;
    private bool filling;
    private string? selectedId;

    public DrawingTab(uint documentSerialNumber)
    {
        docSerial = documentSerialNumber;

        grid.Columns.Add(new GridColumn { HeaderText = "도면", DataCell = new TextBoxCell { Binding = Binding.Property<Row, string>(r => r.Name) }, Width = 170 });
        grid.Columns.Add(new GridColumn { HeaderText = "축척", DataCell = new TextBoxCell { Binding = Binding.Property<Row, string>(r => r.Scale) }, Width = 60 });
        grid.Columns.Add(new GridColumn { HeaderText = "상태", DataCell = new TextBoxCell { Binding = Binding.Property<Row, string>(r => r.State) }, Width = 120 });
        grid.SelectionChanged += (_, _) =>
        {
            if (filling) return;
            selectedId = (grid.SelectedItem as Row)?.Id;
            SelectInRhino();
            FillDetail();
        };

        foreach (var scale in PaperFit.CommonScales) scaleBox.Items.Add(PaperFit.ScaleText(scale));

        newButton.Click += (_, _) => RhinoApp.RunScript("_JohoSection", false);
        blankButton.Click += (_, _) =>
        {
            if (Doc is not { } doc) return;
            Guard(() =>
            {
                var frame = SectionService.CreateBlank(doc, new SectionData());
                selectedId = frame.Data.Id;
                DrawingService.ZoomToSheet(doc, frame);
                Reload(JohoChange.Sections);
            });
        };
        deleteButton.Click += (_, _) => WithSelected((doc, frame) =>
        {
            var (belongs, _) = SectionStore.Belongings(doc, frame);
            var parts = new List<string>();
            if (belongs.Sets.Count > 0) parts.Add($"주기 묶음 {belongs.Sets.Count}개(개체 {belongs.Sets.Values.Sum()}개)");
            if (belongs.Drawn > 0) parts.Add($"도곽 안에 덧그린 것 {belongs.Drawn}개");
            var notes = parts.Count == 0 ? "" : $" 이 도면의 {string.Join("와 ", parts)}도 함께 지웁니다.";
            var answer = MessageBox.Show(this, $"'{frame.Data.Name}' {(frame.Blank ? "빈 도면을" : "단면과 그 도면을")} 지웁니다.{notes} 실행 취소로 되돌릴 수 있습니다.", "JOHO", MessageBoxButtons.OKCancel, MessageBoxType.Question);
            if (answer == DialogResult.Ok) SectionStore.Delete(doc, frame, deleteDrawing: true);
        });
        flipButton.Click += (_, _) => WithSelected((doc, frame) => SectionStore.Flip(doc, frame));
        updateButton.Click += (_, _) => WithSelected((doc, frame) =>
        {
            DrawingService.Update(doc, frame);
            DrawingService.ZoomToSheet(doc, SectionStore.Find(doc, frame.Data.Id));
        });
        zoomButton.Click += (_, _) => WithSelected((doc, frame) => DrawingService.ZoomToSheet(doc, frame));
        updateAllButton.Click += (_, _) =>
        {
            if (Doc is not { } doc) return;
            Guard(() =>
            {
                DrawingService.UpdateExisting(doc);
                JohoDoc.RaiseChanged(doc, JohoChange.Drawings);
            });
        };

        previewBox.CheckedChanged += (_, _) =>
        {
            if (filling) return;
            WithSelected((doc, frame) =>
            {
                if (previewBox.Checked == true)
                {
                    var view = doc.Views.ActiveView;
                    if (view is null || view is Rhino.Display.RhinoPageView) throw new InvalidOperationException("레이아웃이 아닌 모델 뷰를 먼저 고르세요.");
                    SectionStore.SetPreview(doc, frame, view.ActiveViewport);
                }
                else SectionStore.SetPreview(doc, null, null);
            });
        };
        oppositeBox.CheckedChanged += (_, _) =>
        {
            if (filling) return;
            WithSelected((doc, frame) => SectionStore.SetData(doc, frame, d => d.Opposite = oppositeBox.Checked == true));
        };
        outlineBox.CheckedChanged += (_, _) =>
        {
            if (filling) return;
            WithSelected((doc, frame) => SectionStore.SetData(doc, frame, d => d.Outline = outlineBox.Checked == true));
        };
        stairFillBox.CheckedChanged += (_, _) =>
        {
            if (filling) return;
            WithSelected((doc, frame) => SectionStore.SetData(doc, frame, d => d.StairFill = stairFillBox.Checked == true));
        };
        Commit(nameBox, () => WithSelected((doc, frame) =>
        {
            var name = (nameBox.Text ?? "").Trim();
            if (name.Length > 0 && name != frame.Data.Name) SectionStore.SetData(doc, frame, d => d.Name = name);
        }));
        Commit(scaleBox, ApplyScale);
        scaleBox.SelectedIndexChanged += (_, _) => { if (!filling && scaleBox.SelectedIndex >= 0) ApplyScale(); };
        void ApplyOffset() => WithSelected((doc, frame) =>
        {
            double x = offsetXBox.Value, y = offsetYBox.Value;
            if (Math.Abs(x - frame.Data.OffsetX) < 0.05 && Math.Abs(y - frame.Data.OffsetY) < 0.05) return;
            SectionStore.SetData(doc, frame, d => d.SheetOffset = Math.Abs(x) < 0.05 && Math.Abs(y) < 0.05 ? null : new[] { x, y });
        });
        Commit(offsetXBox, ApplyOffset);
        Commit(offsetYBox, ApplyOffset);
        Commit(depthBox, () => WithSelected((doc, frame) =>
        {
            if (Math.Abs(depthBox.Value - frame.Depth) > 0.5) SectionStore.SetSize(doc, frame, null, null, depthBox.Value);
        }));
        Commit(oppositeDepthBox, () => WithSelected((doc, frame) =>
        {
            if (Math.Abs(oppositeDepthBox.Value - frame.Data.OppositeDepth) > 0.5) SectionStore.SetData(doc, frame, d => d.OppositeDepth = oppositeDepthBox.Value);
        }));
        Commit(numberBox, () => WithSelected((doc, frame) =>
        {
            if (numberBox.Text != frame.Data.Number) SectionStore.SetData(doc, frame, d => d.Number = (numberBox.Text ?? "").Trim());
        }));
        Commit(fileNumberBox, () => WithSelected((doc, frame) =>
        {
            if (fileNumberBox.Text != frame.Data.FileNumber) SectionStore.SetData(doc, frame, d => d.FileNumber = (fileNumberBox.Text ?? "").Trim());
        }));
        Commit(dateBox, () => WithSelected((doc, frame) =>
        {
            if (dateBox.Text != frame.Data.Date) SectionStore.SetData(doc, frame, d => d.Date = (dateBox.Text ?? "").Trim());
        }));
        // 여러 줄 칸이라 Enter는 줄바꿈이다. 칸을 떠날 때 적용한다.
        revisionBox.LostFocus += (_, _) =>
        {
            if (filling) return;
            WithSelected((doc, frame) =>
            {
                var rows = RevisionLines.Parse(revisionBox.Text);
                if (rows.Count == frame.Data.Revisions.Count && rows.Zip(frame.Data.Revisions).All(p => p.First.Same(p.Second))) return;
                SectionStore.SetData(doc, frame, d => d.Revisions = rows);
            });
        };
        foreach (var box in new[] { project1Box, project2Box, project3Box }) Commit(box, ApplyProject);
        // 여러 줄 칸이라 Enter는 줄바꿈이다. 칸을 떠날 때 적용한다.
        contactBox.LostFocus += (_, _) => { if (!filling) ApplyContact(); };
        contactResetButton.Click += (_, _) =>
        {
            if (Doc is not { } doc) return;
            Guard(() => JohoDoc.ResetContact(doc));
        };

        autoBox.CheckedChanged += (_, _) => ApplySettings(s => s.AutoUpdate = autoBox.Checked == true);
        additionsBox.CheckedChanged += (_, _) => ApplySettings(s => s.ShowAdditions = additionsBox.Checked == true);

        detail = new TableLayout
        {
            Spacing = new Size(6, 5),
            Rows =
            {
                Line("도면명", nameBox),
                Line("축척", scaleBox),
                Line("깊이 (mm)", depthBox),
                Line("", oppositeBox),
                Line("반대편 깊이", oppositeDepthBox),
                Line("", outlineBox),
                Line("", stairFillBox),
                Line("종이에서 옮기기", new TableLayout { Spacing = new Size(6, 0), Rows = { new TableRow(new TableCell(offsetXBox, true), new TableCell(offsetYBox, true)) } }),
                Line("", info),
                Line("", previewBox),
                Line("", new TableLayout { Spacing = new Size(6, 0), Rows = { new TableRow(new TableCell(updateButton, true), zoomButton, flipButton) } }),
                Line("", result),
                Line("도면 번호", numberBox),
                Line("파일 번호", fileNumberBox),
                Line("날짜", dateBox),
                Line("개정", revisionBox),
            },
        };

        var body = new TableLayout
        {
            Padding = 8,
            Spacing = new Size(0, 8),
            Rows =
            {
                new TableRow(new TableLayout { Spacing = new Size(6, 0), Rows = { new TableRow(newButton, blankButton, new TableCell(null, true), deleteButton) } }),
                new TableRow(grid),
                new TableRow(detail),
                new TableRow(new Label { Text = "공사명 (모든 도면 공통)", Font = SystemFonts.Bold() }),
                new TableRow(new TableLayout { Spacing = new Size(0, 4), Rows = { new TableRow(project1Box), new TableRow(project2Box), new TableRow(project3Box) } }),
                new TableRow(new Expander
                {
                    Header = new Label { Text = "회사 연락처 (모든 도면 공통)", Font = SystemFonts.Bold() },
                    Expanded = false,
                    Content = new TableLayout
                    {
                        Padding = new Padding(0, 4, 0, 0),
                        Spacing = new Size(0, 4),
                        Rows =
                        {
                            new TableRow(contactBox),
                            new TableRow(new Label
                            {
                                Text = $"회사 이름 아래에 들어갑니다. 한 줄에 하나씩, {TitleLines.MaxLines}줄까지. 오른쪽 아래부터 위로 쌓입니다. 고치면 이 컴퓨터가 기억해 새 파일에도 씁니다.",
                                Wrap = WrapMode.Word,
                            }),
                            new TableRow(new TableLayout { Rows = { new TableRow(new TableCell(null, true), contactResetButton) } }),
                        },
                    },
                }),
                new TableRow(autoBox),
                new TableRow(additionsBox),
                new TableRow(updateAllButton),
                new TableRow { ScaleHeight = true },
            },
        };
        Content = new Scrollable { Border = BorderType.None, Content = body, ExpandContentWidth = true };
        Reload(JohoChange.Sections | JohoChange.Settings | JohoChange.Project);
    }

    private static TableRow Line(string label, Control control) =>
        new(new Label { Text = label, VerticalAlignment = VerticalAlignment.Center }, new TableCell(control, true));

    // 글을 다 쓰고(포커스가 떠나거나 Enter) 한 번만 적용한다.
    private void Commit(Control control, Action apply)
    {
        control.LostFocus += (_, _) => { if (!filling) apply(); };
        control.KeyDown += (_, e) =>
        {
            if (e.Key != Keys.Enter || filling) return;
            apply();
            e.Handled = true;
        };
    }

    private RhinoDoc? Doc => RhinoDoc.FromRuntimeSerialNumber(docSerial);

    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            MessageBox.Show(this, error.Message, "JOHO", MessageBoxType.Warning);
            Reload(JohoChange.Sections);
        }
    }

    private void WithSelected(Action<RhinoDoc, SectionFrame> action)
    {
        if (Doc is not { } doc || SectionStore.TryFind(doc, selectedId) is not { } frame) return;
        Guard(() => action(doc, frame));
    }

    private void ApplyScale()
    {
        var text = scaleBox.Text?.Trim() ?? "";
        var slash = text.LastIndexOf('/');
        if (slash >= 0) text = text[(slash + 1)..];
        var colon = text.LastIndexOf(':');
        if (colon >= 0) text = text[(colon + 1)..];
        // 빈 도면은 축척이 없을 수 있다: NONE(또는 0, 빈 칸)이면 축척 없는 장이 된다.
        var none = text.Trim().Length == 0 || text.Trim() == "0" || text.Trim().Equals(PaperFit.NoScaleText, StringComparison.OrdinalIgnoreCase);
        var scale = 0;
        if (!none && (!int.TryParse(text.Trim(), out scale) || scale <= 0)) { FillDetail(); return; }
        WithSelected((doc, frame) =>
        {
            if (none)
            {
                if (frame.Blank && !frame.Data.NoScale) SectionStore.SetData(doc, frame, d => { d.NoScale = true; d.Scale = PaperFit.BlankScale; });
                else FillDetail();
            }
            else if (scale != frame.Data.Scale || frame.Data.NoScale) SectionStore.SetData(doc, frame, d => { d.Scale = scale; d.NoScale = false; });
        });
    }

    private void ApplyProject()
    {
        if (Doc is not { } doc) return;
        var current = JohoDoc.GetProject(doc);
        if (current.Project1 == project1Box.Text && current.Project2 == project2Box.Text && current.Project3 == project3Box.Text) return;
        // 공사명 세 줄만 바꾼다. 같은 곳에 있는 다른 항목(연락처, 북쪽)은 그대로 둔다.
        current.Project1 = (project1Box.Text ?? "").Trim();
        current.Project2 = (project2Box.Text ?? "").Trim();
        current.Project3 = (project3Box.Text ?? "").Trim();
        JohoDoc.SetProject(doc, current);
    }

    private void ApplyContact()
    {
        if (Doc is not { } doc) return;
        var lines = TitleLines.Parse(contactBox.Text);
        if (lines.SequenceEqual(JohoDoc.GetContact(doc))) return;
        Guard(() => JohoDoc.SetContact(doc, lines));
    }

    private void ApplySettings(Action<JohoSettings> edit)
    {
        if (filling || Doc is not { } doc) return;
        var settings = JohoDoc.GetSettings(doc);
        edit(settings);
        JohoDoc.SetSettings(doc, settings);
    }

    private void SelectInRhino()
    {
        if (Doc is not { } doc || SectionStore.TryFind(doc, selectedId) is not { } frame) return;
        doc.Objects.UnselectAll();
        // 빈 도면은 3D에 고를 개체가 없다.
        if (!frame.Blank) doc.Objects.Select(frame.ObjectId);
        doc.Views.Redraw();
    }

    public void Reload(JohoChange change)
    {
        if (Doc is not { } doc) return;
        filling = true;
        try
        {
            if (PendingSelect.Remove(docSerial, out var requested)) selectedId = requested;
            var frames = SectionStore.All(doc);
            var stale = AutoUpdater.IsStale(doc);
            var busy = AutoUpdater.IsBusy(doc);
            var rows = frames.Select(f => new Row
            {
                Id = f.Data.Id,
                Name = f.Data.Name,
                Scale = f.Data.ScaleLabel,
                State = (f.PreviewViewports.Length > 0 ? "미리보기 · " : "") + (!DrawingService.HasDrawing(f) ? "도면 없음" : busy ? "갱신 중…" : stale ? "갱신 필요" : "도면 있음"),
            }).ToList();
            grid.DataStore = rows;
            if (selectedId is null || rows.All(r => r.Id != selectedId)) selectedId = rows.FirstOrDefault()?.Id;
            var index = rows.FindIndex(r => r.Id == selectedId);
            if (index >= 0) grid.SelectRow(index);

            var settings = JohoDoc.GetSettings(doc);
            autoBox.Checked = settings.AutoUpdate;
            additionsBox.Checked = settings.ShowAdditions;
            var additions = DrawingWriter.Additions(doc).Count();
            additionsBox.Text = additions > 0 ? $"덧그린 것 보이기 ({additions}개)" : "덧그린 것 보이기";
            // 쓰는 중인 칸은 덮어쓰지 않는다.
            var project = JohoDoc.GetProject(doc);
            if (!project1Box.HasFocus) project1Box.Text = project.Project1;
            if (!project2Box.HasFocus) project2Box.Text = project.Project2;
            if (!project3Box.HasFocus) project3Box.Text = project.Project3;
            if (!contactBox.HasFocus) contactBox.Text = string.Join("\n", JohoDoc.GetContact(doc));
            updateAllButton.Enabled = frames.Any(DrawingService.HasDrawing);
        }
        finally { filling = false; }
        FillDetail();
    }

    private void FillDetail()
    {
        var doc = Doc;
        var frame = doc is null ? null : SectionStore.TryFind(doc, selectedId);
        filling = true;
        try
        {
            detail.Enabled = frame is not null;
            deleteButton.Enabled = frame is not null;
            if (doc is null || frame is null)
            {
                info.Text = "‘새 단면…’으로 도면이 될 사각형을 만드세요. 점 하나를 찍으면 그 축척의 종이에 맞는 사각형이 생깁니다. 수평이면 평면도, 수직이면 단면도·입면도입니다.";
                result.Text = "";
                return;
            }
            if (!nameBox.HasFocus) nameBox.Text = frame.Data.Name;
            if (!scaleBox.HasFocus) scaleBox.Text = frame.Data.ScaleLabel;
            // 빈 도면에는 자르는 면이 없다. 면에 관한 칸은 쓰지 않는다.
            foreach (var control in new Control[] { depthBox, oppositeBox, outlineBox, stairFillBox, offsetXBox, offsetYBox, previewBox, flipButton })
                control.Enabled = !frame.Blank;
            if (!depthBox.HasFocus) depthBox.Value = Math.Min(frame.Depth, 1e7);
            oppositeBox.Checked = frame.Data.Opposite;
            if (!oppositeDepthBox.HasFocus) oppositeDepthBox.Value = frame.Data.OppositeDepth;
            oppositeDepthBox.Enabled = frame.Data.Opposite && !frame.Blank;
            outlineBox.Checked = frame.Data.Outline;
            stairFillBox.Checked = frame.Data.StairFill;
            if (!offsetXBox.HasFocus) offsetXBox.Value = frame.Data.OffsetX;
            if (!offsetYBox.HasFocus) offsetYBox.Value = frame.Data.OffsetY;
            previewBox.Checked = frame.PreviewViewports.Length > 0;
            if (!numberBox.HasFocus) numberBox.Text = frame.Data.Number;
            if (!fileNumberBox.HasFocus) fileNumberBox.Text = frame.Data.FileNumber;
            if (!dateBox.HasFocus) dateBox.Text = frame.Data.Date;
            if (!revisionBox.HasFocus) revisionBox.Text = RevisionLines.Format(frame.Data.Revisions);

            // 사각형이 도면 칸보다 큰 것은 잘못이 아니다(내용이 칸 안이면 된다). 알려만 주고, 실제로 넘는지는 도면을 만든 결과로 본다.
            var paper = JohoDoc.GetStandard(doc).DefaultPaper;
            var rectFits = PaperFit.Fits(paper, frame.Data.Scale, frame.Width, frame.Height, 0.01);
            var (w, h) = PaperFit.ModelSize(paper, frame.Data.Scale);
            info.Text = frame.Blank
                ? "빈 도면 (단면 없음). 도곽과 표제란만 있는 장입니다. 표·범례·주기를 도곽 안에 놓습니다."
                : $"{frame.Width:0} × {frame.Height:0} mm"
                + (rectFits ? "" : $"\n사각형이 A3 {PaperFit.ScaleText(frame.Data.Scale)}의 도면 칸({w:0} × {h:0} mm)보다 큽니다. 그려진 내용이 칸 안에 들어가면 괜찮습니다.");

            var has = DrawingService.HasDrawing(frame);
            updateButton.Text = has ? "도면 갱신" : "도면 만들기";
            zoomButton.Enabled = has;
            var last = DrawingService.LastResult(doc, frame.Data.Id);
            result.TextColor = last is { FitsPaper: false } ? Colors.Red : SystemColors.ControlText;
            if (last is null) result.Text = "";
            else
            {
                var text = frame.Blank ? "" : $"선 {last.Lines}개, 채움 {last.Fills}개 · {last.Seconds:0.0}초";
                if (last.Unclassified > 0) text += $"\n미분류 레이어의 개체 {last.Unclassified}개";
                foreach (var warning in DrawingService.Warnings(doc, frame)) text += "\n" + warning;
                result.Text = text.TrimStart('\n');
            }
        }
        finally { filling = false; }
    }
}
