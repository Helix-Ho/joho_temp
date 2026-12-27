using System.Text.Json.Nodes;
using Joho.Data;
using Rhino;
using Rhino.Geometry;

namespace Joho.Site;

/// <summary>대지를 만든 결과와 문서에 있는 대지를 JSON으로 적는다(MCP 결과).</summary>
internal static class SiteBuildResults
{
    /// <summary>계산까지만 하고 만들지 못한 때의 답.</summary>
    public static JsonObject NotCreated(SiteStatus status, string? notice) => SiteResults.Begin(status, notice);

    public static JsonObject Created(RhinoDoc doc, SitePlan plan, SiteStatus status, string? notice, SiteCreation created)
    {
        var input = plan.Input;
        var result = SiteResults.Begin(status, notice);
        result["id"] = created.RecordId;
        result["layer"] = created.Layer;
        result["mode"] = input.XYOnly ? "xy" : "model";
        result["objects"] = Objects(created.LayerCounts);
        result["origin"] = SiteRecords.Place(input.Origin);
        var projection = new LocalProjection(input.Origin);
        result["parcels"] = new JsonArray(input.Selection.Parcels.Select(p => (JsonNode?)new JsonObject
        {
            ["pnu"] = p.Pnu,
            ["address"] = SiteResults.Text(p.Address),
            ["jibun"] = SiteResults.Text(p.ParcelLabel),
            ["area_m2"] = Math.Round(Geo.Area(p, projection), 2),
        }).ToArray());
        result["site_area_m2"] = Math.Round(plan.SiteArea, 2);
        result["area_method"] = SiteResults.AreaMethod;
        result["site_elevation_m"] = plan.SiteElevation() is { } z ? new JsonArray(Math.Round(z.Minimum, 2), Math.Round(z.Maximum, 2)) : null;
        result["width_m"] = input.WidthMetres;
        result["depth_m"] = input.DepthMetres;
        result["terrain_level"] = input.XYOnly ? null : input.Request.TerrainLevel;
        result["options"] = SiteOptions.Write(plan.Applied, input.XYOnly);
        result["units"] = doc.ModelUnitSystem.ToString();
        result["model_bounds"] = plan.ModelBounds.IsValid ? new JsonObject { ["min"] = Xyz(plan.ModelBounds.Min), ["max"] = Xyz(plan.ModelBounds.Max) } : null;
        if (plan.Details is { } details)
            result["buildings"] = new JsonObject
            {
                ["height_from_source"] = details.KnownBuildings,
                ["height_from_floors"] = details.FloorEstimatedBuildings,
                ["height_default"] = details.DefaultEstimatedBuildings,
                ["underground_skipped"] = details.UndergroundBuildings,
                ["too_small_skipped"] = details.FilteredBuildings,
                ["outside_skipped"] = details.OutsideBuildings,
                ["invalid_skipped"] = details.InvalidBuildings,
            };
        result["location_written"] = created.LocationWritten;
        result["sources"] = SiteRecords.Strings(input.Sources);
        result["missing"] = SiteRecords.Strings(input.Missing);
        result["warnings"] = SiteRecords.Strings(created.Warnings);
        result["seconds"] = new JsonObject
        {
            ["read"] = Math.Round(plan.ReadSeconds, 1), ["compute"] = Math.Round(plan.ComputeSeconds, 1), ["create"] = Math.Round(created.Seconds, 1),
        };
        return result;
    }

    /// <summary>문서의 기록 모두. 뿌리 레이어가 지워졌으면 layer_exists가 false이고 objects는 null이다.</summary>
    public static JsonObject Read(RhinoDoc doc) => new()
    {
        ["sites"] = new JsonArray(JohoDoc.GetSites(doc).Select(record =>
        {
            var root = SiteLayers.Root(doc, record);
            record.Remove("layer_id");
            // 사용자가 레이어 이름을 바꿨으면 지금 이름을 준다.
            if (root is not null) record["layer"] = root.Name;
            record["layer_exists"] = root is not null;
            record["objects"] = root is null ? null : Objects(SiteLayers.Counts(doc, root.Id));
            return (JsonNode?)record;
        }).ToArray()),
    };

    private static JsonObject Objects(IReadOnlyDictionary<string, int> counts)
    {
        var layers = new JsonObject();
        foreach (var (path, count) in counts) layers[path] = count;
        return new() { ["total"] = counts.Values.Sum(), ["by_layer"] = layers };
    }

    private static JsonArray Xyz(Point3d p) => new(Math.Round(p.X, 3), Math.Round(p.Y, 3), Math.Round(p.Z, 3));
}
