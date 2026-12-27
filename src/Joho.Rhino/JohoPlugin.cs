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
        Panels.RegisterPanel(this, typeof(Site.SitePanel), JohoInfo.Name + " 대지", null, PanelType.PerDoc);
        Panels.RegisterPanel(this, typeof(Sun.SunPanel), JohoInfo.Name + " 해", null, PanelType.PerDoc);
        Mcp.CoreTools.RegisterSet();
        Mcp.AnnotateTools.RegisterGuide();
        Mcp.CoreTools.Register();
        Mcp.OutputTools.Register();
        Mcp.SectionTools.Register();
        Mcp.RefTools.Register();
        Mcp.AnnotateTools.Register();
        Site.SiteTools.Register();
        Sun.SunTools.Register();
        Drawing.AutoUpdater.Start();
        Drawing.PreviewConduit.Instance.Start();
        // 플러그인이 문서보다 늦게 올라온 경우: 이미 열려 있는 문서의 단면 레이어 색을 맞춘다.
        foreach (var doc in Rhino.RhinoDoc.OpenDocuments())
            using (Drawing.DrawingWriter.Quiet()) Drawing.SectionStore.RefreshSectionLayerColor(doc);
        Mcp.McpHost.Restore();
        return LoadReturnCode.Success;
    }
}
