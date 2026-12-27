using System.Globalization;

namespace Joho.Site;

/// <summary>만든 대지에서 사람에게 말할 수. 선만 있는 대지이면 Buildings가 null이다.</summary>
public sealed record SiteBuilt(int Objects, int? NearSolids, SiteBuiltBuildings? Buildings);

public sealed record SiteBuiltBuildings(int RoadParcels, int FloorEstimated, int DefaultEstimated, int Underground, int Unclassified,
    int Filtered, int Outside, int Invalid);

/// <summary>대지 패널의 상태 자리에 나오는 글. 원본(AHA의 TopoPanel)의 글 그대로다.</summary>
public static class SitePanelText
{
    /// <summary>연산에 들어간 입력의 요약. 연산하는 동안과 준비된 동안 입력 칸 대신 보인다.</summary>
    public static string Input(SiteRequest request)
    {
        static string Flag(bool on) => on ? "ON" : "OFF";
        static string Format(bool nurbs) => nurbs ? "NURBS" : "Mesh";
        var options = request.Options;
        var parts = new List<string>
        {
            "Topo 연산 설정",
            $"선택 필지 {request.Pnus.Count}개 · " + string.Join(", ", request.Pnus),
            $"범위 {request.WidthMetres} × {request.DepthMetres} m",
            $"지형 표본 레벨 {request.TerrainLevel}",
            $"지형 {Format(options.TerrainAsNurbs)} · 건물 {Format(options.BuildingsAsNurbs)}",
            options.UseNearRegion ? $"Near {options.NearRatio}R · 깊이 {options.NearDepthMetres} m" : "Near OFF",
            options.EffectiveContour ? $"Contour {options.ContourIntervalMetres} m" : "Contour OFF",
            $"건물과 기초 분리 {Flag(options.SeparateFoundations)}",
            options.EffectiveParapets
                ? $"파라펫 ON · 폭 {Millimetres(options.ParapetWidthMetres)} mm · 높이 {Millimetres(options.ParapetHeightMetres)} mm" : "파라펫 OFF",
            $"도로 {Flag(options.IncludeRoads)} · 분리 {Flag(options.SeparateRoads)} · 내림 {Flag(options.LowerRoads)} ({options.RoadDropMetres} m)",
            $"기본 건물 높이 {options.UnknownHeight} m · 층당 높이 {options.FloorHeight} m · 최소 면적 {options.MinArea} m²",
        };
        return string.Join("\n", parts);
    }

    private static string Millimetres(double metres) => (metres * 1000).ToString("g", CultureInfo.CurrentCulture);

    public static string Ready(string progress, int objects, IEnumerable<string>? warnings) => WithNotices(
        (progress.Length > 0 ? progress + "\n" : "") + $"객체 {objects}개 준비. 생성 버튼을 누르면 Rhino 모델에 추가합니다.", warnings);

    public static string Completed(SiteBuilt built, IEnumerable<string>? warnings)
    {
        var message = $"생성 완료\n객체 {built.Objects}개" + (built.NearSolids is { } near ? $" / 근접 입체 {near}개" : "");
        if (built.Buildings is { } b)
            message += $" / 도로 필지 {b.RoadParcels}개 / 건물: 층수 추정 {b.FloorEstimated}, 기본 높이 {b.DefaultEstimated}, 지하 제외 {b.Underground}, " +
                $"지상·지하 미확인 {b.Unclassified}, 면적 제외 {b.Filtered}, 범위 밖 {b.Outside}, 형상 제외 {b.Invalid}.";
        return WithNotices(message, warnings);
    }

    public static string WithNotices(string message, IEnumerable<string>? warnings)
    {
        var notices = warnings?.Where(warning => !string.IsNullOrWhiteSpace(warning)).ToArray();
        return notices is { Length: > 0 }
            ? message + "\n\n안내\n" + string.Join("\n", notices.Select(warning => "· " + warning))
            : message;
    }

    public static string KeyStatus(VWorldKeyStatus state) => "VWorld KEY · " + (state switch
    {
        VWorldKeyStatus.Missing => "미등록",
        VWorldKeyStatus.Registered => "등록됨 · 미검증",
        VWorldKeyStatus.Validated => "검증 성공",
        VWorldKeyStatus.ValidationFailed => "검증 실패 · KEY/연결 확인",
        _ => "확인 중",
    });
}
