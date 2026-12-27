using Eto.Forms;
using Rhino;

namespace Joho.Site;

internal enum SiteWorkState { Running, Ready, Creating, Completed, Cancelled, Failed }

/// <summary>
/// 패널에서 시작한 연산 하나의 상태: 연산 → 준비 → 생성. 계산과 만들기는 모두 SiteBuilder가 한다(MCP와 같은 코드).
/// 원본(AHA의 Jobs)처럼 패널이 아니라 문서에 딸려 있어, 패널을 닫았다 열어도 남는다. 문서마다 하나이고 메모리에만 있다. 모두 UI 스레드에서 부른다.
/// </summary>
internal sealed class SiteWork
{
    private static readonly Dictionary<uint, SiteWork> Works = new();

    /// <summary>이 문서의 상태가 바뀌었다(UI 스레드).</summary>
    public static event Action<uint>? Changed;

    static SiteWork() => RhinoDoc.CloseDocument += (_, e) =>
    {
        if (!Works.Remove(e.DocumentSerialNumber, out var work)) return;
        work.Release();
    };

    private readonly uint document;
    private readonly CancellationTokenSource cancellation = new();
    private SitePlan? plan;
    private bool stopping;

    private SiteWork(uint document, SiteRequest request)
    {
        this.document = document;
        Input = SitePanelText.Input(request);
    }

    public SiteWorkState State { get; private set; } = SiteWorkState.Running;
    public string Input { get; }
    /// <summary>상태 자리에 보일 글.</summary>
    public string Message { get; private set; } = "자료 취득·형상 계산 중";
    /// <summary>입력을 바꿀 수 없는 동안.</summary>
    public bool Locked => State is SiteWorkState.Running or SiteWorkState.Ready or SiteWorkState.Creating;

    public static SiteWork? Current(uint document) => Works.GetValueOrDefault(document);

    /// <summary>연산을 시작한다. 문서에 길이 단위가 없거나 이미 하는 일이 있으면 InvalidOperationException, 잘못 준 값이면 ArgumentException.</summary>
    public static SiteWork Start(RhinoDoc doc, SiteRequest request, SiteBuilder builder)
    {
        var serial = doc.RuntimeSerialNumber;
        if (Current(serial) is { Locked: true }) throw new InvalidOperationException("이 문서에 Topo 작업이 있습니다. 생성하거나 취소·폐기한 뒤 다시 연산하세요.");
        request.Validate();
        var context = ModelContext.Capture(doc);
        var work = new SiteWork(serial, request);
        Works[serial] = work;
        _ = work.ComputeAsync(builder, context, request);
        Notify(serial);
        return work;
    }

    private async Task ComputeAsync(SiteBuilder builder, ModelContext context, SiteRequest request)
    {
        try
        {
            var answer = await Task.Run(() => builder.ComputeAsync(context, request, new Stage(this), cancellation.Token));
            // 취소한 뒤에 끝난 계산은 쓰지 않는다.
            if (stopping) { answer.Value?.Dispose(); Finish(SiteWorkState.Cancelled, "사용자 요청으로 연산을 취소했습니다."); }
            else if (answer.Value is { } ready)
            {
                plan = ready;
                State = SiteWorkState.Ready;
                Message = SitePanelText.Ready("준비 완료 · 생성 가능", ready.ObjectCount, ready.Warnings);
            }
            else Finish(SiteWorkState.Failed, answer.Notice ?? "작업을 완료하지 못했습니다.");
        }
        catch (OperationCanceledException) { Finish(SiteWorkState.Cancelled, "사용자 요청으로 연산을 취소했습니다."); }
        catch (Exception error) { Finish(SiteWorkState.Failed, Explain(error)); }
        Notify(document);
    }

    /// <summary>준비한 것을 문서에 만든다. 화면이 '추가하고 있습니다'를 그린 뒤에 만든다(만드는 동안은 화면이 멈춘다).</summary>
    public void Create()
    {
        if (State != SiteWorkState.Ready || plan is null) return;
        State = SiteWorkState.Creating;
        Message = "Rhino 모델에 객체·레이어를 추가하고 있습니다.";
        Notify(document);
        Application.Instance.AsyncInvoke(Commit);
    }

    private void Commit()
    {
        if (State != SiteWorkState.Creating || plan is not { } prepared) return;
        try
        {
            if (RhinoDoc.FromRuntimeSerialNumber(document) is not { } doc) Finish(SiteWorkState.Failed, "대상 Rhino 문서가 없습니다.");
            else if (SiteBuilder.InCommand(doc))
            {
                State = SiteWorkState.Ready;
                Message = SitePanelText.Ready("대상 문서에서 Rhino 명령이 진행 중입니다. 명령 종료 후 생성을 다시 요청하세요.", prepared.ObjectCount, prepared.Warnings);
            }
            else
            {
                var made = SiteBuilder.Create(doc, prepared);
                if (made.Value is { } created) Finish(SiteWorkState.Completed, SitePanelText.Completed(Built(prepared, created), created.Warnings));
                else Finish(SiteWorkState.Failed, made.Notice ?? "작업을 완료하지 못했습니다.");
            }
        }
        catch (Exception error) { Finish(SiteWorkState.Failed, Explain(error)); }
        Notify(document);
    }

    private static SiteBuilt Built(SitePlan plan, SiteCreation created) => new(created.ObjectIds.Count,
        plan.Details is { } near && plan.Applied.UseNearRegion ? near.NearSolidCount : null,
        plan.Details is { } d ? new(d.RoadParcels, d.FloorEstimatedBuildings, d.DefaultEstimatedBuildings, d.UndergroundBuildings,
            d.UnclassifiedBuildings, d.FilteredBuildings, d.OutsideBuildings, d.InvalidBuildings) : null);

    /// <summary>하는 중이면 멈추고, 준비된 것이면 버린다. 만들기는 시작한 뒤에 멈추지 않는다.</summary>
    public void Cancel()
    {
        if (State == SiteWorkState.Running)
        {
            if (stopping) return;
            stopping = true;
            Message = "취소 요청됨 · 안전한 처리 지점에서 중단합니다";
            cancellation.Cancel();
        }
        else if (State == SiteWorkState.Ready) Finish(SiteWorkState.Cancelled, "준비 결과를 폐기했습니다.");
        else return;
        Notify(document);
    }

    private void Finish(SiteWorkState state, string message)
    {
        State = state;
        Message = message;
        plan?.Dispose();
        plan = null;
    }

    // 문서가 닫혔다. 뒤늦게 끝난 계산은 ComputeAsync가 버린다.
    private void Release()
    {
        stopping = true;
        cancellation.Cancel();
        plan?.Dispose();
        plan = null;
    }

    private void Report(string text)
    {
        if (State != SiteWorkState.Running || stopping) return;
        Message = text;
        Notify(document);
    }

    internal static string Explain(Exception error) => error is ArgumentException or InvalidOperationException or InvalidDataException or NotSupportedException
        ? error.Message : "작업 실패: " + error.GetType().Name + ". 연결과 입력을 확인하세요.";

    private static void Notify(uint document)
    {
        foreach (Action<uint> observer in Changed?.GetInvocationList() ?? Array.Empty<Delegate>())
            try { observer(document); }
            catch (Exception error) { RhinoApp.WriteLine("JOHO 대지 패널 오류: " + error.GetType().Name); }
    }

    /// <summary>계산하는 스레드에서 온 진행 글을 화면으로 넘긴다. 밀린 것은 마지막 것만 보인다.</summary>
    private sealed class Stage(SiteWork work) : IProgress<string>
    {
        private string? waiting;

        public void Report(string value)
        {
            if (Interlocked.Exchange(ref waiting, value) is not null) return;
            Application.Instance.AsyncInvoke(() =>
            {
                if (Interlocked.Exchange(ref waiting, null) is { } text) work.Report(text);
            });
        }
    }
}
