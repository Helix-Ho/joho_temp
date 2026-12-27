using System.Diagnostics;
using System.Globalization;
using System.Text;
using Joho.Mcp;
using Rhino;
using Rhino.Display;
using D = System.Drawing;

namespace Joho.Sun;

public enum ExportOutcome { Running, Video, FramesOnly, Cancelled, Failed }

/// <summary>
/// 시간표대로 뷰를 한 장씩 받아 MP4로 만드는 일. UI 스레드에서 한 걸음씩 한다: 해를 옮기고 받는다 → 모두 받으면 문서를 되돌리고 인코더를 부른다.
/// PNG로 적는 것만 다른 스레드에서 한 장씩 한다. 끝나거나 취소되거나 실패하면 문서는 시작 전과 같다.
/// 영상 도우미가 없거나 실패하면 프레임 그림과 info.txt를 남긴다(FramesOnly).
/// </summary>
public sealed class ExportJob : IDisposable
{
    private const int MostTries = 120;

    private readonly RhinoDoc doc;
    private readonly uint serial;
    private readonly RhinoView view;
    private readonly MotionPlan plan;
    private readonly string solarContext;
    private readonly SunSite site;
    private readonly SunFootprint before;
    private readonly List<string> manifest = new();
    private readonly object logLock = new();
    private readonly Stopwatch watch = new();
    private SunSession? session;
    private string scene = "", viewState = "";
    private int index, tries;
    private bool restored, busy, cancelled, frameReady, warm, resourcesDisposed;
    private Task? pendingWrite;
    private string? workFolder, frameFolder, encodingPath, failureMessage, encoderMissing;
    private string infoText = "", error = "", lastEncoderLine = "";
    private Process? encoder;
    private volatile string status = "준비 중";

    public event EventHandler? Changed;

    public string Status => status;
    public string Error => error;
    public bool Finished => Outcome != ExportOutcome.Running;
    public ExportOutcome Outcome { get; private set; }
    public bool Succeeded => Outcome is ExportOutcome.Video or ExportOutcome.FramesOnly;
    public uint Document => serial;
    public string ViewName { get; }
    /// <summary>결과가 있는 폴더.</summary>
    public string? Folder { get; private set; }
    /// <summary>만든 영상. 만들지 못했으면 null.</summary>
    public string? VideoPath { get; private set; }
    /// <summary>남긴 프레임 그림의 폴더. 남기지 않았으면 null.</summary>
    public string? FramesFolder { get; private set; }
    public string? InfoPath { get; private set; }
    public int Width { get; }
    public int Height { get; }
    public MotionPlan Plan => plan;
    public int Captured => index;
    public double Seconds => watch.Elapsed.TotalSeconds;
    /// <summary>시작 전과 달라진 채 남은 것. 되돌린 뒤에 정해진다.</summary>
    public string[] Leftovers { get; private set; } = Array.Empty<string>();
    /// <summary>고친 것이 없던 문서에 Rhino의 '수정됨' 표시가 켜진 채 남았다.</summary>
    public bool MarkedModified { get; private set; }

    public ExportJob(RhinoDoc document, RhinoView target, MotionOptions options)
    {
        doc = document; view = target; serial = document.RuntimeSerialNumber;
        SunService.CheckView(view, options);
        plan = Timeline.Build(options);
        ViewName = view.ActiveViewport.Name;
        site = SunSite.Read(doc);
        solarContext = site.ToString();
        before = SunFootprint.Of(doc, view);
        var size = view.ActiveViewport.Size;
        var output = OutputSize.Calculate(options.Width, options.Height, options.ViewportRatio, size.Width, size.Height, options.FooterPercent);
        Width = output.Width; Height = output.Height;
    }

    // ── 촬영하는 동안 바뀌면 안 되는 것 ─────────────────────────────

    private static string SceneState(RhinoDoc d)
    {
        var b = new StringBuilder();
        foreach (var o in d.Objects) if (!o.IsDeleted) b.Append(o.Id).Append(':').Append(o.RuntimeSerialNumber).Append(':').Append(o.IsHidden).Append(':').Append(o.Attributes.LayerIndex).Append(';');
        foreach (var l in d.Layers) if (!l.IsDeleted) b.Append(l.Id).Append(':').Append(l.IsVisible).Append(';');
        return b.ToString();
    }

    private static string ViewState(RhinoView v)
    {
        var p = v.ActiveViewport;
        string projection, camera = p.CameraLocation.ToString();
        // An orthographic view has no lens. Rhino recalculates its nominal
        // 35mm value during redraw, even when the camera did not change.
        if (p.IsParallelProjection)
        {
            p.GetFrustum(out var left, out var right, out var bottom, out var top, out _, out _);
            projection = string.Join(",", new[] { left, right, bottom, top }.Select(x => x.ToString("F6", CultureInfo.InvariantCulture)));
            // Near/far adjustment can also translate an orthographic camera
            // along its sight line. Only lateral movement changes the image.
            var direction = p.CameraDirection; direction.Unitize();
            var location = p.CameraLocation;
            var along = location.X * direction.X + location.Y * direction.Y + location.Z * direction.Z;
            var lateral = location - direction * along;
            camera = string.Join(",", new[] { lateral.X, lateral.Y, lateral.Z }.Select(x => x.ToString("F6", CultureInfo.InvariantCulture)));
        }
        else projection = p.Camera35mmLensLength.ToString("F6", CultureInfo.InvariantCulture);
        using var mode = p.DisplayMode;
        return p.Id + "|" + camera + "|" + p.CameraDirection + "|" + p.CameraUp + "|" + projection + "|" + p.IsParallelProjection + "|" + mode.Id + "|" + p.Size;
    }

    // 원본은 활성 문서와 활성 뷰가 바뀌어도 멈췄다(화면의 버퍼를 읽었으므로). 지금은 찍는 뷰만 그대로면 된다.
    private void VerifyScene()
    {
        if (RhinoDoc.FromRuntimeSerialNumber(serial) is null || session!.IsDisposed) throw new InvalidOperationException("문서가 닫혀 촬영을 중단했습니다.");
        if (doc.Views.Find(view.MainViewport.Id) is null || ViewState(view) != viewState) throw new InvalidOperationException("뷰가 바뀌어 촬영을 중단했습니다. 현재 뷰로 다시 시작하세요.");
        if (SceneState(doc) != scene) throw new InvalidOperationException("모델 또는 표시 상태가 바뀌어 촬영을 중단했습니다.");
        if (SunSite.Read(doc).ToString() != solarContext) throw new InvalidOperationException("위치·북쪽·시간대 설정이 바뀌어 촬영을 중단했습니다.");
    }

    // ── 시작 ────────────────────────────────────────────────────

    public void Start()
    {
        var o = plan.Options;
        if (string.IsNullOrWhiteSpace(o.OutputFolder)) throw new ArgumentException("저장 폴더를 선택하세요.");
        watch.Start();
        encoderMissing = SunEncoder.Missing;
        var name = OutputNaming.Name(o.OutputName, DateTime.Now);
        var keep = o.SaveFrames || encoderMissing is not null;
        try
        {
            workFolder = Path.Combine(Path.GetTempPath(), "JohoSun", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(workFolder);
            if (keep)
            {
                Folder = OutputNaming.AvailableFolder(o.OutputFolder, name);
                VideoPath = Path.Combine(Folder, Path.GetFileName(Folder) + ".mp4");
                FramesFolder = frameFolder = Path.Combine(Folder, "frames");
                InfoPath = Path.Combine(Folder, "info.txt");
            }
            else
            {
                Folder = Path.GetFullPath(o.OutputFolder);
                VideoPath = OutputNaming.AvailableVideo(Folder, name);
                frameFolder = Path.Combine(workFolder, "frames");
            }
            Directory.CreateDirectory(Folder);
            Directory.CreateDirectory(frameFolder);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            CleanWorkFiles();
            throw new InvalidOperationException("저장 폴더에 쓸 수 없습니다: " + problem.Message);
        }
        encodingPath = Path.Combine(workFolder, "video.mp4");
        infoText = Info();
        WriteInfo("Started");
        session = new SunSession(doc, view, o, ViewportFrames.Scale(view.ActiveViewport.Size, Width, Height, o.ViewportRatio));
        session.Resumed += Snapshot;
        Snapshot();
        status = "캡처 0 / " + plan.Frames.Count;
        _ = Task.Run(Loop);
        Notify();
    }

    private void Snapshot() { viewState = ViewState(view); scene = SceneState(doc); frameReady = warm = false; }

    private string Info()
    {
        var o = plan.Options;
        var c = CultureInfo.InvariantCulture;
        using var mode = view.ActiveViewport.DisplayMode;
        var time = o.Mode == MotionMode.TimeOfDay;
        return string.Join("\r\n",
            "JOHO Sun: " + JohoInfo.Version, "Rhino: " + RhinoApp.Version, "View: " + ViewName, "Display: " + mode.EnglishName, "Document: " + doc.Path,
            "Latitude: " + site.Latitude.ToString("R", c), "Longitude: " + site.Longitude.ToString("R", c), "UTC offset: " + site.UtcOffset.ToString(c), "North angle: " + site.North.ToString("R", c),
            "Images: " + plan.Frames.Count, "Playback frames: " + plan.TotalPlaybackFrames, "FPS: " + o.FramesPerSecond, "Expected seconds: " + plan.DurationSeconds.ToString("0.000000", c), "Size: " + Width + "x" + Height,
            "Style: " + (o.UseCurrentDisplay ? "Current viewport" : "Monochrome diagram"), "Surface: " + o.SurfaceColor, "Edges: " + o.EdgeColor + " / " + o.EdgeWidth + " px",
            "Shadow strength: " + o.ShadowStrength + "%", "Dark surface brightness: " + o.DarkBrightness, "Ambient shadows: " + o.AmbientShadows,
            "Mode: " + o.Mode, "Start: " + plan.Start.ToString("yyyy-MM-dd HH:mm", c), "End: " + plan.End.ToString("yyyy-MM-dd HH:mm", c),
            "Interval: " + (time ? o.StepMinutes + " minutes" : o.StepDays + " days"), "Hold points: " + (time ? o.TimeHolds : o.DateHolds), "Extra hold seconds: " + o.HoldSeconds.ToString(c),
            "Capture: view drawn at the output size; centered crop on one axis, footer inside final frame", "Viewport aspect ratio: " + o.ViewportRatio, "Title: " + o.FooterTitle, "Save frames: " + o.SaveFrames,
            "Shadow map: " + o.ShadowResolution + " px", "Footer height: " + o.FooterPercent + "% of final image (" + OutputSize.Footer(Height, o.FooterPercent) + " px)", "");
    }

    // ── 한 걸음 ──────────────────────────────────────────────────

    // 창의 타이머(UITimer)는 Rhino가 뒤에 있으면 Mac이 늦춘다. 그래서 걸음은 다른 스레드에서 재고 한 걸음씩 UI 스레드에 맡긴다.
    private async Task Loop()
    {
        while (!Finished)
        {
            await Task.Delay(15).ConfigureAwait(false);
            await RhinoDispatch.InvokeAsync(() => { Step(); return true; }).ConfigureAwait(false);
        }
    }

    private void Step()
    {
        if (busy || Finished) return;
        busy = true;
        try
        {
            if (pendingWrite is not null)
            {
                if (pendingWrite.IsCompleted) { var completed = pendingWrite; pendingWrite = null; completed.GetAwaiter().GetResult(); }
                else if (cancelled || index == plan.Frames.Count || frameReady) return;
            }
            if (cancelled) { FinishCancelled(); return; }
            if (encoder is not null) { if (encoder.HasExited) FinishEncoding(); Notify(); return; }
            if (index == plan.Frames.Count) { Restore(); BeginEncoding(); Notify(); return; }
            if (session!.Suspended) return; // 문서를 저장하는 동안.
            VerifyScene();
            var frame = plan.Frames[index];
            if (!frameReady)
            {
                session.Apply(frame.When, onlyView: true);
                frameReady = true; tries = 0;
                // 표시 모드를 막 바꾼 첫 장만 한 걸음 기다린다. 해는 옮긴 바로 뒤에 찍어도 그 시각의 그림자다(docs/SUN.md의 실험).
                if (!warm) { warm = true; return; }
            }
            var picture = session.Capture(Width, Height, plan.Options.ViewportRatio);
            if (picture is null)
            {
                if (++tries > MostTries) throw new InvalidOperationException("뷰의 표시 모드가 바뀌지 않아 촬영을 중단했습니다.");
                return;
            }
            try { FramePainter.Paint(picture, plan, frame, site.Latitude, site.Longitude); VerifyScene(); }
            catch { picture.Dispose(); throw; }
            var path = Path.Combine(frameFolder!, index.ToString("D6", CultureInfo.InvariantCulture) + ".png");
            // Own an independent bitmap; the worker never touches Rhino.
            pendingWrite = Task.Run(() => { using (picture) picture.Save(path, D.Imaging.ImageFormat.Png); });
            manifest.Add(path + "\t" + frame.PlaybackFrames.ToString(CultureInfo.InvariantCulture));
            index++; frameReady = false;
            status = "캡처 " + index + " / " + plan.Frames.Count + "   " + frame.When.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            Notify();
        }
        catch (Exception problem)
        {
            if (pendingWrite is { IsCompleted: false }) { failureMessage = problem.Message; cancelled = true; }
            else Finish(ExportOutcome.Failed, problem.Message);
        }
        finally { busy = false; }
    }

    private void BeginEncoding()
    {
        if (encoderMissing is not null) { FinishFrames(encoderMissing); return; }
        var list = Path.Combine(workFolder!, "manifest.tsv");
        File.WriteAllLines(list, manifest, new UTF8Encoding(false));
        encoder = new Process { StartInfo = SunEncoder.Command(list, encodingPath!, Width, Height, plan.Options.FramesPerSecond) };
        encoder.OutputDataReceived += Output; encoder.ErrorDataReceived += Output;
        status = "MP4 준비 중";
        try { encoder.Start(); }
        catch (Exception problem)
        {
            encoder.Dispose(); encoder = null;
            FinishFrames("영상 도우미를 시작하지 못했습니다(" + problem.Message + ").");
            return;
        }
        encoder.BeginOutputReadLine(); encoder.BeginErrorReadLine();
    }

    private void FinishEncoding()
    {
        if (encoder!.ExitCode == 0 && File.Exists(encodingPath) && new FileInfo(encodingPath!).Length > 0)
        {
            File.Move(encodingPath!, VideoPath!);
            Finish(ExportOutcome.Video, "완료 · " + Timeline.Duration(plan.DurationSeconds));
            return;
        }
        try { encoder.WaitForExit(); } catch { }
        FinishFrames("MP4 인코딩에 실패했습니다" + (lastEncoderLine.Length > 0 ? "(" + lastEncoderLine + ")." : "."));
    }

    /// <summary>영상 없이 마친다. 임시 폴더에 있던 프레임은 저장 위치로 옮긴다.</summary>
    private void FinishFrames(string reason)
    {
        VideoPath = null;
        if (FramesFolder is null)
        {
            var name = OutputNaming.Name(plan.Options.OutputName, DateTime.Now);
            var folder = OutputNaming.AvailableFolder(plan.Options.OutputFolder, name);
            var target = Path.Combine(folder, "frames");
            Directory.CreateDirectory(target);
            foreach (var file in Directory.GetFiles(frameFolder!, "*.png")) File.Move(file, Path.Combine(target, Path.GetFileName(file)));
            Folder = folder; FramesFolder = target; InfoPath = Path.Combine(folder, "info.txt");
        }
        Finish(ExportOutcome.FramesOnly, reason + " 프레임 그림 " + index + "장과 info.txt를 남겼습니다.");
    }

    private void Output(object sender, DataReceivedEventArgs e)
    {
        if (e.Data is null) return;
        status = lastEncoderLine = e.Data;
        lock (logLock) { try { File.AppendAllText(Path.Combine(workFolder!, "encoder.log"), e.Data + Environment.NewLine, new UTF8Encoding(false)); } catch { } }
    }

    // ── 끝 ──────────────────────────────────────────────────────

    private void Restore()
    {
        if (restored) return;
        restored = true;
        if (session is null) return;
        session.Resumed -= Snapshot;
        session.Dispose();
        if (session.RestoreProblem.Length > 0) error = session.RestoreProblem;
        if (RhinoDoc.FromRuntimeSerialNumber(serial) is not null && doc.Views.Find(view.MainViewport.Id) is not null)
        {
            var after = SunFootprint.Of(doc, view);
            Leftovers = before.Changes(after);
            MarkedModified = after.Modified && !before.Modified;
        }
    }

    private void FinishCancelled()
    {
        if (failureMessage is not null) Finish(ExportOutcome.Failed, failureMessage);
        else Finish(ExportOutcome.Cancelled, FramesFolder is not null ? "취소됨 · 캡처 파일은 보존했습니다." : "취소됨");
    }

    private void Finish(ExportOutcome outcome, string message)
    {
        if (Finished) return;
        Restore();
        // Drain redirected output before deleting its log; otherwise a late
        // callback can recreate the temporary directory contents after cleanup.
        if (encoder is not null) { try { if (encoder.HasExited) encoder.WaitForExit(); } catch { } }
        if (outcome is ExportOutcome.Failed or ExportOutcome.Cancelled) VideoPath = null;
        status = error.Length > 0 ? message + " · " + error : message;
        if (outcome != ExportOutcome.Video) error = status;
        Outcome = outcome;
        watch.Stop();
        WriteInfo(status);
        CleanWorkFiles();
        ReleaseResources();
        Notify();
    }

    private void ReleaseResources()
    {
        if (resourcesDisposed) return;
        resourcesDisposed = true;
        if (encoder is not null) { encoder.OutputDataReceived -= Output; encoder.ErrorDataReceived -= Output; encoder.Dispose(); }
    }

    private void WriteInfo(string result)
    {
        if (InfoPath is null) return;
        try
        {
            File.WriteAllText(InfoPath, infoText + "\r\nStatus: " + result + "\r\nCaptured images: " + index + " / " + plan.Frames.Count + "\r\n\r\n" + SunText.Timetable(plan), new UTF8Encoding(false));
        }
        catch { }
    }

    private void CleanWorkFiles()
    {
        if (workFolder is null) return;
        // Only files in this job's generated temporary directory are removed.
        var temporary = Path.Combine(workFolder, "frames");
        if (Directory.Exists(temporary))
        {
            foreach (var file in Directory.GetFiles(temporary, "*.png")) { try { File.Delete(file); } catch { } }
            try { Directory.Delete(temporary, false); } catch { }
        }
        foreach (var name in new[] { "manifest.tsv", "encoder.log", "video.mp4" }) { try { File.Delete(Path.Combine(workFolder, name)); } catch { } }
        try { Directory.Delete(workFolder, false); } catch { }
    }

    private void Notify() => Changed?.Invoke(this, EventArgs.Empty);

    public void Cancel()
    {
        if (Finished) return;
        cancelled = true;
        if (encoder is not null) { try { if (!encoder.HasExited) { encoder.Kill(); encoder.WaitForExit(5000); } } catch { } }
        if (!busy && pendingWrite is null) FinishCancelled();
    }

    public void Dispose()
    {
        Cancel();
        if (Finished) ReleaseResources();
    }
}
