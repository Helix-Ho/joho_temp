using Rhino.DocObjects;

namespace Joho.Platform;

/// <summary>
/// 표준 글꼴(NanumSquare)은 컴퓨터마다 깔려 있지 않을 수 있다. 파일(3dm·DWG)에는 언제나 표준 글꼴 이름을 쓰고,
/// 글꼴이 없는 컴퓨터에서는 Rhino가 다른 글꼴로 대신 보여 준다. 여기서는 그 사실을 알리기만 한다.
/// </summary>
public static class Fonts
{
    /// <summary>글꼴이 이 컴퓨터에 없을 때 사용자에게 보일 말. 있으면 null.</summary>
    public static string? Warning(Font? font, string name)
    {
        if (font is { IsInstalled: true }) return null;
        return $"표준 글꼴 {name}이(가) 이 컴퓨터에 없어 표제란 글자가 다른 글꼴로 보입니다. 파일에는 표준 글꼴로 저장됩니다.";
    }
}
