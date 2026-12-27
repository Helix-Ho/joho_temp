using Eto.Forms;

namespace Joho.Site;

/// <summary>
/// 지도 창. 원본(AHA의 WindowsMapView)의 WebView2 자리에 Eto의 WebView를 둔다(Mac은 WKWebView, Windows는 WebView2).
/// JS → C#은 window.eto.postMessage → MessageReceived, C# → JS는 ExecuteScriptAsync. 네트워크는 모두 C#에 있고 화면은 넣어 준 것만 그린다.
/// </summary>
internal sealed class SiteMapView : Panel
{
    private static readonly TimeSpan ScriptLimit = TimeSpan.FromSeconds(5);
    private readonly UITimer watch = new() { Interval = 15 };
    private WebView? browser;
    private int allowedLoads;
    private bool disposed;

    public SiteMapView() => watch.Elapsed += (_, _) => Fail("응답 없음");

    internal event Action<string>? MessageReceived;

    internal void LoadHtml(string html)
    {
        if (disposed) return;
        try
        {
            if (browser is null)
            {
                browser = new WebView { BrowserContextMenuEnabled = false };
                browser.MessageReceived += OnMessage;
                browser.DocumentLoading += OnLoading;
                browser.OpenNewWindow += (_, e) => e.Cancel = true;
            }
            if (Content != browser) Content = browser;
            allowedLoads++;
            browser.LoadHtml(html);
            watch.Start();
        }
        catch (Exception error) { Fail(error.GetType().Name); }
    }

    /// <summary>끝난 뒤의 값은 쓰지 않는다. 화면 쪽이 답하지 않아도 부른 일이 멈추지 않도록 오래 기다리지 않는다.</summary>
    internal async Task ExecuteScriptAsync(string body)
    {
        if (disposed || browser is null) return;
        var run = browser.ExecuteScriptAsync(body);
        if (await Task.WhenAny(run, Task.Delay(ScriptLimit)) == run) await run;
    }

    // 넣어 준 화면 하나에 한 번만 허락한다. 새로 고침이나 바깥 주소가 화면을 바꾸지 못한다.
    private void OnLoading(object? sender, WebViewLoadingEventArgs e)
    {
        if (allowedLoads > 0) allowedLoads--;
        else e.Cancel = true;
    }

    private void OnMessage(object? sender, WebViewMessageEventArgs e)
    {
        if (disposed) return;
        watch.Stop();
        // 늦게라도 열렸으면 알림 대신 지도를 보인다.
        if (Content != browser) Content = browser;
        MessageReceived?.Invoke(e.Message);
    }

    private void Fail(string reason)
    {
        watch.Stop();
        if (disposed) return;
        Content = new Label
        {
            Wrap = WrapMode.Word, TextAlignment = TextAlignment.Left,
            Text = $"지도를 열 수 없습니다 ({reason}). 주소 검색으로도 대지를 선택할 수 있습니다.",
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            watch.Stop();
            watch.Dispose();
            browser?.Dispose();
        }
        base.Dispose(disposing);
    }
}
