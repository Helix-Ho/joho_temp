using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using Eto.Forms;
using Joho.Mcp;
using Rhino;

namespace Joho.Site.Checks;

/// <summary>
/// 대지 패널(원본의 TopoPanelChecks, SettingNativeChecks, EumPanelChecks에서 JOHO에 남은 것). 창을 띄우지 않고 컨트롤의 상태와 글을 본다.
/// 네트워크도 사용자의 키도 쓰지 않는다: 키의 저장소는 메모리이고 값은 꾸민 것(TEST-0000)이다.
/// </summary>
internal static class SitePanelChecks
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string FakeKey = "TEST-0000";

    private static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, Hidden)!.GetValue(owner)!;
    private static void Set(object owner, string name, object? value) => owner.GetType().GetField(name, Hidden)!.SetValue(owner, value);
    private static object? Call(object owner, string name, params object?[] args) => owner.GetType().GetMethod(name, Hidden)!.Invoke(owner, args);
    private static void Click(Button button) => typeof(Button).GetMethod("OnClick", Hidden)!.Invoke(button, new object[] { EventArgs.Empty });
    private static Task<T> Ui<T>(Func<T> action) => RhinoDispatch.InvokeAsync(action);

    private static async Task<bool> Until(Func<bool> done)
    {
        for (var i = 0; i < 300; i++)
        {
            if (await Ui(done)) return true;
            await Task.Delay(20);
        }
        return false;
    }

    /// <summary>메모리에만 있는 키 저장소.</summary>
    private sealed class Memory(string? key = null)
    {
        public string? Value = key;
        public bool Broken;
        public KeyAccess Access() => new(() => Broken ? throw new IOException("시험") : Value,
            value => { if (Broken) throw new IOException("시험"); Value = value; }, () => { if (Broken) throw new IOException("시험"); Value = null; });
    }

    /// <summary>답을 붙들어 둘 수 있는 처리기.</summary>
    private sealed class Handler(Func<Uri, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request.RequestUri!, cancellationToken);
    }

    private static SiteData Offline(string? key = FakeKey) => new(() => key, () => new Handler((_, _) => throw new HttpRequestException("네트워크를 쓰지 않는다")));
    private static SiteBuilder Builder(SiteBuilderChecks.Source? source = null) => new(() => FakeKey, _ => source ?? new SiteBuilderChecks.Source());

    internal static async Task<Dictionary<string, object?>> RunAsync()
    {
        var checks = new Dictionary<string, object?>();
        void Check(string name, bool pass) => checks["패널_" + name] = pass;
        var docs = new List<RhinoDoc>();
        Task<RhinoDoc> Doc() => Ui(() =>
        {
            var doc = RhinoDoc.CreateHeadless(null);
            doc.ModelUnitSystem = UnitSystem.Meters; doc.ModelAbsoluteTolerance = .001; doc.UndoRecordingEnabled = true;
            docs.Add(doc);
            return doc;
        });
        try
        {
            await Ui(() => { Inputs(docs, Check); return true; });
            await Tiles(await Doc(), Check);
            await Work(await Doc(), Check);
            await KeyControls(Check);
            await Regulation(Check);
        }
        finally { await Ui(() => { foreach (var doc in docs) doc.Dispose(); return true; }); }
        checks["geometry_checks_passed"] = checks.Values.All(v => v is true);
        return checks;
    }

    private static GeoFeature Parcel(LocalProjection projection, string pnu = "", double half = 5) => new()
    {
        Id = "synthetic" + pnu, Pnu = pnu, Polygons = new() { new() { new() {
            projection.ToGeo(-half, -half), projection.ToGeo(half, -half), projection.ToGeo(half, half), projection.ToGeo(-half, half), projection.ToGeo(-half, -half) } } },
    };

    private static void Refresh(SitePanel panel) => ((Task)Call(panel, "RefreshOverlay")!).GetAwaiter().GetResult();

    private static void Inputs(List<RhinoDoc> docs, Action<string, bool> check)
    {
        var doc = RhinoDoc.CreateHeadless(null);
        docs.Add(doc);
        var scripts = new List<string>();
        using var panel = new SitePanel(doc.RuntimeSerialNumber, Offline(), Builder(), new Memory(FakeKey).Access(), body => { scripts.Add(body); return Task.CompletedTask; });
        T F<T>(string name) => Field<T>(panel, name);
        var defaults = new ModelOptions();
        check("기본값이_서비스와_같다", (ModelOptions)Call(panel, "ReadOptions")! == defaults with { Contour = false });
        var input = F<ModelRangeInput>("width");
        var text = Field<TextBox>(input, "text");
        var snapped = true;
        foreach (var (value, up, expected) in new[] { (421d, true, 500d), (421d, false, 400d), (400d, true, 500d), (400d, false, 300d), (100d, false, 50d), (50d, false, 50d), (3000d, true, 3000d), (50d, true, 100d) })
        {
            text.Text = value.ToString(CultureInfo.CurrentCulture);
            input.Step(up);
            snapped &= input.Value == expected;
        }
        check("범위의_화살표는_100m_단위", snapped);
        text.Text = 421.3.ToString(CultureInfo.CurrentCulture); input.Commit();
        check("적은_범위는_그대로", input.Value == 421.3);
        text.Text = "invalid"; input.Step(true);
        var rejected = false;
        try { input.Commit(); } catch (ArgumentException) { rejected = true; }
        check("잘못_적은_범위는_앞의_값을_쓰지_않는다", rejected && text.Text == "invalid");
        input.Value = 400;
        var advanced = F<Expander>("advanced");
        var floor = F<NumericStepper>("floorHeight");
        var folded = !advanced.Expanded;
        floor.Value = 4; advanced.Expanded = true; advanced.Expanded = false;
        check("고급_설정은_접혀_있고_접어도_값이_남는다", folded && floor.Value == 4);
        floor.Value = 3;

        var calculate = F<Button>("calculate"); var status = F<Label>("status"); var issue = F<Label>("inputIssue");
        Set(panel, "keyAvailable", true); Set(panel, "mapReady", true);
        Call(panel, "SetBusy", false);
        Refresh(panel);
        check("대지를_고르기_전에는_연산이_꺼져_있다", !calculate.Enabled && status.Text == "대지 미선택" && scripts.Last() == "aha.overlay({rings:[],parcels:[],nearRings:[],bounds:null});");
        var origin = new GeoPoint(127, 37.5); var projection = new LocalProjection(origin);
        ((Task)Call(panel, "SetSelection", new[] { Parcel(projection, "9900000000100030000") }, true, CancellationToken.None)!).GetAwaiter().GetResult();
        check("고르면_목록과_면적과_지도가_바뀐다", F<Label>("selection").Text.StartsWith("선택 필지 1개 · 대지 구역 1개 · 합친 면적 100.0 m²") && F<StackLayout>("selectedParcels").Items.Count == 1
            && scripts.Any(s => s.StartsWith("aha.fit(")) && scripts.Any(s => s.Contains("pnu:9900000000100030000")) && status.Text == "연산 가능");
        check("고른_필지가_토지이용계획에_들어간다", Field<TextBox>(F<RegulationSection>("regulation"), "pnu").Text == "9900000000100030000");

        var near = F<CheckBox>("useNearRegion"); var contour = F<CheckBox>("contour"); var interval = F<NumericStepper>("contourInterval");
        var parapets = F<CheckBox>("parapets"); var parapetWidth = F<NumericStepper>("parapetWidth"); var parapetHeight = F<NumericStepper>("parapetHeight");
        contour.Checked = true; near.Checked = false;
        check("근접을_끄면_딸린_칸이_꺼진다", !contour.Enabled && !interval.Enabled && !parapets.Enabled && !parapetWidth.Enabled && !F<DynamicLayout>("nearSettings").Visible
            && F<Label>("terrainFormatTitle").Text == "지형·도로 형식" && !((ModelOptions)Call(panel, "ReadOptions")!).Contour);
        near.Checked = true;
        check("근접을_다시_켜면_고른_것이_남아_있다", contour.Enabled && interval.Enabled && contour.Checked == true
            && F<Label>("terrainFormatTitle").Text == "원경 지형·도로 형식" && F<Label>("buildingFormatTitle").Text == "원경 건물 형식");
        parapetWidth.Value = 250; parapetHeight.Value = 450; parapets.Checked = false;
        var parapetsOff = !parapetWidth.Enabled && !parapetHeight.Enabled;
        parapets.Checked = true; interval.Value = .5;
        var options = (ModelOptions)Call(panel, "ReadOptions")!;
        check("파라펫_mm는_m로_넘어간다", parapetsOff && options is { Contour: true, ContourIntervalMetres: .5, Parapets: true, ParapetWidthMetres: .25, ParapetHeightMetres: .45 });
        var separate = F<CheckBox>("separateRoads"); var lower = F<CheckBox>("lowerRoads"); var drop = F<NumericStepper>("roadDrop"); var roads = F<CheckBox>("showRoads");
        var on = separate.Enabled && lower.Enabled && drop.Enabled;
        separate.Checked = false; var cut = !lower.Enabled && !drop.Enabled; separate.Checked = true;
        lower.Checked = false; var level = !drop.Enabled; lower.Checked = true;
        roads.Checked = false; var none = !separate.Enabled && !lower.Enabled && !drop.Enabled; roads.Checked = true;
        check("도로의_칸은_차례로_꺼진다", on && cut && level && none);
        contour.Checked = false; parapetWidth.Value = parapetHeight.Value = 300; interval.Value = 1;

        near.Checked = false;
        input.Value = 2921; F<ModelRangeInput>("depth").Value = 2000; F<DropDown>("level").SelectedIndex = 3; Refresh(panel);
        check("지형_타일이_너무_많으면_연산을_끈다", !calculate.Enabled && status.Text.Contains("타일"));
        F<DropDown>("level").SelectedIndex = 0; Refresh(panel);
        check("줄이면_다시_켠다", calculate.Enabled && status.Text == "연산 가능");
        text.Text = "invalid"; Refresh(panel); F<DropDown>("level").SelectedIndex = 1; Refresh(panel);
        check("다른_칸을_고쳐도_범위의_오류는_남는다", !calculate.Enabled && status.Text.Contains("모델 범위 입력 오류"));
        F<DropDown>("level").SelectedIndex = 0; input.Value = 60; F<ModelRangeInput>("depth").Value = 60; near.Checked = true;
        ((Task)Call(panel, "SetSelection", new[] { Parcel(projection, "9900000000100030000", 40) }, false, CancellationToken.None)!).GetAwaiter().GetResult();
        check("고른_필지가_범위보다_크면_범위를_넓힌다", input.Value is >= 80 and < 80.3);
        input.Value = 60; Refresh(panel);
        check("범위를_줄이면_알린다", !calculate.Enabled && status.Text.StartsWith("모델 범위 부족"));

        var broken = new Memory { Broken = true };
        using var blind = new SitePanel(doc.RuntimeSerialNumber, Offline(null), Builder(), broken.Access(), _ => Task.CompletedTask);
        Call(blind, "Listen");
        check("저장소를_못_읽어도_화면은_산다", Field<Label>(blind, "keyStatus").Text.Contains("저장소 접근 실패") && !Field<Button>(blind, "calculate").Enabled);
        broken.Broken = false;
        Call(blind, "StopListening"); Call(blind, "Listen");
        check("키가_없으면_넣으라고_알린다", Field<Label>(blind, "keyStatus").Text == "VWorld KEY · 미등록" && Field<DynamicLayout>(blind, "mapPlaceholder").Visible
            && !Field<SiteMapView>(blind, "map").Visible && Field<Button>(blind, "issueKey").Visible && Field<Label>(blind, "mapNotice").Text.StartsWith("지도를 사용하려면")
            && !Field<Button>(blind, "search").Enabled && !Field<DynamicLayout>(blind, "modelControls").Enabled);
    }

    /// <summary>늦게 온 지도 조각은 버린다(원본의 여섯 경우 가운데 남은 넷과 실패, 그대로인 경우).</summary>
    private static async Task Tiles(RhinoDoc doc, Action<string, bool> check)
    {
        foreach (var change in new[] { "generation", "request", "key", "dispose", "failure", "current" })
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            var data = new SiteData(() => FakeKey, () => new Handler((_, _) => { entered.TrySetResult(); return release.Task; }));
            var sent = new List<string>();
            var (panel, load) = await Ui(() =>
            {
                var made = new SitePanel(doc.RuntimeSerialNumber, data, Builder(), new Memory(FakeKey).Access(), body => { sent.Add(body); return Task.CompletedTask; });
                Set(made, "keyAvailable", true); Set(made, "mapReady", true);
                return (made, (Task)Call(made, "LoadTile", 12, 1000, 1000, 0, 0, CancellationToken.None)!);
            });
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Ui(() =>
            {
                if (change == "generation") Set(panel, "mapGeneration", 1);
                if (change == "request") Set(panel, "tileSequence", 1);
                if (change == "key") Set(panel, "keyAvailable", false);
                if (change == "dispose") panel.Dispose();
                return true;
            });
            if (change == "failure") release.SetException(new HttpRequestException("늦은 실패 " + FakeKey));
            else release.SetResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new ByteArrayContent(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }.Concat(new byte[24]).ToArray()) { Headers = { ContentType = new("image/png") } } });
            await load;
            check("지도_조각_" + change, await Ui(() => change switch
            {
                "current" => sent.Count == 1 && sent[0].StartsWith("aha.tile(\"12/1000/1000\",\"data:image/png;base64,") && !sent[0].Contains(FakeKey) && Field<Dictionary<string, string>>(panel, "tileCache").Count == 1,
                "failure" => sent.Count == 0 && Field<Label>(panel, "status").Text == "일부 배경지도를 받지 못했습니다. 키와 연결을 확인하세요.",
                _ => sent.Count == 0 && Field<Dictionary<string, string>>(panel, "tileCache").Count == 0 && !Field<Label>(panel, "status").Text.Contains("배경지도"),
            }));
            await Ui(() => { if (change != "dispose") panel.Dispose(); return true; });
        }
    }

    /// <summary>연산 → 준비 → 생성, 취소와 폐기, 패널을 닫았다 여는 경우.</summary>
    private static async Task Work(RhinoDoc doc, Action<string, bool> check)
    {
        var serial = doc.RuntimeSerialNumber;
        var scripts = new List<string>();
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new SiteBuilderChecks.Source { BeforeParcels = () => hold.Task };
        SitePanel Panel(SiteBuilderChecks.Source from)
        {
            var made = new SitePanel(serial, Offline(), Builder(from), new Memory(FakeKey).Access(), body => { scripts.Add(body); return Task.CompletedTask; });
            Call(made, "Listen");
            Set(made, "mapReady", true);
            // 창 없이 시험하므로 지도는 열리지 않는다. 고른 것만 넣는다.
            var parcels = new[] { from.ParcelByPnuAsync(SiteBuilderChecks.A, default).Result, from.ParcelByPnuAsync(SiteBuilderChecks.B, default).Result };
            ((Task)Call(made, "SetSelection", parcels, false, CancellationToken.None)!).GetAwaiter().GetResult();
            Field<ModelRangeInput>(made, "width").Value = 200; Field<ModelRangeInput>(made, "depth").Value = 160;
            return made;
        }
        SiteWorkState? State() => SiteWork.Current(serial)?.State;

        var panel = await Ui(() => Panel(source));
        T F<T>(string name) => Field<T>(panel, name);
        await Ui(() => { Click(F<Button>("calculate")); return true; });
        check("연산하는_동안_입력이_잠기고_요약이_보인다", await Ui(() => State() == SiteWorkState.Running && !F<Button>("calculate").Enabled && !F<Button>("generate").Enabled && F<Button>("cancel").Enabled
            && !F<DynamicLayout>("modelControls").Visible && !F<SiteMapView>("map").Visible && !F<ModelRangeInput>("width").Enabled && F<Label>("jobSummary").Visible
            && F<Label>("jobSummary").Text.Contains("범위 200 × 160 m") && F<Label>("jobSummary").Text.Contains(SiteBuilderChecks.A)));
        check("진행_글이_보인다", await Until(() => F<Label>("status").Text.Contains("읽고 있습니다")));
        await Ui(() => { scripts.Clear(); Click(F<Button>("cancel")); return true; });
        check("연산_취소", await Until(() => State() == SiteWorkState.Cancelled && F<Label>("status").Text == "사용자 요청으로 연산을 취소했습니다." && F<DynamicLayout>("modelControls").Visible
            && F<Button>("calculate").Enabled && !F<Label>("jobSummary").Visible));
        check("취소한_뒤에_지도를_다시_그린다", await Until(() => scripts.LastOrDefault() == "aha.refresh();"));

        var again = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new SiteBuilderChecks.Source { BeforeParcels = () => again.Task };
        await Ui(() => { panel.Dispose(); panel = Panel(second); Click(F<Button>("calculate")); panel.Dispose(); return true; });
        again.SetResult();
        check("패널을_닫아도_연산이_남는다", await Until(() => State() == SiteWorkState.Ready));
        await Ui(() => { panel = Panel(new()); return true; });
        check("다시_연_패널에_준비된_것이_보인다", await Ui(() => F<Button>("generate").Enabled && !F<Button>("calculate").Enabled && F<Button>("cancel").Text == "준비 결과 폐기"
            && F<Label>("status").Text.StartsWith("준비 완료 · 생성 가능\n객체 ")));
        await Ui(() => { Click(F<Button>("cancel")); return true; });
        check("준비한_것을_버린다", await Ui(() => State() == SiteWorkState.Cancelled && F<Label>("status").Text == "준비 결과를 폐기했습니다." && F<Button>("cancel").Text == "취소"
            && !ModelGeometryChecks.AllObjects(doc).Any()));

        await Ui(() => { Click(F<Button>("calculate")); return true; });
        var ready = await Until(() => State() == SiteWorkState.Ready);
        await Ui(() => { Set(panel, "keyAvailable", false); Call(panel, "SetBusy", false); return true; });
        check("준비된_것은_키가_없어도_만들_수_있다", ready && await Ui(() => F<Button>("generate").Enabled));
        await Ui(() => { scripts.Clear(); Set(panel, "keyAvailable", true); Click(F<Button>("generate")); return true; });
        check("생성하고_입력을_돌려준다", await Until(() => State() == SiteWorkState.Completed) && await Ui(() =>
        {
            var count = ModelGeometryChecks.AllObjects(doc).Count();
            var text = F<Label>("status").Text;
            return count > 0 && text.StartsWith($"생성 완료\n객체 {count}개 / 근접 입체 ") && !text.Contains("준비") && !F<Button>("generate").Enabled && !F<Button>("cancel").Enabled
                && F<DynamicLayout>("modelControls").Visible && Joho.Data.JohoDoc.GetSites(doc).Count == 1;
        }));
        check("생성한_뒤에_지도를_다시_그린다", await Until(() => scripts.LastOrDefault() == "aha.refresh();"));
        check("새_입력의_오류가_끝난_결과를_지우지_않는다", await Ui(() =>
        {
            var done = F<Label>("status").Text;
            F<ModelRangeInput>("width").Value = 50; F<CheckBox>("useNearRegion").Checked = true; F<NumericStepper>("nearRatio").Value = 50; Refresh(panel);
            var shown = F<Label>("inputIssue").Visible && !F<Button>("calculate").Enabled && F<Label>("status").Text == done;
            F<NumericStepper>("nearRatio").Value = 2; F<ModelRangeInput>("width").Value = 200; Refresh(panel);
            return shown && !F<Label>("inputIssue").Visible && F<Button>("calculate").Enabled && F<Label>("status").Text == done;
        }));
        await Ui(() =>
        {
            var undone = doc.Undo(); TopoWorkflowChecks.EndHostRecord(doc);
            check("되돌리기_한_번에_사라진다", undone && !ModelGeometryChecks.AllObjects(doc).Any() && Joho.Data.JohoDoc.GetSites(doc).Count == 0);
            panel.Dispose();
            return true;
        });
    }

    private static async Task KeyControls(Action<string, bool> check)
    {
        var memory = new Memory();
        var keys = memory.Access();
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? asked = null;
        var section = await Ui(() => new KeySection(keys, (key, _) => { asked = key; return answer.Task; }));
        T F<T>(string name) => Field<T>(section, name);
        string Status() => F<Label>("keyStatus").Text;
        await Ui(() => { typeof(Control).GetMethod("OnLoad", Hidden)!.Invoke(section, new object[] { EventArgs.Empty }); return true; });
        check("키가_없으면_넣고_저장할_수_있다", await Ui(() => F<PasswordBox>("maskedKey") is { ReadOnly: false, Enabled: true, Text: "" } && F<Button>("saveKey").Enabled
            && !F<Button>("deleteKey").Enabled && !F<Button>("validateKey").Enabled && !F<CheckBox>("showKey").Enabled));
        await Ui(() => { Click(F<Button>("saveKey")); return true; });
        check("빈_키는_저장하지_않는다", memory.Value is null && await Ui(() => Status() == "저장할 VWorld KEY를 입력하세요."));
        await Ui(() => { F<PasswordBox>("maskedKey").Text = " " + FakeKey + " "; Click(F<Button>("saveKey")); return true; });
        check("저장하면_점으로_남고_읽기만_된다", memory.Value == FakeKey && await Ui(() => F<PasswordBox>("maskedKey") is { ReadOnly: true, Text: FakeKey } && F<Panel>("keyInput").Content is PasswordBox
            && !F<Button>("saveKey").Enabled && F<Button>("deleteKey").Enabled && F<Button>("validateKey").Enabled && keys.State == VWorldKeyStatus.Registered));
        check("보기를_켜면_실제_키이고_끄면_다시_점이다", await Ui(() =>
        {
            F<CheckBox>("showKey").Checked = true;
            var shown = F<Panel>("keyInput").Content is TextBox { Text: FakeKey, ReadOnly: true };
            F<CheckBox>("showKey").Checked = false;
            return shown && F<Panel>("keyInput").Content is PasswordBox;
        }));
        await Ui(() => { Click(F<Button>("validateKey")); return true; });
        check("검증하는_동안_단추가_꺼진다", asked == FakeKey && await Ui(() => Status() == "KEY 검증 중…" && !F<Button>("deleteKey").Enabled && !F<Button>("validateKey").Enabled));
        answer.SetResult(true);
        check("검증_성공", await Until(() => Status().StartsWith("검증 성공") && keys.State == VWorldKeyStatus.Validated && F<Button>("deleteKey").Enabled));
        answer = new(); answer.SetException(new HttpRequestException("x"));
        await Ui(() => { Click(F<Button>("validateKey")); return true; });
        check("검증_실패", await Until(() => Status().StartsWith("KEY 검증에 실패했습니다.") && keys.State == VWorldKeyStatus.ValidationFailed));
        answer = new();
        await Ui(() => { Click(F<Button>("validateKey")); keys.Delete(); keys.Save("TEST-0001"); return true; });
        answer.SetResult(true);
        check("검증하는_사이에_바뀐_키에는_붙지_않는다", await Until(() => F<PasswordBox>("maskedKey").Text == "TEST-0001" && keys.State == VWorldKeyStatus.Registered && F<Button>("deleteKey").Enabled));
        await Ui(() => { memory.Broken = true; Click(F<Button>("deleteKey")); memory.Broken = false; return true; });
        check("지우지_못하면_알리고_키가_남는다", memory.Value == "TEST-0001" && await Ui(() => Status().StartsWith("KEY를 삭제하지 못했습니다.")));
        await Ui(() => { Click(F<Button>("deleteKey")); return true; });
        check("지우면_다시_넣을_수_있다", memory.Value is null && await Ui(() => F<PasswordBox>("maskedKey") is { ReadOnly: false, Text: "" } && F<TextBox>("visibleKey").Text == "" && keys.State == VWorldKeyStatus.Missing));
        await Ui(() => { keys.Save(FakeKey); return true; });
        check("다른_창에서_넣은_키가_보인다", await Until(() => F<PasswordBox>("maskedKey").Text == FakeKey));
        await Ui(() => { section.Dispose(); return true; });
        check("닫으면_칸을_비운다", await Ui(() => F<PasswordBox>("maskedKey").Text == "" && F<TextBox>("visibleKey").Text == "" && memory.Value == FakeKey));
    }

    private static async Task Regulation(Action<string, bool> check)
    {
        const string pnu = "9900000000100010000";
        var folder = Path.Combine(Path.GetDirectoryName(typeof(SitePanelChecks).Assembly.Location)!, "fixtures");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        HttpResponseMessage Page(Uri uri) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(File.ReadAllText(Path.Combine(folder, uri.AbsolutePath.EndsWith("luLandDet.jsp") ? "parcel-synthetic.html" : uri.AbsolutePath.Contains("GYAjax") ? "ratios-synthetic.html"
                : uri.AbsolutePath.Contains("CAjax") ? "height-synthetic.html" : "setback-synthetic.html")), Encoding.GetEncoding(949), "text/html"),
        };
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failing = false;
        var data = new SiteData(() => null, () => new Handler(async (uri, cancel) =>
        {
            await gate.Task.WaitAsync(cancel);
            return failing ? throw new HttpRequestException("끊김") : Page(uri);
        }));
        var section = await Ui(() => new RegulationSection(data));
        T F<T>(string name) => Field<T>(section, name);
        string Value(string key) => F<Dictionary<string, (Label Value, Label Check)>>("results")[key].Value.Text;
        string Mark(string key) => F<Dictionary<string, (Label Value, Label Check)>>("results")[key].Check.Text;
        await Ui(() => { F<TextBox>("pnu").Text = "123"; Click(F<Button>("search")); return true; });
        check("규제_PNU가_아니면_부르지_않고_알린다", await Until(() => F<Label>("status").Text.StartsWith("검색 실패 · ") && F<Button>("search").Enabled));
        await Ui(() => { F<TextBox>("pnu").Text = pnu; Click(F<Button>("search")); return true; });
        check("규제_찾는_동안", await Ui(() => F<Label>("status").Text == "토지이음 검색 중…" && !F<Button>("search").Enabled));
        await Ui(() => { F<TextBox>("pnu").Text = "9900000000100020000"; return true; });
        gate.SetResult();
        await Task.Delay(300);
        check("규제_바꾼_PNU에_옛_결과가_붙지_않는다", await Ui(() => Value("land_category") == "미조회" && F<Label>("queryAddress").Text == "검색 전" && F<Button>("search").Enabled));
        await Ui(() => { F<TextBox>("pnu").Text = pnu; Click(F<Button>("search")); return true; });
        check("규제_후보와_확인_필요", await Until(() => F<Label>("status").Text.StartsWith("검색 완료.")) && await Ui(() => Value("setback_m").StartsWith("조건부\n") && Value("max_height_m") == "미확인"
            && Mark("bcr_percent") == "확인 필요" && F<Button>("original").Enabled && F<Expander>("sections").Visible && F<TextArea>("details").Text.Contains("기준일: ")));
        await Ui(() => { F<Expander>("sections").Expanded = true; Call(section, "BuildSections"); return true; });
        check("규제_구역별_표", await Ui(() => F<StackLayout>("sectionBody").Items.Count > 5));
        await Ui(() => { failing = true; Click(F<Button>("search")); return true; });
        check("규제_실패하면_앞의_값을_지운다", await Until(() => F<Label>("queryAddress").Text == "검색 실패" || F<Label>("status").Text.Contains("일부 구역")) && await Ui(() => Value("bcr_percent") is "미조회" or "미확인"));
        await Ui(() => { section.Dispose(); return true; });
    }
}
