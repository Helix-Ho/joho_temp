using System.Globalization;
using System.Runtime.InteropServices;
using Eto.Drawing;
using Eto.Forms;
using Joho.UI;
using Rhino;
using Rhino.UI;

namespace Joho.Sun;

using Pen = Eto.Drawing.Pen;

/// <summary>
/// 해 도구의 패널. 문서마다 하나씩 만들어진다. 화면(구성, 차례, 글, 기본값, 켜고 끄는 조건)은 원본(SunMotion의 MotionWindow)을 그대로 옮긴 것이고,
/// 하는 일은 SunService가 한다(MCP와 같은 코드). 원본과 달라진 곳은 docs/SUN.md의 '패널'.
/// </summary>
[Guid("5E0C2B7F-93D4-4C1A-8A6E-71F2B0D4C983")]
public sealed class SunPanel : Panel, IPanel
{
    private const int PresetWidth = 67, PresetHeight = 24, LabelColumn = 104, Gap = 12, WideContent = 640, LeastContent = 412;
    private const string Length = "joho-sun-length", LengthStrong = "joho-sun-length-strong", Right = "joho-sun-right";
    private static readonly int[] ShadowSizes = { 1024, 2048, 4096, 8192, 16384 };

    private readonly DropDown mode = new(), style = new();
    private readonly Label shadowResolution = new() { Width = ClockInput.InputWidth };
    private readonly List<Button> shadowButtons = new();
    private int selectedShadow = 8192;
    private Font? presetFont, presetBoldFont;
    private readonly CheckBox saveFrames = new() { Text = "프레임 저장", Width = 108 };
    private readonly NumericStepper width = Number(320, 4096, 1280), videoHeight = Number(2, 4096, 720), footerPercent = Number(0, 50, 5);
    private readonly Slider footerSlider = new() { MinValue = 0, MaxValue = 50 };
    private readonly CheckBox viewportRatio = new() { Text = "뷰포트 비율", Width = 108, Checked = true };
    private Size lastOutputViewSize = Size.Empty;
    private readonly ColorButton face = new() { Width = 80 }, edge = new() { Width = 80 };
    private readonly Button location = new() { Text = "위치 · 북쪽 설정", Width = 132 };
    private readonly NumericStepper edgeWidth = Number(0, 10, 1), shadowStrength = Number(0, 100, 85), darkBrightness = Number(0, 255, 160);
    private readonly CheckBox stylePreview = new() { Text = "뷰에 임시 적용", Width = 108 };
    private readonly CheckBox ambient = new() { Text = "앰비언트 그림자", Width = 108 };
    private readonly DateTimePicker fixedDate = new(), startDate = new(), endDate = new();
    private readonly ClockInput startClock = new(), endClock = new(), fixedClock = new();
    private readonly TextBox holds = new(), folder = new(), folderName = new(), footerTitle = new();
    private readonly Slider shadowSlider = new() { MinValue = 0, MaxValue = 100 }, darkSlider = new() { MinValue = 0, MaxValue = 255 };
    private readonly NumericStepper minutes = Number(1, 1440, 10), days = Number(1, 3660, 1), fps = Number(1, 60, 10), pause = Number(0, 600, 2);
    private readonly Label context = new() { Style = UiFix.Strong }, sunInfo = new() { Wrap = WrapMode.Word }, summary = new() { Style = Length }, duration = new() { Style = LengthStrong };
    private readonly Label details = new(), holdLabel = new(), position = new() { Style = Right, Tag = "align" }, status = new() { Wrap = WrapMode.Word };
    private readonly Slider scrub = new();
    private readonly TimelineTicks ticks = new();
    private readonly Panel modeHost = new();
    private readonly Bitmap playIcon = TransportIcon(0), pauseIcon = TransportIcon(1), stopIcon = TransportIcon(2);
    private readonly TransportButton play = new() { ToolTip = "뷰포트 프리뷰 재생" }, stop = new() { ToolTip = "종료 · 원래 뷰 복원" };
    private readonly Button record = new() { Text = "MP4 만들기" }, browse = new() { Text = "찾기", Width = 65 };
    private readonly List<Control> editControls = new();
    private readonly UITimer contextTimer = new() { Interval = 1 };
    private readonly Control daily, calendar;
    private readonly bool remember;
    private bool updating, busy, attached, closing;
    private string timeHolds = "09:00, 12:00, 15:00, 18:00", dateHolds = "";
    private readonly HoursSection hours;
    private PreviewPlayer? player;
    private ExportJob? job;

    public static Guid PanelId => typeof(SunPanel).GUID;

    public MotionPlan? CurrentPlan { get; private set; }
    public uint DocumentSerialNumber { get; }
    private RhinoDoc? Document => RhinoDoc.FromRuntimeSerialNumber(DocumentSerialNumber);

    public SunPanel(uint documentSerialNumber) : this(documentSerialNumber, true) { }

    /// <param name="remember">false면 기억한 옵션을 읽지도 적지도 않는다(시험).</param>
    internal SunPanel(uint documentSerialNumber, bool remember)
    {
        DocumentSerialNumber = documentSerialNumber;
        this.remember = remember;
        UiFix.AddLabelStyles(this);
        Styles.Add<Label>(Length, l => { l.Font = new Font(SystemFont.Default, 13); l.VerticalAlignment = VerticalAlignment.Center; });
        Styles.Add<Label>(LengthStrong, l => { l.Font = new Font(SystemFont.Bold, 13); l.VerticalAlignment = VerticalAlignment.Center; });
        Styles.Add<Label>(Right, l => { l.TextAlignment = TextAlignment.Right; l.VerticalAlignment = VerticalAlignment.Center; });
        play.Image = playIcon; stop.Image = stopIcon;
        mode.DataStore = new[] { "시간 변화 · 날짜 고정", "날짜 변화 · 시각 고정" }; mode.SelectedIndex = 0;
        width.Increment = 2; width.Width = 100; videoHeight.Increment = 2; videoHeight.Width = 100; videoHeight.Enabled = false;
        videoHeight.ToolTip = "하단 정보란을 포함한 최종 영상의 세로 픽셀 수입니다.";
        viewportRatio.ToolTip = "켜면 뷰포트 비율을 유지합니다. 끄면 입력한 크기에 맞춰 중앙 기준으로 한 방향만 자릅니다.";
        shadowResolution.Text = "8192 px";
        shadowStrength.ToolTip = shadowSlider.ToolTip = "높일수록 태양과 주변 그림자가 진해집니다.";
        darkBrightness.ToolTip = darkSlider.ToolTip = "높일수록 빛을 직접 받지 않는 면이 밝아집니다. 앰비언트 그림자가 꺼져 있을 때 적용됩니다.";
        shadowResolution.ToolTip = "그림자 맵 크기입니다. 높일수록 GPU 메모리 사용량이 늘어납니다.";
        width.ToolTip = "현재 뷰를 이 크기로 그립니다.";
        style.DataStore = new[] { "단색 다이어그램", "현재 표시 모드 사용" }; style.SelectedIndex = 0;
        edgeWidth.Width = 54;
        foreach (var picker in new[] { fixedDate, startDate, endDate }) { picker.Mode = DateTimePickerMode.Date; picker.Width = ClockInput.InputWidth; }
        pause.DecimalPlaces = 1; pause.Increment = .5;

        daily = BuildDaily(); calendar = BuildCalendar(); modeHost.Content = daily;
        holdLabel.Width = LabelColumn; holdLabel.VerticalAlignment = VerticalAlignment.Center;
        var root = new DynamicLayout { Spacing = new Size(8, 10), Padding = new Padding(14) };
        root.AddRow(new Label { Text = "JOHO  /  SUN", Style = UiFix.Title });
        Stretch(context, w => w - 132 - Gap);
        root.AddRow(H(context, location)); root.AddRow(Stretch(sunInfo, w => w)); root.AddRow(Divider());
        editControls.Add(location); location.Click += (_, _) => EditLocation();
        root.AddRow(OptionSplit(H(LabelWidth("표시 스타일", LabelColumn), Stretch(style, w => Field(w))), stylePreview));
        root.AddRow(OptionSplit(H(LabelWidth("", LabelColumn), Appearance()), ambient));
        root.AddRow(Row("그늘 밝기", Level(darkSlider, darkBrightness)));
        root.AddRow(Row("그림자 진하기", Level(shadowSlider, shadowStrength)));
        root.AddRow(Row("그림자 해상도", Fold(shadowResolution, ShadowButtons())));
        root.AddRow(Row("변화 방식", Stretch(mode, w => w - LabelColumn - Gap))); root.AddRow(modeHost);
        root.AddRow(H(holdLabel, Stretch(holds, w => w - LabelColumn - Gap)));
        root.AddRow(Row("추가 정지", Tight(pause, L("초씩"), L("재생 속도"), fps, L("장 / 초"))));
        footerPercent.Width = 72;
        root.AddRow(Row("하단 정보 높이", H(Stretch(footerSlider, w => w - LabelColumn - Gap - 72 - 16 - 2 * Gap), footerPercent, L("%"))));
        root.AddRow(Row("영상 제목", Stretch(footerTitle, w => w - LabelColumn - Gap)));
        root.AddRow(Divider());
        var lengthRow = H(summary, duration); lengthRow.Height = 26;
        root.AddRow(H(Stretch(lengthRow, w => w - 26 * 2 - 2 * Gap), H(play, stop)));
        details.Height = 24; position.Height = 24; details.VerticalAlignment = VerticalAlignment.Center;
        root.AddRow(H(Stretch(details, w => w - 130 - Gap), Stretch(position, _ => 126)));
        scrub.MinValue = 0; scrub.MaxValue = 1; scrub.TickFrequency = int.MaxValue;
        var seekArea = new StackLayout { Orientation = Orientation.Vertical, Spacing = 0, HorizontalContentAlignment = HorizontalAlignment.Stretch, Items = { scrub, ticks } };
        root.AddRow(Stretch(seekArea, w => w)); fits.Add(w => ticks.Width = w);
        root.AddRow(Divider());
        root.AddRow(OptionSplit(H(LabelWidth("영상 크기", LabelColumn), Tight(L("가로"), width, L("세로"), videoHeight, L("px"))), viewportRatio));
        folderName.PlaceholderText = "자동: " + OutputNaming.Name("", DateTime.Now);
        root.AddRow(OptionSplit(Row("저장 이름", Stretch(folderName, w => Field(w))), saveFrames));
        root.AddRow(Row("저장 위치", H(Stretch(folder, w => w - LabelColumn - 65 - 2 * Gap), browse)));
        root.AddRow(Stretch(record, w => w)); root.AddRow(Stretch(status, w => w));
        root.AddRow(Divider());
        hours = new HoursSection(() => Document);
        fits.Add(hours.Fit);
        root.AddRow(new Expander { Header = "일조 시간 분석", Padding = new Padding(0), Expanded = false, Content = hours });
        root.AddRow(null);
        var scroll = new Scrollable { Content = root, Border = BorderType.None, ExpandContentWidth = false, ExpandContentHeight = false };
        Content = scroll;
        Size = new Size(WideContent + 60, 850);
        var fitted = -1;
        void FitWidth()
        {
            var view = scroll.ClientSize.Width > 0 ? scroll.ClientSize.Width : ClientSize.Width;
            var content = Math.Max(LeastContent, Math.Min(WideContent, view - root.Padding?.Horizontal ?? 0));
            if (content == fitted) return;
            fitted = content;
            foreach (var fit in fits) fit(content);
            root.Width = content + (root.Padding?.Horizontal ?? 0);
        }
        scroll.SizeChanged += (_, _) => FitWidth();
        SizeChanged += (_, _) => FitWidth();
        FitWidth();
        Wire();
        ApplyInitialOptions();
        contextTimer.Elapsed += (_, _) => Safe(() => { if (!busy) RefreshContext(); hours.Refresh(); });
        Load += (_, _) => Listen();
    }

    // ── 화면의 틀: 원본의 폭(640)이 기본이고, 패널이 좁으면 줄어들거나 아래로 접힌다 ───────────

    private readonly List<Action<int>> fits = new();

    private T Stretch<T>(T control, Func<int, int> size) where T : Control { fits.Add(w => control.Width = Math.Max(20, size(w))); return control; }

    /// <summary>이름표와 오른쪽 열(108) 사이의 칸. 좁으면 오른쪽 열이 아래로 접히므로 끝까지 쓴다.</summary>
    private static int Field(int w) => w >= WideContent ? 404 : w - LabelColumn - Gap;

    private static NumericStepper Number(double min, double max, double value) => new() { MinValue = min, MaxValue = max, Value = value, DecimalPlaces = 0, Increment = 1, Width = 82 };
    private static Label L(string s) => new() { Text = s, VerticalAlignment = VerticalAlignment.Center };
    private static Label LabelWidth(string text, int width) { var label = L(text); label.Width = width; return label; }
    private static StackLayout Row(string label, Control control) => H(LabelWidth(label, LabelColumn), control);

    private static StackLayout H(params Control[] controls)
    {
        var s = new StackLayout { Orientation = Orientation.Horizontal, Spacing = Gap, VerticalContentAlignment = VerticalAlignment.Center };
        foreach (var c in controls) s.Items.Add(c);
        return s;
    }

    /// <summary>좁으면 사이를 줄인다.</summary>
    private StackLayout Tight(params Control[] controls)
    {
        var s = H(controls);
        fits.Add(w =>
        {
            s.Spacing = w >= WideContent ? Gap : 5;
            foreach (var number in controls.OfType<NumericStepper>()) number.Width = w >= WideContent ? (number == width || number == videoHeight ? 100 : 82) : (number == width || number == videoHeight ? 84 : 70);
        });
        return s;
    }

    /// <summary>좁으면 둘째가 첫째 아래로 간다.</summary>
    private StackLayout Fold(Control first, Control second, int indent = 0)
    {
        var host = new Panel { Content = second };
        var s = H(first, host);
        fits.Add(w =>
        {
            var wide = w >= WideContent;
            s.Orientation = wide ? Orientation.Horizontal : Orientation.Vertical;
            s.Spacing = wide ? Gap : 6;
            host.Padding = new Padding(wide ? 0 : indent, 0, 0, 0);
        });
        return s;
    }

    private Control OptionSplit(Control left, Control right)
    {
        fits.Add(w => left.Width = w >= WideContent ? 520 : w);
        return Fold(left, right, LabelColumn + Gap);
    }

    private Control Level(Slider slider, NumericStepper number)
    {
        number.Width = 82;
        return H(Stretch(slider, w => w - LabelColumn - 82 - 2 * Gap), number);
    }

    private Control Divider()
    {
        var line = new Drawable { Height = 14 };
        line.Paint += (_, e) => { using var pen = new Pen(Color.FromArgb(190, 190, 190), 2); e.Graphics.DrawLine(pen, 0, 7, line.Width, 7); };
        return Stretch(line, w => w);
    }

    private Control Appearance()
    {
        var box = new PixelLayout();
        Label faceLabel = LabelWidth("면", 16), edgeLabel = LabelWidth("외곽선", 40), thicknessLabel = LabelWidth("두께", 28);
        foreach (var label in new[] { faceLabel, edgeLabel, thicknessLabel }) label.Height = 23;
        box.Add(faceLabel, 0, 0); box.Add(face, 24, 0); box.Add(edgeLabel, 145, 0); box.Add(edge, 193, 0); box.Add(thicknessLabel, 314, 0); box.Add(edgeWidth, 350, 0);
        fits.Add(w =>
        {
            var wide = w >= WideContent;
            box.Size = new Size(wide ? 404 : w - LabelColumn - Gap, 24);
            face.Width = edge.Width = wide ? 80 : 70;
            box.Move(face, wide ? 24 : 18, 0); box.Move(edgeLabel, wide ? 145 : 94, 0); box.Move(edge, wide ? 193 : 134, 0);
            box.Move(thicknessLabel, wide ? 314 : 210, 0); box.Move(edgeWidth, wide ? 350 : 240, 0);
        });
        return box;
    }

    private Control BuildDaily() => Stack(
        Row("고정 날짜", Fold(fixedDate, SeasonButtons(fixedDate))),
        Row("시간 범위", H(startClock, L("→"), endClock)),
        Row("촬영 간격", H(minutes, L("분마다 1장"))));

    private Control BuildCalendar() => Stack(
        Row("시작 날짜", Fold(startDate, SeasonButtons(startDate))),
        Row("종료 날짜", Fold(endDate, SeasonButtons(endDate))),
        Row("고정 시각", fixedClock),
        Row("촬영 간격", H(days, L("일마다 1장"))));

    private static Control Stack(params Control[] rows)
    {
        var d = new DynamicLayout { Spacing = new Size(8, 10) };
        foreach (var row in rows) d.AddRow(row);
        return d;
    }

    private StackLayout Buttons(List<Control> buttons, int narrow)
    {
        var s = H(buttons.ToArray());
        fits.Add(w => { s.Spacing = w >= WideContent ? Gap : 4; foreach (var b in buttons) b.Width = w >= WideContent ? PresetWidth : narrow; });
        return s;
    }

    private Control SeasonButtons(DateTimePicker picker)
    {
        var buttons = new List<Control>();
        string[] names = { "춘분", "하지", "추분", "동지" };
        for (var i = 0; i < 4; i++)
        {
            var season = i;
            var b = new Button { Text = names[i], Width = PresetWidth, Height = PresetHeight };
            b.Click += (_, _) => Safe(() =>
            {
                if (Document is not { } doc) return;
                var site = SunSite.Read(doc);
                picker.Value = Seasons.LocalDate((picker.Value ?? DateTime.Today).Year, season, site.UtcOffset, site.Latitude);
            });
            buttons.Add(b); editControls.Add(b);
        }
        return Buttons(buttons, PresetWidth);
    }

    private Control ShadowButtons()
    {
        var controls = new List<Control>();
        foreach (var size in ShadowSizes)
        {
            var b = new Button { Text = size.ToString(CultureInfo.InvariantCulture), Width = PresetWidth, Height = PresetHeight };
            presetFont ??= new Font(b.Font.Family, b.Font.Size, FontStyle.None);
            presetBoldFont ??= new Font(b.Font.Family, b.Font.Size, FontStyle.Bold);
            b.Click += (_, _) => { selectedShadow = size; DisplayChanged(); };
            shadowButtons.Add(b); editControls.Add(b); controls.Add(b);
        }
        return Buttons(controls, 55);
    }

    private static Bitmap TransportIcon(int kind)
    {
        var image = new Bitmap(18, 18, PixelFormat.Format32bppRgba);
        using var g = new Graphics(image);
        var ink = SystemColors.ControlText;
        g.Clear(Colors.Transparent);
        if (kind == 0) g.FillPolygon(ink, new PointF(5, 1), new PointF(17, 9), new PointF(5, 17));
        else if (kind == 1) { g.FillRectangle(ink, new RectangleF(3, 1, 4, 16)); g.FillRectangle(ink, new RectangleF(11, 1, 4, 16)); }
        else g.FillRectangle(ink, new RectangleF(2, 2, 14, 14));
        return image;
    }

    private void Wire()
    {
        shadowSlider.ValueChanged += (_, _) => { if (!updating) shadowStrength.Value = shadowSlider.Value; };
        darkSlider.ValueChanged += (_, _) => { if (!updating) darkBrightness.Value = darkSlider.Value; };
        footerSlider.ValueChanged += (_, _) => { if (!updating) footerPercent.Value = footerSlider.Value; };
        footerPercent.ValueChanged += (_, _) => { if (updating) return; updating = true; footerSlider.Value = (int)footerPercent.Value; updating = false; OutputChanged(); };
        editControls.AddRange(new Control[] { mode, fixedDate, startDate, endDate, startClock, endClock, fixedClock, minutes, days, fps, pause, holds, width, videoHeight, viewportRatio, folder, folderName, footerTitle, saveFrames, browse,
            style, face, edge, edgeWidth, ambient, stylePreview, shadowStrength, darkBrightness, shadowSlider, darkSlider, shadowResolution, footerSlider, footerPercent });
        mode.SelectedIndexChanged += ModeChanged;
        foreach (var p in new[] { fixedDate, startDate, endDate }) p.ValueChanged += (_, _) => OptionsChanged();
        foreach (var t in new[] { startClock, endClock, fixedClock }) t.ValueChanged += (_, _) => OptionsChanged();
        holds.TextChanged += (_, _) => OptionsChanged();
        foreach (var n in new[] { minutes, days, fps, pause }) n.ValueChanged += (_, _) => OptionsChanged();
        width.ValueChanged += (_, _) => OutputChanged(); videoHeight.ValueChanged += (_, _) => OutputChanged(); viewportRatio.CheckedChanged += (_, _) => OutputChanged();
        folder.TextChanged += (_, _) => { if (!updating) SaveOptions(); };
        folderName.TextChanged += (_, _) => OutputChanged(); footerTitle.TextChanged += (_, _) => OutputChanged();
        saveFrames.CheckedChanged += (_, _) => { if (!updating) SaveOptions(); };
        stylePreview.CheckedChanged += (_, _) => Safe(() =>
        {
            if (updating || busy) return;
            if (Playing is not null) { updating = true; stylePreview.Checked = true; updating = false; return; }
            ReleaseStyle(); SyncStylePreview();
        });
        face.Click += (_, _) => PickColor(face); edge.Click += (_, _) => PickColor(edge);
        style.SelectedIndexChanged += (_, _) => DisplayChanged(); edgeWidth.ValueChanged += (_, _) => DisplayChanged(); ambient.CheckedChanged += (_, _) => DisplayChanged();
        shadowStrength.ValueChanged += (_, _) => DisplayChanged(); darkBrightness.ValueChanged += (_, _) => DisplayChanged();
        scrub.ValueChanged += (_, _) => Safe(() => { if (updating || busy || CurrentPlan is null) return; var target = scrub.Value; EnsurePreview().Seek(target); });
        play.Click += (_, _) => Safe(() => { var p = EnsurePreview(); if (p.Playing) p.Pause(); else p.Play(); });
        stop.Click += (_, _) => Safe(() => { if (busy && job is not null) job.Cancel(); else { StopPreview(); updating = true; stylePreview.Checked = false; updating = false; } });
        record.Click += (_, _) => StartRecording();
        browse.Click += (_, _) => Safe(() =>
        {
            using var dialog = new SelectFolderDialog { Title = "영상 저장 폴더", Directory = folder.Text };
            if (dialog.ShowDialog(this) == DialogResult.Ok) folder.Text = dialog.Directory;
        });
    }

    private void ApplyInitialOptions()
    {
        if (Document is not { } doc) return;
        var defaults = SunService.Defaults(doc);
        try { SetOptions((remember ? SunSettings.Options : null) ?? defaults); }
        catch { SetOptions(defaults); }
    }

    /// <summary>화면의 일 하나. 여기서 빠져나간 예외는 Rhino를 멈추게 하므로 모두 글로 바꾼다.</summary>
    private void Safe(Action action)
    {
        try { action(); }
        catch (Exception error) { if (!closing) status.Text = error.Message; }
    }

    // ── 패널의 수명 ──────────────────────────────────────────────

    public void PanelShown(uint documentSerialNumber, ShowPanelReason reason) => Listen();

    /// <summary>다른 탭으로 가리거나 닫으면 미리보기를 그만두고 뷰를 되돌린다. 만들고 있는 영상은 이어 간다.</summary>
    public void PanelHidden(uint documentSerialNumber, ShowPanelReason reason) => StopListening();

    public void PanelClosing(uint documentSerialNumber, bool onCloseDocument)
    {
        StopListening();
        if (job is { Finished: false }) job.Cancel();
        hours.Stop();
    }

    private void Listen()
    {
        if (attached || closing) return;
        attached = true;
        SunService.Idle += OnIdle;
        contextTimer.Start();
        Safe(RefreshContext);
    }

    private void StopListening()
    {
        if (!attached) return;
        attached = false;
        SunService.Idle -= OnIdle;
        contextTimer.Stop();
        if (!busy) Safe(StopPreview);
        updating = true; stylePreview.Checked = false; updating = false;
        SunSettings.Flush();
    }

    private void OnIdle() { if (!closing && attached) Safe(SyncStylePreview); }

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
        if (disposing && !closing)
        {
            StopListening();
            closing = true;
            hours.Close();
            if (job is not null) { job.Changed -= JobChanged; job.Dispose(); }
            contextTimer.Dispose(); playIcon.Dispose(); pauseIcon.Dispose(); stopIcon.Dispose(); ticks.Release();
        }
        base.Dispose(disposing);
    }

    // ── 옵션 ────────────────────────────────────────────────────

    private void ModeChanged(object? sender, EventArgs e)
    {
        if (updating) return;
        var time = mode.SelectedIndex == 0;
        if (time) dateHolds = holds.Text; else timeHolds = holds.Text;
        updating = true; holds.Text = time ? timeHolds : dateHolds; updating = false;
        modeHost.Content = time ? daily : calendar;
        UiFix.LeftAlignLabels(this);
        OptionsChanged();
    }

    public MotionOptions OptionsFromUi() => new()
    {
        Mode = (MotionMode)mode.SelectedIndex, FixedDate = (fixedDate.Value ?? DateTime.Today).Date, StartDate = (startDate.Value ?? DateTime.Today).Date, EndDate = (endDate.Value ?? DateTime.Today).Date,
        StartClock = startClock.ClockText, EndClock = endClock.ClockText, FixedClock = fixedClock.ClockText, StepMinutes = (int)minutes.Value, StepDays = (int)days.Value,
        FramesPerSecond = (int)fps.Value, HoldSeconds = pause.Value, TimeHolds = mode.SelectedIndex == 0 ? holds.Text : timeHolds, DateHolds = mode.SelectedIndex == 1 ? holds.Text : dateHolds,
        Width = (int)width.Value, Height = (int)videoHeight.Value, ViewportRatio = viewportRatio.Checked == true, FooterPercent = (int)footerPercent.Value, OutputName = folderName.Text,
        ShadowResolution = selectedShadow, FooterTitle = footerTitle.Text, SaveFrames = saveFrames.Checked == true, OutputFolder = folder.Text, UseCurrentDisplay = style.SelectedIndex == 1,
        SurfaceColor = face.Text, EdgeColor = edge.Text, EdgeWidth = (int)edgeWidth.Value, ShadowStrength = (int)shadowStrength.Value, DarkBrightness = (int)darkBrightness.Value, AmbientShadows = ambient.Checked == true,
    };

    public void SetOptions(MotionOptions o)
    {
        updating = true;
        try
        {
            mode.SelectedIndex = (int)o.Mode; fixedDate.Value = o.FixedDate; startDate.Value = o.StartDate; endDate.Value = o.EndDate;
            startClock.ClockText = o.StartClock; endClock.ClockText = o.EndClock; fixedClock.ClockText = o.FixedClock; minutes.Value = o.StepMinutes; days.Value = o.StepDays;
            fps.Value = o.FramesPerSecond; pause.Value = o.HoldSeconds; timeHolds = o.TimeHolds; dateHolds = o.DateHolds; holds.Text = o.Mode == MotionMode.TimeOfDay ? timeHolds : dateHolds;
            width.Value = o.Width; videoHeight.Value = o.Height; viewportRatio.Checked = o.ViewportRatio; footerPercent.Value = o.FooterPercent; footerSlider.Value = o.FooterPercent; folderName.Text = o.OutputName;
            selectedShadow = ShadowSizes.Contains(o.ShadowResolution) ? o.ShadowResolution : 8192; footerTitle.Text = o.FooterTitle; saveFrames.Checked = o.SaveFrames; folder.Text = o.OutputFolder;
            style.SelectedIndex = o.UseCurrentDisplay ? 1 : 0; SetColor(face, o.SurfaceColor); SetColor(edge, o.EdgeColor); edgeWidth.Value = o.EdgeWidth;
            shadowStrength.Value = o.ShadowStrength; darkBrightness.Value = o.DarkBrightness; ambient.Checked = o.AmbientShadows; modeHost.Content = o.Mode == MotionMode.TimeOfDay ? daily : calendar;
        }
        finally { updating = false; }
        DisplayControls(); OptionsChanged();
    }

    private static void SetColor(ColorButton button, string hex)
    {
        var c = System.Drawing.ColorTranslator.FromHtml(hex);
        button.Set(hex.ToUpperInvariant(), Color.FromArgb(c.R, c.G, c.B), c.R + c.G + c.B > 380 ? Colors.Black : Colors.White);
    }

    private void PickColor(ColorButton button) => Safe(() =>
    {
        using var dialog = new ColorDialog { Color = button.Fill };
        if (dialog.ShowDialog(this) != DialogResult.Ok) return;
        var c = dialog.Color;
        SetColor(button, string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", (int)Math.Round(c.R * 255), (int)Math.Round(c.G * 255), (int)Math.Round(c.B * 255)));
        DisplayChanged();
    });

    private void DisplayControls()
    {
        videoHeight.Enabled = !busy && viewportRatio.Checked != true;
        var prior = updating; updating = true;
        try { shadowSlider.Value = (int)shadowStrength.Value; darkSlider.Value = (int)darkBrightness.Value; }
        finally { updating = prior; }
        var on = !busy && style.SelectedIndex == 0;
        shadowResolution.Text = selectedShadow + " px";
        foreach (var b in shadowButtons)
        {
            b.Enabled = on;
            var font = int.Parse(b.Text, CultureInfo.InvariantCulture) == selectedShadow ? presetBoldFont : presetFont;
            if (b.Font != font) b.Font = font;
        }
        face.Enabled = on; edge.Enabled = on; edgeWidth.Enabled = on; ambient.Enabled = on; shadowStrength.Enabled = on; shadowSlider.Enabled = on;
        darkBrightness.Enabled = on && ambient.Checked != true; darkSlider.Enabled = darkBrightness.Enabled;
    }

    private void DisplayChanged()
    {
        if (updating || busy) return;
        DisplayControls(); SaveOptions();
        Safe(() => { if (Playing is { } p) p.UpdateDisplay(OptionsFromUi()); else SyncStylePreview(); });
    }

    private void OptionsChanged()
    {
        if (updating || busy) return;
        if (Playing is not null) { updating = true; stylePreview.Checked = false; updating = false; }
        StopPreview();
        try
        {
            CurrentPlan = Timeline.Build(OptionsFromUi());
            holdLabel.Text = mode.SelectedIndex == 0 ? "멈출 시각" : "멈출 날짜";
            holds.PlaceholderText = mode.SelectedIndex == 0 ? "09:00, 12:00, 15:00, 18:00" : "03-20, 06-21 또는 2026-12-22";
            summary.Text = "예상 영상 길이"; duration.Text = Timeline.Duration(CurrentPlan.DurationSeconds);
            details.Text = "촬영 " + CurrentPlan.Frames.Count + "장  ·  주요 시점 " + CurrentPlan.HoldCount + "곳  ·  " + CurrentPlan.Options.FramesPerSecond + "장/초" + (CurrentPlan.IgnoredHolds > 0 ? "  ·  범위 밖 " + CurrentPlan.IgnoredHolds + "개 제외" : "");
            updating = true; scrub.MaxValue = Math.Max(1, CurrentPlan.Frames.Count - 1); scrub.Value = 0; updating = false;
            ticks.SetPlan(CurrentPlan);
            position.Text = Stamp(CurrentPlan.Start); position.ToolTip = Stamp(CurrentPlan.Start) + " → " + Stamp(CurrentPlan.End); details.ToolTip = details.Text;
            play.Enabled = true; record.Enabled = true; status.Text = "";
            UpdateOutputInfo(); SaveOptions(); SyncStylePreview();
        }
        catch (Exception error)
        {
            CurrentPlan = null; ticks.SetPlan(null); summary.Text = "설정을 확인하세요"; duration.Text = ""; position.Text = ""; details.Text = error.Message; details.ToolTip = error.Message;
            play.Enabled = false; record.Enabled = false;
        }
    }

    private static string Stamp(DateTime when) => when.ToString("yyyy.MM.dd HH:mm", CultureInfo.InvariantCulture);

    private void UpdateOutputInfo()
    {
        if (Document is not { } doc || doc.Views.ActiveView is not { } view) throw new InvalidOperationException("활성 뷰가 없습니다.");
        var size = view.ActiveViewport.Size;
        var output = OutputSize.Calculate((int)width.Value, (int)videoHeight.Value, viewportRatio.Checked == true, size.Width, size.Height, (int)footerPercent.Value);
        if (viewportRatio.Checked == true) { var prior = updating; updating = true; videoHeight.Value = output.Height; updating = prior; }
        videoHeight.Enabled = !busy && viewportRatio.Checked != true;
        OutputNaming.Name(folderName.Text, DateTime.Now);
    }

    private void OutputChanged()
    {
        if (updating || busy) return;
        videoHeight.Enabled = viewportRatio.Checked != true;
        if (CurrentPlan is null) { OptionsChanged(); return; }
        try
        {
            UpdateOutputInfo();
            var o = OptionsFromUi();
            CurrentPlan.Options.FooterPercent = o.FooterPercent; CurrentPlan.Options.Width = o.Width; CurrentPlan.Options.Height = o.Height; CurrentPlan.Options.ViewportRatio = o.ViewportRatio; CurrentPlan.Options.FooterTitle = o.FooterTitle;
            Playing?.UpdateOutput(o);
            play.Enabled = true; record.Enabled = true; status.Text = "";
            SaveOptions();
        }
        catch (Exception error) { play.Enabled = false; record.Enabled = false; status.Text = error.Message; }
    }

    private void SaveOptions() { if (remember) SunSettings.Remember(OptionsFromUi()); }

    // ── 위치 ────────────────────────────────────────────────────

    private void EditLocation() => Safe(() =>
    {
        if (Document is not { } doc || busy) return;
        var p = Playing;
        var playing = p is { Playing: true };
        p?.Pause();
        using (var dialog = new LocationDialog(doc)) { if (dialog.ShowModal(this)) ApplyLocation(doc, dialog); }
        if (playing && p is { IsDisposed: false }) p.Play();
    });

    private void ApplyLocation(RhinoDoc doc, LocationDialog dialog)
    {
        dialog.Apply(doc);
        if (Playing is { } p) p.Seek(p.Index);
        else if (SunService.StyleHeldBy(doc)) SunService.RefreshStyle();
        else SyncStylePreview();
        RefreshContext();
    }

    private void RefreshContext()
    {
        if (Document is not { } doc || doc.Views.ActiveView is not { } view) return;
        var v = view.ActiveViewport;
        var size = new Size(v.Size.Width, v.Size.Height);
        if (lastOutputViewSize != size) { lastOutputViewSize = size; if (!updating && !busy) OutputChanged(); }
        context.Text = "현재 뷰  ·  " + v.Name;
        var site = SunSite.Read(doc);
        var text = string.Format(CultureInfo.InvariantCulture, "위도 {0:0.####}° · 경도 {1:0.####}° · UTC{2:+0.##;-0.##;0} · 북쪽 {3:0.##}°", site.Latitude, site.Longitude, site.UtcOffset, site.North);
        if (!site.IsSet) text += "  ·  문서에 위치가 없습니다. ‘위치 · 북쪽 설정’에서 정하세요";
        else if (LocationDialog.CheckKoreanTime(site.Latitude, site.Longitude, site.TimeZone, site.DaylightSaving)) text += "  ·  한국 현장이라면 UTC+9 확인";
        if (sunInfo.Text != text) sunInfo.Text = text;
    }

    // ── 미리보기, 임시 적용, 영상 ───────────────────────────────────

    private PreviewPlayer? Playing => player is { IsDisposed: false } p ? p : null;

    private PreviewPlayer EnsurePreview()
    {
        if (CurrentPlan is null) throw new InvalidOperationException("설정을 확인하세요.");
        if (Playing is { } p) return p;
        ReleaseStyle();
        p = player = SunService.OpenPreview(Document ?? throw new InvalidOperationException("문서가 닫혔습니다."), OptionsFromUi());
        p.Changed += PreviewChanged;
        updating = true; stylePreview.Checked = true; stylePreview.Enabled = false; updating = false;
        PreviewChanged(p, EventArgs.Empty);
        return p;
    }

    private void PreviewChanged(object? sender, EventArgs e)
    {
        var p = (PreviewPlayer)sender!;
        if (p.IsDisposed) p.Changed -= PreviewChanged;
        if (closing) return;
        if (p.IsDisposed)
        {
            play.Image = playIcon; play.ToolTip = "뷰포트 프리뷰 재생";
            updating = true; stylePreview.Checked = false; updating = false; stylePreview.Enabled = !busy;
            return;
        }
        updating = true; scrub.Value = p.Index; updating = false;
        play.Image = p.Playing ? pauseIcon : playIcon; play.ToolTip = p.Playing ? "일시정지" : "재생";
        position.Text = Stamp(p.Plan.Frames[p.Index].When);
        position.ToolTip = Timeline.Duration(p.ElapsedSeconds) + " / " + Timeline.Duration(p.Plan.DurationSeconds);
    }

    private void ReleaseStyle()
    {
        var problem = SunService.ReleaseStyle();
        if (problem.Length == 0) return;
        RhinoApp.WriteLine("JOHO 해: " + problem);
        if (!closing) status.Text = problem;
    }

    private void SyncStylePreview()
    {
        if (closing || busy || CurrentPlan is null || stylePreview.Checked != true || Playing is not null || Document is not { } doc) return;
        var frame = Math.Min(scrub.Value, CurrentPlan.Frames.Count - 1);
        SunService.HoldStyle(doc, OptionsFromUi(), CurrentPlan.Frames[frame].When);
    }

    private void StopPreview()
    {
        if (Playing is not null) SunService.StopPreview();
        if (Document is { } doc && SunService.StyleHeldBy(doc)) ReleaseStyle();
        if (closing) return;
        stylePreview.Enabled = !busy; play.Image = playIcon; play.ToolTip = "뷰포트 프리뷰 재생";
    }

    public void StartRecording()
    {
        try
        {
            StopPreview(); SaveOptions(); SunSettings.Flush();
            if (Document is not { } doc || doc.Views.ActiveView is not { } view) throw new InvalidOperationException("활성 뷰가 없습니다.");
            job = SunService.StartExport(doc, view, OptionsFromUi());
            job.Changed += JobChanged;
            SetBusy(true);
            JobChanged(job, EventArgs.Empty);
        }
        catch (Exception error) { status.Text = error.Message; SetBusy(false); }
    }

    private void SetBusy(bool value)
    {
        busy = value;
        foreach (var c in editControls) c.Enabled = !value;
        DisplayControls();
        play.Enabled = !value; scrub.Enabled = !value; record.Enabled = !value;
        stop.ToolTip = value ? "영상 생성 취소" : "종료 · 원래 뷰 복원";
    }

    private void JobChanged(object? sender, EventArgs e)
    {
        if (closing || job is null) return;
        status.Text = job.Status;
        if (!job.Finished) return;
        SetBusy(false);
        status.Text = job.Outcome switch { ExportOutcome.Video => "완료: " + job.VideoPath, ExportOutcome.FramesOnly => job.Status + " " + job.Folder, _ => job.Error };
        if (job.Succeeded) RhinoApp.WriteLine("JOHO 해: " + (job.VideoPath ?? job.Folder));
        job.Changed -= JobChanged;
        Safe(SyncStylePreview);
    }
}

/// <summary>색을 바탕에 보이는 단추. Mac의 Button은 바탕색을 어둡게 섞어 흰색이 회색으로 보인다.</summary>
internal sealed class ColorButton : Drawable
{
    private readonly Font font = new(SystemFont.Default, 11);
    private Color ink = Colors.Black;

    public ColorButton()
    {
        Height = 23;
        Cursor = Cursors.Pointer;
        CanFocus = true;
        MouseUp += (_, e) => { if (Enabled && e.Buttons == MouseButtons.Primary && new RectangleF(Size).Contains(e.Location)) Click?.Invoke(this, EventArgs.Empty); };
        KeyDown += (_, e) => { if (Enabled && e.Key is Keys.Space or Keys.Enter) { e.Handled = true; Click?.Invoke(this, EventArgs.Empty); } };
        EnabledChanged += (_, _) => Invalidate();
        Paint += (_, e) =>
        {
            var alpha = Enabled ? 1f : .4f;
            using var shape = GraphicsPath.GetRoundRect(new RectangleF(.5f, .5f, Width - 1, Height - 1), 4);
            using var line = new Pen(new Color(SystemColors.ControlText, .35f));
            e.Graphics.FillPath(new Color(Fill, alpha), shape);
            e.Graphics.DrawPath(line, shape);
            var size = e.Graphics.MeasureString(font, Text);
            e.Graphics.DrawText(font, new Color(ink, alpha), (Width - size.Width) / 2, (Height - size.Height) / 2, Text);
        };
    }

    public event EventHandler<EventArgs>? Click;

    public string Text { get; private set; } = "";
    public Color Fill { get; private set; } = Colors.White;

    public void Set(string text, Color fill, Color textColor)
    {
        (Text, Fill, ink) = (text, fill, textColor);
        Invalidate();
    }
}
