using Eto.Drawing;
using Eto.Forms;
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

/// <summary>JohoSiteKey: VWorld 키를 넣고 지우고 검증하는 창. 명령줄로는 받지 않는다(명령 기록에 남는다).</summary>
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
        SiteKeyDialog.Show(doc, new KeySection());
        return Result.Success;
    }
}

/// <summary>키 구역 하나를 담은 창. JohoSiteKey 명령과 대지 패널의 'Setting'이 함께 쓴다.</summary>
internal static class SiteKeyDialog
{
    public static void Show(RhinoDoc? doc, KeySection section)
    {
        var close = new Button { Text = "닫기" };
        using var dialog = new Dialog
        {
            Title = "JOHO Setting",
            Padding = 12,
            MinimumSize = new Size(420, 0),
            Content = section,
            PositiveButtons = { close },
            AbortButton = close,
        };
        close.Click += (_, _) => dialog.Close();
        dialog.ShowModal(doc is null ? RhinoEtoApp.MainWindow : RhinoEtoApp.MainWindowForDocument(doc));
    }
}
