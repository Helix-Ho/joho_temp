using System.Globalization;
using Eto.Drawing;
using Eto.Forms;
using Joho.UI;
using Rhino;

namespace Joho.Sun;

/// <summary>
/// 해 패널 아래의 '일조 시간 분석' 구역. 하는 일은 SunHours가 한다(MCP의 joho_sun_hours와 같은 코드, 같은 기본값).
/// 격자 크기는 정해 두지 않는다: 비어 있으면 분석을 시작할 수 없다.
/// </summary>
internal sealed class HoursSection : Panel
{
    private const int LabelColumn = 104, Gap = 12;

    private readonly Func<RhinoDoc?> document;
    private readonly Label targetText = Wrapped(), occluderText = Wrapped(), rangeText = Plain(), estimate = Wrapped(), status = Wrapped();
    private readonly Button targetObjects = new() { Text = "선택한 개체" }, targetLayers = new() { Text = "레이어…" };
    private readonly Button occluderObjects = new() { Text = "선택한 개체" }, occluderLayers = new() { Text = "레이어…" }, occluderAll = new() { Text = "모두" };
    private readonly TextBox grid = new() { PlaceholderText = "예: 1", Width = 82 };
    private readonly DateTimePicker date = new() { Mode = DateTimePickerMode.Date, Width = ClockInput.InputWidth };
    private readonly ClockInput start = new() { ClockText = "00:00" }, end = new() { ClockText = "00:00" };
    private readonly NumericStepper step = new() { MinValue = 1, MaxValue = 1440, Value = 10, DecimalPlaces = 0, Width = 82 };
    private readonly DropDown color = new() { DataStore = new[] { "총 일조 시간", "가장 긴 연속 일조 시간" }, SelectedIndex = 0 };
    private readonly Button analyse = new() { Text = "일조 시간 분석" }, cancel = new() { Text = "취소", Width = 65, Enabled = false };
    private readonly ProgressBar progress = new() { MaxValue = 100, Visible = false };
    private readonly Panel figures = new() { Visible = false };
    private readonly List<(Control Control, Func<int, int> Width)> fits = new();
    private SunPick targets = SunPick.None, occluders = SunPick.None;
    private (int Objects, double Area)? measured;
    private int measuring;
    private bool working, closed;

    internal HoursSection(Func<RhinoDoc?> document)
    {
        this.document = document;
        if (document() is { } doc) date.Value = SunService.Defaults(doc).FixedDate;
        var root = new DynamicLayout { Spacing = new Size(8, 10), Padding = new Padding(0, 8) };
        root.AddRow(Row("분석할 면", H(targetObjects, targetLayers)));
        root.AddRow(Row("", Fit(targetText, w => w - LabelColumn - Gap)));
        root.AddRow(Row("가리는 것", H(occluderAll, occluderObjects, occluderLayers)));
        root.AddRow(Row("", Fit(occluderText, w => w - LabelColumn - Gap)));
        root.AddRow(Row("격자 크기", H(grid, Plain("m  (작을수록 촘촘합니다)"))));
        root.AddRow(Row("날짜", date));
        root.AddRow(Row("", SeasonButtons()));
        root.AddRow(Row("시간 범위", H(start, Plain("→"), end)));
        root.AddRow(Row("", Fit(rangeText, w => w - LabelColumn - Gap)));
        root.AddRow(Row("간격", H(step, Plain("분마다 한 번"))));
        root.AddRow(Row("색으로 칠할 값", Fit(color, w => w - LabelColumn - Gap)));
        root.AddRow(Fit(estimate, w => w));
        root.AddRow(H(Fit(analyse, w => w - 65 - Gap), cancel));
        root.AddRow(Fit(progress, w => w));
        root.AddRow(Fit(status, w => w));
        root.AddRow(figures);
        root.AddRow(Fit(Wrapped("시간만 셉니다. 법의 일조 기준에 맞는지는 판정하지 않습니다."), w => w));
        Content = root;

        targetObjects.Click += (_, _) => Safe(() => { if (Selected() is { } pick) SetTargets(pick); });
        targetLayers.Click += (_, _) => Safe(() => { if (Layers() is { } pick) SetTargets(pick); });
        occluderObjects.Click += (_, _) => Safe(() => { if (Selected() is { } pick) SetOccluders(pick); });
        occluderLayers.Click += (_, _) => Safe(() => { if (Layers() is { } pick) SetOccluders(pick); });
        occluderAll.Click += (_, _) => Safe(() => SetOccluders(SunPick.None));
        grid.TextChanged += (_, _) => Safe(Describe);
        foreach (var clock in new[] { start, end }) clock.ValueChanged += (_, _) => Safe(Describe);
        date.ValueChanged += (_, _) => Safe(Describe);
        step.ValueChanged += (_, _) => Safe(Describe);
        analyse.Click += async (_, _) => await AnalyseAsync();
        cancel.Click += (_, _) => Safe(() => { if (Mine is { } run) { run.Cancel(); status.Text = "취소하고 있습니다…"; } });
        SetOccluders(SunPick.None);
        SetTargets(SunPick.None);
    }

    /// <summary>이 문서에서 하고 있는 분석. MCP로 시작한 것도 보이고 취소할 수 있다.</summary>
    private SunHoursRun? Mine => SunHours.Current is { } run && run.Document == document()?.RuntimeSerialNumber ? run : null;

    // ── 화면 ────────────────────────────────────────────────────

    private static Label Plain(string text = "") => new() { Text = text, VerticalAlignment = VerticalAlignment.Center };
    private static Label Wrapped(string text) => new() { Text = text, Wrap = WrapMode.Word };
    private static Label Wrapped() => Wrapped("");

    private T Fit<T>(T control, Func<int, int> width) where T : Control { fits.Add((control, width)); return control; }

    private static StackLayout H(params Control[] controls)
    {
        var row = new StackLayout { Orientation = Orientation.Horizontal, Spacing = Gap, VerticalContentAlignment = VerticalAlignment.Center };
        foreach (var control in controls) row.Items.Add(control);
        return row;
    }

    private static StackLayout Row(string label, Control control)
    {
        var name = Plain(label);
        name.Width = LabelColumn;
        return H(name, control);
    }

    private Control SeasonButtons()
    {
        var row = new StackLayout { Orientation = Orientation.Horizontal, Spacing = 4 };
        var names = new[] { "춘분", "하지", "추분", "동지" };
        for (var i = 0; i < 4; i++)
        {
            var season = i;
            var button = new Button { Text = names[i], Width = 67, Height = 24 };
            button.Click += (_, _) => Safe(() =>
            {
                if (document() is not { } doc) return;
                var site = SunSite.Read(doc);
                date.Value = Seasons.LocalDate((date.Value ?? DateTime.Today).Year, season, site.UtcOffset, site.Latitude);
            });
            row.Items.Add(button);
        }
        return row;
    }

    internal void Fit(int width) { foreach (var (control, size) in fits) control.Width = Math.Max(40, size(width)); }

    /// <summary>화면의 일 하나. 빠져나간 예외는 Rhino를 끝내므로 글로 바꾼다.</summary>
    private void Safe(Action action)
    {
        try { action(); }
        catch (Exception error) { if (!closed) status.Text = error.Message; }
    }

    private static Control Table(IEnumerable<string[]> rows)
    {
        var table = new TableLayout { Spacing = new Size(Gap, 3) };
        foreach (var row in rows)
        {
            var line = new TableRow();
            for (var i = 0; i < row.Length; i++) line.Cells.Add(new Label { Text = row[i], Width = LabelColumn + 20, TextAlignment = i == 0 ? TextAlignment.Left : TextAlignment.Right });
            line.Cells.Add(null);
            table.Rows.Add(line);
        }
        return table;
    }

    // ── 고르기 ──────────────────────────────────────────────────

    private SunPick? Selected()
    {
        var ids = document()?.Objects.GetSelectedObjects(false, false).Select(o => o.Id.ToString()).ToArray() ?? Array.Empty<string>();
        if (ids.Length > 0) return new(ids, Array.Empty<string>());
        status.Text = "Rhino에서 개체를 먼저 선택한 뒤 누르세요.";
        return null;
    }

    private SunPick? Layers()
    {
        if (document() is not { } doc || !Rhino.UI.Dialogs.ShowSelectMultipleLayersDialog(Array.Empty<int>(), "레이어 고르기", false, out var picked) || picked is not { Length: > 0 }) return null;
        return new(Array.Empty<string>(), picked.Select(i => doc.Layers[i].Id.ToString()).ToArray());
    }

    private string Words(SunPick pick) => pick.Objects.Count > 0 ? $"고른 개체 {pick.Objects.Count}개"
        : "레이어 " + string.Join(", ", pick.Layers.Select(id => Guid.TryParse(id, out var guid) && document()?.Layers.FindId(guid) is { } layer ? layer.FullPath : id));

    internal void SetOccluders(SunPick pick)
    {
        occluders = pick;
        occluderText.Text = pick.IsEmpty ? "보이는 모든 개체" : Words(pick) + "와(과) 분석할 면의 개체";
        if (!working) status.Text = "";
    }

    internal void SetTargets(SunPick pick)
    {
        targets = pick;
        targetText.Text = pick.IsEmpty ? "고른 것이 없습니다. Rhino에서 선택하고 ‘선택한 개체’를 누르세요." : Words(pick);
        measured = null;
        if (!working) status.Text = "";
        _ = MeasureAsync();
    }

    private async Task MeasureAsync()
    {
        var mine = ++measuring;
        Safe(Describe);
        if (targets.IsEmpty || document() is not { } doc) return;
        try
        {
            var size = await SunHours.MeasureAsync(doc, targets);
            if (closed || mine != measuring) return;
            measured = size;
        }
        catch (Exception error) { if (!closed && mine == measuring) status.Text = error.Message; }
        Safe(Describe);
    }

    private double? Grid => double.TryParse(grid.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value > 0 && double.IsFinite(value) ? value : null;

    internal SunHoursRequest Request() => new(targets, Grid ?? throw new ArgumentException("격자 크기를 0보다 큰 미터 값으로 적으세요."))
    {
        Date = (date.Value ?? DateTime.Today).Date, StartTime = start.ClockText, EndTime = end.ClockText, StepMinutes = (int)step.Value,
        ColorByLongest = color.SelectedIndex == 1, Occluders = occluders,
    };

    /// <summary>계산하기 전에 보이는 것: 범위의 길이와 시각의 수, 칸의 어림수.</summary>
    private void Describe()
    {
        if (closed) return;
        var time = SunHoursTime.Build((date.Value ?? DateTime.Today).Date, start.ClockText, end.ClockText, (int)step.Value);
        rangeText.Text = string.Create(CultureInfo.InvariantCulture, $"{time.StartText}부터 {(time.EndsNextDay ? "다음 날 " : "")}{time.EndText}까지 {time.Hours:0.##}시간 · {time.Slots.Count}시각");
        estimate.Text = targets.IsEmpty ? "" : measured is not { } size ? "면의 넓이를 재고 있습니다…"
            : string.Create(CultureInfo.InvariantCulture, $"면이 있는 개체 {size.Objects}개 · {size.Area:N1} m²") +
              (Grid is { } g ? string.Create(CultureInfo.InvariantCulture, $" · 약 {Math.Max(size.Objects, Math.Ceiling(size.Area / (g * g))):N0}칸 (세모로 된 면은 더 많습니다)") : " · 격자 크기를 적으면 칸 수를 어림합니다");
        analyse.Enabled = !working && !targets.IsEmpty && Grid is not null;
    }

    // ── 분석 ────────────────────────────────────────────────────

    internal async Task AnalyseAsync()
    {
        if (working || document() is not { } doc) return;
        try
        {
            var request = Request();
            working = true;
            figures.Visible = false;
            status.Text = "";
            Safe(Describe);
            var task = SunHours.RunAsync(doc, request);
            Refresh();
            var answer = await task;
            if (closed) return;
            working = false;
            Show(request, answer);
        }
        catch (Exception error) { if (!closed) status.Text = error.Message; }
        finally
        {
            working = false;
            if (!closed) { Refresh(); Safe(Describe); }
        }
    }

    private void Show(SunHoursRequest request, SunHoursAnswer answer)
    {
        if (answer.Result is not { } made) { status.Text = answer.Notice ?? answer.Status; return; }
        status.Text = $"완료: 레이어 ‘{made.LayerName}’ · {made.Cells.Count:N0}칸 · {made.Area:N1} m² · {made.Seconds:0.0}초\n그 시간대에 해가 떠 있는 시간 {made.SunUpHours:0.##}" + (answer.Notice is { } notice ? "\n" + notice : "");
        figures.Content = Table(SunHoursText.Rows(made.Area, made.Total, made.Longest));
        figures.Visible = true;
    }

    /// <summary>진행을 다시 보인다. 패널의 1초 타이머와 시작·끝에서 부른다.</summary>
    internal void Refresh()
    {
        if (closed) return;
        var run = Mine;
        cancel.Enabled = run is not null;
        progress.Visible = run is not null;
        if (run is null) { if (watching) { watching = false; if (!working && status.Text.StartsWith(Prefix, StringComparison.Ordinal)) status.Text = "분석이 끝났습니다."; } return; }
        watching = true;
        progress.Value = (int)(run.Part * 100);
        if (!run.Stop.IsCancellationRequested) status.Text = Prefix + run.Stage;
    }

    private const string Prefix = "분석 중 · ";
    private bool watching;

    /// <summary>패널을 닫는다: 여기서 시작한 분석을 그만둔다.</summary>
    internal void Stop() { if (working) Mine?.Cancel(); }

    internal void Close()
    {
        Stop();
        closed = true;
    }
}
