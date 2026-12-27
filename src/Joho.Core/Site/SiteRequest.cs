using System.Text.Json.Nodes;
using Joho.Mcp;

namespace Joho.Site;

/// <summary>
/// 대지를 만들 때 주는 것. 필지는 이미 읽은 것(Parcels, 지도에서 고른 것)이나 PNU로 준다.
/// 범위(m)를 비우면 400이고, 고른 필지와 가까운 영역이 그 안에 들지 않으면 들어갈 만큼 넓힌다.
/// </summary>
public sealed record SiteRequest(IReadOnlyList<string> Pnus)
{
    public const double DefaultRange = 400, MinimumRange = 50, MaximumRange = 3000;
    public const int DefaultTerrainLevel = 12, MaximumParcels = 100;

    public IReadOnlyList<GeoFeature>? Parcels { get; init; }
    public double? WidthMetres { get; init; }
    public double? DepthMetres { get; init; }
    public int TerrainLevel { get; init; } = DefaultTerrainLevel;
    public ModelOptions Options { get; init; } = new();
    /// <summary>원본 선만 Z=0에 만든다. 지형을 받지 않는다. 옵션은 도로와 건물 최소 면적만 쓴다.</summary>
    public bool XYOnly { get; init; }

    /// <summary>네트워크를 쓰기 전에 알 수 있는 잘못. 잘못 준 값이면 ArgumentException.</summary>
    public void Validate()
    {
        foreach (var range in new[] { WidthMetres, DepthMetres })
            if (range is { } value && (!double.IsFinite(value) || value is < MinimumRange or > MaximumRange))
                throw new ArgumentException("모델 가로·세로는 각각 50~3,000 m여야 합니다.");
        if (Parcels is { Count: 0 }) throw new ArgumentException("대상 필지를 하나 이상 선택하세요.");
        if (Parcels is null)
        {
            if (Pnus.Any(p => p is null || p.Length != 19 || p.Any(c => c is < '0' or > '9')))
                throw new ArgumentException("PNU는 19자리 숫자여야 합니다.");
            if (Pnus.Count is 0 or > MaximumParcels || Pnus.Distinct().Count() != Pnus.Count)
                throw new ArgumentException("중복 없는 대상 PNU를 1~100개 지정하세요.");
        }
        if (XYOnly)
        {
            if (!double.IsFinite(Options.MinArea) || Options.MinArea < 0) throw new ArgumentException("최소 건물 면적은 0 이상이어야 합니다.");
            return;
        }
        BuildingRules.Validate(Options);
        if (TerrainLevel is < 3 or > 15) throw new ArgumentException("지형 레벨은 3~15여야 합니다.");
    }
}

/// <summary>옵션의 이름. MCP 도구의 인자, 결과, 문서의 기록이 같은 이름을 쓴다. 기본값은 ModelOptions(원본)의 것이다.</summary>
public static class SiteOptions
{
    private static readonly ModelOptions Default = new();

    public static ModelOptions Read(JsonObject args) => new(
        UnknownHeight: args.Num("unknown_height_m") ?? Default.UnknownHeight,
        FloorHeight: args.Num("floor_height_m") ?? Default.FloorHeight,
        MinArea: args.Num("min_building_area_m2") ?? Default.MinArea,
        NearRatio: args.Num("near_ratio") ?? Default.NearRatio,
        RoadDropMetres: args.Num("road_drop_m") ?? Default.RoadDropMetres,
        UseNearRegion: args.Bool("near_region") ?? Default.UseNearRegion,
        NearDepthMetres: args.Num("near_depth_m") ?? Default.NearDepthMetres,
        TerrainAsNurbs: args.Bool("terrain_nurbs") ?? Default.TerrainAsNurbs,
        BuildingsAsNurbs: args.Bool("buildings_nurbs") ?? Default.BuildingsAsNurbs,
        SeparateRoads: args.Bool("separate_roads") ?? Default.SeparateRoads,
        LowerRoads: args.Bool("lower_roads") ?? Default.LowerRoads,
        IncludeRoads: args.Bool("roads") ?? Default.IncludeRoads,
        Contour: args.Bool("contour") ?? Default.Contour,
        ContourIntervalMetres: args.Num("contour_interval_m") ?? Default.ContourIntervalMetres,
        SeparateFoundations: args.Bool("separate_foundations") ?? Default.SeparateFoundations,
        Parapets: args.Bool("parapets") ?? Default.Parapets,
        ParapetWidthMetres: args.Num("parapet_width_m") ?? Default.ParapetWidthMetres,
        ParapetHeightMetres: args.Num("parapet_height_m") ?? Default.ParapetHeightMetres);

    public static JsonObject Write(ModelOptions options, bool xyOnly) => xyOnly
        ? new() { ["roads"] = options.IncludeRoads, ["min_building_area_m2"] = options.MinArea }
        : new()
        {
            ["near_region"] = options.UseNearRegion,
            ["near_ratio"] = options.NearRatio,
            ["near_depth_m"] = options.NearDepthMetres,
            ["contour"] = options.Contour,
            ["contour_interval_m"] = options.ContourIntervalMetres,
            ["terrain_nurbs"] = options.TerrainAsNurbs,
            ["buildings_nurbs"] = options.BuildingsAsNurbs,
            ["roads"] = options.IncludeRoads,
            ["separate_roads"] = options.SeparateRoads,
            ["lower_roads"] = options.LowerRoads,
            ["road_drop_m"] = options.RoadDropMetres,
            ["separate_foundations"] = options.SeparateFoundations,
            ["parapets"] = options.Parapets,
            ["parapet_width_m"] = options.ParapetWidthMetres,
            ["parapet_height_m"] = options.ParapetHeightMetres,
            ["unknown_height_m"] = options.UnknownHeight,
            ["floor_height_m"] = options.FloorHeight,
            ["min_building_area_m2"] = options.MinArea,
        };
}
