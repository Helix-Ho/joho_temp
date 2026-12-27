using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Joho.Mcp;

/// <summary>
/// 이 컴퓨터 안에서만 듣는 MCP HTTP 서버(127.0.0.1, POST + JSON).
/// AHA 0.1.1의 McpHttpServer에서 옮겨 왔다.
/// </summary>
public sealed class McpHttpServer : IDisposable
{
    public const int DefaultPort = 18941;
    private const int MaxBytes = 4 * 1024 * 1024;
    private readonly HttpListener listener = new();
    private readonly CancellationTokenSource lifetime = new();
    // 서버를 끈 뒤에도 도는 도구가 볼 수 있게 토큰을 따로 쥔다(CancellationTokenSource는 끌 때 버린다).
    private readonly CancellationToken stopping;
    private readonly McpProtocol protocol;

    public string Url { get; }

    public McpHttpServer(int port, McpRegistry registry, string instructions)
    {
        if (port is < 1024 or > 65535) throw new ArgumentException("MCP 포트는 1024~65535 범위여야 합니다.");
        Url = $"http://127.0.0.1:{port}/mcp/";
        protocol = new McpProtocol(registry, instructions);
        listener.Prefixes.Add(Url);
        stopping = lifetime.Token;
    }

    public void Start()
    {
        listener.Start();
        _ = AcceptLoopAsync();
    }

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (!lifetime.IsCancellationRequested)
            {
                var context = await listener.GetContextAsync().ConfigureAwait(false);
                _ = HandleAsync(context);
            }
        }
        catch (Exception error) when (error is OperationCanceledException or HttpListenerException or ObjectDisposedException) { }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        var response = context.Response;
        try
        {
            var request = context.Request;
            var endpoint = new Uri(Url);
            // 주소는 /mcp 와 /mcp/ 둘 다 받는다.
            var path = request.Url?.AbsolutePath.TrimEnd('/') + "/";
            if (request.RemoteEndPoint == null || !IPAddress.IsLoopback(request.RemoteEndPoint.Address) ||
                request.Url?.Authority != endpoint.Authority || path != endpoint.AbsolutePath)
            { response.StatusCode = 403; return; }
            // 브라우저 페이지에서 오는 요청은 막는다(Origin이 있으면 같은 출처여야 한다).
            var origin = request.Headers["Origin"];
            if (origin != null && (!Uri.TryCreate(origin, UriKind.Absolute, out var o) || o.Scheme != endpoint.Scheme || o.Authority != endpoint.Authority))
            { response.StatusCode = 403; return; }
            if (request.HttpMethod != "POST") { response.StatusCode = 405; response.Headers["Allow"] = "POST"; return; }
            var version = request.Headers["MCP-Protocol-Version"];
            if (version != null && !McpProtocol.Versions.Contains(version)) { response.StatusCode = 400; return; }
            if (request.ContentType?.Split(';')[0].Trim() != "application/json") { response.StatusCode = 415; return; }
            if (request.ContentLength64 > MaxBytes) { response.StatusCode = 413; return; }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var body = new MemoryStream();
            var buffer = new byte[8192];
            int count;
            while ((count = await request.InputStream.ReadAsync(buffer, 0, buffer.Length, timeout.Token).ConfigureAwait(false)) > 0)
            {
                if (body.Length + count > MaxBytes) { response.StatusCode = 413; return; }
                body.Write(buffer, 0, count);
            }
            JsonObject? output;
            try
            {
                body.Position = 0;
                // 같은 이름이 두 번 나오는 JSON은 도구로 넘기기 전에 거절한다.
                using var document = JsonDocument.Parse(body);
                body.Position = 0;
                output = HasDuplicateProperties(document.RootElement)
                    ? McpProtocol.Error(null, -32600, "Duplicate JSON properties are not allowed.")
                    : await protocol.DispatchAsync(JsonNode.Parse(body), stopping).ConfigureAwait(false);
            }
            catch (JsonException) { output = McpProtocol.Error(null, -32700, "Invalid JSON."); }
            catch (InvalidOperationException) { output = McpProtocol.Error(null, -32600, "Invalid JSON-RPC request."); }
            if (output == null) { response.StatusCode = 202; return; }
            var bytes = Encoding.UTF8.GetBytes(output.ToJsonString(McpProtocol.JsonOptions));
            response.ContentType = "application/json";
            response.ContentLength64 = bytes.Length;
            response.Headers["Cache-Control"] = "no-store";
            await response.OutputStream.WriteAsync(bytes, 0, bytes.Length, lifetime.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { response.StatusCode = 408; }
        catch (Exception error) when (error is HttpListenerException or IOException or ObjectDisposedException) { }
        finally
        {
            try { response.Close(); } catch (Exception error) when (error is HttpListenerException or ObjectDisposedException or InvalidOperationException) { }
        }
    }

    private static bool HasDuplicateProperties(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
                if (!names.Add(property.Name) || HasDuplicateProperties(property.Value)) return true;
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
                if (HasDuplicateProperties(item)) return true;
        }
        return false;
    }

    public void Dispose()
    {
        lifetime.Cancel();
        listener.Close();
        lifetime.Dispose();
    }
}
