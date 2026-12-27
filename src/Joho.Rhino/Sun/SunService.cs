using System.Globalization;
using Joho.Mcp;
using Rhino;
using Rhino.Display;

namespace Joho.Sun;

/// <summary>오류는 아니지만 할 수 없는 까닭. Status는 MCP가 그대로 알린다(busy, no_location, failed).</summary>
public sealed class SunException : InvalidOperationException
{
    public SunException(string status, string message) : base(message) => Status = status;
    public string Status { get; }
}

/// <summary>한 장을 받은 결과.</summary>
/// <param name="Leftovers">시작 전과 달라진 채 남은 것. 없어야 한다.</param>
/// <param name="MarkedModified">고친 것이 없던 문서에 Rhino의 '수정됨' 표시가 켜진 채 남았다.</param>
public sealed record SunStill(byte[] Png, int Width, int Height, string View, SunAngle Sun, string[] Leftovers, bool MarkedModified);

/// <summary>
/// 해 도구의 서비스. 패널과 MCP가 함께 쓴다. 문서의 해와 뷰의 표시를 빌리는 일(미리보기, 임시 적용, 그림, 영상)은 한 번에 하나만 한다.
/// 따로 적지 않은 것은 UI 스레드에서 부른다.
/// </summary>
public static class SunService
{
    private static SunSession? style;
    private static bool still;

    public static PreviewPlayer? Preview { get; private set; }
    public static ExportJob? Current { get; private set; }

    /// <summary>그림이나 영상이 끝나 다시 임시 적용을 할 수 있다.</summary>
    public static event Action? Idle;

    public static bool Busy => still || Current is { Finished: false };

    /// <summary>처음 쓰는 옵션. 원본의 기본값이고, 날짜와 절기는 문서의 해 설정에서 온다.</summary>
    public static MotionOptions Defaults(RhinoDoc doc)
    {
        var o = new MotionOptions();
        var year = DateTime.Today.Year;
        var sunDate = doc.Lights.Sun.GetDateTime(DateTimeKind.Local);
        if (sunDate.Year >= 1900 && sunDate.Year <= 2100) { year = sunDate.Year; o.FixedDate = sunDate.Date; }
        o.StartDate = new DateTime(year, 1, 1); o.EndDate = new DateTime(year, 12, 31);
        o.DateHolds = SeasonHolds(year, SunSite.Read(doc));
        o.OutputFolder = DefaultFolder(doc);
        return o;
    }

    public static string SeasonHolds(int year, SunSite site) => string.Join(", ", Enumerable.Range(0, 4).Select(i => Seasons.LocalDate(year, i, site.UtcOffset, site.Latitude).ToString("MM-dd", CultureInfo.InvariantCulture)));

    public static string DefaultFolder(RhinoDoc doc)
    {
        var parent = string.IsNullOrEmpty(doc.Path) ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : Path.GetDirectoryName(doc.Path);
        return Path.Combine(parent ?? "", "JohoSun_Exports");
    }

    /// <summary>해의 위치가 없는 문서의 말. 있으면 null.</summary>
    public static string? LocationProblem(RhinoDoc doc)
    {
        if (SunSite.Read(doc).IsSet) return null;
        // 기준점에만 있으면 해는 그 위치를 모른다. 대신 쓰지 않고 알린다.
        var anchor = Data.DocLocation.Read(doc).Location;
        return "문서에 위치가 없습니다. " + (anchor is null ? "" : FormattableString.Invariant($"지구 기준점에는 위도 {anchor.Latitude}, 경도 {anchor.Longitude}이(가) 있지만 해 설정에는 없습니다. ")) +
            "JOHO 해 패널(JohoSun 명령)의 ‘위치 · 북쪽 설정’이나 joho_sun_set으로 위도와 경도를 정하세요.";
    }

    private static void NeedLocation(RhinoDoc doc)
    {
        if (LocationProblem(doc) is { } problem) throw new SunException("no_location", problem);
    }

    internal static void CheckView(RhinoView view, MotionOptions options)
    {
        // 창 없이 열린 문서의 뷰는 크기가 0이다. 그릴 화면이 없으므로 그렇게 말한다.
        var size = view.ActiveViewport.Size;
        if (size.Width <= 0 || size.Height <= 0)
            throw new SunException("failed", "이 문서의 뷰가 화면에 열려 있지 않습니다. 문서의 창을 연 뒤 다시 하세요.");
        using var mode = view.ActiveViewport.DisplayMode;
        if (options.UseCurrentDisplay && mode.EnglishName.Contains("Raytraced", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("현재 표시 모드는 실시간 뷰포트만 지원합니다. 단색 다이어그램을 선택하세요.");
    }

    // ── 미리보기와 임시 적용(패널) ─────────────────────────────────

    public static PreviewPlayer OpenPreview(RhinoDoc doc, MotionOptions options)
    {
        if (Busy) throw new SunException("busy", "MP4 생성이 끝난 뒤 프리뷰를 실행하세요.");
        StopPreview();
        ReleaseStyle();
        return Preview = new PreviewPlayer(doc, Timeline.Build(options));
    }

    public static void StopPreview()
    {
        Preview?.Dispose();
        Preview = null;
    }

    /// <summary>재생 없이 표시만 잠시 적용한다. 같은 문서와 뷰에 이미 적용했으면 표시만 바꾼다.</summary>
    public static void HoldStyle(RhinoDoc doc, MotionOptions options, DateTime when)
    {
        if (Busy || doc.Views.ActiveView is not { } view) return;
        if (style is { } held)
        {
            if (held.Suspended && !held.IsDisposed) return;
            if (held.Matches(doc, view)) { held.UpdateDisplay(options); return; }
            ReleaseStyle();
        }
        style = new SunSession(doc, view, options);
        try { style.Apply(when); }
        catch { ReleaseStyle(); throw; }
    }

    public static bool StyleHeldBy(RhinoDoc doc) => style is { IsDisposed: false } held && held.Matches(doc, held.View);

    /// <summary>위치를 고친 뒤: 임시 적용한 조명을 새 해에 맞춘다.</summary>
    public static void RefreshStyle() => style?.UpdateLighting();

    /// <summary>임시 적용을 푼다. 되돌리지 못한 것이 있으면 그 말을 준다.</summary>
    public static string ReleaseStyle()
    {
        var held = style;
        style = null;
        held?.Dispose();
        return held?.RestoreProblem ?? "";
    }

    // ── 영상 ────────────────────────────────────────────────────

    /// <summary>시간표대로 받아 영상으로 만드는 일을 시작한다. 끝나면 ExportJob.Changed가 온다.</summary>
    public static ExportJob StartExport(RhinoDoc doc, RhinoView view, MotionOptions options)
    {
        if (Busy) throw new SunException("busy", "이미 촬영 중입니다.");
        NeedLocation(doc);
        StopPreview();
        ReleaseStyle();
        Current?.Dispose();
        var job = Current = new ExportJob(doc, view, options);
        job.Changed += (_, _) => { if (job.Finished) Idle?.Invoke(); };
        try { job.Start(); return job; }
        catch { job.Dispose(); Current = null; throw; }
    }

    // ── 한 장 ────────────────────────────────────────────────────

    /// <summary>
    /// 한 시각의 그림 한 장. 아래 띠는 없다. 아무 스레드에서나 부른다: 문서와 뷰를 만지는 걸음만 UI 스레드에서 하고, 걸음 사이에 Rhino가 화면을 그리게 둔다.
    /// </summary>
    public static async Task<SunStill> CaptureAsync(RhinoDoc doc, RhinoView view, MotionOptions options, DateTime when, CancellationToken cancel)
    {
        SunSession? session = null;
        SunFootprint? before = null;
        var (width, height, name, mine) = (0, 0, "", false);
        try
        {
            await RhinoDispatch.InvokeAsync(() =>
            {
                if (Busy) throw new SunException("busy", "이미 촬영 중입니다.");
                NeedLocation(doc);
                StopPreview();
                ReleaseStyle();
                still = mine = true;
                CheckView(view, options);
                var size = view.ActiveViewport.Size;
                var output = OutputSize.Calculate(options.Width, options.Height, options.ViewportRatio, size.Width, size.Height, 0);
                (width, height, name) = (output.Width, output.Height, view.ActiveViewport.Name);
                before = SunFootprint.Of(doc, view);
                session = new SunSession(doc, view, options, ViewportFrames.Scale(size, width, height, options.ViewportRatio));
                session.Apply(when);
                return true;
            });
            for (var tries = 0; ; tries++)
            {
                await Task.Delay(30, cancel);
                var png = await RhinoDispatch.InvokeAsync(() =>
                {
                    if (session!.IsDisposed) throw new InvalidOperationException("문서가 닫혀 촬영을 중단했습니다.");
                    using var picture = session.Suspended ? null : session.Capture(width, height, options.ViewportRatio);
                    if (picture is null) return null;
                    using var stream = new MemoryStream();
                    picture.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                    return stream.ToArray();
                });
                if (png is not null)
                {
                    return await RhinoDispatch.InvokeAsync(() =>
                    {
                        session!.Dispose();
                        var after = SunFootprint.Of(doc, view);
                        return new SunStill(png, width, height, name, SunPosition.At(SunSite.Read(doc), when), before!.Changes(after), after.Modified && !before.Modified);
                    });
                }
                if (tries > 100) throw new InvalidOperationException("뷰의 표시 모드가 바뀌지 않아 그림을 받지 못했습니다.");
            }
        }
        finally
        {
            if (mine) await RhinoDispatch.InvokeAsync(() => { session?.Dispose(); still = false; Idle?.Invoke(); return true; });
        }
    }
}
