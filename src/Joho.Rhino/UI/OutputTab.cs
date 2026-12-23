using Eto.Drawing;
using Eto.Forms;
using Joho.Mcp;

namespace Joho.UI;

/// <summary>출력 탭: 선두께 프리셋, 내보내기, MCP 서버.</summary>
internal sealed class OutputTab : Panel
{
    private readonly uint docSerial;
    private readonly CheckBox mcpToggle = new() { Text = "MCP 서버 켜기 (이 컴퓨터 안에서만)" };
    private readonly Label mcpStatus = new() { Wrap = WrapMode.Word };
    private readonly StackLayout body = new() { Spacing = 8, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private bool filling;

    public OutputTab(uint documentSerialNumber)
    {
        docSerial = documentSerialNumber;
        mcpToggle.CheckedChanged += (_, _) =>
        {
            if (filling) return;
            if (mcpToggle.Checked == true) McpHost.Start();
            else McpHost.Stop();
        };
        McpHost.StateChanged += OnMcpState;
        body.Items.Add(new Label { Text = "AI 연결", Font = SystemFonts.Bold() });
        body.Items.Add(mcpToggle);
        body.Items.Add(mcpStatus);
        Content = new Scrollable { Border = BorderType.None, Padding = 8, Content = body };
        ShowMcpState();
    }

    /// <summary>다른 구역(프리셋, 내보내기)을 위에 끼워 넣는다.</summary>
    public void InsertSection(Control control) => body.Items.Insert(0, control);

    private void OnMcpState() => Application.Instance.AsyncInvoke(ShowMcpState);

    private void ShowMcpState()
    {
        filling = true;
        mcpToggle.Checked = McpHost.IsRunning;
        mcpStatus.Text = McpHost.IsRunning
            ? $"주소: {McpHost.Url}\n도구 {McpHost.Registry.Names.Count}개"
            : McpHost.LastError ?? "꺼져 있습니다.";
        filling = false;
    }

    protected override void OnUnLoad(EventArgs e)
    {
        base.OnUnLoad(e);
    }
}
