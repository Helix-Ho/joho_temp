namespace Joho.Site;

/// <summary>확인된 지상·지하 구분만 본다. 원본(AHA)의 면적·높이·옵션 규칙은 엔진과 함께 들어온다.</summary>
public static class BuildingRules
{
    public static bool HasKnownPosition(GeoFeature feature) =>
        feature.BuildingClassification == BuildingClassificationStatus.Verified &&
        feature.BuildingPositionCode is "0" or "1";

    public static bool IsUnderground(GeoFeature feature) =>
        HasKnownPosition(feature) && feature.BuildingPositionCode == "1";
}
