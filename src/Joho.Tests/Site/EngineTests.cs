using Joho.Site.Checks;
using Xunit;

namespace Joho.Tests;

/// <summary>
/// 대지 도구의 엔진에서 Rhino 없는 부분. AHA 0.1.1의 topo/checks/core를 이름공간만 바꿔 옮겼다(Engine/ 아래):
/// 묶음마다 해석적으로 알 수 있는 답과 견주고, 틀리면 무엇이 틀렸는지 예외로 말한다. 네트워크를 쓰지 않는다.
/// </summary>
public class EngineTests
{
    [Fact] public void 대지와_가까운_영역() => Assert.True(EditRegionChecks.Run() > 0);
    [Fact] public void 가까운_영역의_바깥선() => Assert.True(HullChecks.Run() > 0);
    [Fact] public void 옵션과_건물_높이() => Assert.True(BuildingChecks.Run() > 0);
    [Fact] public void 파라펫_단면() => Assert.True(ParapetProfileChecks.Run() > 0);
    [Fact] public void 건물이_놓이는_지반() => Assert.True(BuildingPlacementChecks.Run() > 0);
    [Fact] public void 건물까지_덮는_지형_범위() => Assert.True(TerrainCoverageChecks.Run() > 0);
    [Fact] public void 도로_필지에서_도로_면() => Assert.True(RoadGeometryChecks.Run() > 0);
    [Fact] public void 도로_높이_고르기() => Assert.True(RoadGradingChecks.Run() > 0);
    [Fact] public void 평면의_작은_조각_정리() => Assert.True(ModelPlanChecks.Run() > 0);
    [Fact] public void 가까운_영역_경계의_도로_조각() => Assert.True(NearRoadChecks.Run() > 0);
    [Fact] public void 평면_나누기() => Assert.True(PlanarPartitionChecks.Run() > 0);
    [Fact] public void 나눈_경계의_원본_선() => Assert.True(PlanBoundarySourcesChecks.Run() > 0);
    [Fact] public void 등고선_판() => Assert.True(ContourChecks.Run() > 0);
    [Fact] public void 등고선_판의_정밀도() => Assert.True(ContourPrecisionChecks.Run() > 0);
    [Fact] public void 등고선_단면() => Assert.True(ContourSectionChecks.Run() > 0);
    [Fact] public void 등고선_단면의_접촉() => Assert.True(ProfileContactChecks.Run() > 0);
    [Fact] public void 정확한_가까운_영역() => Assert.True(ExactNearRegionsChecks.Run() > 0);
    [Fact] public void 정확한_등고선_단면() => Assert.True(ExactContourProfileChecks.Run() > 0);
}
