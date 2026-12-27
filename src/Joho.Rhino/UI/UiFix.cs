using Eto.Drawing;
using Eto.Forms;

namespace Joho.UI;

internal static class UiFix
{
    // Label에 직접 준 글꼴은 화면에 올라올 때 Rhino의 기본 모양이 되돌린다. 이름 붙인 모양은 그 뒤에 입혀져 남는다.
    // 쓰는 컨테이너에 AddLabelStyles를 한 번 부르고 Label.Style에 이름을 적는다(빈칸으로 둘을 이을 수 있다).
    public const string Title = "joho-title", Strong = "joho-strong", Small = "joho-small", TopLeft = "joho-top-left";

    public static void AddLabelStyles(Container root)
    {
        root.Styles.Add<Label>(Title, label => label.Font = new Font(SystemFont.Bold, 16));
        root.Styles.Add<Label>(Strong, label => label.Font = new Font(SystemFont.Bold, 12));
        root.Styles.Add<Label>(Small, label => label.Font = new Font(SystemFont.Default, 10));
        root.Styles.Add<Label>(TopLeft, label => { label.TextAlignment = TextAlignment.Left; label.VerticalAlignment = VerticalAlignment.Top; });
    }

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
