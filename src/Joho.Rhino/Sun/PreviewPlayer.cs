using System.Diagnostics;
using Eto.Forms;
using Rhino;

namespace Joho.Sun;

/// <summary>뷰에서 재생하는 미리보기. 활성 뷰의 표시를 잠시 바꾸고 그 위에 아래 띠와 잘리는 자리를 겹쳐 그린다. 그만두면 원래대로다.</summary>
public sealed class PreviewPlayer : IDisposable
{
    private readonly RhinoDoc doc;
    private readonly SunSession? session;
    private readonly UITimer timer = new();
    private readonly Stopwatch clock = new();
    private readonly long[] ends;
    private readonly PreviewOverlay? overlay;
    private bool disposed, inTick;
    private double offset;

    public MotionPlan Plan { get; }
    public uint Document { get; }
    public int Index { get; private set; }
    public bool Playing { get; private set; }
    public bool IsDisposed => disposed;
    public double ElapsedSeconds => Math.Min(Plan.DurationSeconds, offset + clock.Elapsed.TotalSeconds);
    public event EventHandler? Changed;

    public PreviewPlayer(RhinoDoc document, MotionPlan plan)
    {
        doc = document; Plan = plan; Document = document.RuntimeSerialNumber;
        var view = doc.Views.ActiveView ?? throw new InvalidOperationException("활성 뷰가 없습니다.");
        ends = new long[plan.Frames.Count];
        long frames = 0;
        for (var i = 0; i < ends.Length; i++) { frames += plan.Frames[i].PlaybackFrames; ends[i] = frames; }
        try
        {
            session = new SunSession(doc, view, plan.Options);
            overlay = new PreviewOverlay(this, doc) { Enabled = true };
            Index = -1;
            timer.Interval = .03; timer.Elapsed += Tick; Seek(0);
        }
        catch { Dispose(); throw; }
    }

    public void Play()
    {
        if (disposed) return;
        if (ElapsedSeconds >= Plan.DurationSeconds) Seek(0);
        Playing = true; clock.Restart(); timer.Start(); Notify();
    }

    public void Pause()
    {
        if (disposed) return;
        offset = ElapsedSeconds; clock.Reset(); timer.Stop(); Playing = false; Notify();
    }

    public void Seek(int index)
    {
        if (disposed) return;
        Index = Math.Max(0, Math.Min(Plan.Frames.Count - 1, index));
        offset = (Index == 0 ? 0 : ends[Index - 1]) / (double)Plan.Options.FramesPerSecond;
        clock.Reset(); if (Playing) clock.Start();
        Apply(); Notify();
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (inTick || disposed) return;
        inTick = true;
        try
        {
            // 문서를 닫으면 세션이 먼저 끝난다. Mac에서는 문서 창을 닫은 뒤 활성 문서가 없는 때가 있다.
            if (session!.IsDisposed || (RhinoDoc.ActiveDoc is { } active && active.RuntimeSerialNumber != Document)) { Dispose(); return; }
            var elapsed = ElapsedSeconds;
            if (elapsed >= Plan.DurationSeconds)
            {
                Index = Plan.Frames.Count - 1; offset = Plan.DurationSeconds; clock.Reset(); timer.Stop(); Playing = false; Apply(); Notify();
                return;
            }
            var frame = (long)Math.Floor(elapsed * Plan.Options.FramesPerSecond);
            int lo = 0, hi = ends.Length - 1;
            while (lo < hi) { var mid = (lo + hi) / 2; if (ends[mid] > frame) hi = mid; else lo = mid + 1; }
            if (lo != Index) { Index = lo; Apply(); Notify(); }
        }
        catch { Dispose(); }
        finally { inTick = false; }
    }

    public void UpdateDisplay(MotionOptions options)
    {
        if (disposed) return;
        try
        {
            session!.UpdateDisplay(options);
            var o = Plan.Options;
            o.UseCurrentDisplay = options.UseCurrentDisplay; o.AmbientShadows = options.AmbientShadows; o.SurfaceColor = options.SurfaceColor; o.EdgeColor = options.EdgeColor;
            o.EdgeWidth = options.EdgeWidth; o.ShadowStrength = options.ShadowStrength; o.DarkBrightness = options.DarkBrightness; o.ShadowResolution = options.ShadowResolution;
            Notify();
        }
        catch { Dispose(); throw; }
    }

    public void UpdateOutput(MotionOptions options)
    {
        if (disposed) return;
        Plan.Options.Width = options.Width; Plan.Options.Height = options.Height; Plan.Options.ViewportRatio = options.ViewportRatio;
        UpdateFooter(options.FooterPercent, options.FooterTitle);
    }

    public void UpdateFooter(int percent, string title)
    {
        if (disposed) return;
        Plan.Options.FooterPercent = percent; Plan.Options.FooterTitle = title; doc.Views.Redraw(); Notify();
    }

    private void Apply() => session!.Apply(Plan.Frames[Index].When);

    private void Notify() => Changed?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        if (disposed) return;
        disposed = true; Playing = false;
        timer.Stop(); timer.Dispose(); clock.Stop();
        overlay?.Release();
        session?.Dispose();
        Notify();
    }
}
