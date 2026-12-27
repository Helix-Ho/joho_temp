using System.Text.Json.Nodes;
using Joho.Mcp;
using Rhino;

namespace Joho.Mcp;

/// <summary>Rhino의 UI 스레드에서 일을 하고 결과를 기다린다. MCP 요청은 다른 스레드에서 온다.</summary>
public static class RhinoDispatch
{
    public static Task<T> InvokeAsync<T>(Func<T> action)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        RhinoApp.InvokeOnUiThread((Action)(() =>
        {
            try { completion.TrySetResult(action()); }
            catch (Exception error) { completion.TrySetException(error); }
        }));
        return completion.Task;
    }
}

/// <summary>
/// 플러그인 안의 MCP 서버. 기본은 꺼져 있고 패널에서 켠다. 켠 상태와 포트는 이 컴퓨터의
/// Rhino 설정에 남는다(프로젝트 데이터가 아니다).
/// </summary>
public static class McpHost
{
    private const string EnabledKey = "McpEnabled";
    private const string PortKey = "McpPort";
    private static McpHttpServer? server;

    // 도구 하나에 관한 말은 그 도구가 등록할 때 함께 준다(ToolSet.Instructions). 여기에는 모음 전체의 말만 둔다.
    private const string Common =
        "JOHO is a collection of separate tools for architectural work in Rhino. Use only what the task needs: no tool requires another. " +
        "They meet only in the Rhino document (layers and objects, the document's location, user text). " +
        "joho_context shows the open documents; with more than one open, pass document_id to every call. " +
        "joho_guide gives each tool's method in short texts, listed by tool.";

    /// <summary>서버 안내문. 등록된 도구의 것만 들어간다.</summary>
    public static string Instructions => Registry.Instructions(Common);

    public static McpRegistry Registry { get; } = new();

    public static event Action? StateChanged;

    public static bool IsRunning => server is not null;
    public static string? Url => server?.Url;
    public static string? LastError { get; private set; }

    public static int Port
    {
        get => JohoPlugin.Instance?.Settings.GetInteger(PortKey, McpHttpServer.DefaultPort) ?? McpHttpServer.DefaultPort;
        set => JohoPlugin.Instance?.Settings.SetInteger(PortKey, value);
    }

    private static bool EnabledSetting
    {
        get => JohoPlugin.Instance?.Settings.GetBool(EnabledKey, false) ?? false;
        set => JohoPlugin.Instance?.Settings.SetBool(EnabledKey, value);
    }

    /// <summary>플러그인이 올라올 때: 지난번에 켜 두었으면 다시 켠다.</summary>
    public static void Restore()
    {
        if (EnabledSetting) Start(remember: false);
    }

    public static bool Start(bool remember = true)
    {
        if (server is not null) return true;
        try
        {
            var created = new McpHttpServer(Port, Registry, Instructions);
            created.Start();
            server = created;
            LastError = null;
        }
        catch (Exception error) when (error is System.Net.HttpListenerException or ArgumentException or InvalidOperationException or System.Net.Sockets.SocketException)
        {
            LastError = $"MCP 서버를 켜지 못했습니다(포트 {Port}): {error.Message}";
            RhinoApp.WriteLine("JOHO: " + LastError);
        }
        if (remember) EnabledSetting = server is not null;
        StateChanged?.Invoke();
        return server is not null;
    }

    public static void Stop(bool remember = true)
    {
        server?.Dispose();
        server = null;
        if (remember) EnabledSetting = false;
        StateChanged?.Invoke();
    }

    /// <summary>UI 스레드에서 실행되는 도구를 등록한다.</summary>
    public static void Add(string name, string description, JsonObject properties, string[] required, bool readOnly,
        Func<JsonObject, JsonNode?> onUiThread, bool destructive = false) =>
        Registry.Add(new McpTool
        {
            Name = name,
            Description = description,
            Properties = properties,
            Required = required,
            ReadOnly = readOnly,
            Destructive = destructive,
            Handler = (args, _) => RhinoDispatch.InvokeAsync(() => onUiThread(args)),
        });

    /// <summary>
    /// 네트워크를 쓰거나 오래 걸리는 도구를 등록한다. UI 스레드 밖에서 돌아 Rhino의 화면이 멈추지 않는다.
    /// Rhino 문서를 읽고 쓰는 부분만 <see cref="RhinoDispatch.InvokeAsync"/>로 감싼다.
    /// </summary>
    public static void AddAsync(string name, string description, JsonObject properties, string[] required, bool readOnly,
        Func<JsonObject, CancellationToken, Task<JsonNode?>> offUiThread, bool destructive = false, bool openWorld = false) =>
        Registry.Add(new McpTool
        {
            Name = name,
            Description = description,
            Properties = properties,
            Required = required,
            ReadOnly = readOnly,
            Destructive = destructive,
            OpenWorld = openWorld,
            Handler = (args, cancel) => Task.Run(() => offUiThread(args, cancel), cancel),
        });
}
