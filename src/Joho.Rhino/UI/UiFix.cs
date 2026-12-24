using Eto.Forms;

namespace Joho.UI;

internal static class UiFix
{
    /// <summary>
    /// 이 Rhino(Mac)의 Eto는 정렬을 정하지 않은 Label을 오른쪽에 붙여 그린다. 패널 안의 Label을 모두 왼쪽으로 맞춘다.
    /// 일부러 다른 정렬을 쓰려면 Tag에 "align"을 적어 둔다.
    /// </summary>
    public static void LeftAlignLabels(Control root)
    {
        if (root is Label own && own.Tag as string != "align") own.TextAlignment = TextAlignment.Left;
        if (root is not Container container) return;
        foreach (var label in container.Children.OfType<Label>())
            if (label.Tag as string != "align") label.TextAlignment = TextAlignment.Left;
    }
}
