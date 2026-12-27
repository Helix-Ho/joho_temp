using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Joho.Sun;

/// <summary>
/// 프레임 그림들을 MP4로 만드는 도우미(별도 프로세스). Mac의 것은 tools/sun-encoder의 Swift 원본에서 플러그인을 빌드할 때 만들어 Joho.rhp 옆에 둔다.
/// 입력은 원본의 인코더와 같다: 그림 목록(경로와 프레임 수), 출력 경로, 가로, 세로, 초당 장수.
/// </summary>
public static class SunEncoder
{
    /// <summary>시험이 '도우미가 없는 컴퓨터'를 흉내 낼 때 쓴다.</summary>
    internal static string? PathForTest;

    public static string ExpectedPath => PathForTest ??
        System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(SunEncoder).Assembly.Location) ?? "", OperatingSystem.IsWindows() ? "JohoSunEncoder.exe" : "JohoSunEncoder");

    /// <summary>쓸 수 없으면 그 까닭. 쓸 수 있으면 null.</summary>
    public static string? Missing =>
        File.Exists(ExpectedPath) ? null
        : OperatingSystem.IsMacOS() ? "영상 도우미(JohoSunEncoder)가 플러그인 옆에 없습니다."
        : "이 운영체제에서는 아직 MP4를 만들지 못합니다.";

    public static ProcessStartInfo Command(string manifest, string output, int width, int height, int framesPerSecond)
    {
        var start = new ProcessStartInfo(ExpectedPath) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        foreach (var argument in new[] { manifest, output, width.ToString(CultureInfo.InvariantCulture), height.ToString(CultureInfo.InvariantCulture), framesPerSecond.ToString(CultureInfo.InvariantCulture) })
            start.ArgumentList.Add(argument);
        return start;
    }
}
