using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Joho.Data;
using Rhino;
using Rhino.DocObjects;

namespace Joho.Drawing;

/// <summary>도면 만들기·갱신. 패널, 명령, MCP, 자동 갱신이 모두 여기를 거친다.</summary>
public static class DrawingService
{
    private static readonly Dictionary<(uint Doc, string Section), WriteResult> Results = new();
    private static readonly Dictionary<(uint Doc, string Section), string> Signatures = new();

    /// <summary>마지막으로 도면을 만든 결과. 경고는 도면 자체의 것만 들어 있다(주기의 경고는 Warnings가 그때그때 다시 본다).</summary>
    public static WriteResult? LastResult(RhinoDoc doc, string sectionId) =>
        Results.TryGetValue((doc.RuntimeSerialNumber, sectionId), out var result) ? result : null;

    /// <summary>
    /// 이 도면에 지금 해당하는 경고: 마지막으로 만들 때의 도면 자체의 경고와, 지금 놓인 주기의 검사.
    /// 주기는 도면을 만든 뒤에도 바뀌므로 만들 때의 주기 경고를 기억해 두지 않는다.
    /// </summary>
    public static List<string> Warnings(RhinoDoc doc, SectionFrame frame)
    {
        var warnings = new List<string>(LastResult(doc, frame.Data.Id)?.Warnings ?? new List<string>());
        warnings.AddRange(Annotator.Check(doc, frame));
        return warnings;
    }

    public static bool HasDrawing(SectionFrame frame) => frame.Data.Origin is { Length: 2 };

    /// <summary>
    /// 도면에 영향을 주는 것 전부의 지문. 같으면 다시 만들어도 같은 도면이 나온다.
    /// (범위 안의 개체와 그 분류, 단면의 형상과 데이터, 표준, 설정, 공사명)
    /// 도면과 함께 3dm에 적히므로 Rhino를 다시 켜도 같은 값이어야 한다.
    /// </summary>
    public static string Signature(RhinoDoc doc, SectionFrame frame, EngineInput input)
    {
        var p = frame.Plane;
        var settings = JohoDoc.GetSettings(doc);
        static string N(params double[] values) => string.Join(",", values.Select(v => (Math.Round(v, 6) + 0.0).ToString("r", CultureInfo.InvariantCulture)));
        var all = string.Join("|",
            input.Signature.ToString("x"), input.Items.Count,
            N(p.OriginX, p.OriginY, p.OriginZ, p.XAxis.X, p.XAxis.Y, p.XAxis.Z, p.YAxis.X, p.YAxis.Y, p.YAxis.Z, frame.Width, frame.Height, frame.Depth),
            frame.Data.ToJson(), settings.Unclassified, JohoDoc.GetProject(doc).ToJson(), string.Join("\n", JohoDoc.GetContact(doc)),
            JohoDoc.HasCustomStandard(doc) ? JohoDoc.GetStandard(doc).ToJson() : "",
            N(doc.ModelAbsoluteTolerance),
            doc.LayoutSpaceAnnotationScalingEnabled);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(all)))[..32].ToLowerInvariant();
    }

    /// <summary>단면 하나의 도면을 (다시) 만든다. 끝날 때까지 기다린다.</summary>
    public static WriteResult Update(RhinoDoc doc, SectionFrame frame)
    {
        var input = DrawingEngine.Collect(doc, frame);
        var output = DrawingEngine.Compute(input);
        return Finish(doc, frame, input, output);
    }

    internal static WriteResult Finish(RhinoDoc doc, SectionFrame frame, EngineInput input, EngineOutput output)
    {
        var result = DrawingWriter.Write(doc, frame, output);
        var key = (doc.RuntimeSerialNumber, frame.Data.Id);
        Results[key] = result with { Warnings = new List<string>(result.Warnings) };
        // 쓰면서 배치 원점이 처음 정해질 수 있다. 지문은 쓴 뒤의 상태로 남긴다.
        var written = SectionStore.TryFind(doc, frame.Data.Id) ?? frame;
        // 3D의 축선·레벨을 이 도면에 놓는다(도면을 만들 때마다 지금의 기준대로).
        // 다시 놓으면서 생긴 일(놓지 못한 묶음 등)은 이 결과에만 담고, 주기의 검사는 다 놓은 뒤 도면 전체를 한 번 본다.
        // 선이 도곽 안에서 움직였으면 주기 묶음도 모두 보낸 내용대로 다시 놓는다.
        try { result.Warnings.AddRange(RefStore.Apply(doc, written, check: false, all: result.Moved)); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { result.Warnings.Add("축선·레벨을 놓지 못했습니다: " + error.Message); }
        result.Warnings.AddRange(Annotator.Check(doc, written));
        Signatures[key] = Signature(doc, written, input);
        // 빈 도면에는 모델에서 나오는 것이 없어 뒤처질 것이 없다.
        if (!written.Blank) JohoDoc.SetPrint(doc, JohoKeys.Drawings, written.Data.Id, Signatures[key]);
        return result;
    }

    /// <summary>
    /// 다시 만들지 않아도 되는가(자동 갱신, 내보내기). 이 파일을 연 뒤로 만든 도면만 그렇다:
    /// 파일에 적힌 지문은 어느 버전의 JOHO가 만들었는지까지는 모르므로, 연 뒤 처음에는 다시 만든다.
    /// </summary>
    internal static bool IsCurrent(RhinoDoc doc, SectionFrame frame, EngineInput input) =>
        Signatures.TryGetValue((doc.RuntimeSerialNumber, frame.Data.Id), out var last) && last == Signature(doc, frame, input);

    /// <summary>모델이나 설정이 도면을 만든 뒤로 바뀌었는가. 3dm에 적어 둔 지문과 견준다. 적힌 것이 없으면(전의 JOHO로 만든 도면) null.</summary>
    internal static bool? IsBehind(RhinoDoc doc, SectionFrame frame)
    {
        if (frame.Blank) return false;
        if (!JohoDoc.GetPrints(doc, JohoKeys.Drawings).TryGetValue(frame.Data.Id, out var made)) return null;
        return made != Signature(doc, frame, DrawingEngine.Collect(doc, frame, materialize: false));
    }

    /// <summary>이 도면을 만든 기억을 지운다. 다음에 자동 갱신이 볼 때 다시 만든다.</summary>
    internal static void Forget(RhinoDoc doc, string sectionId)
    {
        Results.Remove((doc.RuntimeSerialNumber, sectionId));
        Signatures.Remove((doc.RuntimeSerialNumber, sectionId));
        JohoDoc.SetPrint(doc, JohoKeys.Drawings, sectionId, null);
    }

    internal static void Forget(uint docSerial)
    {
        foreach (var key in Results.Keys.Where(k => k.Doc == docSerial).ToList()) Results.Remove(key);
        foreach (var key in Signatures.Keys.Where(k => k.Doc == docSerial).ToList()) Signatures.Remove(key);
    }

    /// <summary>이미 도면이 있는 단면 전부를 지금 다시 만든다.</summary>
    public static int UpdateExisting(RhinoDoc doc)
    {
        var count = 0;
        foreach (var frame in SectionStore.All(doc))
        {
            if (!HasDrawing(frame)) continue;
            try
            {
                Update(doc, frame);
                count++;
            }
            catch (Exception error)
            {
                RhinoApp.WriteLine($"JOHO: '{frame.Data.Name}' 도면을 갱신하지 못했습니다: {error.Message}");
            }
        }
        AutoUpdater.Clear(doc);
        return count;
    }

    /// <summary>활성 뷰를 그 도면의 도곽에 맞춘다(모델 뷰일 때만).</summary>
    public static bool ZoomToSheet(RhinoDoc doc, SectionFrame frame)
    {
        if (!HasDrawing(frame)) return false;
        var place = DrawingWriter.Place(doc, frame, allocate: false);
        var view = doc.Views.ActiveView;
        if (view is null || view is Rhino.Display.RhinoPageView) return false;
        var viewport = view.ActiveViewport;
        if (!viewport.IsParallelProjection || Math.Abs(viewport.CameraDirection.Z) < 0.99)
            viewport.SetProjection(Rhino.Display.DefinedViewportProjection.Top, "Top", false);
        viewport.ZoomBoundingBox(place.Bounds);
        view.Redraw();
        return true;
    }
}

/// <summary>
/// 자동 갱신. 모델·레이어 연결·표준·단면이 바뀌면 표시해 두었다가, Rhino가 한가해지면 도면을 다시 만든다.
/// 계산은 형상의 사본으로 뒤에서 하고(Rhino가 멈추지 않는다), 문서에 쓰는 것만 Rhino의 주 스레드에서 한다.
/// 범위 안이 바뀌지 않은 도면은 건너뛴다. 설정에서 끌 수 있고, 끄면 갱신 단추로만 바뀐다.
/// </summary>
public static class AutoUpdater
{
    private static readonly Dictionary<uint, DateTime> Dirty = new();
    private static readonly Dictionary<uint, DateTime> RefDirty = new();
    private static readonly HashSet<uint> Stale = new();
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(600);
    private static bool started;
    private static uint running;

    /// <summary>미리보기(절단면 채움)가 다시 계산해야 할 때.</summary>
    public static event Action<RhinoDoc>? ModelChanged;

    /// <summary>자동 갱신이 꺼져 있어 도면이 모델보다 뒤처져 있는가.</summary>
    public static bool IsStale(RhinoDoc doc) => Stale.Contains(doc.RuntimeSerialNumber);

    /// <summary>뒤에서 도면을 다시 만드는 중인가.</summary>
    public static bool IsBusy(RhinoDoc doc) => running == doc.RuntimeSerialNumber;

    public static void Start()
    {
        if (started) return;
        started = true;
        RhinoDoc.AddRhinoObject += (_, e) => OnObject(e.TheObject);
        RhinoDoc.DeleteRhinoObject += (_, e) => OnObject(e.TheObject);
        RhinoDoc.UndeleteRhinoObject += (_, e) => OnObject(e.TheObject);
        RhinoDoc.ReplaceRhinoObject += (_, e) => OnObject(e.NewRhinoObject ?? e.OldRhinoObject);
        RhinoDoc.ModifyObjectAttributes += (_, e) => OnObject(e.RhinoObject);
        RhinoDoc.LayerTableEvent += (_, e) => { if (!DrawingWriter.Writing && e.Document is not null) Mark(e.Document); };
        RhinoDoc.CloseDocument += (_, e) =>
        {
            var serial = e.Document.RuntimeSerialNumber;
            lock (Dirty) Dirty.Remove(serial);
            Stale.Remove(serial);
            DrawingService.Forget(serial);
        };
        // 파일을 연 컴퓨터의 화면(밝은/어두운 바탕)에 맞게 7번 색 레이어의 표시색을 맞춘다.
        RhinoDoc.EndOpenDocument += (_, e) =>
        {
            if (e.Document is null || e.Merge || e.Reference) return;
            using (DrawingWriter.Quiet())
            {
                DrawingLayers.Refresh(e.Document);
                SectionStore.RefreshSectionLayerColor(e.Document);
            }
        };
        JohoDoc.Changed += OnJohoChanged;
        RhinoApp.Idle += OnIdle;
    }

    private static void OnObject(RhinoObject? obj)
    {
        if (DrawingWriter.Writing || obj?.Document is not { } doc) return;
        // 도면 쪽 개체(만든 것, 덧그린 것)의 변화는 도면을 다시 만들 이유가 아니다.
        // 기준(축선·레벨)이 바뀌면 선은 그대로 두고 도면 위의 축선·레벨만 다시 놓는다.
        if (RefStore.IsRef(obj))
        {
            lock (Dirty) RefDirty[doc.RuntimeSerialNumber] = DateTime.UtcNow;
            return;
        }
        if (doc.Layers[obj.Attributes.LayerIndex] is { } layer && JohoDoc.IsJohoLayer(doc, layer) && obj.ObjectType != ObjectType.ClipPlane) return;
        Mark(doc);
    }

    private static void OnJohoChanged(RhinoDoc doc, JohoChange change)
    {
        if (DrawingWriter.Writing) return;
        if ((change & (JohoChange.Settings | JohoChange.Standard)) != 0)
        {
            using (DrawingWriter.Quiet())
            {
                DrawingLayers.Refresh(doc);
                DrawingWriter.ApplyAdditionsVisibility(doc);
            }
        }
        if ((change & (JohoChange.Links | JohoChange.Standard | JohoChange.Settings | JohoChange.Sections | JohoChange.Project)) != 0) Mark(doc);
    }

    public static void Mark(RhinoDoc doc)
    {
        lock (Dirty) Dirty[doc.RuntimeSerialNumber] = DateTime.UtcNow;
        ModelChanged?.Invoke(doc);
    }

    public static bool IsDirty(RhinoDoc doc)
    {
        lock (Dirty) return Dirty.ContainsKey(doc.RuntimeSerialNumber);
    }

    /// <summary>방금 모든 도면을 새로 만들었다.</summary>
    public static void Clear(RhinoDoc doc)
    {
        lock (Dirty) Dirty.Remove(doc.RuntimeSerialNumber);
        Stale.Remove(doc.RuntimeSerialNumber);
    }

    private static void OnIdle(object? sender, EventArgs e)
    {
        if (running != 0 || DrawingWriter.Writing || Rhino.Commands.Command.InCommand()) return;
        ApplyRefs();
        uint serial = 0;
        lock (Dirty)
        {
            if (Dirty.Count == 0) return;
            var now = DateTime.UtcNow;
            foreach (var (key, time) in Dirty)
            {
                if (now - time < Quiet) continue;
                serial = key;
                break;
            }
            if (serial == 0) return;
            Dirty.Remove(serial);
        }
        var doc = RhinoDoc.FromRuntimeSerialNumber(serial);
        if (doc is null) return;
        try { Begin(doc); }
        catch (Exception error) { RhinoApp.WriteLine("JOHO 자동 갱신 오류: " + error.Message); }
    }

    /// <summary>기준이 바뀌고 잠잠해진 문서의 도면들에 축선·레벨을 다시 놓는다.</summary>
    private static void ApplyRefs()
    {
        uint serial = 0;
        lock (Dirty)
        {
            var now = DateTime.UtcNow;
            foreach (var (key, time) in RefDirty)
            {
                if (now - time < Quiet) continue;
                serial = key;
                break;
            }
            if (serial == 0) return;
            RefDirty.Remove(serial);
        }
        var doc = RhinoDoc.FromRuntimeSerialNumber(serial);
        if (doc is null) return;
        try
        {
            if (RefStore.ApplyAll(doc) > 0) doc.Views.Redraw();
        }
        catch (Exception error) { RhinoApp.WriteLine("JOHO 축선·레벨 갱신 오류: " + error.Message); }
        JohoDoc.RaiseChanged(doc, JohoChange.Drawings);
    }

    /// <summary>방금 축선·레벨을 모든 도면에 다시 놓았다.</summary>
    public static void ClearRefs(RhinoDoc doc)
    {
        lock (Dirty) RefDirty.Remove(doc.RuntimeSerialNumber);
    }

    private static void Begin(RhinoDoc doc)
    {
        var serial = doc.RuntimeSerialNumber;
        if (DrawingWriter.DeleteOrphans(doc) > 0) doc.Views.Redraw();
        var frames = SectionStore.All(doc).Where(DrawingService.HasDrawing).ToList();
        if (frames.Count == 0) { Stale.Remove(serial); return; }

        // 범위 안이 그대로인 도면은 건너뛴다.
        var jobs = new List<(SectionFrame Frame, EngineInput Input)>();
        foreach (var frame in frames)
        {
            var input = DrawingEngine.Collect(doc, frame, materialize: false);
            if (!DrawingService.IsCurrent(doc, frame, input)) jobs.Add((frame, input));
        }
        if (jobs.Count == 0)
        {
            if (Stale.Remove(serial)) JohoDoc.RaiseChanged(doc, JohoChange.Drawings);
            return;
        }
        if (!JohoDoc.GetSettings(doc).AutoUpdate)
        {
            if (Stale.Add(serial)) JohoDoc.RaiseChanged(doc, JohoChange.Drawings);
            return;
        }

        foreach (var (_, input) in jobs) input.Materialize();
        running = serial;
        JohoDoc.RaiseChanged(doc, JohoChange.Drawings);
        Task.Run(() => jobs.Select(job => DrawingEngine.Compute(job.Input)).ToList()).ContinueWith(task =>
            RhinoApp.InvokeOnUiThread((Action)(() => End(serial, jobs, task))));
    }

    private static void End(uint serial, List<(SectionFrame Frame, EngineInput Input)> jobs, Task<List<EngineOutput>> task)
    {
        running = 0;
        var doc = RhinoDoc.FromRuntimeSerialNumber(serial);
        if (doc is null) return;
        try
        {
            if (task.IsFaulted)
            {
                RhinoApp.WriteLine("JOHO 자동 갱신 오류: " + (task.Exception?.GetBaseException().Message ?? "알 수 없는 오류"));
                return;
            }
            // 계산하는 동안 또 바뀌었으면 이 결과는 낡았다. 버리고, 다음에 한가할 때 다시 한다.
            if (IsDirty(doc)) return;
            for (var i = 0; i < jobs.Count; i++)
            {
                var frame = SectionStore.TryFind(doc, jobs[i].Frame.Data.Id);
                if (frame is null) continue;
                DrawingService.Finish(doc, frame, jobs[i].Input, task.Result[i]);
            }
            Stale.Remove(serial);
        }
        catch (Exception error)
        {
            RhinoApp.WriteLine("JOHO 자동 갱신 오류: " + error.Message);
        }
        finally
        {
            JohoDoc.RaiseChanged(doc, JohoChange.Drawings);
        }
    }
}
