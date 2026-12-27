using System.Diagnostics;
using Eto.Drawing;
using Eto.Forms;
using Joho.UI;

namespace Joho.Site;

/// <summary>
/// 토지이용계획 구역. 원본(AHA의 EumPanel)의 조회 화면이다. 개체에 반영하는 칸과 단추는 JOHO에 없으므로 그 자리에 '확인 필요'를 보인다.
/// 읽는 것은 SiteData.RegulationAsync(MCP의 joho_site_regulation과 같다). VWorld 키가 없어도 된다.
/// </summary>
internal sealed class RegulationSection : Panel
{
    private const int LabelWidth = 76, CheckWidth = 66;

    private readonly SiteData data;
    private readonly TextBox pnu = new() { PlaceholderText = "19자리 PNU" };
    private readonly Label queryAddress = Text("검색 전");
    private readonly DropDown parcelSlot = new() { Visible = false };
    private readonly Button search = new() { Text = "검색" };
    private readonly Button original = new() { Text = "토지이음 열람", Enabled = false };
    private readonly Label status = Text("검색할 PNU를 입력한 뒤 검색을 누르세요.");
    private readonly List<(Control Control, int Inset)> valueCells = new();
    private readonly List<Control> fullWidth = new();
    private readonly Dictionary<string, (Label Value, Label Check)> results = new();
    private readonly TextArea details = new() { ReadOnly = true, Wrap = true, Height = 170 };
    private readonly Expander sections;
    private readonly Expander reference;
    private readonly StackLayout sectionBody = new() { Spacing = 6, Padding = new Padding(0, 6) };
    private IReadOnlyList<GeoFeature> parcels = Array.Empty<GeoFeature>();
    private CancellationTokenSource? pending;
    private SiteRegulation? read;
    private string readPnu = "";
    private bool filling;
    private bool sectionsBuilt;
    private int inner = 380;

    internal RegulationSection(SiteData data)
    {
        this.data = data;
        UiFix.AddLabelStyles(this);
        var layout = new DynamicLayout { Padding = new Padding(0, 8), Spacing = new Size(6, 8) };
        layout.AddRow(parcelSlot);
        var identity = Grid();
        AddRow(identity, Text("항목"), Text("조회"), Text("확인"), header: true);
        AddRow(identity, Text("주소"), queryAddress, Text());
        AddRow(identity, Text("PNU"), pnu, Text());
        layout.AddRow(identity);
        var actions = new StackLayout
        {
            Orientation = Orientation.Horizontal, Spacing = 6, VerticalContentAlignment = VerticalAlignment.Center, Items = { search, original },
        };
        var hint = Text("PNU로 검색 · 주소는 자동 조회");
        var ratioNotice = Text(EumParser.RatioPolicyNotice);
        layout.AddRow(actions);
        layout.AddRow(hint);
        layout.AddRow(ratioNotice);
        var table = Grid();
        foreach (var (key, label) in RegulationView.Labels)
        {
            var value = Text("미조회");
            var check = Text();
            results.Add(key, (value, check));
            AddRow(table, Text(label), value, check);
        }
        layout.AddRow(table);
        sections = new Expander { Header = "구역별 표", Padding = new Padding(0), Content = sectionBody, Expanded = false, Visible = false };
        reference = new Expander { Header = "조회 참고", Padding = new Padding(0), Content = details, Expanded = false, Visible = false };
        layout.AddRow(sections);
        layout.AddRow(reference);
        layout.AddRow(status);
        var attribution = new LinkButton { Text = "출처: 국토교통부 · 토지이음", ToolTip = "https://www.eum.go.kr/" };
        layout.AddRow(attribution);
        fullWidth.AddRange(new Control[] { hint, ratioNotice, status, details });
        Content = layout;

        attribution.Click += (_, _) => Open("https://www.eum.go.kr/");
        original.Click += (_, _) => { if (read is not null) Open(EumClient.ParcelUrl(readPnu)); };
        search.Click += async (_, _) => await SearchAsync();
        pnu.KeyDown += async (_, e) =>
        {
            if (e.Key != Keys.Enter || pending is not null) return;
            e.Handled = true;
            await SearchAsync();
        };
        pnu.TextChanged += (_, _) =>
        {
            if (filling) return;
            Clear();
            queryAddress.Text = "검색 전";
            status.Text = "검색할 PNU를 입력한 뒤 검색을 누르세요.";
        };
        parcelSlot.SelectedIndexChanged += (_, _) => { if (!filling) LoadSlot(); };
        sections.ExpandedChanged += (_, _) => BuildSections();
    }

    /// <summary>대지에서 고른 필지. 여러 개이면 어느 필지를 읽을지 고른다.</summary>
    internal void SetParcels(IReadOnlyList<GeoFeature> selected)
    {
        if (parcels.Select(p => p.Pnu).SequenceEqual(selected.Select(p => p.Pnu))) return;
        var current = pnu.Text.Trim();
        parcels = selected.Where(p => p.Pnu.Length > 0).ToArray();
        // 읽고 있던 필지가 아직 골라져 있으면 그대로 둔다.
        var index = parcels.ToList().FindIndex(p => p.Pnu == current);
        filling = true;
        try
        {
            parcelSlot.DataStore = parcels.Select((p, i) => $"원필지 {i + 1} · {(p.Address.Length > 0 ? p.Address : p.Pnu)}").ToArray();
            parcelSlot.SelectedIndex = parcels.Count == 0 ? -1 : Math.Max(0, index);
        }
        finally { filling = false; }
        parcelSlot.Visible = parcels.Count > 1;
        if (index < 0) LoadSlot();
    }

    private void LoadSlot()
    {
        var parcel = parcelSlot.SelectedIndex >= 0 && parcelSlot.SelectedIndex < parcels.Count ? parcels[parcelSlot.SelectedIndex] : null;
        Clear();
        filling = true;
        try { pnu.Text = parcel?.Pnu ?? ""; }
        finally { filling = false; }
        queryAddress.Text = parcel is null ? "검색 전" : parcel.Address.Length > 0 ? parcel.Address : "주소 미확인";
        status.Text = "검색할 PNU를 입력한 뒤 검색을 누르세요.";
    }

    internal async Task SearchAsync()
    {
        if (pending is not null) return;
        Clear();
        var query = pnu.Text.Trim();
        var request = new CancellationTokenSource();
        pending = request;
        queryAddress.Text = "검색 중…";
        status.Text = "토지이음 검색 중…";
        search.Enabled = false;
        try
        {
            var answer = await data.RegulationAsync(query, request.Token);
            if (pending != request) return;
            if (answer.Value is not { } value) { ShowFailure(answer.Notice ?? "토지이음의 응답을 읽지 못했습니다."); return; }
            Show(query, value, answer.Status == SiteStatus.Partial);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (pending == request) ShowFailure(SiteWork.Explain(error)); }
        finally
        {
            if (pending == request) { pending = null; search.Enabled = true; }
            request.Dispose();
        }
    }

    private void ShowFailure(string reason)
    {
        queryAddress.Text = "검색 실패";
        status.Text = "검색 실패 · " + reason;
    }

    private void Show(string query, SiteRegulation value, bool partial)
    {
        read = value;
        readPnu = query;
        queryAddress.Text = value.Lookup["address"]?.ToString() ?? "주소 미확인";
        foreach (var field in RegulationView.Fields(value))
        {
            results[field.Key].Value.Text = field.Text;
            results[field.Key].Check.Text = field.NeedsCheck ? "확인 필요" : "";
        }
        details.Text = RegulationView.Details(value);
        sections.Visible = reference.Visible = original.Enabled = true;
        BuildSections();
        status.Text = "검색 완료. 열람을 누르면 토지이음 페이지가 열립니다." +
            (partial ? "\n일부 구역을 읽지 못했거나 본문이 없습니다. 규제가 없다는 뜻이 아닙니다. ‘조회 참고’를 확인하세요." : "");
    }

    /// <summary>하던 읽기를 그만두고 보이던 결과를 지운다.</summary>
    private void Clear()
    {
        pending?.Cancel();
        pending = null;
        search.Enabled = true;
        read = null;
        readPnu = "";
        foreach (var (value, check) in results.Values) { value.Text = "미조회"; check.Text = ""; }
        details.Text = "";
        sections.Visible = reference.Visible = original.Enabled = false;
        sectionBody.Items.Clear();
        sectionsBuilt = false;
    }

    /// <summary>패널에서 내려갈 때: 하던 읽기만 그만둔다.</summary>
    internal void CancelPending()
    {
        if (pending is null) return;
        Clear();
        queryAddress.Text = "검색 취소";
        status.Text = "검색이 취소되었습니다. 다시 검색하세요.";
    }

    // 표는 펼칠 때 만든다. 구역 하나에 칸이 수백 개일 수 있다.
    private void BuildSections()
    {
        if (sectionsBuilt || !sections.Expanded || read is null) return;
        sectionsBuilt = true;
        sectionBody.Items.Clear();
        foreach (var part in RegulationView.Parts(read))
        {
            sectionBody.Items.Add(Sized(Text(part.Title, bold: true), inner));
            if (part.Notice.Length > 0) sectionBody.Items.Add(Sized(Text(part.Notice), inner));
            foreach (var block in part.Blocks)
                if (block.Rows is null) sectionBody.Items.Add(Sized(Text(block.Text, block.Heading), inner));
                else sectionBody.Items.Add(SourceTable(block));
        }
    }

    // 합친 칸이 있어 줄마다 따로 짠다. 열의 폭은 모두 같다.
    private Control SourceTable(RegulationBlock block)
    {
        var unit = Math.Max(28, (inner - 1 - block.Columns) / block.Columns);
        var body = new StackLayout { Spacing = 1, Padding = 1, BackgroundColor = SystemColors.DisabledText };
        foreach (var row in block.Rows!)
        {
            var line = new TableRow();
            foreach (var cell in row)
            {
                var width = unit * cell.Columns + cell.Columns - 1;
                line.Cells.Add(new TableCell(Cell(Sized(Text(cell.Text, cell.Header), Math.Max(1, width - 8)), width, new Padding(4, 4))));
            }
            body.Items.Add(new TableLayout { Spacing = new Size(1, 1), Rows = { line } });
        }
        return body;
    }

    internal void Fit(int width)
    {
        if (width == inner) return;
        inner = Math.Max(240, width);
        var valueWidth = Math.Max(84, inner - LabelWidth - CheckWidth - 4);
        foreach (var (control, inset) in valueCells) control.Width = valueWidth - inset;
        foreach (var control in fullWidth) control.Width = inner;
        sectionsBuilt = false;
        BuildSections();
    }

    private void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { status.Text = $"기본 브라우저를 열지 못했습니다. {url}에서 토지이음을 확인하세요."; }
    }

    private static Label Text(string text = "", bool bold = false)
    {
        return new Label { Text = text, Wrap = WrapMode.Word, Style = bold ? UiFix.TopLeft + " " + UiFix.Strong : UiFix.TopLeft };
    }

    private static Control Sized(Control control, int width)
    {
        control.Width = width;
        return control;
    }

    private static TableLayout Grid() => new() { Spacing = new Size(1, 1), Padding = 1, BackgroundColor = SystemColors.DisabledText };

    private static Panel Cell(Control content, int width, Padding padding) => new()
    {
        Content = content, Padding = padding, BackgroundColor = SystemColors.ControlBackground, Width = width,
    };

    private void AddRow(TableLayout grid, Label field, Control value, Label check, bool header = false)
    {
        if (header)
            foreach (var text in new[] { field, value, check }.OfType<Label>()) text.Style = UiFix.TopLeft + " " + UiFix.Strong;
        field.Width = LabelWidth - 12;
        check.Width = CheckWidth - 8;
        var valueWidth = Math.Max(84, inner - LabelWidth - CheckWidth - 4);
        value.Width = valueWidth - 12;
        var cell = Cell(value, valueWidth, new Padding(6, 7));
        valueCells.Add((cell, 0));
        valueCells.Add((value, 12));
        grid.Rows.Add(new TableRow(new TableCell(Cell(field, LabelWidth, new Padding(6, 7))), new TableCell(cell, true),
            new TableCell(Cell(check, CheckWidth, new Padding(4, 7)))));
    }
}
