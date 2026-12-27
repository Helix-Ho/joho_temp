using Rhino;
using Rhino.Commands;
using Rhino.UI;

namespace Joho.Sun;

/// <summary>JohoSun: 해 패널을 연다.</summary>
public sealed class JohoSunCommand : Command
{
    public override string EnglishName => "JohoSun";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        Panels.OpenPanel(SunPanel.PanelId);
        return Result.Success;
    }
}
