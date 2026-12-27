using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;

namespace Joho.Mcp;

/// <summary>
/// MCP Streamable HTTP 가운데 상태 없는 요청/응답 부분만 구현한다(GET/SSE 없음).
/// AHA 0.1.1의 McpProtocol에서 옮겨 왔다.
/// </summary>
public sealed class McpProtocol(McpRegistry registry, string instructions)
{
    public static readonly string[] Versions = ["2025-11-25", "2025-06-18", "2025-03-26"];

    // MCP는 HTML이 아니라 JSON 글을 보낸다. 한글을 그대로 둔다.
    internal static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    /// <summary>도구 결과에 이 키가 있으면 그림(base64 PNG)으로 따로 돌려준다.</summary>
    public const string ImageKey = "_image_png";

    public async Task<JsonObject?> DispatchAsync(JsonNode? message, CancellationToken cancel = default)
    {
        if (message is not JsonObject request || request["jsonrpc"] is not JsonValue rpc ||
            !rpc.TryGetValue<string>(out var rpcVersion) || rpcVersion != "2.0" ||
            request["method"] is not JsonValue methodNode || !methodNode.TryGetValue<string>(out var method))
            return Error(null, -32600, "Invalid JSON-RPC request.");
        var id = request["id"]?.DeepClone();
        if (id is not null && id.GetValueKind() is not (JsonValueKind.String or JsonValueKind.Number))
            return Error(null, -32600, "Invalid JSON-RPC id.");
        if (request.ContainsKey("params") && request["params"] is not JsonObject)
            return Error(id, -32602, "Parameters must be an object.");
        if (id == null) return null;
        var p = request["params"] as JsonObject ?? new JsonObject();
        JsonNode? result;
        switch (method)
        {
            case "initialize":
                if (p.ContainsKey("protocolVersion") &&
                    (p["protocolVersion"] is not JsonValue v || !v.TryGetValue<string>(out _)))
                    return Error(id, -32602, "Protocol version must be a string.");
                var requested = p["protocolVersion"]?.GetValue<string>();
                result = new JsonObject
                {
                    ["protocolVersion"] = Versions.Contains(requested) ? requested : Versions[0],
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                    ["serverInfo"] = new JsonObject { ["name"] = "joho", ["version"] = JohoInfo.Version },
                    ["instructions"] = instructions,
                };
                break;
            case "ping": result = new JsonObject(); break;
            case "tools/list": result = new JsonObject { ["tools"] = registry.List() }; break;
            case "resources/list": result = new JsonObject { ["resources"] = new JsonArray() }; break;
            case "resources/templates/list": result = new JsonObject { ["resourceTemplates"] = new JsonArray() }; break;
            case "prompts/list": result = new JsonObject { ["prompts"] = new JsonArray() }; break;
            case "tools/call":
                if (p["name"] is not JsonValue n || !n.TryGetValue<string>(out var name)) return Error(id, -32602, "Tool name is required.");
                if (p.ContainsKey("arguments") && p["arguments"] is not JsonObject)
                    return Error(id, -32602, "Tool arguments must be an object.");
                var args = p["arguments"] as JsonObject ?? new JsonObject();
                try
                {
                    var data = await registry.CallAsync(name, args, cancel).ConfigureAwait(false);
                    var content = new JsonArray();
                    if (data is JsonObject obj && obj[ImageKey] is JsonValue img && img.TryGetValue<string>(out var png))
                    {
                        obj.Remove(ImageKey);
                        content.Add(new JsonObject { ["type"] = "image", ["data"] = png, ["mimeType"] = "image/png" });
                    }
                    content.Insert(0, new JsonObject { ["type"] = "text", ["text"] = data?.ToJsonString(JsonOptions) ?? "null" });
                    result = new JsonObject { ["content"] = content, ["isError"] = false };
                    if (data is JsonObject) result["structuredContent"] = data;
                }
                catch (Exception error)
                {
                    var text = error is ArgumentException or InvalidOperationException or InvalidDataException or NotSupportedException
                        ? error.Message
                        : error is OperationCanceledException && cancel.IsCancellationRequested
                            ? "JOHO의 MCP 서버가 꺼져 이 호출은 끝나지 않았습니다."
                        // 도구가 도는 사이에 Rhino가 그 문서를 닫거나 다시 읽은 경우(Rhino.Runtime.DocumentCollectedException). 무엇을 하면 되는지 알린다.
                        : error.GetType().Name == "DocumentCollectedException"
                            ? "작업 도중 Rhino 문서가 닫히거나 다시 열려 이 호출은 끝나지 않았습니다. joho_context로 문서 목록을 다시 읽고, 바뀐 것이 남아 있는지 확인한 뒤 다시 부르세요."
                        : "JOHO tool failed: " + error.GetType().Name + ": " + error.Message;
                    result = new JsonObject { ["isError"] = true, ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }) };
                }
                break;
            default: return Error(id, -32601, "Unknown method.");
        }
        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };
    }

    public static JsonObject Error(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    };
}
