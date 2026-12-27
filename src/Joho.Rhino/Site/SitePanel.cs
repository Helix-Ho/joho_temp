using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Eto.Drawing;
using Eto.Forms;
using Joho.UI;
using Rhino;
using Rhino.UI;

namespace Joho.Site;

/// <summary>
/// 대지 도구의 패널. 문서마다 하나씩 만들어진다. 화면(구성, 글, 기본값, 켜고 끄는 조건)은 원본(AHA의 TopoPanel)을 그대로 옮긴 것이고,
/// 읽는 일은 SiteData, 연산과 생성은 SiteBuilder가 한다(MCP와 같은 코드). 원본과 달라진 곳은 docs/SITE.md의 '패널'.
/// </summary>
[Guid("B0C5A7D2-6E0F-4B57-9C35-2F1D8E4A7B61")]
public sealed class SitePanel : Panel, IPanel
{
    private const string Prompt = "주소를 검색하거나 지도에서 필지를 클릭해 추가하세요. 다시 클릭하면 해제합니다.";

    private readonly Button settings = new() { Text = "Setting" };
    private readonly Label keyStatus = new() { Text = SitePanelText.KeyStatus(VWorldKeyStatus.Unknown), Wrap = WrapMode.Word };
    private readonly Button issueKey = new() { Text = "V-WORLD 디지털트윈국토 · API 인증키 발급" };
    private readonly Label mapNotice = new() { Text = "VWorld KEY 등록 여부를 확인하고 있습니다.", Wrap = WrapMode.Word };
    private readonly DynamicLayout mapPlaceholder = new() { Spacing = new Size(8, 7) };
    private readonly DynamicLayout modelControls = new() { Spacing = new Size(8, 7), Enabled = false };
    private readonly TextBox address = new() { Text = "서울특별시 중구 세종대로 110" };
    private readonly ListBox candidates = new() { Height = 90, Visible = false };
    private readonly StackLayout selectedParcels = new() { Orientation = Orientation.Vertical, Spacing = 4, Visible = false };
    private readonly SiteMapView map = new() { Height = 300, Visible = false };
    private readonly ModelRangeInput width = new(SiteRequest.DefaultRange);
    private readonly ModelRangeInput depth = new(SiteRequest.DefaultRange);
    private readonly CheckBox useNearRegion = new() { Checked = true };
    private readonly CheckBox contour = new() { Checked = false };
    private readonly NumericStepper contourInterval = Number(1, .001, 10000, .1, 3);
    private readonly CheckBox separateFoundations = new() { Checked = false };
    private readonly CheckBox parapets = new() { Checked = true };
    private readonly NumericStepper parapetWidth = Number(300, .001, double.MaxValue, 50, 3);
    private readonly NumericStepper parapetHeight = Number(300, .001, double.MaxValue, 50, 3);
    private readonly NumericStepper nearRatio = Number(2, 1.5, 100, .5);
    private readonly NumericStepper nearDepth = Number(30, .1, 3000, 5);
    private readonly DynamicLayout nearSettings = new() { Visible = false, Spacing = new Size(8, 7) };
    private readonly Label terrainFormatTitle = new();
    private readonly Label buildingFormatTitle = new();
    private readonly DynamicLayout advancedSettings = new() { Spacing = new Size(8, 7) };
    private readonly Expander advanced = new() { Header = "고급 설정", Expanded = false, Padding = new Padding(0) };
    private readonly NumericStepper unknownHeight = Number(6, 0.1, 500, 1);
    private readonly NumericStepper floorHeight = Number(3, 0.1, 20, 0.1);
    private readonly NumericStepper minArea = Number(10, 0, 10000, 5);
    private readonly DropDown terrainFormat = new() { DataStore = new[] { "Mesh", "NURBS" }, SelectedIndex = 0 };
    private readonly DropDown buildingFormat = new() { DataStore = new[] { "Mesh", "NURBS" }, SelectedIndex = 0 };
    private readonly CheckBox separateRoads = new() { Checked = true };
    private readonly CheckBox lowerRoads = new() { Checked = true };
    private readonly NumericStepper roadDrop = Number(200, 0, 10000, 50, 0);
    private readonly DropDown level = new() { DataStore = new[] { "12 · 약 15 m 표본", "13 · 약 8 m 표본", "14 · 약 4 m 표본", "15 · 약 2 m 표본" }, SelectedIndex = 0 };
    private readonly Label selection = new() { Text = Prompt, Wrap = WrapMode.Word };
    private readonly Label status = new() { Text = "대지 미선택", Wrap = WrapMode.Word };
    private readonly Label inputIssue = new() { Wrap = WrapMode.Word, Visible = false };
    private readonly Label terrainSize = new() { Text = "대지 미선택", Wrap = WrapMode.Word, Style = UiFix.Small };
    private readonly CheckBox showRoads = new() { Checked = true };
    private readonly Button search = new() { Text = "주소 검색" };
    private readonly Button clearParcels = new() { Text = "전체 해제", Enabled = false, Visible = false };
    private readonly Button calculate = new() { Text = "연산", Enabled = false };
    private readonly Button generate = new() { Text = "생성", Enabled = false };
    private readonly Button cancel = new() { Text = "취소", Enabled = false };
    private readonly Label jobSummary = new() { Wrap = WrapMode.Word, Visible = false };
    private readonly RegulationSection regulation;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim tileSlots = new(4);
    private readonly Dictionary<string, string> tileCache = new();
    private readonly SiteData data;
    private readonly SiteBuilder builder;
    private readonly KeyAccess keys;
    private readonly Func<string, Task>? sendMap;
    private CancellationTokenSource? operation;
    private CancellationTokenSource? tileRequests;
    private IReadOnlyList<AddressCandidate> found = Array.Empty<AddressCandidate>();
    private SiteSelection? target;
    private GeoPoint? origin;
    private bool closed, mapReady, busy, validRange, updatingRange;
    private int mapGeneration, tileSequence;
    private bool attached, keyAvailable;
    private long mapKeyRevision = -1;
    private SiteWork? work;
    private bool shownLocked; // 앞서 보인 상태가 잠긴 것이었는가. work는 제자리에서 바뀌므로 따로 적어 둔다.

    private bool JobLocked => work is { Locked: true };

    public static Guid PanelId => typeof(SitePanel).GUID;

    public SitePanel(uint documentSerialNumber) : this(documentSerialNumber, SiteTools.Data, SiteTools.Builder, VWorldKey.Keys) { }

    internal SitePanel(uint documentSerialNumber, SiteData data, SiteBuilder builder, KeyAccess keys, Func<string, Task>? sendMap = null)
    {
        DocumentSerialNumber = documentSerialNumber;
        this.data = data; this.builder = builder; this.keys = keys; this.sendMap = sendMap;
        UiFix.AddLabelStyles(this);
        regulation = new RegulationSection(data);
        var layout = new DynamicLayout { Padding = new Padding(14), Spacing = new Size(8, 7) };
        var section = layout;
        var fullWidthControls = new List<Control>();
        StackLayout Row(params Control[] controls)
        {
            var row = new StackLayout { Orientation = Orientation.Horizontal, Spacing = 8, VerticalContentAlignment = VerticalAlignment.Center };
            foreach (var control in controls)
                row.Items.Add(new StackLayoutItem(control, control is TextBox || control == calculate || control == generate || control == selection || control == keyStatus));
            return row;
        }
        void Add(params Control[] controls)
        {
            if (controls.Length == 1)
            {
                if (controls[0] is Label label) label.Wrap = WrapMode.Word;
                fullWidthControls.Add(controls[0]);
                section.AddRow(controls[0]);
                return;
            }
            section.AddRow(Row(controls));
        }
        Add(new Label { Text = "JOHO  /  SITE", Style = UiFix.Title });
        Add(keyStatus, settings);
        settings.Click += (_, _) => SiteKeyDialog.Show(RhinoDoc.FromRuntimeSerialNumber(DocumentSerialNumber), new KeySection());
        issueKey.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("https://www.vworld.kr/dev/v4apiRefer.do") { UseShellExecute = true }); }
            catch { status.Text = "기본 브라우저를 열지 못했습니다. V-WORLD 디지털트윈국토에서 API 인증키를 발급받으세요."; }
        };
        Add(address, search);
        Add(candidates);
        mapPlaceholder.AddRow(mapNotice);
        mapPlaceholder.AddRow(issueKey);
        fullWidthControls.Add(mapNotice);
        fullWidthControls.Add(issueKey);
        Add(mapPlaceholder);
        Add(map);
        Add(modelControls);
        section = modelControls;
        Add(new Label { Text = "지도: 드래그 이동 · 휠 또는 +/− 확대·축소 · 클릭 필지 추가/해제  |  출처: 국토교통부 · VWorld", Style = UiFix.Small });
        Add(selection, clearParcels);
        Add(selectedParcels);
        TableLayout SettingRow(Label title, Control input)
        {
            title.Width = 152; title.VerticalAlignment = VerticalAlignment.Center;
            return new() { Spacing = new Size(8, 0), Rows = { new TableRow(title, new TableCell(input, true)) } };
        }
        // Keep the same title column in the basic and advanced sections.
        void Setting(string title, Control input) => section.AddRow(SettingRow(new Label { Text = title }, input));
        void NamedSetting(Label title, Control input) => section.AddRow(SettingRow(title, input));
        Setting("가로 (m)", width);
        Setting("세로 (m)", depth);
        Setting("근접 영역", useNearRegion);
        Add(nearSettings);
        section = nearSettings;
        Setting("근접 반경 배수", nearRatio);
        Setting("입체 깊이 (m)", nearDepth);
        Setting("근접 건물 파라펫", parapets);
        Setting("파라펫 폭 (mm)", parapetWidth);
        Setting("파라펫 높이 (mm)", parapetHeight);
        Setting("Contour · 계단식 지형", contour);
        Setting("Contour 간격 (m)", contourInterval);
        section = modelControls;
        advanced.Content = advancedSettings;
        Add(advanced);
        section = advancedSettings;
        NamedSetting(terrainFormatTitle, terrainFormat);
        NamedSetting(buildingFormatTitle, buildingFormat);
        Setting("지형 표본 간격", level);
        Add(terrainSize);
        Add(new Label { Text = "도로", Style = UiFix.Strong });
        Setting("도로 표시", showRoads);
        Setting("땅과 도로 분리", separateRoads);
        Setting("도로 내리기", lowerRoads);
        Setting("내림값 (mm)", roadDrop);
        Add(new Label { Text = "건물", Style = UiFix.Strong });
        Setting("건물과 기초 분리", separateFoundations);
        Setting("층당 높이 (m)", floorHeight);
        Setting("기본 높이 (m)", unknownHeight);
        Setting("제외 면적 (m² 미만)", minArea);
        section = layout;
        Add(jobSummary);
        Add(status);
        Add(inputIssue);
        Add(calculate, generate, cancel);
        Add(new Label { Text = "\n주의\n아래 지형은 VWorld 고도 격자로 생성하며, 측량 자료가 아닙니다. 상세 레벨은 지역에 따라 제공되지 않을 수 있습니다.", Style = UiFix.Small });
        Add(new Expander { Header = "토지이용계획", Padding = new Padding(0), Expanded = false, Content = regulation });
        // 세로로 남는 자리는 맨 아래가 갖는다. 없으면 줄 사이가 벌어진다.
        layout.AddRow(null);
        var scroll = new Scrollable { Content = layout, Border = BorderType.None };
        Content = scroll;
        Size = new Size(440, 850);
        int previousContentWidth = -1;
        void FitContentWidth()
        {
            int viewportWidth = scroll.ClientSize.Width > 0 ? scroll.ClientSize.Width : ClientSize.Width;
            int contentWidth = Math.Max(1, viewportWidth - (layout.Padding?.Horizontal ?? 0));
            if (contentWidth == previousContentWidth) return;
            previousContentWidth = contentWidth;
            // A scrollable asks its content for an unconstrained preferred size.
            // Explicit viewport widths let long messages wrap instead of widening
            // the entire document when a validation error changes their text.
            layout.Width = viewportWidth;
            foreach (var control in fullWidthControls) control.Width = contentWidth;
            regulation.Fit(contentWidth);
            if (scroll.ScrollPosition.X != 0)
                scroll.ScrollPosition = new Point(0, scroll.ScrollPosition.Y);
        }
        scroll.SizeChanged += (_, _) => FitContentWidth();
        SizeChanged += (_, _) => FitContentWidth();
        FitContentWidth();
        search.Click += (_, _) => Go(() => Run(Search));
        address.TextChanged += (_, _) => ClearSearchResults();
        address.KeyDown += (_, e) => { if (e.Key == Keys.Enter && !busy) Go(() => Run(Search)); };
        candidates.SelectedIndexChanged += (_, _) =>
        {
            if (busy || candidates.SelectedIndex < 0 || candidates.SelectedIndex >= found.Count) return;
            var candidate = found[candidates.SelectedIndex];
            Go(() => Run(async ct =>
            {
                candidates.SelectedIndex = -1;
                await Select(Need(await data.ParcelAsync(candidate.Pnu, ct)), false, true, ct);
                ClearSearchResults();
            }));
        };
        clearParcels.Click += (_, _) => Go(() => Run(ct => SetSelection(Array.Empty<GeoFeature>(), false, ct)));
        calculate.Click += (_, _) => StartPreparation();
        generate.Click += (_, _) => { if (!closed && !busy) work?.Create(); };
        cancel.Click += (_, _) => CancelCurrent();
        width.ValueChanged += (_, _) => { if (!updatingRange) Go(RefreshOverlay); };
        depth.ValueChanged += (_, _) => { if (!updatingRange) Go(RefreshOverlay); };
        useNearRegion.CheckedChanged += (_, _) => { RefreshNearControls(); Go(RefreshOverlay); };
        contour.CheckedChanged += (_, _) => { RefreshNearControls(); Go(RefreshOverlay); };
        parapets.CheckedChanged += (_, _) => RefreshNearControls();
        showRoads.CheckedChanged += (_, _) => RefreshRoadControls();
        separateRoads.CheckedChanged += (_, _) => RefreshRoadControls();
        lowerRoads.CheckedChanged += (_, _) => RefreshRoadControls();
        level.SelectedIndexChanged += (_, _) => Go(RefreshOverlay);
        foreach (var number in new[] { contourInterval, nearRatio, nearDepth, unknownHeight, floorHeight, minArea, roadDrop, parapetWidth, parapetHeight })
            number.ValueChanged += (_, _) => Go(RefreshOverlay);
        GotFocus += (_, _) => tileCache.Clear();
        map.MessageReceived += message => Go(() => ProcessMapMessage(message));
        Load += (_, _) => { Listen(); FitContentWidth(); };
        SetBusy(false);
    }

    public uint DocumentSerialNumber { get; }

    public void PanelShown(uint documentSerialNumber, ShowPanelReason reason) { Listen(); Go(RefreshMapView); }
    public void PanelHidden(uint documentSerialNumber, ShowPanelReason reason) => StopListening();
    public void PanelClosing(uint documentSerialNumber, bool onCloseDocument) => StopListening();

    // Label의 정렬은 화면에 올라올 때 다시 풀린다(UiFix).
    protected override void OnLoadComplete(EventArgs e)
    {
        base.OnLoadComplete(e);
        UiFix.LeftAlignLabels(this);
    }

    protected override void OnUnLoad(EventArgs e)
    {
        StopListening();
        base.OnUnLoad(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !closed)
        {
            StopListening();
            closed = true;
            operation?.Cancel();
            lifetime.Cancel();
            ResetMapRequests();
        }
        base.Dispose(disposing);
    }

    /// <summary>화면의 일 하나. 여기서 빠져나간 예외는 Rhino를 멈추게 하므로 모두 글로 바꾼다.</summary>
    private async void Go(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (!closed && !PreserveJobSummary) status.Text = "작업을 완료하지 못했습니다: " + error.GetType().Name; }
    }

    // ── 키와 연산의 상태 ──────────────────────────────────────────

    private void Listen()
    {
        if (closed) return;
        if (!attached)
        {
            attached = true;
            keys.Changed += OnKeyChanged;
            SiteWork.Changed += OnWorkChanged;
        }
        ShowKeyStatus();
        ShowWork();
    }

    private void StopListening()
    {
        if (!attached) return;
        attached = false;
        keys.Changed -= OnKeyChanged;
        SiteWork.Changed -= OnWorkChanged;
        regulation.CancelPending();
    }

    private void OnKeyChanged() => Application.Instance.AsyncInvoke(() => { if (!closed && attached) ShowKeyStatus(); });

    private void OnWorkChanged(uint document)
    {
        if (document == DocumentSerialNumber && !closed) ShowWork();
    }

    private void ShowKeyStatus()
    {
        try { keys.Contains(); }
        catch (Exception)
        {
            keyStatus.Text = "VWorld KEY · 저장소 접근 실패";
            ApplyKeyAvailability(false, "KEY 저장소에 접근하지 못했습니다. 상단 Setting에서 저장소 접근과 KEY 등록 상태를 확인하세요.");
            return;
        }
        var state = keys.State;
        keyStatus.Text = SitePanelText.KeyStatus(state);
        ApplyKeyAvailability(state is VWorldKeyStatus.Registered or VWorldKeyStatus.Validated or VWorldKeyStatus.ValidationFailed,
            "지도를 사용하려면 상단 Setting에서 VWorld KEY를 입력하고 저장하세요. KEY가 없다면 ‘V-WORLD 디지털트윈국토 · API 인증키 발급’을 여세요.");
    }

    private void ApplyKeyAvailability(bool available, string notice)
    {
        long revision = keys.Revision;
        bool reload = available && (!keyAvailable || mapKeyRevision != revision);
        bool wasAvailable = keyAvailable;
        keyAvailable = available;
        map.Visible = available;
        mapPlaceholder.Visible = !available;
        issueKey.Visible = !available;
        mapNotice.Text = notice;
        modelControls.Enabled = available;
        if (!available)
        {
            operation?.Cancel();
            if (wasAvailable) ResetMapRequests();
            ClearSearchResults();
        }
        SetBusy(busy);
        if (!reload) return;
        mapKeyRevision = revision;
        ResetMapRequests();
        tileRequests = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Joho.Site.TopoMap.html");
        if (stream == null)
        {
            map.Visible = false; mapPlaceholder.Visible = true;
            mapNotice.Text = "지도 화면 리소스를 찾지 못했습니다. JOHO 설치를 확인하세요.";
            return;
        }
        using var reader = new StreamReader(stream);
        map.LoadHtml(reader.ReadToEnd().Replace("__AHA_MAP_GENERATION__", mapGeneration.ToString(CultureInfo.InvariantCulture)));
    }

    private void ShowWork()
    {
        bool wasLocked = shownLocked;
        work = SiteWork.Current(DocumentSerialNumber);
        shownLocked = JobLocked;
        if (JobLocked) inputIssue.Visible = false;
        if (work is null)
        {
            jobSummary.Visible = false;
            SetBusy(busy);
            Go(wasLocked ? RefreshMapView : RefreshOverlay);
            return;
        }
        if (JobLocked) operation?.Cancel();
        jobSummary.Text = work.Input;
        jobSummary.Visible = JobLocked;
        status.Text = work.Message;
        SetBusy(busy);
        if (wasLocked && !JobLocked) Go(RefreshMapView);
    }

    private bool PreserveJobSummary => work is not null;

    private void ResetMapRequests()
    {
        mapReady = false;
        mapGeneration++;
        tileSequence = 0;
        tileRequests?.Cancel(); tileRequests?.Dispose(); tileRequests = null;
        tileCache.Clear();
    }

    private static NumericStepper Number(double value, double min, double max, double increment, int decimalPlaces = 1) =>
        new() { DecimalPlaces = decimalPlaces, MinValue = min, MaxValue = max, Increment = increment, Value = value, Width = 100 };

    /// <summary>읽은 값. 읽지 못했으면 알림이 그대로 상태 자리에 나온다.</summary>
    private static T Need<T>(SiteAnswer<T> answer) where T : class =>
        answer.Value ?? throw new InvalidOperationException(answer.Notice ?? "작업을 완료하지 못했습니다.");

    private async Task Run(Func<CancellationToken, Task> action)
    {
        if (busy || JobLocked || closed || !keyAvailable) return;
        operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        operation.CancelAfter(TimeSpan.FromMinutes(10));
        SetBusy(true);
        try { await action(operation.Token); }
        catch (OperationCanceledException) { if (!closed && !JobLocked) status.Text = "취소되었거나 요청 시간이 초과되었습니다."; }
        catch (Exception error)
        {
            // Provider exceptions deliberately contain no URL, key or response body.
            if (!closed && !JobLocked) status.Text = error is InvalidOperationException || error is ArgumentException || error is InvalidDataException
                ? error.Message : "작업을 완료하지 못했습니다: " + error.GetType().Name;
        }
        finally { operation.Dispose(); operation = null; if (!closed) SetBusy(false); }
    }

    private void SetBusy(bool value)
    {
        busy = value;
        bool locked = value || JobLocked || !keyAvailable;
        modelControls.Visible = !JobLocked;
        map.Visible = keyAvailable && !JobLocked;
        address.Visible = search.Visible = !JobLocked;
        if (JobLocked) candidates.Visible = false;
        search.Enabled = !locked; address.Enabled = !locked; settings.Enabled = true;
        candidates.Enabled = !locked; calculate.Enabled = !locked && target != null && validRange;
        generate.Enabled = !value && work is { State: SiteWorkState.Ready };
        selectedParcels.Enabled = !locked;
        clearParcels.Enabled = !locked && target != null;
        width.Enabled = depth.Enabled = level.Enabled = unknownHeight.Enabled = floorHeight.Enabled = minArea.Enabled = terrainFormat.Enabled = buildingFormat.Enabled = !locked;
        showRoads.Enabled = separateFoundations.Enabled = !locked;
        RefreshRoadControls();
        RefreshNearControls();
        map.Enabled = !locked;
        cancel.Text = work is { State: SiteWorkState.Ready } ? "준비 결과 폐기" : "취소";
        cancel.Enabled = value || work is { State: SiteWorkState.Running or SiteWorkState.Ready };
    }

    private void RefreshRoadControls()
    {
        separateRoads.Enabled = keyAvailable && !busy && !JobLocked && showRoads.Checked == true;
        lowerRoads.Enabled = keyAvailable && !busy && !JobLocked && showRoads.Checked == true && separateRoads.Checked == true;
        roadDrop.Enabled = lowerRoads.Enabled && lowerRoads.Checked == true;
    }

    private void RefreshNearControls()
    {
        useNearRegion.Enabled = keyAvailable && !busy && !JobLocked;
        bool enabled = useNearRegion.Checked == true;
        nearSettings.Visible = enabled;
        nearRatio.Enabled = nearDepth.Enabled = contour.Enabled = keyAvailable && !busy && !JobLocked && enabled;
        contourInterval.Enabled = contour.Enabled && contour.Checked == true;
        terrainFormatTitle.Text = enabled ? "원경 지형·도로 형식" : "지형·도로 형식";
        buildingFormatTitle.Text = enabled ? "원경 건물 형식" : "건물 형식";
        parapets.Enabled = contour.Enabled;
        parapetWidth.Enabled = parapetHeight.Enabled = parapets.Enabled && parapets.Checked == true;
    }

    // ── 대지 고르기 ──────────────────────────────────────────────

    private async Task Search(CancellationToken ct)
    {
        ClearSearchResults();
        status.Text = "주소 후보를 조회하고 있습니다…";
        var answer = await data.SearchAsync(address.Text.Trim(), ct);
        ct.ThrowIfCancellationRequested();
        found = Need(answer);
        candidates.DataStore = found.Select(x => x.Label).ToList();
        candidates.SelectedIndex = -1;
        candidates.Visible = found.Count > 0;
        status.Text = found.Count == 0 ? "검색 결과가 없습니다. 도로명 또는 지번 주소를 입력하세요." : $"주소 후보 {found.Count}개. 목록에서 추가할 필지를 선택하세요. 기존 선택은 유지됩니다.";
    }

    private void ClearSearchResults()
    {
        candidates.Visible = false;
        candidates.SelectedIndex = -1;
        candidates.DataStore = Array.Empty<string>();
        found = Array.Empty<AddressCandidate>();
    }

    private void RefreshSelectedParcels(LocalProjection? projection = null)
    {
        selectedParcels.Items.Clear();
        selectedParcels.Visible = target != null;
        clearParcels.Visible = target != null;
        regulation.SetParcels(target?.Parcels ?? Array.Empty<GeoFeature>());
        if (target == null || projection == null) return;
        foreach (var parcel in target.Parcels)
        {
            var parcelKey = ParcelKey(parcel);
            var label = new Label
            {
                Text = $"{(string.IsNullOrWhiteSpace(parcel.Pnu) ? parcel.Id : parcel.Pnu)}  ·  {Geo.Area(parcel, projection):N1} m²",
                VerticalAlignment = VerticalAlignment.Center,
            };
            var remove = new Button { Text = "해제", ToolTip = "이 필지를 선택에서 해제합니다." };
            remove.Click += (_, _) => Go(() => Run(ct => Remove(parcelKey, ct)));
            selectedParcels.Items.Add(new StackLayout
            {
                Orientation = Orientation.Horizontal, Spacing = 8,
                VerticalContentAlignment = VerticalAlignment.Center,
                Items = { new StackLayoutItem(label, true), remove },
            });
        }
        UiFix.LeftAlignLabels(selectedParcels);
    }

    private static string ParcelKey(GeoFeature parcel) =>
        string.IsNullOrWhiteSpace(parcel.Pnu) ? "id:" + parcel.Id : "pnu:" + parcel.Pnu;

    private async Task Select(GeoFeature parcel, bool toggle, bool fitMap, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var parcels = target?.Parcels.ToList() ?? new List<GeoFeature>();
        int existing = parcels.FindIndex(p => ParcelKey(p) == ParcelKey(parcel));
        if (existing >= 0)
        {
            if (!toggle) { status.Text = "이미 선택한 필지입니다. 지도에서 다시 클릭하거나 목록에서 해제할 수 있습니다."; return; }
            parcels.RemoveAt(existing);
        }
        else parcels.Add(parcel);
        await SetSelection(parcels, fitMap, ct);
    }

    private Task Remove(string parcelKey, CancellationToken ct) =>
        SetSelection(target?.Parcels.Where(p => ParcelKey(p) != parcelKey).ToArray() ?? Array.Empty<GeoFeature>(), false, ct);

    private async Task SetSelection(IReadOnlyList<GeoFeature> parcels, bool fitMap, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (parcels.Count == 0)
        {
            target = null; origin = null; validRange = false;
            RefreshSelectedParcels();
            selection.Text = Prompt;
            terrainSize.Text = "대지 미선택";
            status.Text = "선택한 필지를 모두 해제했습니다.";
            await RefreshOverlay();
            return;
        }
        var centre = SiteReader.Centre(parcels);
        var projection = new LocalProjection(centre);
        var combined = SiteSelection.Create(parcels, projection);
        target = combined; origin = centre;
        FitRangeToSelection(projection);
        RefreshSelectedParcels(projection);
        selection.Text = $"선택 필지 {combined.Parcels.Count}개 · 대지 구역 {combined.Components.Count}개 · 합친 면적 {Geo.Area(combined.Boundary, projection):N1} m²";
        await RefreshOverlay();
        if (fitMap)
        {
            var fitPoints = combined.Boundary.Polygons.SelectMany(p => p).SelectMany(r => r).ToArray();
            await Script("aha.fit(" + JsonSerializer.Serialize(new
            {
                bounds = new[] { fitPoints.Min(p => p.Lon), fitPoints.Min(p => p.Lat), fitPoints.Max(p => p.Lon), fitPoints.Max(p => p.Lat) },
            }) + ");");
        }
        if (validRange && !PreserveJobSummary) status.Text = "연산 가능";
    }

    // ── 범위와 옵션 ──────────────────────────────────────────────

    private async Task RefreshOverlay()
    {
        if (closed || JobLocked) return;
        inputIssue.Visible = false;
        if (target == null || origin == null)
        {
            validRange = false;
            calculate.Enabled = false;
            ShowInputIssue("대지 미선택");
            await Script("aha.overlay({rings:[],parcels:[],nearRings:[],bounds:null});");
            return;
        }
        IReadOnlyList<IReadOnlyList<GeoPoint>> nearRings = Array.Empty<IReadOnlyList<GeoPoint>>();
        GeoBounds? bounds = null;
        bool nearValid = true;
        try
        {
            var projection = new LocalProjection(origin);
            ValidateRange(projection);
            bounds = SiteReader.BoundsFor(origin, width.Value, depth.Value);
            BuildingRules.Validate(ReadOptions());
            if (useNearRegion.Checked == true)
            {
                nearRings = EditRegion.CreateUnbounded(target, projection, nearRatio.Value).Rings;
                EditRegion.Create(target, projection, bounds, nearRatio.Value);
            }
            var plan = TerrainClient.Plan(bounds, level.SelectedIndex + 12);
            terrainSize.Text = $"지형 {plan.TileCount}타일 · 예상 높이 표본 {plan.MeshVertices:N0}개";
            validRange = true;
            if (!PreserveJobSummary && !busy) status.Text = "연산 가능";
        }
        catch (ArgumentException error)
        {
            validRange = false; nearValid = false;
            ShowInputIssue(error.Message);
        }
        calculate.Enabled = keyAvailable && !busy && validRange;
        await Script("aha.overlay(" + JsonSerializer.Serialize(new
        {
            rings = target.Boundary.Polygons.SelectMany(p => p).Select(r => r.Select(p => new[] { p.Lon, p.Lat })),
            parcels = target.Parcels.Select(parcel => new
            {
                id = ParcelKey(parcel),
                polygons = parcel.Polygons.Select(p => p.Select(r => r.Select(point => new[] { point.Lon, point.Lat }))),
            }),
            nearRings = nearRings.Select(r => r.Select(p => new[] { p.Lon, p.Lat })), nearValid,
            bounds = bounds is null ? null : new[] { bounds.West, bounds.South, bounds.East, bounds.North },
        }) + ");");
    }

    private void ShowInputIssue(string message)
    {
        if (!PreserveJobSummary) status.Text = message;
        else { inputIssue.Text = message; inputIssue.Visible = true; }
    }

    private void FitRangeToSelection(LocalProjection projection)
    {
        var required = SiteReader.ParcelRange(target!, projection);
        // Only selecting parcels may enlarge the extent. Writing Value during
        // a ValueChanged callback also replaces the native text being edited.
        updatingRange = true;
        try
        {
            if (width.Value < required.Width) width.Value = Math.Min(SiteRequest.MaximumRange, required.Width);
            if (depth.Value < required.Depth) depth.Value = Math.Min(SiteRequest.MaximumRange, required.Depth);
        }
        catch (ArgumentException) { } // 칸에 잘못된 글이 있다. RefreshOverlay가 그 까닭을 보인다.
        finally { updatingRange = false; }
    }

    private void ValidateRange(LocalProjection projection)
    {
        var required = SiteReader.ParcelRange(target!, projection);
        if (required.Width > SiteRequest.MaximumRange || required.Depth > SiteRequest.MaximumRange)
            throw new ArgumentException($"모델 범위 초과 · 최소 {required.Width:N1} × {required.Depth:N1} m / 최대 3,000 × 3,000 m");
        if (width.Value < required.Width || depth.Value < required.Depth)
            throw new ArgumentException($"모델 범위 부족 · 최소 {Math.Max(50, required.Width):N1} × {Math.Max(50, required.Depth):N1} m");
    }

    private ModelOptions ReadOptions() => new(UnknownHeight: unknownHeight.Value, FloorHeight: floorHeight.Value, MinArea: minArea.Value,
        RoadDropMetres: roadDrop.Value / 1000, TerrainAsNurbs: terrainFormat.SelectedIndex == 1,
        BuildingsAsNurbs: buildingFormat.SelectedIndex == 1, SeparateRoads: separateRoads.Checked == true,
        LowerRoads: lowerRoads.Checked == true, IncludeRoads: showRoads.Checked == true,
        UseNearRegion: useNearRegion.Checked == true, NearRatio: nearRatio.Value, NearDepthMetres: nearDepth.Value,
        Contour: useNearRegion.Checked == true && contour.Checked == true,
        ContourIntervalMetres: contourInterval.Value, SeparateFoundations: separateFoundations.Checked == true,
        Parapets: parapets.Checked == true, ParapetWidthMetres: parapetWidth.Value / 1000, ParapetHeightMetres: parapetHeight.Value / 1000);

    // ── 연산과 생성 ──────────────────────────────────────────────

    private void StartPreparation()
    {
        if (closed || busy || JobLocked || !keyAvailable || origin is null || target is null) return;
        // Commit the native numeric editor before reading and locking its value.
        cancel.Enabled = true;
        cancel.Focus();
        try
        {
            width.Commit(); depth.Commit();
            ValidateRange(new LocalProjection(origin));
            var doc = RhinoDoc.FromRuntimeSerialNumber(DocumentSerialNumber) ?? throw new InvalidOperationException("대상 Rhino 문서가 없습니다.");
            // 지도에서 받은 경계를 그대로 준다(다시 읽지 않는다). 그 밖은 joho_site_create와 같은 부탁이다.
            SiteWork.Start(doc, new SiteRequest(target.Parcels.Select(p => p.Pnu).ToArray())
            {
                Parcels = target.Parcels, WidthMetres = width.Value, DepthMetres = depth.Value, TerrainLevel = level.SelectedIndex + 12, Options = ReadOptions(),
            }, builder);
            ShowWork();
        }
        catch (Exception error) { status.Text = SiteWork.Explain(error); SetBusy(busy); }
    }

    private void CancelCurrent()
    {
        if (closed) return;
        if (JobLocked) work!.Cancel();
        else operation?.Cancel();
    }

    // ── 지도 ─────────────────────────────────────────────────────

    private async Task ProcessMapMessage(string message)
    {
        try
        {
            if (closed || !keyAvailable) return;
            using var json = JsonDocument.Parse(message);
            var root = json.RootElement;
            if (!root.TryGetProperty("generation", out var pageGeneration)
                || pageGeneration.GetString() != mapGeneration.ToString(CultureInfo.InvariantCulture)) return;
            string? type = root.GetProperty("type").GetString();
            if (type != "ready" && !mapReady) return;
            switch (type)
            {
                case "ready":
                    if (mapReady) return;
                    mapReady = true;
                    await Script("aha.center(" + JsonSerializer.Serialize(new
                    {
                        lon = origin?.Lon ?? 126.9782, lat = origin?.Lat ?? 37.5666,
                        zoom = origin == null ? 16 : 17,
                    }) + ");");
                    await RefreshOverlay();
                    break;
                case "tiles":
                    if (JobLocked) return;
                    var tiles = root.GetProperty("tiles").EnumerateArray().Select(x => (z: x.GetProperty("z").GetInt32(), x: x.GetProperty("x").GetInt32(), y: x.GetProperty("y").GetInt32())).ToArray();
                    if (tiles.Length > 30 || tileRequests is null) return;
                    var generation = mapGeneration;
                    var sequence = ++tileSequence;
                    var tileToken = tileRequests.Token;
                    await Task.WhenAll(tiles.Select(t => LoadTile(t.z, t.x, t.y, generation, sequence, tileToken)));
                    break;
                case "pick":
                    if (busy || JobLocked) return;
                    var point = new GeoPoint(root.GetProperty("lon").GetDouble(), root.GetProperty("lat").GetDouble());
                    if (point.Lon < 124 || point.Lon > 132 || point.Lat < 33 || point.Lat > 39) { status.Text = "한국 영역의 필지를 선택하세요."; return; }
                    await Run(async ct =>
                    {
                        status.Text = "선택 지점의 필지를 조회하고 있습니다…";
                        await Select(Need(await data.ParcelAtAsync(point.Lon, point.Lat, ct)), true, false, ct);
                    });
                    break;
                case "remove":
                    if (busy || JobLocked) return;
                    var id = root.GetProperty("id").GetString();
                    if (id != null) await Run(ct => Remove(id, ct));
                    break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (!closed && !PreserveJobSummary) status.Text = "지도 처리 실패: " + error.GetType().Name; }
    }

    private async Task RefreshMapView()
    {
        if (closed || !keyAvailable || JobLocked) return;
        await RefreshOverlay();
        await Script("aha.refresh();");
    }

    private async Task LoadTile(int z, int x, int y, int generation, int sequence, CancellationToken ct)
    {
        if (z < 7 || z > 19 || x < 0 || y < 0 || x >= (1 << z) || y >= (1 << z)) return;
        bool Stale() => generation != mapGeneration || sequence != tileSequence || closed || !keyAvailable;
        try { await tileSlots.WaitAsync(ct); }
        catch (OperationCanceledException) { return; }
        try
        {
            if (Stale()) return;
            var id = $"{z}/{x}/{y}";
            if (!tileCache.TryGetValue(id, out var image))
            {
                var bytes = Need(await data.TileAsync(z, x, y, ct));
                if (Stale()) return;
                image = "data:image/png;base64," + Convert.ToBase64String(bytes);
                if (tileCache.Count > 150) tileCache.Clear();
                tileCache[id] = image;
            }
            if (!Stale()) await Script("aha.tile(" + JsonSerializer.Serialize(id) + "," + JsonSerializer.Serialize(image) + ");");
        }
        catch (OperationCanceledException) { }
        catch (Exception) { if (!Stale() && !PreserveJobSummary) status.Text = "일부 배경지도를 받지 못했습니다. 키와 연결을 확인하세요."; }
        finally { tileSlots.Release(); }
    }

    private async Task Script(string body)
    {
        if (closed || !keyAvailable || !mapReady) return;
        if (sendMap is not null) await sendMap(body);
        else await map.ExecuteScriptAsync(body + " return 'ok';");
    }
}
