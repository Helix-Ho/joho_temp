using System.Text.Json.Nodes;

namespace Joho.Mcp;

/// <summary>MCP 도구 하나: 이름, 설명, 입력 스키마, 실행.</summary>
public sealed class McpTool
{
    public required string Name { get; init; }
    public required string Description { get; init; }
    public JsonObject Properties { get; init; } = new();
    public string[] Required { get; init; } = Array.Empty<string>();
    /// <summary>true면 아무것도 바꾸지 않는다.</summary>
    public bool ReadOnly { get; init; }
    /// <summary>true면 기존 데이터를 지우거나 덮어쓴다.</summary>
    public bool Destructive { get; init; }
    /// <summary>true면 이 컴퓨터 밖(인터넷)과 주고받는다.</summary>
    public bool OpenWorld { get; init; }
    /// <summary>실행. 취소 토큰은 서버가 꺼질 때(패널에서 끄거나 Rhino가 끝날 때) 취소된다.</summary>
    public required Func<JsonObject, CancellationToken, Task<JsonNode?>> Handler { get; init; }

    public JsonObject Describe() => new()
    {
        ["name"] = Name,
        ["description"] = Description,
        ["inputSchema"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = Properties.DeepClone(),
            ["required"] = new JsonArray(Required.Select(r => (JsonNode?)JsonValue.Create(r)).ToArray()),
            ["additionalProperties"] = false,
        },
        ["annotations"] = new JsonObject
        {
            ["readOnlyHint"] = ReadOnly,
            ["destructiveHint"] = Destructive,
            ["idempotentHint"] = ReadOnly,
            ["openWorldHint"] = OpenWorld,
        },
    };

    // ---- 스키마를 짧게 쓰기 위한 도우미

    public static JsonObject Prop(string type, string description) => new() { ["type"] = type, ["description"] = description };

    public static JsonObject Enum(string description, params string[] values) => new()
    {
        ["type"] = "string",
        ["description"] = description,
        ["enum"] = new JsonArray(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray()),
    };

    public static JsonObject ArrayOf(JsonObject items, string description) => new()
    {
        ["type"] = "array",
        ["description"] = description,
        ["items"] = items,
    };
}

/// <summary>
/// JOHO의 도구 하나(도면, 대지, 해 …). id는 이름의 앞머리다: MCP 도구 `joho_&lt;id&gt;_…`, 안내문 주제 `&lt;id&gt;`와 `&lt;id&gt;-…`.
/// 안내문(영어)은 서버 안내문에 들어간다.
/// </summary>
public sealed record ToolSet(string Id, string Name, string Instructions);

/// <summary>MCP 도구의 목록. JOHO의 도구(ToolSet)가 각자 등록한다. 가장 먼저 등록한 것이 앞머리 없는 이름의 주인이다.</summary>
public sealed class McpRegistry
{
    private readonly Dictionary<string, McpTool> tools = new(StringComparer.Ordinal);
    private readonly List<string> order = new();
    private readonly List<ToolSet> sets = new();

    public IReadOnlyList<ToolSet> Sets => sets;

    public void Add(ToolSet set)
    {
        if (sets.Any(s => s.Id == set.Id)) throw new ArgumentException("이미 있는 도구: " + set.Id);
        sets.Add(set);
    }

    /// <summary>안내문 주제가 어느 도구의 것인가. 앞머리가 등록된 도구의 id가 아니면 첫 도구(도면)의 것이다.</summary>
    public ToolSet SetOf(string topic) => sets.FirstOrDefault(s => topic == s.Id || topic.StartsWith(s.Id + "-", StringComparison.Ordinal)) ?? sets[0];

    /// <summary>서버 안내문: 모음 전체의 글 + 등록된 도구마다의 글.</summary>
    public string Instructions(string common) => string.Join("\n\n", sets.Select(s => s.Instructions).Prepend(common));

    public void Add(McpTool tool)
    {
        if (!tools.TryAdd(tool.Name, tool)) throw new ArgumentException("이미 있는 도구 이름: " + tool.Name);
        order.Add(tool.Name);
    }

    public IReadOnlyList<string> Names => order;

    public JsonArray List() => new(order.Select(n => (JsonNode?)tools[n].Describe()).ToArray());

    public Task<JsonNode?> CallAsync(string name, JsonObject args, CancellationToken cancel = default)
    {
        if (!tools.TryGetValue(name, out var tool)) throw new ArgumentException("Unknown tool: " + name);
        foreach (var required in tool.Required)
            if (!args.ContainsKey(required)) throw new ArgumentException($"Missing required argument '{required}'.");
        foreach (var (key, _) in args)
            if (!tool.Properties.ContainsKey(key)) throw new ArgumentException($"Unknown argument '{key}'.");
        return tool.Handler(args, cancel);
    }
}

/// <summary>도구 인자를 읽는 도우미. 형식이 틀리면 ArgumentException.</summary>
public static class McpArgs
{
    public static string? Str(this JsonObject args, string key)
    {
        if (args[key] is null) return null;
        return args[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : throw new ArgumentException($"'{key}' must be a string.");
    }

    public static string NeedStr(this JsonObject args, string key) =>
        args.Str(key) ?? throw new ArgumentException($"Missing required argument '{key}'.");

    public static bool? Bool(this JsonObject args, string key)
    {
        if (args[key] is null) return null;
        return args[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : throw new ArgumentException($"'{key}' must be a boolean.");
    }

    public static double? Num(this JsonObject args, string key)
    {
        if (args[key] is null) return null;
        return args[key] is JsonValue v && v.TryGetValue<double>(out var d) ? d : throw new ArgumentException($"'{key}' must be a number.");
    }

    public static int? Int(this JsonObject args, string key)
    {
        var n = args.Num(key);
        if (n is null) return null;
        return Math.Abs(n.Value - Math.Round(n.Value)) < 1e-9 ? (int)Math.Round(n.Value) : throw new ArgumentException($"'{key}' must be an integer.");
    }

    public static double[]? Vec(this JsonObject args, string key, int length)
    {
        if (args[key] is null) return null;
        if (args[key] is not JsonArray a || a.Count != length) throw new ArgumentException($"'{key}' must be an array of {length} numbers.");
        var result = new double[length];
        for (var i = 0; i < length; i++)
            result[i] = a[i] is JsonValue v && v.TryGetValue<double>(out var d) ? d : throw new ArgumentException($"'{key}' must be an array of {length} numbers.");
        return result;
    }

    public static List<string>? StrList(this JsonObject args, string key)
    {
        if (args[key] is null) return null;
        if (args[key] is not JsonArray a) throw new ArgumentException($"'{key}' must be an array of strings.");
        return a.Select(n => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : throw new ArgumentException($"'{key}' must be an array of strings.")).ToList();
    }
}
