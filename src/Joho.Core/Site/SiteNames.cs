using System.Text.RegularExpressions;

namespace Joho.Site;

/// <summary>
/// 대지 모델의 레이어와 개체에 붙는 이름. 엔진은 원본(AHA)의 레이어 길을 그대로 쓰고, 문서에 적을 때 여기서 한글로 바꾼다.
/// 대응표는 docs/SITE.md.
/// </summary>
public static class SiteNames
{
    /// <summary>원본의 레이어 이름 하나에 한글 이름 하나.</summary>
    public static readonly IReadOnlyDictionary<string, string> Layers = new Dictionary<string, string>
    {
        ["TargetBoundary"] = "대지경계선",
        ["Site"] = "대지",
        ["Near"] = "가까운 영역",
        ["Far"] = "먼 영역",
        ["Surfaces"] = "지면",
        ["Terrain"] = "지형",
        ["Roads"] = "도로",
        ["RoadSides"] = "도로 옆면",
        ["Base"] = "기단",
        ["Connections"] = "외벽",
        ["Buildings"] = "주변 건물",
        ["SourceHeight"] = "높이 자료",
        ["FloorEstimate"] = "층수로 추정",
        ["DefaultEstimate"] = "기본 높이",
        ["Foundations"] = "기초",
        ["Parapets"] = "파라펫",
        ["XY"] = "XY 원본",
        ["ParcelBoundary"] = "필지선",
        ["RoadBoundary"] = "도로 필지선",
        ["BuildingFootprints"] = "건물 윤곽",
    };

    /// <summary>등고선 판을 켜면 가까운 영역의 지면은 판이다. 이 자리만 이름이 다르다.</summary>
    public const string ContourPlates = "등고선 판";

    /// <summary>레이어 길("Near::Surfaces")의 마지막 칸의 이름.</summary>
    public static string Layer(string path, bool contour)
    {
        if (contour && path == "Near::Surfaces") return ContourPlates;
        var last = path[(path.LastIndexOf(':') + 1)..];
        return Layers.TryGetValue(last, out var name) ? name : last;
    }

    /// <summary>뿌리 레이어: "대지 31", 여러 필지면 "대지 31 외 2필지". 같은 이름이 있을 때의 번호는 문서에 적을 때 붙인다.</summary>
    public static string Root(IReadOnlyList<GeoFeature> parcels) =>
        ("대지 " + LotNumber(parcels[0])).TrimEnd() + (parcels.Count > 1 ? $" 외 {parcels.Count - 1}필지" : "");

    /// <summary>지번에서 지목 글자를 뺀 것. 지도의 지번 표기가 없으면 주소의 끝, 그것도 없으면 PNU.</summary>
    private static string LotNumber(GeoFeature parcel)
    {
        var label = parcel.ParcelLabel.Trim();
        if (ParcelLandCategory.ParseLabel(label) is not null) label = label[..^1].TrimEnd();
        if (label.Length == 0) label = parcel.Address.Trim().Split(' ')[^1];
        if (label.Length == 0) label = parcel.Pnu;
        return Regex.Replace(label.Replace("::", " "), @"\s+", " ");
    }

    /// <summary>필지 개체의 이름: 지도의 지번 표기 그대로("31대"). 합친 대지는 이어 적는다.</summary>
    public static string Parcels(IEnumerable<GeoFeature> parcels) =>
        string.Join(", ", parcels.Select(p => p.ParcelLabel.Trim()).Where(label => label.Length > 0));

    /// <summary>건물 개체의 이름: 건물 이름과 동 이름, 없으면 도로명주소. 둘 다 없으면 비운다(짐작하지 않는다).</summary>
    public static string Building(GeoFeature building)
    {
        if (building.BuildingDetails is not { } details) return "";
        var name = string.Join(" ", new[] { details.Name, details.PartName }.Select(s => s.Trim()).Where(s => s.Length > 0));
        return name.Length > 0 ? name : details.RoadAddress;
    }
}
