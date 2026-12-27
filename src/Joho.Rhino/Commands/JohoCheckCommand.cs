using Joho.Services;
using Rhino;
using Rhino.Commands;

namespace Joho.Commands;

/// <summary>JohoCheck: 내보내기 전에 볼 만한 사실을 명령줄에 적는다. 출력 탭의 '검사' 단추, MCP의 joho_drawing_check와 같다.</summary>
public sealed class JohoCheckCommand : Command
{
    public override string EnglishName => "JohoCheck";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        foreach (var line in CheckService.Run(doc).Text().Split('\n')) RhinoApp.WriteLine(line);
        return Result.Success;
    }
}
