using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Joho.Sun;

/// <summary>해 도구가 글로 읽고 쓰는 것 가운데 Rhino가 필요 없는 부분: 저장하는 옵션, 날짜와 시각, 북쪽의 두 표기, info.txt의 시간표.</summary>
public static class SunText
{
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };

    public static string Serialize(MotionOptions options) => JsonSerializer.Serialize(options, Json);

    /// <summary>저장한 옵션. 읽을 수 없으면 null(기본값을 쓴다).</summary>
    public static MotionOptions? Deserialize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return JsonSerializer.Deserialize<MotionOptions>(text, Json); }
        catch (JsonException) { return null; }
    }

    /// <summary>yyyy-MM-dd. 문서 현지의 날짜다.</summary>
    public static DateTime Date(string text) =>
        DateTime.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)
            ? value
            : throw new ArgumentException($"날짜는 yyyy-MM-dd 형식입니다: '{text}'");

    /// <summary>Rhino의 해 설정은 북쪽을 모델 +X에서 시계 반대 방향으로 잰다(90 = +Y). JOHO의 MCP는 +Y에서 시계 방향으로 잰다(0 = +Y).</summary>
    public static double NorthClockwise(double rhinoNorth) => Turn(90 - rhinoNorth);

    public static double RhinoNorth(double clockwise) => Turn(90 - clockwise);

    private static double Turn(double degrees)
    {
        var value = Math.Round((degrees % 360 + 360) % 360, 6);
        return value >= 360 ? 0 : value;
    }

    /// <summary>프레임 그림마다 어느 시각이고 영상에서 몇 프레임을 차지하는가.</summary>
    public static string Timetable(MotionPlan plan)
    {
        var text = new StringBuilder("Timetable (image, local time, playback frames)\r\n");
        for (var i = 0; i < plan.Frames.Count; i++)
            text.Append(CultureInfo.InvariantCulture, $"{i:D6}.png\t{plan.Frames[i].When:yyyy-MM-dd HH:mm}\t{plan.Frames[i].PlaybackFrames}\r\n");
        return text.ToString();
    }
}
