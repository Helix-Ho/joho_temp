namespace Joho.Site;

/// <summary>
/// 만든 개체 하나가 모델에서 무엇인가. 레이어를 나누고 개수를 세고 시험하는 데만 쓰는 메모리의 값이고, 문서에는 적지 않는다
/// (JOHO는 모델 개체에 데이터를 쓰지 않는다. 원본은 이 자리에 AHA.* 사용자 문자열을 달았다).
/// 높이는 모두 m이고 원점의 높이는 표고 0이다.
/// </summary>
internal sealed record ModelPart(string Role)
{
    /// <summary>Near, Far, 영역을 나누지 않으면 All.</summary>
    public string Zone { get; init; } = "All";
    /// <summary>나온 원본 도형(필지, 건물)의 번호. 합친 대지는 site-1, site-2….</summary>
    public string FeatureId { get; init; } = "";
    /// <summary>원본 선: XY(Z=0) 또는 Projected(지형에 얹음).</summary>
    public string CurveSpace { get; init; } = "";
    /// <summary>건물 높이의 근거: source_height, floor_estimate, default_estimate.</summary>
    public string HeightSource { get; init; } = "";
    public double? HeightMetres { get; init; }
    public double? GroundMetres { get; init; }
    public double? FoundationBottomMetres { get; init; }
    public double? ReferenceMeanElevationMetres { get; init; }
    public double? RoofElevationMetres { get; init; }
    public double? TopMetres { get; init; }
}
