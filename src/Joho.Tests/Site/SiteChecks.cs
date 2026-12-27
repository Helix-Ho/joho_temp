using System.Net;
using System.Text;
using System.Text.Json;
using Joho.Site;
using Xunit;

namespace Joho.Tests;

/// <summary>대지 도구의 시험이 함께 쓰는 것. 시험은 네트워크를 쓰지 않는다: 요청은 모두 아래의 처리기가 받는다.</summary>
internal static class SiteChecks
{
    public static void Check(bool condition, string name) => Assert.True(condition, name);

    /// <summary>실패해야 하는 일. 실패한 예외를 돌려준다.</summary>
    public static async Task<Exception> Fails(Func<Task> action, string name)
    {
        Exception? failure = null;
        try { await action(); }
        catch (Exception error) { failure = error; }
        Assert.True(failure is not null, name);
        return failure!;
    }

    public static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public static Dictionary<string, string> Query(Uri uri) => uri.Query.TrimStart('?').Split('&')
        .Select(item => item.Split('=', 2))
        .ToDictionary(item => Uri.UnescapeDataString(item[0]), item => Uri.UnescapeDataString(item[1]));

    /// <summary>토지이음의 꾸민 응답(AHA 0.1.1의 fixtures).</summary>
    public static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Site", "fixtures", name));

    public static JsonElement Facts => JsonDocument.Parse(Fixture("facts.json")).RootElement.Clone();
}

internal sealed class FakeHandler(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
{
    public int Calls { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Calls++;
        return Task.FromResult(respond(request.RequestUri!));
    }
}

/// <summary>토지이음 한 필지의 다섯 쪽을 EUC-KR로 돌려준다.</summary>
internal sealed class FixtureHandler(bool failTab = false, string? stalledPath = null) : HttpMessageHandler
{
    public List<Uri> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var uri = request.RequestUri!;
        Requests.Add(uri);
        if (uri.Host != "www.eum.go.kr" || uri.Scheme != "https") throw new Exception("Unexpected endpoint");
        if (stalledPath is not null && uri.AbsolutePath.Contains(stalledPath))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StalledBody()) });
        if (failTab && uri.AbsolutePath.Contains("GYAjax")) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var file = uri.AbsolutePath.EndsWith("luLandDet.jsp") ? "parcel-synthetic.html" :
            uri.AbsolutePath.Contains("GYAjax") ? "ratios-synthetic.html" : uri.AbsolutePath.Contains("CAjax") ? "height-synthetic.html" : "setback-synthetic.html";
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(SiteChecks.Fixture(file), Encoding.GetEncoding(949), "text/html") });
    }
}

/// <summary>머리만 보내고 멈춘 응답.</summary>
internal sealed class StalledBody : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    { await Task.Delay(Timeout.Infinite, cancellationToken); return 0; }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
