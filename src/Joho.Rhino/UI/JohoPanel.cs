using System.Runtime.InteropServices;
using Eto.Forms;

namespace Joho.UI;

/// <summary>JOHO 패널. 탭 셋(레이어·도면·출력)을 담는다.</summary>
[Guid("354F51C7-4B3A-490E-9D69-5B73A9C7B8A0")]
public sealed class JohoPanel : Panel
{
    public static Guid PanelId => typeof(JohoPanel).GUID;

    public JohoPanel(uint documentSerialNumber)
    {
        DocumentSerialNumber = documentSerialNumber;
        Content = new TabControl
        {
            Pages =
            {
                new TabPage { Text = "레이어", Content = Placeholder("레이어 연결") },
                new TabPage { Text = "도면", Content = Placeholder("단면과 도면") },
                new TabPage { Text = "출력", Content = Placeholder("선두께와 내보내기") },
            },
        };
    }

    public uint DocumentSerialNumber { get; }

    private static Control Placeholder(string text) =>
        new Label { Text = text + " (준비 중)", VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
}
