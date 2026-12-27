using System.Collections.Concurrent;
using System.Globalization;
using Rhino;
using Rhino.DocObjects;

namespace Joho.Site.Checks;

/// <summary>
/// 원본의 시험은 개체의 AHA.* 사용자 문자열을 읽었다. JOHO는 개체에 아무것도 적지 않으므로 만들 때의 메모리 값(ModelPart)을
/// 개체의 id로 찾아 같은 글로 돌려준다. 3dm에 저장했다 연 개체도 id가 같아 찾힌다.
/// </summary>
internal static class Parts
{
    private static readonly ConcurrentDictionary<Guid, ModelPart> Known = new();

    internal static T CommitNoted<T>(this PreparedModel<T> prepared, RhinoDoc doc) => prepared.Commit(doc, Note);
    internal static void Note(ModelResult result) { foreach (var (id, part) in result.Parts) Known[id] = part; }

    internal static string? Part(this ObjectAttributes attributes, string name)
    {
        if (!Known.TryGetValue(attributes.ObjectId, out var part)) return null;
        string? Number(double? value) => value?.ToString("R", CultureInfo.InvariantCulture);
        string? Text(string value) => value.Length == 0 ? null : value;
        return name switch
        {
            "Role" => part.Role, "Zone" => part.Zone, "FeatureId" => Text(part.FeatureId), "CurveSpace" => Text(part.CurveSpace),
            "HeightSource" => Text(part.HeightSource), "HeightMetres" => Number(part.HeightMetres), "GroundMetres" => Number(part.GroundMetres),
            "FoundationBottomMetres" => Number(part.FoundationBottomMetres), "ReferenceMeanElevationMetres" => Number(part.ReferenceMeanElevationMetres),
            "RoofElevationMetres" => Number(part.RoofElevationMetres), "TopMetres" => Number(part.TopMetres),
            _ => throw new ArgumentException("ModelPart에 없는 이름: " + name),
        };
    }

    internal static string Name(ObjectAttributes attributes) => attributes.Name ?? "";

    /// <summary>개체에 사용자 문자열이 하나도 없어야 한다(원본의 aha.info 시험을 대신한다).</summary>
    internal static bool Clean(ObjectAttributes attributes) => attributes.UserStringCount == 0;
}
