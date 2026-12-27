using Joho.Sun;
using Joho.Sun.Checks;
using Xunit;

namespace Joho.Tests;

/// <summary>해 도구에서 Rhino 없는 부분: 원본(SunMotion 0.1.1)의 시험과, JOHO에서 더한 글 읽기.</summary>
public class SunTests
{
    [Fact] public void 시간표와_절기() => Assert.True(TimelineChecks.Run() > 2700);
    [Fact] public void 출력_크기와_이름() => Assert.True(OutputSettingsChecks.Run() > 690);

    [Fact]
    public void 옵션은_저장했다_읽어도_같다()
    {
        var options = new MotionOptions
        {
            Mode = MotionMode.Calendar, FixedDate = new(2026, 12, 22), StartDate = new(2026, 3, 1), EndDate = new(2026, 9, 1), StartClock = "09:10", StepDays = 7,
            HoldSeconds = 1.5, OutputFolder = "/tmp/그림자", OutputName = "동지", FooterTitle = "", SaveFrames = true, ViewportRatio = false, Height = 1080,
            UseCurrentDisplay = true, AmbientShadows = true, SurfaceColor = "#FAFAFA", EdgeWidth = 0, ShadowResolution = 4096,
        };
        var again = SunText.Deserialize(SunText.Serialize(options))!;
        foreach (var field in typeof(MotionOptions).GetFields()) Assert.Equal(field.GetValue(options), field.GetValue(again));
        Assert.Null(SunText.Deserialize(""));
        Assert.Null(SunText.Deserialize("<MotionOptions/>"));
        // 나중에 칸이 늘어도 옛 설정을 읽는다: 없는 칸은 기본값.
        Assert.Equal(10, SunText.Deserialize("{\"EdgeWidth\": 3}")!.StepMinutes);
    }

    [Theory]
    [InlineData(90, 0)]
    [InlineData(0, 90)]
    [InlineData(180, 270)]
    [InlineData(100, 350)]
    public void 북쪽의_두_표기(double rhino, double clockwise)
    {
        Assert.Equal(clockwise, SunText.NorthClockwise(rhino), 6);
        Assert.Equal(rhino, SunText.RhinoNorth(clockwise), 6);
    }

    [Fact]
    public void 날짜는_한_가지_모양만()
    {
        Assert.Equal(new DateTime(2026, 12, 22), SunText.Date(" 2026-12-22 "));
        Assert.Throws<ArgumentException>(() => SunText.Date("12/22"));
        Assert.Throws<ArgumentException>(() => SunText.Date("2026-02-30"));
    }

    [Fact]
    public void 시간표_글은_그림마다_한_줄()
    {
        var plan = Timeline.Build(new MotionOptions { FixedDate = new(2026, 12, 22), StartClock = "09:00", EndClock = "10:00", StepMinutes = 30, TimeHolds = "09:30", HoldSeconds = 1, FramesPerSecond = 4 });
        var rows = SunText.Timetable(plan).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(new[] { "000000.png\t2026-12-22 09:00\t1", "000001.png\t2026-12-22 09:30\t5", "000002.png\t2026-12-22 10:00\t1" }, rows[1..]);
    }
}
