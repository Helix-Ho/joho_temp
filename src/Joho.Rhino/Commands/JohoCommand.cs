using Rhino;
using Rhino.Commands;
using Rhino.UI;

namespace Joho.Commands;

/// <summary>JOHO 패널을 연다.</summary>
public sealed class JohoCommand : Command
{
    public override string EnglishName => "Joho";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        Panels.OpenPanel(UI.JohoPanel.PanelId);
        return Result.Success;
    }
}
