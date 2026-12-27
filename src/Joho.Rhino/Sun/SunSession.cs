using Rhino;
using Rhino.Display;
using Joho.Data;

namespace Joho.Sun;

/// <summary>시작할 때의 해 설정. 시각을 옮기고, 끝나면 되돌린다.</summary>
internal sealed class SunState
{
    private readonly DateTime clock;
    private readonly bool enabled, manual;
    private readonly double intensity, altitude, azimuth;
    private readonly SunSite site;
    private readonly Rhino.DocObjects.EarthAnchorPoint anchor;

    public SunState(RhinoDoc doc)
    {
        var s = doc.Lights.Sun;
        clock = s.GetDateTime(DateTimeKind.Local); enabled = s.Enabled; manual = s.ManualControlOn; intensity = s.Intensity; altitude = s.Altitude; azimuth = s.Azimuth;
        site = SunSite.Read(doc);
        anchor = doc.EarthAnchorPoint;
    }

    public double DayIntensity => intensity > 0 ? intensity : 1;

    internal void ApplyFrame(RhinoDoc doc, SolarDisplayScope display, DateTime siteTime, RhinoView? only)
    {
        var sun = doc.Lights.Sun;
        sun.ManualControlOn = false;
        sun.Enabled = true;
        sun.SetDateTime(DateTime.SpecifyKind(siteTime, DateTimeKind.Local), DateTimeKind.Local);
        UpdateLighting(doc, display);
        if (only is null) doc.Views.Redraw(); else only.Redraw();
    }

    internal void UpdateLighting(RhinoDoc doc, SolarDisplayScope display)
    {
        var sun = doc.Lights.Sun;
        if (!sun.Enabled) sun.Enabled = true;
        sun.Intensity = sun.Altitude > 0 ? DayIntensity : 0;
        display.UpdateSun(DayIntensity);
    }

    public void Restore(RhinoDoc doc)
    {
        var s = doc.Lights.Sun;
        s.ManualControlOn = false;
        s.SetDateTime(clock, DateTimeKind.Local);
        s.Intensity = intensity;
        if (manual) { s.ManualControlOn = true; s.Azimuth = azimuth; s.Altitude = altitude; }
        s.Enabled = enabled;
        // 해 설정을 바꾸면 Rhino가 지구 기준점을 해의 위치로 덮는다. 그동안 사람이 위치를 고치지 않았으면 기준점도 되돌린다.
        if (SunSite.Read(doc) == site) doc.EarthAnchorPoint = anchor;
        doc.Views.Redraw();
    }
}

/// <summary>
/// 문서의 해와 뷰의 표시를 잠시 빌려 쓰는 동안. 미리보기, 임시 적용, 그림, 영상이 모두 이것을 쓴다. Dispose하면 시작 전으로 되돌린다.
/// 그동안 문서를 저장하면 저장하는 동안만 되돌렸다가 이어 가고(임시 상태가 3dm에 들어가지 않는다), 문서를 닫으면 되돌리고 끝낸다.
/// UI 스레드에서 쓴다.
/// </summary>
internal sealed class SunSession : IDisposable
{
    private static readonly List<SunSession> Open = new();

    private readonly RhinoDoc doc;
    private readonly uint serial;
    private readonly double edgeScale;
    private MotionOptions options;
    private SunState sun;
    private SolarDisplayScope? display;
    private DateTime? time;
    private bool clean;

    static SunSession()
    {
        RhinoDoc.BeginSaveDocument += (_, e) => Each(e.DocumentSerialNumber, s => s.Suspend());
        RhinoDoc.EndSaveDocument += (_, e) => Each(e.DocumentSerialNumber, s => Eto.Forms.Application.Instance.AsyncInvoke(s.Resume));
        RhinoDoc.CloseDocument += (_, e) => Each(e.DocumentSerialNumber, s => s.Dispose());
    }

    public SunSession(RhinoDoc document, RhinoView view, MotionOptions options, double edgeScale = 1)
    {
        doc = document;
        serial = document.RuntimeSerialNumber;
        View = view;
        this.options = options.Clone();
        this.edgeScale = edgeScale;
        clean = !doc.Modified;
        sun = new SunState(doc);
        Edit(() => display = new SolarDisplayScope(doc, View, this.options, edgeScale));
        Open.Add(this);
    }

    public RhinoView View { get; }
    public bool IsDisposed { get; private set; }

    /// <summary>문서를 저장하는 동안이다. 문서는 시작 전의 모습이고 그림을 받을 수 없다.</summary>
    public bool Suspended { get; private set; }

    /// <summary>저장이 끝나 다시 이어 간다. 표시 모드의 id가 달라졌을 수 있다.</summary>
    public event Action? Resumed;

    /// <summary>되돌리지 못한 것이 있으면 그 말. 없으면 비어 있다.</summary>
    public string RestoreProblem { get; private set; } = "";

    public bool Matches(RhinoDoc? document, RhinoView? target) => !IsDisposed && !Suspended && display is { } scope && scope.Matches(document, target);

    /// <param name="onlyView">다른 뷰는 다시 그리지 않는다. 여러 장을 찍을 때 쓴다(뷰마다 그림자를 그리는 시간이 찍는 시간보다 길다).</param>
    public void Apply(DateTime when, bool onlyView = false)
    {
        time = when;
        if (display is { } scope) Edit(() => sun.ApplyFrame(doc, scope, when, onlyView ? View : null));
    }

    public void UpdateDisplay(MotionOptions changed)
    {
        options = changed.Clone();
        if (display is not { } scope) return;
        Edit(() => { scope.UpdateDisplay(options); sun.UpdateLighting(doc, scope); doc.Views.Redraw(); });
    }

    public void UpdateLighting()
    {
        if (display is { } scope) Edit(() => { sun.UpdateLighting(doc, scope); doc.Views.Redraw(); });
    }

    /// <summary>
    /// 지금의 뷰를 그림으로 받는다. 표시 모드를 바꾼 직후에는 앞의 모드로 그려지므로, 바꾼 모드로 그려지지 않았으면 null이다(잠시 뒤에 다시 부른다).
    /// </summary>
    public System.Drawing.Bitmap? Capture(int width, int height, bool viewportRatio)
    {
        if (display is not { } scope) return null;
        return ViewportFrames.Read(View, width, height, viewportRatio, scope.DiagramMode);
    }

    private void Suspend()
    {
        if (IsDisposed || Suspended) return;
        Suspended = true;
        Restore();
        // 저장이 끝났다는 알림이 오지 않아도 이어 간다.
        var timer = new Eto.Forms.UITimer { Interval = 3 };
        timer.Elapsed += (_, _) => { timer.Stop(); timer.Dispose(); Resume(); };
        timer.Start();
    }

    private void Resume()
    {
        if (IsDisposed || !Suspended || RhinoDoc.FromRuntimeSerialNumber(serial) is null) return;
        try
        {
            clean = !doc.Modified;
            sun = new SunState(doc);
            Edit(() => display = new SolarDisplayScope(doc, View, options, edgeScale));
            if (time is { } when) Apply(when);
            Suspended = false;
            Resumed?.Invoke();
        }
        catch (Exception error)
        {
            Dispose();
            RhinoApp.WriteLine("JOHO 해: " + error.Message);
        }
    }

    private void Restore()
    {
        Edit(() =>
        {
            try { display?.Dispose(); } catch (Exception error) { RestoreProblem = "표시 설정 복원 확인 필요: " + error.Message; }
            display = null;
            try { sun.Restore(doc); } catch (Exception error) { RestoreProblem += (RestoreProblem.Length == 0 ? "" : " · ") + "태양 설정 복원 확인 필요: " + error.Message; }
        });
    }

    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        Open.Remove(this);
        // 저장하는 동안이면 이미 되돌려져 있다. 문서가 없으면 되돌릴 것도 없다.
        if (!Suspended && RhinoDoc.FromRuntimeSerialNumber(serial) is not null) Restore();
    }

    /// <summary>
    /// 우리가 바꾸고 되돌리는 것은 문서를 고친 것이 아니다. 시작할 때 고친 것이 없던 문서는 '수정됨'이 켜지지 않게 한다.
    /// 그사이에 다른 것이 문서를 고쳤으면 그 뒤로는 손대지 않는다. Mac에서는 듣지 않는다(SunFootprint.Modified).
    /// </summary>
    private void Edit(Action change)
    {
        clean &= !doc.Modified;
        // 사용자의 명령이 도는 중이어도 그 명령의 되돌리기에 우리의 임시 조명이 섞이지 않게 한다.
        var undo = doc.UndoRecordingEnabled;
        doc.UndoRecordingEnabled = false;
        try { change(); }
        finally
        {
            doc.UndoRecordingEnabled = undo;
            if (clean) doc.Modified = false;
        }
    }

    private static void Each(uint document, Action<SunSession> action)
    {
        foreach (var session in Open.Where(s => s.serial == document).ToList()) action(session);
    }
}

/// <summary>
/// 끝난 뒤에 시작 전과 견줄 문서의 모습. 해 설정, 지구 기준점, 조명, 뷰의 표시, Rhino의 표시 모드 목록, 하늘빛과 바닥.
/// </summary>
internal sealed class SunFootprint
{
    private readonly Dictionary<string, string> parts = new();

    /// <summary>
    /// 저장하지 않은 변경이 있다고 Rhino가 말하는가. 되돌린 것과 따로 센다: Mac의 Rhino는 doc.Modified = false를 넣어도 참으로 읽히므로
    /// 문서가 모두 되돌아와도 이 표시는 켜진 채 남을 수 있다.
    /// </summary>
    public bool Modified { get; private set; }

    public static SunFootprint Of(RhinoDoc doc, RhinoView view)
    {
        var made = new SunFootprint();
        var p = made.parts;
        var s = doc.Lights.Sun;
        FormattableString sun = $"{s.Enabled}|{s.ManualControlOn}|{s.Intensity:R}|{s.GetDateTime(DateTimeKind.Local):O}|{SunSite.Read(doc)}|{(s.ManualControlOn ? $"{s.Azimuth:F6}|{s.Altitude:F6}" : "")}";
        p["sun"] = FormattableString.Invariant(sun);
        using (var a = doc.EarthAnchorPoint)
            p["earth_anchor"] = FormattableString.Invariant($"{a.EarthBasepointLatitude:F9}|{a.EarthBasepointLongitude:F9}|{a.EarthBasepointElevation:F6}|{a.ModelBasePoint}|{a.ModelNorth}|{a.ModelEast}");
        p["lights"] = string.Join(";", doc.Lights.Where(l => !l.IsDeleted).Select(l => $"{l.Id}|{l.LightGeometry.IsEnabled}|{l.LightGeometry.Intensity}|{l.LightGeometry.Direction}|{l.LightGeometry.Location}|{l.LightGeometry.Diffuse.ToArgb()}").OrderBy(x => x, StringComparer.Ordinal));
        var v = view.ActiveViewport;
        using (var mode = v.DisplayMode) p["view_display"] = $"{mode.Id}|{v.ConstructionGridVisible}|{v.ConstructionAxesVisible}|{v.WorldAxesVisible}";
        p["display_modes"] = string.Join(";", DisplayModeDescription.GetDisplayModes().Select(m => m.Id.ToString()).OrderBy(x => x, StringComparer.Ordinal));
        p["environment"] = FormattableString.Invariant($"{doc.RenderSettings.Skylight.Enabled}|{doc.RenderSettings.Skylight.ShadowIntensity:R}|{doc.RenderSettings.GroundPlane.Enabled}");
        made.Modified = doc.Modified;
        return made;
    }

    /// <summary>달라진 것의 이름. 없으면 빈 목록.</summary>
    public string[] Changes(SunFootprint after) => parts.Where(p => after.parts[p.Key] != p.Value).Select(p => p.Key).ToArray();
}
