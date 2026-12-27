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

    public const string Instructions =
        "JOHO turns a Rhino 3D model into the office's standard 2D drawings (A3 sheets, J layers, pen widths, title block). " +
        "When the task is to make, change or export drawings from a Rhino model, do it with JOHO rather than drawing 2D by hand. " +
        "Call joho_guide first: it explains the method (topic=workflow) and is short. " +
        "A drawing has three tiers. (1) Automatic: lines and fills cut from the model, plus the sheet frame — joho_section_create → joho_drawing_update; never edit these, change the model, " +
        "the layer links or the section instead. (2) Annotation: dimensions, text, leaders, symbols — joho_annotate; you decide what goes where, JOHO decides how it looks. " +
        "Grid lines and levels are defined once in 3D (joho_refs_set) and appear on every drawing. " +
        "(3) Free: anything else, drawn by you on JOHO::도면::J-… layers (joho_guide topic=freehand). Tiers 2 and 3 survive regeneration and are exported. " +
        "Everything is layer-centric: Rhino layers are linked to drawing classes (joho_layers_update); objects carry no JOHO data, so never tag objects. " +
        "Which drawings to make, where to cut, where grid lines and levels sit, the scales, where a drawing sits on its sheet and what to annotate follow the design and are your judgement: JOHO gives no values for them. " +
        "joho_drawing_check lists what may be worth a look before an export (unlinked layers, sheets changed since the last export, marks to missing sheets); it is optional. " +
        "Shapes (layers, text heights, symbol sizes) come from the standard, do not invent them. " +
        "Lengths are millimetres. With more than one document open, pass document_id (from joho_context) to every call. " +
        "Do not guess a class for a layer whose purpose is unclear; leave it unclassified and tell the user.";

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
            Handler = args => RhinoDispatch.InvokeAsync(() => onUiThread(args)),
        });
}
