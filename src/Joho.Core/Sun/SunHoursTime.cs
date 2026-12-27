using System.Globalization;

namespace Joho.Sun;

/// <summary>시간 칸 하나. 해는 가운데 시각에 한 번 본다.</summary>
public sealed record SunSlot(DateTime Middle, int Minutes);

/// <summary>
/// 일조 시간을 세는 시간 범위. 시작부터 간격대로 나눈 칸들이고, 나누어떨어지지 않으면 마지막 칸이 짧다. 그래서 칸의 합은 늘 범위의 길이다.
/// </summary>
public sealed record SunHoursTime(DateTime Start, DateTime End, int StepMinutes, IReadOnlyList<SunSlot> Slots)
{
    public const string WholeDayStart = "00:00", WholeDayEnd = "24:00";

    public double Hours => (End - Start).TotalHours;

    /// <summary>종료가 시작보다 늦지 않으면 다음 날의 그 시각이다. 종료에는 24:00도 쓴다. 잘못 준 값이면 ArgumentException.</summary>
    public static SunHoursTime Build(DateTime date, string start, string end, int stepMinutes)
    {
        if (stepMinutes is < 1 or > 1440) throw new ArgumentException("간격은 1–1440분입니다.");
        var first = Timeline.ParseClock(start);
        var last = end.Trim() == WholeDayEnd ? 1440 : Timeline.ParseClock(end);
        if (last <= first) last += 1440;
        var day = DateTime.SpecifyKind(date.Date, DateTimeKind.Unspecified);
        var slots = new List<SunSlot>();
        for (var at = first; at < last; at += stepMinutes)
        {
            var minutes = Math.Min(stepMinutes, last - at);
            slots.Add(new(day.AddMinutes(at + minutes / 2.0), minutes));
        }
        return new(day.AddMinutes(first), day.AddMinutes(last), stepMinutes, slots);
    }

    public string DateText => Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public string StartText => Start.ToString("HH:mm", CultureInfo.InvariantCulture);
    /// <summary>시작한 날의 자정이면 24:00.</summary>
    public string EndText => End == Start.Date.AddDays(1) ? WholeDayEnd : End.ToString("HH:mm", CultureInfo.InvariantCulture);
    public bool EndsNextDay => End > Start.Date.AddDays(1);
}

/// <summary>한 점이 볕을 받은 시간: 모두 더한 것과, 끊기지 않고 가장 길게 이어진 것.</summary>
public struct SunTally
{
    private int total, longest, run;

    public void Add(int minutes, bool lit)
    {
        if (!lit) { run = 0; return; }
        total += minutes;
        run += minutes;
        if (run > longest) longest = run;
    }

    public readonly double TotalHours => total / 60.0;
    public readonly double LongestHours => longest / 60.0;
}

/// <summary>넓이로 잰 값의 요약. Areas[n]은 n시간 이상 n+1시간 미만인 칸의 넓이다.</summary>
public sealed record SunFigures(double Min, double Max, double Mean, double ZeroArea, double[] Areas)
{
    /// <param name="top">나올 수 있는 가장 큰 값. 분포의 칸 수를 정한다.</param>
    public static SunFigures Of(IEnumerable<(double Hours, double Area)> cells, double top)
    {
        var areas = new double[(int)Math.Floor(top) + 1];
        double min = double.PositiveInfinity, max = 0, sum = 0, all = 0, zero = 0;
        foreach (var (hours, area) in cells)
        {
            min = Math.Min(min, hours);
            max = Math.Max(max, hours);
            sum += hours * area;
            all += area;
            if (hours == 0) zero += area;
            areas[(int)Math.Floor(hours)] += area;
        }
        return all > 0 ? new(min, max, sum / all, zero, areas) : new(0, 0, 0, 0, areas);
    }
}

/// <summary>색띠(파랑 → 노랑 → 빨강)와 범례의 눈금.</summary>
public static class SunColors
{
    private static readonly (double At, int R, int G, int B)[] Stops =
    {
        (0, 52, 88, 158), (.25, 150, 190, 226), (.5, 250, 232, 92), (.75, 240, 138, 30), (1, 214, 40, 24),
    };

    /// <summary>0에서 1까지. 벗어난 값은 끝의 색이다.</summary>
    public static (int R, int G, int B) At(double part)
    {
        var t = double.IsNaN(part) ? 0 : Math.Clamp(part, 0, 1);
        var i = 1;
        while (t > Stops[i].At) i++;
        var (a, b) = (Stops[i - 1], Stops[i]);
        var k = (t - a.At) / (b.At - a.At);
        int Mix(int x, int y) => (int)Math.Round(x + (y - x) * k);
        return (Mix(a.R, b.R), Mix(a.G, b.G), Mix(a.B, b.B));
    }

    private static readonly double[] Steps = { .1, .25, .5, 1, 2, 3, 4 };

    /// <summary>0부터 top까지의 눈금. 끝은 늘 top이고, 그 바로 앞의 눈금이 너무 가까우면 뺀다.</summary>
    public static double[] Ticks(double top)
    {
        var step = Steps.FirstOrDefault(s => top / s <= 8, Steps[^1]);
        var ticks = new List<double>();
        for (var i = 0; i * step < top - step / 2; i++) ticks.Add(i * step);
        ticks.Add(top);
        return ticks.ToArray();
    }

    public static string Number(double hours) => hours.ToString("0.##", CultureInfo.InvariantCulture);
}
