using System.Runtime.InteropServices;
using Rhino.PlugIns;
using Rhino.UI;

[assembly: Guid("9AB9D2AC-A494-40F5-8616-C4F02E85CE5C")]
[assembly: PlugInDescription(DescriptionType.Organization, "JOHO Architecture")]
[assembly: PlugInDescription(DescriptionType.WebSite, "www.johoarchitecture.com")]
[assembly: PlugInDescription(DescriptionType.Email, "")]
[assembly: PlugInDescription(DescriptionType.Phone, "")]
[assembly: PlugInDescription(DescriptionType.Address, "")]
[assembly: PlugInDescription(DescriptionType.Country, "")]
[assembly: PlugInDescription(DescriptionType.Fax, "")]
[assembly: PlugInDescription(DescriptionType.UpdateUrl, "")]

namespace Joho;

public sealed class JohoPlugin : PlugIn
{
    public JohoPlugin() => Instance = this;

    public static JohoPlugin? Instance { get; private set; }

    protected override LoadReturnCode OnLoad(ref string errorMessage)
    {
        Panels.RegisterPanel(this, typeof(UI.JohoPanel), JohoInfo.Name, null, PanelType.PerDoc);
        Mcp.CoreTools.Register();
        Mcp.OutputTools.Register();
        Mcp.SectionTools.Register();
        Drawing.AutoUpdater.Start();
        Drawing.PreviewConduit.Instance.Start();
        Mcp.McpHost.Restore();
        return LoadReturnCode.Success;
    }
}
