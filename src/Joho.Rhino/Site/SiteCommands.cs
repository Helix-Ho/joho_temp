using Eto.Drawing;
using Eto.Forms;
using Joho.UI;
using Rhino;
using Rhino.Commands;
using Rhino.UI;
using Command = Rhino.Commands.Command;

namespace Joho.Site;

/// <summary>JohoSite: 대지 패널을 연다.</summary>
public sealed class JohoSiteCommand : Command
{
    public override string EnglishName => "JohoSite";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        Panels.OpenPanel(SitePanel.PanelId);
        return Result.Success;
    }
}

/// <summary>JohoSiteKey: VWorld 키를 넣고 지우는 대화상자. 명령줄로는 받지 않는다(명령 기록에 남는다).</summary>
public sealed class JohoSiteKeyCommand : Command
{
    public override string EnglishName => "JohoSiteKey";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        if (mode == RunMode.Scripted)
        {
            RhinoApp.WriteLine("VWorld " + VWorldKey.StatusText());
            return Result.Success;
        }
        var close = new Button { Text = "닫기" };
        using var dialog = new Dialog
        {
            Title = "JOHO VWorld 키",
            Padding = 12,
            MinimumSize = new Size(380, 0),
            Content = new KeySection(),
            PositiveButtons = { close },
            AbortButton = close,
        };
        close.Click += (_, _) => dialog.Close();
        dialog.LoadComplete += (_, _) => UiFix.LeftAlignLabels(dialog);
        dialog.ShowModal(RhinoEtoApp.MainWindowForDocument(doc));
        return Result.Success;
    }
}
