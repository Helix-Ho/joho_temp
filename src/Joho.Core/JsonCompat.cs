using System.Text.Json;
using System.Text.Json.Nodes;

namespace Joho;

/// <summary>net7.0의 System.Text.Json에는 DeepClone이 없다(.NET 8부터). 같은 일을 하는 확장 메서드.</summary>
public static class JsonCompat
{
    public static JsonNode DeepClone(this JsonNode node) => JsonNode.Parse(node.ToJsonString())!;

    public static JsonValueKind GetValueKind(this JsonNode node) => node switch
    {
        JsonObject => JsonValueKind.Object,
        JsonArray => JsonValueKind.Array,
        _ => JsonSerializer.SerializeToElement(node).ValueKind,
    };
}
