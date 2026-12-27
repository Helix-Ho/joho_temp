using System.Drawing;
using System.Reflection;
using System.Text.Json;
using Joho.Data;
using Joho.Mcp;
using Rhino;
using Rhino.Display;
using Rhino.Geometry;

namespace Joho.Sun.Checks;

/// <summary>
/// 해 도구 가운데 MCP로는 볼 수 없는 것을 Rhino 안에서 시험한다: 미리보기, 임시 적용, 취소와 실패, 저장하는 동안, 되돌리기, 도우미가 없거나 실패할 때, 패널.
/// 활성 문서가 비어 있어야 시작한다(그 문서에 상자와 바닥을 만들고, 끝나면 지운다). 결과는 OUT/report.json.
/// </summary>
public static class SunCheckRunner
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly List<object> Results = new();
    private static int failures;
    private static string output = "";

    /// <summary>일조 시간 분석의 시험만 돌린다.</summary>
    public static string StartHours(string folder) => Start(folder, true);

    public static string Start(string folder) => Start(folder, false);

    private static string Start(string folder, bool hoursOnly)
    {
        var doc = RhinoDoc.ActiveDoc;
        if (doc is null || doc.Objects.Count > 0 || doc.Views.ActiveView is null) return "비어 있는 활성 문서에서 실행하세요.";
        output = folder;
        Directory.CreateDirectory(folder);
        Results.Clear();
        failures = 0;
        File.Delete(Path.Combine(folder, "report.json"));
        _ = Task.Run(() => RunAsync(doc, hoursOnly));
        return "시작했습니다: " + folder;
    }

    private static void Check(string name, bool ok, object? detail = null)
    {
        lock (Results) Results.Add(new { name, ok, detail = ok ? null : detail?.ToString() });
        if (!ok) failures++;
        File.AppendAllText(Path.Combine(output, "progress.log"), (ok ? "  통과  " : "  실패  ") + name + (ok ? "" : "  " + detail) + "\n");
    }

    private static Task<T> Ui<T>(Func<T> action) => RhinoDispatch.InvokeAsync(action);
    private static Task Ui(Action action) => RhinoDispatch.InvokeAsync(() => { action(); return true; });

    private static async Task<bool> Until(Func<bool> done, double seconds = 60)
    {
        for (var waited = 0.0; waited < seconds; waited += .02)
        {
            if (await Ui(done)) return true;
            await Task.Delay(20);
        }
        return false;
    }

    private static async Task RunAsync(RhinoDoc doc, bool hoursOnly)
    {
        try
        {
            if (hoursOnly) { await SunHoursChecks.RunAsync(doc, output, Check); return; }
            await Ui(() =>
            {
                doc.Objects.AddSurface(new PlaneSurface(Plane.WorldXY, new Interval(-24, 24), new Interval(-24, 24)));
                doc.Objects.AddBrep(new Box(Plane.WorldXY, new Interval(-2, 2), new Interval(-2, 2), new Interval(0, 8)).ToBrep());
                doc.Views.ActiveView!.ActiveViewport.ZoomExtents();
            });
            await Bitmaps();
            await Location(doc);
            await Position(doc);
            await Shadows(doc);
            await Lights(doc);
            await Preview(doc);
            await Held(doc);
            await Saving(doc);
            await Frames(doc);
            await Export(doc);
            await PanelRun(doc);
            await SunHoursChecks.RunAsync(doc, output, Check);
        }
        catch (Exception error) { Check("시험이 끝까지 돌았다", false, error); }
        finally
        {
            await Ui(() =>
            {
                SunEncoder.PathForTest = null;
                SunService.StopPreview();
                SunService.ReleaseStyle();
                foreach (var item in doc.Objects.ToList()) doc.Objects.Delete(item, true);
                doc.Modified = false;
            });
            File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(new { status = failures == 0 ? "passed" : "failed", failures, checks = Results },
                new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        }
    }

    // ── 원본의 그림 시험(OutputSettingsTests.cs) ──────────────────────

    private static Task Bitmaps() => Ui(() =>
    {
        static bool Is(Bitmap b, int x, int y, Color c) => b.GetPixel(x, y).ToArgb() == c.ToArgb();
        using var source = new Bitmap(100, 100);
        using (var g = Graphics.FromImage(source)) { g.Clear(Color.Red); g.FillRectangle(Brushes.Lime, 25, 0, 50, 100); }
        using (var crop = FrameCrop.Resize(source, 50, 100, false)) Check("세로 그림은 옆만 자른다", Is(crop, 5, 50, Color.Lime) && Is(crop, 44, 50, Color.Lime));
        using (var g = Graphics.FromImage(source)) { g.Clear(Color.Red); g.FillRectangle(Brushes.Lime, 0, 25, 100, 50); }
        using (var crop = FrameCrop.Resize(source, 100, 50, false)) Check("가로 그림은 위아래만 자른다", Is(crop, 50, 5, Color.Lime) && Is(crop, 50, 44, Color.Lime));
        using var guide = FrameCrop.Guide(100, 100, OutputGeometry.CenterCrop(100, 100, 50, 100), Color.White);
        Check("잘리는 자리는 가리고 남는 자리는 비운다", guide.GetPixel(10, 50).A == 255 && guide.GetPixel(90, 50).A == 255 && guide.GetPixel(50, 50).A == 0);
        Check("경계는 검은 선", Is(guide, 25, 50, Color.Black), guide.GetPixel(25, 50));
    });

    // ── 위치 ─────────────────────────────────────────────────────

    private static readonly SunSite Seoul = new(37.5665, 126.9780, 90, 9);

    // 명령 밖에서 부른 Undo/Redo와 Rhino MCP의 run_python은 되돌리기 기록을 열어 둔 채 끝난다. 그러면 다음 되돌리기가 듣지 않는다.
    private static void EndHostRecord(RhinoDoc doc)
    {
        if (doc.UndoRecordingIsActive) doc.EndUndoRecord(doc.CurrentUndoRecordSerialNumber);
    }

    private static async Task Location(RhinoDoc doc)
    {
        await Ui(() => EndHostRecord(doc));
        var (before, anchor) = await Ui(() => (SunSite.Read(doc), DocLocation.Read(doc).Location));
        await Ui(() => SunLocation.Write(doc, Seoul));
        Check("위치를 적으면 해 설정과 지구 기준점이 같다", await Ui(() => SunSite.Read(doc) == Seoul && DocLocation.Read(doc).Location is { Latitude: 37.5665, Longitude: 126.978, North: 0 }), await Ui(() => DocLocation.Read(doc)));
        await Ui(() => { doc.Undo(); EndHostRecord(doc); });
        Check("되돌리면 앞의 위치", await Ui(() => SunSite.Read(doc) == before && DocLocation.Read(doc).Location == anchor), await Ui(() => (SunSite.Read(doc), DocLocation.Read(doc))));
        await Ui(() => { doc.Redo(); EndHostRecord(doc); });
        Check("다시 하면 새 위치", await Ui(() => SunSite.Read(doc) == Seoul && DocLocation.Read(doc).Location is { Latitude: 37.5665 }), await Ui(() => (SunSite.Read(doc), DocLocation.Read(doc))));
        await Ui(() =>
        {
            using var other = doc.EarthAnchorPoint;
            other.EarthBasepointLatitude = 10; other.EarthBasepointLongitude = 20;
            doc.EarthAnchorPoint = other;
            SunLocation.Write(doc, Seoul);
        });
        Check("해 설정이 그대로여도 어긋난 기준점을 맞춘다", await Ui(() => DocLocation.Read(doc).Location is { Latitude: 37.5665, Longitude: 126.978 }), await Ui(() => DocLocation.Read(doc)));
    }

    private static Task Position(RhinoDoc doc) => Ui(() =>
    {
        // 문서 밖에서 계산한 것과 문서의 해가 같은가. 네 위치, 두 북쪽, 여러 시각.
        var worst = 0.0;
        var sites = new[] { Seoul, Seoul with { North = 57 }, new SunSite(-33.8688, 151.2093, 90, 10, true, 60), new SunSite(64.1466, -21.9426, 200, 0), new SunSite(40.7128, -74.0060, 90, -5, true, 60) };
        var sun = doc.RenderSettings.Sun;
        var clock = sun.GetDateTime(DateTimeKind.Local);
        foreach (var site in sites)
        {
            SunLocation.Write(doc, site);
            foreach (var when in new[] { new DateTime(2026, 3, 20, 12, 0, 0), new(2026, 6, 21, 5, 30, 0), new(2026, 9, 23, 17, 0, 0), new(2026, 12, 22, 9, 0, 0), new(2028, 2, 29, 23, 0, 0) })
            {
                sun.SetDateTime(DateTime.SpecifyKind(when, DateTimeKind.Local), DateTimeKind.Local);
                var own = SunPosition.At(site, when);
                var vector = sun.Vector; vector.Unitize();
                worst = Math.Max(worst, Math.Max(Math.Abs(own.Altitude - sun.Altitude), (own.Direction - vector).Length));
            }
        }
        SunLocation.Write(doc, Seoul);
        sun.SetDateTime(DateTime.SpecifyKind(clock, DateTimeKind.Local), DateTimeKind.Local);
        Check("문서 밖의 계산은 문서의 해와 같다", worst < 1e-6, worst);
    });

    /// <summary>한 장 그림의 그림자가 계산한 해와 맞는가: 높이 8의 상자가 바닥에 드리우는 그림자의 끝을 화소로 본다.</summary>
    private static async Task Shadows(RhinoDoc doc)
    {
        var top = await Ui(() => { var v = doc.Views.Find("Top", false); v.ActiveViewport.ZoomExtents(); return v; });
        foreach (var (site, when) in new[]
                 {
                     (Seoul, new DateTime(2026, 3, 20, 12, 0, 0)), (Seoul, new(2026, 6, 21, 9, 0, 0)), (Seoul, new(2026, 12, 22, 12, 30, 0)), (Seoul, new(2026, 3, 20, 15, 0, 0)),
                     (Seoul with { North = 60 }, new(2026, 3, 20, 12, 0, 0)),
                 })
        {
            await Ui(() => SunLocation.Write(doc, site));
            foreach (var square in new[] { false, true })
            {
                var options = new MotionOptions { Width = 1000, Height = 1000, ViewportRatio = !square };
                var still = await SunService.CaptureAsync(doc, top, options, when, CancellationToken.None);
                var name = $"{when:MM-dd HH:mm} 북쪽 {site.North}{(square ? " 정사각형" : "")}";
                File.WriteAllBytes(Path.Combine(output, "shadow " + name.Replace(':', '.') + ".png"), still.Png);
                await Ui(() =>
                {
                    using var picture = new Bitmap(new MemoryStream(still.Png));
                    var size = top.ActiveViewport.Size;
                    var frame = OutputGeometry.Frame(size.Width, size.Height, still.Width, still.Height, !square);
                    int Tone(Point3d at)
                    {
                        var p = top.ActiveViewport.WorldToClient(at);
                        return picture.GetPixel((int)((p.X - frame.X) * still.Width / frame.Width), (int)((p.Y - frame.Y) * still.Height / frame.Height)).R;
                    }
                    var d = still.Sun.Direction;
                    // 지붕 한가운데의 그림자가 바닥에 닿는 자리. 그 앞은 그늘이고, 지붕의 반대각선만큼 더 가면 볕이다.
                    var tip = new Vector3d(d.X, d.Y, 0) * (8 / -d.Z);
                    var along = tip; along.Unitize();
                    var (shade, beyond, behind) = (Tone(Point3d.Origin + tip), Tone(Point3d.Origin + tip + along * 3.2), Tone(Point3d.Origin - along * 4));
                    Check($"그림자의 끝: {name}", shade < beyond - 40 && Math.Abs(beyond - behind) < 6, (shade, beyond, behind, tip));
                    if (site == Seoul && when.Hour == 12) Check($"한낮의 그림자는 북쪽: {name}", tip.Y > 0 && Math.Abs(tip.X) < tip.Y);
                });
                if (still.Leftovers.Length > 0) Check("그림을 받은 뒤 문서가 그대로다: " + name, false, string.Join(", ", still.Leftovers));
            }
        }
        await Ui(() => SunLocation.Write(doc, Seoul));
    }

    // ── 빌리고 되돌리기 ─────────────────────────────────────────────

    /// <summary>사용자의 조명 둘(하나는 꺼짐)과 손으로 정한 해, 켜진 하늘빛. 되돌리기가 어려운 상태에서 시험한다.</summary>
    private static Task Lights(RhinoDoc doc) => Ui(() =>
    {
        doc.Lights.Add(new Light { LightStyle = LightStyle.WorldPoint, Location = new(5, 5, 10), Diffuse = Color.Orange, IsEnabled = true, Name = "사용자 조명" });
        doc.Lights.Add(new Light { LightStyle = LightStyle.WorldPoint, Location = new(-5, 5, 10), Diffuse = Color.Blue, IsEnabled = false, Name = "꺼 둔 조명" });
        var sun = doc.Lights.Sun;
        sun.Enabled = false; sun.ManualControlOn = true; sun.Azimuth = 123; sun.Altitude = 45; sun.Intensity = .7;
        doc.RenderSettings.Skylight.Enabled = true;
        using (var anchor = doc.EarthAnchorPoint) { anchor.EarthBasepointElevation = 12; anchor.ModelBasePoint = new(3, 4, 0); doc.EarthAnchorPoint = anchor; }
        doc.Modified = false;
    });

    private static SunFootprint Foot(RhinoDoc doc) => SunFootprint.Of(doc, doc.Views.ActiveView!);

    private static MotionOptions Short(RhinoDoc doc)
    {
        var o = SunService.Defaults(doc);
        o.FixedDate = new(2026, 3, 20); o.StartClock = "09:00"; o.EndClock = "12:00"; o.StepMinutes = 30; o.TimeHolds = "12:00"; o.HoldSeconds = .3; o.Width = 640;
        o.OutputFolder = Path.Combine(output, "movies");
        return o;
    }

    private static async Task Same(RhinoDoc doc, string name, SunFootprint before)
    {
        // Rhino가 나중에 하는 일까지 끝난 뒤에 본다.
        await Task.Delay(300);
        var changes = await Ui(() => before.Changes(Foot(doc)));
        Check(name + ": 문서가 시작 전과 같다", changes.Length == 0, string.Join(", ", changes));
    }

    private static async Task Preview(RhinoDoc doc)
    {
        var before = await Ui(() => Foot(doc));
        var player = await Ui(() => SunService.OpenPreview(doc, Short(doc)));
        Check("미리보기를 열면 뷰가 다이어그램이고 해가 첫 시각이다", await Ui(() => doc.Views.ActiveView!.ActiveViewport.DisplayMode.EnglishName == SolarDisplayScope.ModeName && doc.Lights.Sun.GetDateTime(DateTimeKind.Local) == new DateTime(2026, 3, 20, 9, 0, 0)));
        await Ui(player.Play);
        Check("재생이 끝까지 가서 멈춘다", await Until(() => !player.Playing && player.Index == player.Plan.Frames.Count - 1, 20), (player.Playing, player.Index));
        await Ui(() => player.Seek(2));
        Check("골라 보면 그 시각의 해", await Ui(() => doc.Lights.Sun.GetDateTime(DateTimeKind.Local) == new DateTime(2026, 3, 20, 10, 0, 0)), await Ui(() => doc.Lights.Sun.GetDateTime(DateTimeKind.Local)));
        await Ui(SunService.StopPreview);
        await Same(doc, "미리보기를 그만두면", before);
    }

    private static async Task Held(RhinoDoc doc)
    {
        var before = await Ui(() => Foot(doc));
        await Ui(() => SunService.HoldStyle(doc, Short(doc), new(2026, 6, 21, 15, 0, 0)));
        await Ui(() => { var o = Short(doc); o.AmbientShadows = true; o.SurfaceColor = "#112233"; SunService.HoldStyle(doc, o, new(2026, 6, 21, 15, 0, 0)); });
        await Ui(() => { var o = Short(doc); o.UseCurrentDisplay = true; SunService.HoldStyle(doc, o, new(2026, 6, 21, 15, 0, 0)); });
        Check("임시 적용 중이다", await Ui(() => SunService.StyleHeldBy(doc)));
        await Ui(() => { SunService.ReleaseStyle(); });
        await Same(doc, "임시 적용을 풀면(다이어그램에서 현재 표시로 바꾼 뒤)", before);

        await Ui(() => SunService.HoldStyle(doc, Short(doc), new(2026, 6, 21, 15, 0, 0)));
        var id = await Ui(() => doc.Objects.AddPoint(new Point3d(20, 20, 0)));
        await Ui(() => { SunService.ReleaseStyle(); });
        Check("그동안 사용자가 고친 문서는 '수정됨'으로 남는다", await Ui(() => doc.Modified));
        await Ui(() => { doc.Objects.Delete(id, true); doc.Modified = false; });
        await Same(doc, "그 점을 지우면", before);
    }

    private static async Task Saving(RhinoDoc doc)
    {
        var before = await Ui(() => Foot(doc));
        var path = Path.Combine(output, "saved.3dm");
        var original = await Ui(() => doc.Views.ActiveView!.ActiveViewport.DisplayMode.Id);
        await Ui(() => SunService.HoldStyle(doc, Short(doc), new(2026, 6, 21, 15, 0, 0)));
        var temporary = await Ui(() => doc.Views.ActiveView!.ActiveViewport.DisplayMode.Id);
        var wrote = await Ui(() => doc.WriteFile(path, new Rhino.FileIO.FileWriteOptions { SuppressDialogBoxes = true, UpdateDocumentPath = false }));
        await Until(() => SunService.StyleHeldBy(doc), 10);
        Check("저장한 뒤 임시 적용이 이어진다", wrote && await Ui(() => SunService.StyleHeldBy(doc) && doc.Views.ActiveView!.ActiveViewport.DisplayMode.EnglishName == SolarDisplayScope.ModeName));
        await Ui(() => { SunService.ReleaseStyle(); });
        await Same(doc, "저장한 뒤 풀면", before);
        await Ui(() =>
        {
            using var file = Rhino.FileIO.File3dm.Read(path);
            var lights = file.Objects.Where(o => o.Geometry is Light).Select(o => (((Light)o.Geometry).Name, ((Light)o.Geometry).IsEnabled)).ToArray();
            Check("저장한 파일에 임시 조명이 없고 사용자의 조명은 켜져 있다", lights.All(l => !l.Name.Contains("JOHO")) && lights.Any(l => l is ("사용자 조명", true)), string.Join(", ", lights));
            var bytes = File.ReadAllBytes(path);
            bool Holds(Guid mode) => bytes.AsSpan().IndexOf(mode.ToByteArray()) >= 0;
            Check("저장한 파일의 뷰에 임시 표시 모드가 없다", Holds(original) && !Holds(temporary), $"원래 {Holds(original)}, 임시 {Holds(temporary)}");
        });
    }

    // ── 영상 ─────────────────────────────────────────────────────

    private static Task<ExportJob> Begin(RhinoDoc doc, Action<MotionOptions>? change = null) => Ui(() =>
    {
        var o = Short(doc);
        change?.Invoke(o);
        return SunService.StartExport(doc, doc.Views.ActiveView!, o);
    });

    /// <summary>영상의 장마다 그림자가 그 시각의 것인가: 띠 없이 찍은 프레임을 따로 찍은 한 장 그림과 견준다.</summary>
    private static async Task Frames(RhinoDoc doc)
    {
        var job = await Begin(doc, o => { o.OutputName = "프레임"; o.SaveFrames = true; o.FooterPercent = 0; });
        await Until(() => job.Finished);
        var view = await Ui(() => doc.Views.ActiveView!);
        for (var i = 0; i < job.Plan.Frames.Count; i++)
        {
            var when = job.Plan.Frames[i].When;
            var still = await SunService.CaptureAsync(doc, view, Short(doc), when, CancellationToken.None);
            using var alone = new Bitmap(new MemoryStream(still.Png));
            using var frame = new Bitmap(Path.Combine(job.FramesFolder!, $"{i:D6}.png"));
            var different = 0;
            for (var y = 0; y < alone.Height; y += 2) for (var x = 0; x < alone.Width; x += 2) if (Math.Abs(alone.GetPixel(x, y).R - frame.GetPixel(x, y).R) > 8) different++;
            Check($"프레임 {i}은 {when:HH:mm}의 그림이다", alone.Size == frame.Size && different < 20, (alone.Size, frame.Size, different));
        }
    }

    private static async Task Export(RhinoDoc doc)
    {
        var before = await Ui(() => Foot(doc));
        ExportJob job;
        if (SunEncoder.Missing is null)
        {
            job = await Begin(doc, o => o.OutputName = "보통");
            var refused = await Ui(() => { try { SunService.OpenPreview(doc, Short(doc)); return ""; } catch (SunException e) { return e.Status; } });
            Check("영상을 만드는 동안 다른 일은 busy", refused == "busy", refused);
            await Until(() => job.Finished);
            Check("영상이 만들어진다", job.Outcome == ExportOutcome.Video && File.Exists(job.VideoPath) && job.Leftovers.Length == 0, job.Status);
            await Same(doc, "영상이 끝나면", before);
        }

        job = await Begin(doc, o => { o.OutputName = "취소"; o.StepMinutes = 1; });
        await Until(() => job.Captured >= 5);
        await Ui(job.Cancel);
        await Until(() => job.Finished);
        Check("취소하면 결과가 없다", job.Outcome == ExportOutcome.Cancelled && job.VideoPath is null && !File.Exists(Path.Combine(output, "movies", "취소.mp4")), job.Status);
        await Same(doc, "취소하면", before);

        job = await Begin(doc, o => { o.OutputName = "취소 프레임"; o.StepMinutes = 1; o.SaveFrames = true; });
        await Until(() => job.Captured >= 5);
        await Ui(job.Cancel);
        await Until(() => job.Finished);
        Check("프레임 저장을 켜고 취소하면 찍은 그림이 남는다", job.Outcome == ExportOutcome.Cancelled && Directory.GetFiles(job.FramesFolder!, "*.png").Length >= 5 && File.ReadAllText(job.InfoPath!).Contains("Status: 취소됨"), job.Status);

        job = await Begin(doc, o => { o.OutputName = "실패"; o.StepMinutes = 1; });
        await Until(() => job.Captured >= 3);
        var extra = await Ui(() => doc.Objects.AddPoint(new Point3d(20, 20, 0)));
        await Until(() => job.Finished);
        Check("만드는 동안 모델이 바뀌면 까닭을 말하고 멈춘다", job.Outcome == ExportOutcome.Failed && job.Error.Contains("모델"), job.Status);
        await Ui(() => { doc.Objects.Delete(extra, true); doc.Modified = false; });
        await Same(doc, "실패하면", before);

        job = await Begin(doc, o => { o.OutputName = "뷰"; o.StepMinutes = 1; });
        await Until(() => job.Captured >= 3);
        var camera = await Ui(() => { var v = doc.Views.ActiveView!.ActiveViewport; var from = v.CameraLocation; v.SetCameraLocation(from + new Vector3d(3, 0, 0), false); return from; });
        await Until(() => job.Finished);
        Check("만드는 동안 뷰를 움직이면 까닭을 말하고 멈춘다", job.Outcome == ExportOutcome.Failed && job.Error.Contains("뷰가 바뀌어"), job.Status);
        await Ui(() => { doc.Views.ActiveView!.ActiveViewport.SetCameraLocation(camera, false); doc.Modified = false; });
        await Same(doc, "뷰를 움직여 멈춰도", before);

        await Ui(() => SunEncoder.PathForTest = Path.Combine(output, "없는 도우미"));
        job = await Begin(doc, o => o.OutputName = "도우미 없음");
        await Until(() => job.Finished);
        Check("도우미가 없으면 프레임 그림과 시간표를 남긴다", job.Outcome == ExportOutcome.FramesOnly && job.VideoPath is null && Directory.GetFiles(job.FramesFolder!, "*.png").Length == 7 && File.ReadAllText(job.InfoPath!).Contains("000006.png\t2026-03-20 12:00\t4"), job.Status);
        await Same(doc, "도우미가 없어도", before);

        await Ui(() => SunEncoder.PathForTest = OperatingSystem.IsWindows() ? @"C:\Windows\System32\where.exe" : "/usr/bin/false");
        job = await Begin(doc, o => o.OutputName = "도우미 실패");
        await Until(() => job.Finished);
        Check("도우미가 실패해도 프레임 그림과 시간표를 남긴다", job.Outcome == ExportOutcome.FramesOnly && Directory.GetFiles(job.FramesFolder!, "*.png").Length == 7 && File.Exists(job.InfoPath), job.Status);
        await Same(doc, "도우미가 실패해도", before);
        await Ui(() => SunEncoder.PathForTest = null);

        var blocked = Path.Combine(output, "파일");
        await File.WriteAllTextAsync(blocked, "");
        var refusedFolder = await Ui(() => { try { var o = Short(doc); o.OutputFolder = blocked; SunService.StartExport(doc, doc.Views.ActiveView!, o); return ""; } catch (InvalidOperationException e) { return e.Message; } });
        Check("쓸 수 없는 폴더는 시작하지 않고 까닭을 말한다", refusedFolder.Contains("저장 폴더에 쓸 수 없습니다") && !SunService.Busy, refusedFolder);
        await Same(doc, "쓸 수 없는 폴더에서도", before);

        job = await Begin(doc, o => { o.OutputName = "저장"; o.StepMinutes = 2; });
        await Until(() => job.Captured >= 3);
        await Ui(() => doc.WriteFile(Path.Combine(output, "during.3dm"), new Rhino.FileIO.FileWriteOptions { SuppressDialogBoxes = true, UpdateDocumentPath = false }));
        await Until(() => job.Finished, 90);
        Check("만드는 동안 저장해도 끝까지 간다", job.Succeeded && job.Captured == job.Plan.Frames.Count, job.Status);
        await Same(doc, "만드는 동안 저장해도", before);

        var temporary = Path.Combine(Path.GetTempPath(), "JohoSun");
        Check("임시 폴더에 남긴 것이 없다", !Directory.Exists(temporary) || Directory.GetFileSystemEntries(temporary).Length == 0, temporary);
    }

    // ── 패널 ─────────────────────────────────────────────────────

    private static T Part<T>(object owner, string name) => (T)owner.GetType().GetField(name, Any)!.GetValue(owner)!;
    private static void Press(object owner, string method, params object[] args) => owner.GetType().GetMethod(method, Any)!.Invoke(owner, args);

    private static async Task PanelRun(RhinoDoc doc)
    {
        var before = await Ui(() => Foot(doc));
        var (panel, form) = await Ui(() =>
        {
            var made = new SunPanel(doc.RuntimeSerialNumber, remember: false);
            var window = new Eto.Forms.Form { Title = "JOHO 해 시험", ClientSize = new(720, 900), Content = made };
            window.Show();
            return (made, window);
        });
        try
        {
            await Task.Delay(300);
            await Ui(() =>
            {
                Check("패널의 처음 값은 원본의 기본값", panel.OptionsFromUi() is { Mode: MotionMode.TimeOfDay, StartClock: "08:00", EndClock: "21:00", StepMinutes: 10, FramesPerSecond: 10, HoldSeconds: 2, Width: 1280, ViewportRatio: true, FooterPercent: 5, ShadowResolution: 8192, SurfaceColor: "#FFFFFF", EdgeColor: "#35414B", EdgeWidth: 1, ShadowStrength: 85, DarkBrightness: 160, AmbientShadows: false, SaveFrames: false, UseCurrentDisplay: false, FooterTitle: "Daylight Analysis" });
                panel.SetOptions(Short(doc));
                Check("옵션을 넣고 읽으면 같다", panel.CurrentPlan?.Frames.Count == 7 && panel.OptionsFromUi().StepMinutes == 30);
                Press(panel, "EnsurePreview");
                // 코드로 값을 바꾸면 Mac의 Slider는 알리지 않는다. 사람이 옮긴 것처럼 알린다.
                var slider = Part<Eto.Forms.Slider>(panel, "scrub");
                slider.Value = 3;
                Press(slider, "OnValueChanged", EventArgs.Empty);
            });
            Check("막대를 옮기면 그 시각의 해", await Ui(() => doc.Lights.Sun.GetDateTime(DateTimeKind.Local) == new DateTime(2026, 3, 20, 10, 30, 0) && Part<Eto.Forms.Label>(panel, "position").Text == "2026.03.20 10:30"), await Ui(() => (doc.Lights.Sun.GetDateTime(DateTimeKind.Local), Part<Eto.Forms.Label>(panel, "position").Text)));
            await Ui(() => Press(panel, "StopPreview"));
            await Same(doc, "패널의 정지 단추", before);

            await Ui(() => { Part<Eto.Forms.CheckBox>(panel, "stylePreview").Checked = true; });
            Check("'뷰에 임시 적용'을 켜면 뷰가 바뀐다", await Ui(() => SunService.StyleHeldBy(doc)));
            await Ui(() => { Part<Eto.Forms.CheckBox>(panel, "stylePreview").Checked = false; });
            await Same(doc, "'뷰에 임시 적용'을 끄면", before);

            await Ui(panel.StartRecording);
            Check("만드는 동안 칸이 잠긴다", await Ui(() => !Part<Eto.Forms.Button>(panel, "record").Enabled && !Part<Eto.Forms.DropDown>(panel, "mode").Enabled));
            await Until(() => SunService.Current is { Finished: true });
            Check("패널에서 만든 영상", await Ui(() => SunService.Current!.Succeeded && Part<Eto.Forms.Button>(panel, "record").Enabled), await Ui(() => Part<Eto.Forms.Label>(panel, "status").Text));
            await Same(doc, "패널에서 만들면", before);

            await Ui(() => { Part<Eto.Forms.CheckBox>(panel, "stylePreview").Checked = true; });
        }
        finally { await Ui(() => { form.Close(); form.Dispose(); }); }
        await Same(doc, "임시 적용한 채 패널을 닫으면", before);

        await Ui(() => SunLocation.Write(doc, Seoul with { Latitude = 0, Longitude = 0 }));
        var stopped = await Ui(() => { try { SunService.StartExport(doc, doc.Views.ActiveView!, Short(doc)); return ""; } catch (SunException e) { return e.Status + " " + e.Message; } });
        Check("위치가 없으면 영상을 시작하지 않고 할 일을 말한다", stopped.StartsWith("no_location 문서에 위치가 없습니다.", StringComparison.Ordinal), stopped);
    }
}
