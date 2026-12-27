using Clipper2Lib;
using Rhino;
using Rhino.Geometry;

namespace Joho.Site;

public sealed class ModelResult
{
    [System.Text.Json.Serialization.JsonIgnore]
    public TerrainField SurfaceField { get; internal set; } = null!;
    [System.Text.Json.Serialization.JsonIgnore]
    public RoadGradingResult RoadGrading { get; internal set; } = null!;
    public ModelOptions AppliedSettings { get; internal set; } = new();
    public int? TerrainLevel { get; internal set; }
    public GeoBounds Bounds { get; internal set; } = null!;
    public GeoPoint Origin { get; internal set; } = null!;
    public string DocumentUnits { get; internal set; } = "";
    public double DocumentUnitsPerMetre { get; internal set; }
    public int SelectedParcels { get; internal set; }
    public int SiteComponents { get; internal set; }
    public int CreatedCount { get; internal set; }
    public int NearSolidCount { get; internal set; }
    public double? NearBottomElevationMetres { get; internal set; }
    public Guid ParentLayerId { get; internal set; }
    public int TerrainVertices { get; internal set; }
    public int SurfaceCount { get; internal set; }
    public int NearSurfaces { get; internal set; }
    public int FarSurfaces { get; internal set; }
    public int DisplayTriangles { get; internal set; }
    public int NearBuildings { get; internal set; }
    public int FarBuildings { get; internal set; }
    public int UnzonedBuildings { get; internal set; }
    public double SurfacePlanAreaResidualSquareMetres { get; internal set; }
    public double MaximumBoundaryChordErrorMetres { get; internal set; }
    public int DroppedZeroAreaBranches { get; internal set; }
    public int MergedPatchBlocks { get; internal set; }
    public int KnownBuildings { get; internal set; }
    public int FloorEstimatedBuildings { get; internal set; }
    public int DefaultEstimatedBuildings { get; internal set; }
    public int FilteredBuildings { get; internal set; }
    public int OutsideBuildings { get; internal set; }
    public int InvalidBuildings { get; internal set; }
    public int UndergroundBuildings { get; internal set; }
    public int UnclassifiedBuildings { get; internal set; }
    public int ClippedParcelRings { get; internal set; }
    public int RoadParcels { get; internal set; }
    public int RoadSurfaces { get; internal set; }
    public RoadGeometryDiagnostics RoadDiagnostics { get; internal set; } = RoadGeometryDiagnostics.Empty;
    public IReadOnlyList<ModelPlanDiagnostics> PlanCleanup { get; internal set; } = Array.Empty<ModelPlanDiagnostics>();
    public double RoadAreaSquareMetres { get; internal set; }
    public double MaximumDisplayHeightErrorMetres { get; internal set; }
    public string LayerName { get; internal set; } = "";
    public List<Guid> ObjectIds { get; } = new();
    public List<Guid> SiteObjectIds { get; } = new();
    /// <summary>만든 개체마다 모델에서 무엇인가. 문서에는 없고 이 결과에만 있다.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    internal Dictionary<Guid, ModelPart> Parts { get; } = new();
    public int ContourPlateCount { get; internal set; }
    public double ContourOmittedAreaSquareMetres { get; internal set; }
    public double ContourOverlayReassignedAreaSquareMetres { get; internal set; }
    public double PartitionReassignedAreaSquareMetres { get; internal set; }
    public List<string> Warnings { get; } = new();
    public List<string> InvalidBuildingIds { get; } = new();
}

/// <summary>Calculates detached model geometry from acquired data and copied document units.</summary>
public static class RhinoModel
{
    private sealed record Pending(GeometryBase Geometry, string Layer, string Name, ModelPart Part, SolidExpectation? ExpectedSolid = null);

    public static PreparedModel<ModelResult> Prepare(ModelContext context, GeoPoint origin, GeoBounds bounds,
        GeoFeature target, IReadOnlyList<GeoFeature> parcels, IReadOnlyList<GeoFeature> buildings,
        TerrainGrid terrain, ModelOptions options, CancellationToken ct = default)
        => Prepare(context, origin, bounds, new[] { target }, parcels, buildings, terrain, options, ct);

    public static PreparedModel<ModelResult> Prepare(ModelContext context, GeoPoint origin, GeoBounds bounds,
        IReadOnlyList<GeoFeature> targets, IReadOnlyList<GeoFeature> parcels, IReadOnlyList<GeoFeature> buildings,
        TerrainGrid terrain, ModelOptions options, CancellationToken ct = default)
    {
        var projection = new LocalProjection(origin);
        var coverage = TerrainCoverage.For(SiteSelection.Create(targets, projection), projection, bounds, buildings, options);
        return Prepare(context, origin, bounds, targets, parcels, buildings,
            TerrainField.FromGrid(coverage, projection, terrain), options, ct);
    }

    public static PreparedModel<ModelResult> Prepare(ModelContext context, GeoPoint origin, GeoBounds bounds,
        GeoFeature target, IReadOnlyList<GeoFeature> parcels, IReadOnlyList<GeoFeature> buildings,
        TerrainField terrain, ModelOptions options, CancellationToken ct = default)
        => Prepare(context, origin, bounds, new[] { target }, parcels, buildings, terrain, options, ct);

    public static PreparedModel<ModelResult> Prepare(ModelContext context, GeoPoint origin, GeoBounds bounds,
        IReadOnlyList<GeoFeature> targets, IReadOnlyList<GeoFeature> parcels, IReadOnlyList<GeoFeature> buildings,
        TerrainField terrain, ModelOptions options, CancellationToken ct = default, IProgress<string>? progress = null)
    {
        ct.ThrowIfCancellationRequested();
        progress?.Report("도로·지반 기준을 계산하고 있습니다…");
        BuildingRules.Validate(options);
        var projection = new LocalProjection(origin);
        var selection = SiteSelection.Create(targets, projection);
        var near = options.UseNearRegion
            ? EditRegion.Create(selection, projection, bounds, options.NearRatio) : null;
        var area = RoadGeometry.Build(options.IncludeRoads ? parcels : Array.Empty<GeoFeature>(),
            projection, terrain.Bounds, bounds, near, ct);
        ct.ThrowIfCancellationRequested();
        return PrepareCore(context, origin, bounds, selection, near, parcels, buildings,
            RoadGrading.Apply(terrain, area, ct), options, area, ct, progress);
    }

    private static PreparedModel<ModelResult> PrepareCore(ModelContext context, GeoPoint origin, GeoBounds bounds,
        SiteSelection selection, EditRegion? near, IReadOnlyList<GeoFeature> parcels, IReadOnlyList<GeoFeature> buildings,
        RoadGradingResult grading, ModelOptions options, RoadArea roadArea,
        CancellationToken ct, IProgress<string>? progress)
    {
        ct.ThrowIfCancellationRequested();
        var terrain = grading.Field;
        using var supports = new TerrainSupportSurfaces(terrain);
        if (context is null) throw new ArgumentNullException(nameof(context));
        BuildingRules.Validate(options); bounds.Validate();
        var scale = context.UnitsPerMetre;
        var projection = new LocalProjection(origin);
        if (terrain.Projection.Origin != origin || terrain.Bounds.West > bounds.West || terrain.Bounds.South > bounds.South ||
            terrain.Bounds.East < bounds.East || terrain.Bounds.North < bounds.North)
            throw new ArgumentException("지형 자료는 같은 원점에서 모델 출력 범위를 포함해야 합니다.");
        var result = new ModelResult { LayerName = SiteNames.Root(selection.Parcels), AppliedSettings = options with
            { NearRatio = options.UseNearRegion ? options.NearRatio : 2, NearDepthMetres = options.UseNearRegion ? options.NearDepthMetres : 30,
                RoadDropMetres = options.EffectiveRoadDrop, Contour = options.EffectiveContour, ContourIntervalMetres = options.EffectiveContour ? options.ContourIntervalMetres : 1,
                Parapets = options.EffectiveParapets },
            Bounds = bounds, Origin = origin, DocumentUnits = context.Units.ToString(), DocumentUnitsPerMetre = scale };
        result.SelectedParcels = selection.Parcels.Count; result.SiteComponents = selection.Components.Count;
        var pending = new List<Pending>();
        var ownedSurfaces = new List<GeometryBase>();
        bool transferred = false;
        var tolerance = Math.Max(context.AbsoluteTolerance, .000001 * scale);
        result.RoadGrading = grading;
        result.SurfaceField = result.RoadGrading.Field;
        try
        {
            var references = PlanarReferences.Prepare(selection, parcels, buildings, projection, bounds,
                options.IncludeRoads, options.MinArea);
            result.ClippedParcelRings = references.ClippedParcelRings;
            result.InvalidBuildingIds.AddRange(references.InvalidBuildingIds);
            result.InvalidBuildings = references.InvalidBuildingIds.Count;
            result.Warnings.AddRange(references.Warnings);
            var candidates = new List<GeoFeature>();
            foreach (var building in references.EligibleBuildings)
            {
                if (BuildingRules.IsUnderground(building)) { result.UndergroundBuildings++; continue; }
                if (TerrainCoverage.IsGenerated(building, projection, bounds, options.MinArea)) candidates.Add(building);
                else result.OutsideBuildings++;
            }
            var eligibleIds = references.EligibleBuildings.Select(building => building.Id).ToHashSet(StringComparer.Ordinal);
            var invalidIds = references.InvalidBuildingIds.ToHashSet(StringComparer.Ordinal);
            foreach (var building in buildings.Where(building => !eligibleIds.Contains(building.Id) && !invalidIds.Contains(building.Id)))
            {
                if (!BuildingRules.IsUnderground(building) && Geo.Area(building, projection) < options.MinArea) result.FilteredBuildings++;
                else result.OutsideBuildings++;
            }
            var sitePaths = SiteSelection.FeaturePaths(selection.Boundary, projection);
            var surface = TerrainSurface.Prepare(result.SurfaceField, roadArea, options.EffectiveRoadDrop,
                options.TerrainAsNurbs, options.SeparateRoads,
                near, options.NearDepthMetres, bounds, includeNear: !options.EffectiveContour);
            roadArea = surface.GroundRoadArea;
            ct.ThrowIfCancellationRequested();
            var placementRoads = options.EffectiveContour ? roadArea with
                { Outlines = Clipper.Difference(roadArea.Outlines, sitePaths, FillRule.NonZero, EditRegion.ClipPrecision) } : roadArea;
            var placement = BuildingPlacement.Prepare(terrain, placementRoads, options.EffectiveRoadDrop,
                options.SeparateRoads, candidates);
            foreach (var rejection in placement.Rejections) RejectBuilding(rejection.FeatureId, rejection.Reason);
            var originals = candidates.ToDictionary(feature => feature.Id, StringComparer.Ordinal);
            bool IsNear(BuildingPlacementResult item) => near is not null &&
                near.ContainsStrict(originals[item.SourceFeatureId], projection) && near.ContainsStrict(item.Footprint);
            var nearIds = placement.Placements.Where(IsNear).Select(item => item.SourceFeatureId).ToHashSet(StringComparer.Ordinal);
            var overlapGroups = BuildingOverlapGroups.Create(placement.Placements
                .Where(item => nearIds.Contains(item.SourceFeatureId)).Select(item => (item.SourceFeatureId, item.Footprint)));
            var placements = BuildingPlacement.ShareLowestFloors(placement.Placements, overlapGroups);
            ContourPlan? contour = null;
            if (options.EffectiveContour)
            {
                progress?.Report("등고 단면·도로·기초 판을 계산하고 있습니다…");
                var siteArea = PlanarTriangulation.ToGridGeometry(sitePaths);
                contour = ContourPlan.Build(terrain, roadArea.Outlines, near!, sitePaths,
                    options.ContourIntervalMetres, options.EffectiveRoadDrop, options.NearDepthMetres, options.SeparateRoads,
                    placements.Where(item => nearIds.Contains(item.SourceFeatureId)).Select(item =>
                        new ContourBuilding(item.SourceFeatureId, item.Footprint, item.BaseElevationMetres,
                            !siteArea.Intersects(PlanarTriangulation.ToGridGeometry(item.Footprint)) &&
                            !siteArea.Intersects(PlanarTriangulation.ToGridGeometry(SiteSelection.FeaturePaths(originals[item.SourceFeatureId], projection))))).ToArray(), roadArea.PlanarNearBoundary, overlapGroups, ct, progress);

                result.ContourOmittedAreaSquareMetres = Math.Abs(Clipper.Area(contour.RemovedDetail));
                result.ContourOverlayReassignedAreaSquareMetres = ContourPaths.Area(contour.OverlayRoleChanges);
            }
            ct.ThrowIfCancellationRequested();
            progress?.Report("Rhino 형상과 표시망을 준비하고 있습니다…");
            surface.Materialize(scale, Math.Min(.001, tolerance / scale), supports);
            ownedSurfaces.AddRange(surface.Pieces.Select(piece => piece.Geometry));
            foreach (var item in placements)
            {
                ct.ThrowIfCancellationRequested();
                double floor = item.BaseElevationMetres;
                if (contour is not null)
                {
                    if (contour.BuildingBottoms.TryGetValue(item.SourceFeatureId, out double contourFloor)) floor = contourFloor;
                    else if (contour.MinimumGroundElevation(item.Footprint) is { } steppedMinimum)
                        floor = Math.Min(floor, steppedMinimum - 1);
                }
                AddBuilding(item.Feature, nearIds.Contains(item.SourceFeatureId), floor, item.MeanElevationMetres);
            }
            var expectedBuildings = placements.Select(item => item.SourceFeatureId).ToHashSet(StringComparer.Ordinal);
            var actualBuildings = pending.Where(item => item.Part.Role == "Building")
                .Select(item => item.Part.FeatureId).ToHashSet(StringComparer.Ordinal);
            if (!actualBuildings.SetEquals(expectedBuildings))
                throw new InvalidOperationException("생성 대상 건물과 실제 출력 건물의 식별자가 일치하지 않습니다.");
            var allSurfaces = surface.Pieces.ToList();
            if (contour is not null)
            {
                var plates = ContourGeometry.Create(contour, terrain, scale, Math.Min(.001, tolerance / scale));
                ownedSurfaces.AddRange(plates.Select(piece => piece.Geometry)); allSurfaces.AddRange(plates);
                result.ContourPlateCount = plates.Count(piece => piece.Geometry is Extrusion);
                foreach (var site in selection.Components)
                foreach (var solid in SiteGeometry.Build(terrain, site, contour.BaseTop, scale, Math.Min(.001, tolerance / scale), supports))
                    pending.Add(new(solid, "Site", SiteNames.Parcels(site.Parcels),
                        new("Site") { FeatureId = site.Boundary.Id, GroundMetres = contour.BaseTop }));
            }
            roadArea = surface.ConsumedRoadArea;
            foreach (var piece in allSurfaces)
                pending.Add(new(piece.Geometry, piece.Layer, SiteNames.Layer(Leaf(piece.Role) ?? piece.Layer, false), new(piece.Role) { Zone = piece.Zone }));
            result.TerrainVertices = terrain.Heights.Length;
            result.SurfaceCount = allSurfaces.Count(piece => piece.Role != "RoadSide");
            result.NearSurfaces = allSurfaces.Count(piece => piece.Zone == "Near" && piece.Role != "RoadSide");
            result.FarSurfaces = allSurfaces.Count(piece => piece.Zone == "Far" && piece.Role != "RoadSide");
            result.NearSolidCount = contour is null ? surface.NearSolidCount : allSurfaces.Count(piece => piece.Geometry is Extrusion);
            result.NearBottomElevationMetres = contour?.BaseBottom ?? surface.BottomElevationMetres;
            result.DisplayTriangles = surface.DisplayTriangles;
            result.SurfacePlanAreaResidualSquareMetres = surface.PlanAreaResidualSquareMetres;
            result.MaximumBoundaryChordErrorMetres = surface.MaximumBoundaryChordErrorMetres;
            result.MaximumDisplayHeightErrorMetres = surface.MaximumDisplayHeightErrorMetres;
            result.DroppedZeroAreaBranches = surface.DroppedZeroAreaBranches;
            result.MergedPatchBlocks = surface.MergedPatchBlocks;
            result.PartitionReassignedAreaSquareMetres = surface.ReassignedRoleAreaSquareMetres;
            result.RoadParcels = roadArea.Diagnostics.RoadParcelCount;
            result.RoadDiagnostics = roadArea.Diagnostics;
            result.PlanCleanup = roadArea.Diagnostics.ModelCleanup is { } cleanup ? new[] { cleanup } : Array.Empty<ModelPlanDiagnostics>();
            result.RoadAreaSquareMetres = roadArea.AreaSquareMetres;
            result.RoadSurfaces = allSurfaces.Count(p => p.Role == "Road");
            foreach (var item in PlanarReferences.CreateObjects(references, projection, scale))
                pending.Add(new(item.Geometry, item.Path, item.Name, item.Part));
            if (contour is null)
            foreach (var reference in references.Paths.Where(reference => reference.Layer == "TargetBoundary"))
                pending.Add(new(new PolylineCurve(surface.Drape(reference.Path, scale)), "TargetBoundary", reference.Name,
                    reference.Part with { CurveSpace = "Projected" }));
            if (result.UnclassifiedBuildings > 0)
                result.Warnings.Add($"건물 {result.UnclassifiedBuildings}개의 지상·지하 구분을 확인하지 못했습니다. 지상 건물과 같은 높이 규칙을 적용했습니다.");
            if (result.NearBuildings + result.FarBuildings + result.UnzonedBuildings > 0)
                result.Warnings.Add("건물 지붕은 연속 지형의 면적 가중평균에 원천·추정 높이를 더합니다. 기초는 모델링 표현이며 실제 기초·지하층 정보가 아닙니다.");
            if (result.RoadParcels > 0) result.Warnings.Add("도로 경계는 지적도의 도로 부지입니다. 포장면·보도 구분과 단차·교량·터널 높이는 실측값이 아닙니다.");
            if (result.RoadParcels > 0)
                result.Warnings.Add($"모델 면은 {ModelPlanPolicy.Default.MinimumWidthMetres * 1000:N0}mm 기준으로 미세 형상을 정리했습니다. 원본 필지선과 대지경계선은 보존합니다.");
            if (result.RoadDiagnostics.UnknownCategoryCount > 0)
                result.Warnings.Add($"지목 미확인 필지 {result.RoadDiagnostics.UnknownCategoryCount}개는 도로로 분류하지 않았습니다.");
            if (result.RoadDiagnostics.RepairedParcelCount > 0)
                result.Warnings.Add($"원천 필지 {result.RoadDiagnostics.RepairedParcelCount}개의 교차 경계를 정리해 면을 구성했습니다. 원본 필지는 보존합니다.");
            if (result.RoadDiagnostics.ConflictAreaSquareMetres > 0)
                result.Warnings.Add($"원천에서 도로와 다른 필지가 겹치는 {result.RoadDiagnostics.ConflictAreaSquareMetres:N2}m²는 도로 분류에서 제외했습니다.");
            var objects = pending.Select(item =>
            {
                string role = item.Part.Role;
                string leaf = role == "Building" ? item.Part.HeightSource switch
                    { "source_height" => "SourceHeight", "floor_estimate" => "FloorEstimate", _ => "DefaultEstimate" }
                    : Leaf(role) ?? item.Layer;
                bool reference = item.Geometry is Curve;
                string zone = item.Part.Zone;
                string prefix = zone is "Near" or "Far" ? zone + "::" : "";
                string path = role == "Site" ? "Site" : reference ? item.Layer
                    : prefix + (role is "Building" or "Foundation" or "Parapet" ? "Buildings::" : "Surfaces::") + leaf;
                return new ModelDocumentObject(item.Geometry, path, item.Name, item.Part, item.ExpectedSolid);
            }).ToArray();
            ct.ThrowIfCancellationRequested();
            progress?.Report("준비 형상을 검증하고 있습니다…");
            ct.ThrowIfCancellationRequested();
            var initialPaths = contour is not null
                ? new[] { "Site", "Near::Surfaces", "Near::Buildings", "Far::Surfaces", "Far::Buildings", "XY" }
                : options.UseNearRegion
                    ? new[] { "TargetBoundary", "Near::Surfaces", "Near::Buildings", "Far::Surfaces", "Far::Buildings", "XY" }
                    : new[] { "TargetBoundary", "Surfaces", "Buildings", "XY" };
            var prepared = new PreparedModel<ModelResult>(context, result, objects, initialPaths, value => value, ct: ct, progress: progress);
            transferred = true;
            return prepared;

            void AddBuilding(GeoFeature building, bool isNear, double ground, double referenceMean)
            {
                var built = new List<(GeometryBase Geometry, string Role, SolidExpectation? ExpectedSolid)>();
                try
                {
                    var decision = BuildingRules.Resolve(building, options);
                    double roof = referenceMean + decision.Height;
                    var footprint = BuildingGeometry.PrepareFootprint(building, projection);
                    string name = SiteNames.Building(building);
                    if (options.SeparateFoundations)
                    {
                        Create(referenceMean, roof, false);
                        Create(ground, referenceMean, true);
                    }
                    else Create(ground, roof, false);
                    if (isNear && options.EffectiveParapets)
                        built.AddRange(BuildingGeometry.PrepareEditable(ParapetProfiles.Create(footprint.Roof, options.ParapetWidthMetres),
                            roof, options.ParapetHeightMetres, scale, tolerance).Select(item => ((GeometryBase)item.Geometry, "Parapet", (SolidExpectation?)item.Expectation)));
                    string zone = near is null ? "All" : isNear ? "Near" : "Far";
                    foreach (var item in built)
                    {
                        bool foundation = item.Role == "Foundation", parapet = item.Role == "Parapet";
                        double objectBottom = parapet ? roof : foundation || !options.SeparateFoundations ? ground : referenceMean;
                        double objectTop = parapet ? roof + options.ParapetHeightMetres : foundation ? referenceMean : roof;
                        pending.Add(new(item.Geometry, "Buildings", name, new(item.Role)
                        {
                            Zone = zone, FeatureId = building.Id, HeightSource = decision.Source, HeightMetres = decision.Height,
                            GroundMetres = objectBottom, FoundationBottomMetres = ground, ReferenceMeanElevationMetres = referenceMean,
                            RoofElevationMetres = roof, TopMetres = objectTop,
                        }, item.ExpectedSolid));
                    }
                    built.Clear();
                    if (!BuildingRules.HasKnownPosition(building)) result.UnclassifiedBuildings++;
                    if (near is null) result.UnzonedBuildings++; else if (isNear) result.NearBuildings++; else result.FarBuildings++;
                    if (decision.Source == "source_height") result.KnownBuildings++;
                    else if (decision.Source == "floor_estimate") result.FloorEstimatedBuildings++; else result.DefaultEstimatedBuildings++;

                    void Create(double bottom, double top, bool foundation)
                    {
                        if (isNear || options.BuildingsAsNurbs)
                            built.AddRange(BuildingGeometry.PrepareEditable(footprint.Profiles, bottom, top - bottom, scale, tolerance)
                                .Select(item => ((GeometryBase)item.Geometry, foundation ? "Foundation" : "Building", (SolidExpectation?)item.Expectation)));
                        else built.Add((BuildingGeometry.CreateMesh(footprint, bottom, top - bottom, scale), foundation ? "Foundation" : "Building", null));
                    }
                }
                catch
                {
                    foreach (var item in built) item.Geometry.Dispose();
                    throw;
                }
            }
            static string? Leaf(string role) => role switch
            {
                "Land" => "Terrain", "Road" => "Roads", "RoadSide" => "RoadSides",
                "Base" => "Base", "Foundation" => "Foundations", "Parapet" => "Parapets", "Connection" => "Connections",
                _ => null
            };
            void RejectBuilding(string id, string reason)
            {
                result.InvalidBuildings++; result.InvalidBuildingIds.Add(id);
                result.Warnings.Add("건물 " + id + "의 유효하지 않은 모델 윤곽 제외: " + reason + " 원본 XY는 유지합니다.");
            }

        }
        finally
        {
            var retained = transferred ? pending.Select(item => item.Geometry).ToHashSet() : new HashSet<GeometryBase>();
            foreach (var geometry in pending.Select(item => item.Geometry).Concat(ownedSurfaces).Distinct())
                if (!retained.Contains(geometry)) geometry.Dispose();
        }
    }

}
