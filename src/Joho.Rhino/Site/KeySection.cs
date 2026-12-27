using Eto.Drawing;
using Eto.Forms;

namespace Joho.Site;

/// <summary>VWorld 키 구역: 가려진 입력 칸, 저장, 지우기, 상태. 대지 패널과 JohoSiteKey의 대화상자가 함께 쓴다.</summary>
internal sealed class KeySection : Panel
{
    private readonly PasswordBox input = new();
    private readonly Button save = new() { Text = "저장", Enabled = false };
    private readonly Button delete = new() { Text = "지우기" };
    private readonly Label status = new() { Wrap = WrapMode.Word };

    public KeySection()
    {
        input.Enabled = VWorldKey.Supported;
        input.TextChanged += (_, _) => save.Enabled = !string.IsNullOrWhiteSpace(input.Text);
        input.KeyDown += (_, e) =>
        {
            if (e.Key != Keys.Enter || !save.Enabled) return;
            e.Handled = true;
            Save();
        };
        save.Click += (_, _) => Save();
        delete.Click += (_, _) => Run(VWorldKey.Delete);
        Content = new StackLayout
        {
            Spacing = 8,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Items =
            {
                new Label { Text = "VWorld 키", Font = SystemFonts.Bold() },
                new Label
                {
                    Text = "vworld.kr에서 각자 받은 인증키. 이 컴퓨터의 키체인에만 저장하고 다시 보여 주지 않습니다.",
                    Wrap = WrapMode.Word, TextColor = SystemColors.DisabledText,
                },
                input,
                new StackLayout { Orientation = Orientation.Horizontal, Spacing = 6, Items = { save, delete } },
                status,
            },
        };
        Refresh();
    }

    public void Refresh()
    {
        status.Text = VWorldKey.StatusText();
        delete.Enabled = VWorldKey.Stored() == true;
    }

    private void Save() => Run(() =>
    {
        VWorldKey.Save(input.Text);
        input.Text = "";
    });

    private void Run(Action action)
    {
        try { action(); Refresh(); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            Refresh();
            status.Text = error.Message;
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        VWorldKey.Changed += OnChanged;
        Refresh();
    }

    protected override void OnUnLoad(EventArgs e)
    {
        VWorldKey.Changed -= OnChanged;
        input.Text = "";
        base.OnUnLoad(e);
    }

    private void OnChanged() => Application.Instance.AsyncInvoke(Refresh);
}
