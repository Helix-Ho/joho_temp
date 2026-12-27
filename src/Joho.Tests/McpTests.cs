using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Joho.Mcp;
using Xunit;

namespace Joho.Tests;

public class McpTests
{
    private static McpTool Tool(string name, Func<JsonObject, CancellationToken, Task<JsonNode?>> run, bool openWorld = false) =>
        new() { Name = name, Description = name, OpenWorld = openWorld, Handler = run };

    private static McpRegistry Sets(params string[] ids)
    {
        var registry = new McpRegistry();
        foreach (var id in ids) registry.Add(new ToolSet(id, id, "About " + id + "."));
        return registry;
    }

    [Fact]
    public void 안내문에는_등록된_도구만_들어간다()
    {
        Assert.Equal("Common.\n\nAbout drawing.", Sets("drawing").Instructions("Common."));
        Assert.Equal("Common.\n\nAbout drawing.\n\nAbout site.", Sets("drawing", "site").Instructions("Common."));
    }

    [Fact]
    public void 주제는_이름의_앞머리로_도구에_묶이고_나머지는_첫_도구의_것이다()
    {
        var registry = Sets("drawing", "site", "sun");
        Assert.Equal("site", registry.SetOf("site").Id);
        Assert.Equal("site", registry.SetOf("site-regulation").Id);
        Assert.Equal("sun", registry.SetOf("sun").Id);
        Assert.Equal("drawing", registry.SetOf("workflow").Id);
        Assert.Equal("drawing", registry.SetOf("sitework").Id);
        Assert.Equal("drawing", Sets("drawing").SetOf("site").Id);
    }

    [Fact]
    public void openWorldHint는_도구마다_준다()
    {
        Task<JsonNode?> Nothing(JsonObject args, CancellationToken cancel) => Task.FromResult<JsonNode?>(null);
        Assert.False((bool)Tool("a", Nothing).Describe()["annotations"]!["openWorldHint"]!);
        Assert.True((bool)Tool("b", Nothing, openWorld: true).Describe()["annotations"]!["openWorldHint"]!);
    }

    [Fact]
    public async Task 서버를_끄면_돌고_있던_도구의_취소_토큰이_취소된다()
    {
        var started = new TaskCompletionSource();
        var cancelled = new TaskCompletionSource();
        var registry = new McpRegistry();
        registry.Add(Tool("wait", async (_, cancel) =>
        {
            started.SetResult();
            try { await Task.Delay(Timeout.Infinite, cancel); }
            catch (OperationCanceledException) { cancelled.SetResult(); throw; }
            return null;
        }));
        var probe = new TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        var port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var server = new McpHttpServer(port, registry, "");
        server.Start();
        using var client = new HttpClient();
        var call = client.PostAsync(server.Url, new StringContent(
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"wait"}}""", Encoding.UTF8, "application/json"));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        server.Dispose();
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try { (await call).Dispose(); } catch (HttpRequestException) { }
    }
}
