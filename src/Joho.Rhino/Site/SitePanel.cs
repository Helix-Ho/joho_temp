using System.Runtime.InteropServices;
using Eto.Forms;
using Joho.UI;
using Rhino.UI;

namespace Joho.Site;

/// <summary>대지 도구의 패널. 문서마다 하나씩 만들어진다.</summary>
[Guid("B0C5A7D2-6E0F-4B57-9C35-2F1D8E4A7B61")]
public sealed class SitePanel : Panel, IPanel
{
    private readonly KeySection key = new();

    public static Guid PanelId => typeof(SitePanel).GUID;

    public SitePanel(uint documentSerialNumber)
    {
        DocumentSerialNumber = documentSerialNumber;
        var body = new StackLayout { Padding = 8, Spacing = 8, HorizontalContentAlignment = HorizontalAlignment.Stretch, Items = { key } };
        var scroll = new Scrollable { Border = BorderType.None, Content = body };
        // 폭을 정해 주지 않으면 긴 글이 줄을 바꾸지 않고 패널 밖으로 나간다.
        scroll.SizeChanged += (_, _) => body.Width = Math.Max(1, scroll.ClientSize.Width);
        Content = scroll;
        UiFix.LeftAlignLabels(this);
    }

    public uint DocumentSerialNumber { get; }

    // 키는 JOHO 밖(터미널)에서도 바뀔 수 있으므로 패널이 보일 때마다 상태를 다시 읽는다.
    public void PanelShown(uint documentSerialNumber, ShowPanelReason reason) => key.Refresh();
    public void PanelHidden(uint documentSerialNumber, ShowPanelReason reason) { }
    public void PanelClosing(uint documentSerialNumber, bool onCloseDocument) { }

    // Label의 정렬은 화면에 올라올 때 다시 풀린다(UiFix).
    protected override void OnLoadComplete(EventArgs e)
    {
        base.OnLoadComplete(e);
        UiFix.LeftAlignLabels(this);
    }
}
