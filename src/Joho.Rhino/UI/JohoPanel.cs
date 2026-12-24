using System.Runtime.InteropServices;
using Eto.Forms;
using Joho.Data;
using Rhino;
using Rhino.DocObjects.Tables;

namespace Joho.UI;

/// <summary>JOHO 패널. 탭(레이어·분류·CTB·도면·출력)을 담는다. 문서마다 하나씩 만들어진다.</summary>
[Guid("354F51C7-4B3A-490E-9D69-5B73A9C7B8A0")]
public sealed class JohoPanel : Panel
{
    public static Guid PanelId => typeof(JohoPanel).GUID;

    private readonly LayerTab layerTab;
    private readonly ClassTab classTab;
    private readonly CtbTab ctbTab;
    private readonly DrawingTab drawingTab;
    private readonly OutputTab outputTab;
    private JohoChange pending;
    private bool layersDirty;
    private bool subscribed;

    public JohoPanel(uint documentSerialNumber)
    {
        DocumentSerialNumber = documentSerialNumber;
        layerTab = new LayerTab(documentSerialNumber);
        classTab = new ClassTab(documentSerialNumber);
        ctbTab = new CtbTab(documentSerialNumber);
        drawingTab = new DrawingTab(documentSerialNumber);
        outputTab = new OutputTab(documentSerialNumber);
        Content = new TabControl
        {
            Pages =
            {
                new TabPage { Text = "레이어", Content = layerTab },
                new TabPage { Text = "분류", Content = classTab },
                new TabPage { Text = "CTB", Content = ctbTab },
                new TabPage { Text = "도면", Content = drawingTab },
                new TabPage { Text = "출력", Content = outputTab },
            },
        };
        UiFix.LeftAlignLabels(this);
        Subscribe();
    }

    public uint DocumentSerialNumber { get; }

    /// <summary>도면 탭에서 이 단면을 고르게 한다.</summary>
    public static void RequestSelect(RhinoDoc doc, string sectionId) => DrawingTab.RequestSelect(doc.RuntimeSerialNumber, sectionId);

    private void Subscribe()
    {
        if (subscribed) return;
        subscribed = true;
        JohoDoc.Changed += OnJohoChanged;
        RhinoDoc.LayerTableEvent += OnLayerTable;
        RhinoDoc.AddRhinoObject += OnObjectCount;
        RhinoDoc.DeleteRhinoObject += OnObjectCount;
        RhinoDoc.UndeleteRhinoObject += OnObjectCount;
        RhinoDoc.ModifyObjectAttributes += OnObjectAttributes;
        RhinoDoc.CloseDocument += OnCloseDocument;
        RhinoApp.Idle += OnIdle;
    }

    private void Unsubscribe()
    {
        if (!subscribed) return;
        subscribed = false;
        JohoDoc.Changed -= OnJohoChanged;
        RhinoDoc.LayerTableEvent -= OnLayerTable;
        RhinoDoc.AddRhinoObject -= OnObjectCount;
        RhinoDoc.DeleteRhinoObject -= OnObjectCount;
        RhinoDoc.UndeleteRhinoObject -= OnObjectCount;
        RhinoDoc.ModifyObjectAttributes -= OnObjectAttributes;
        RhinoDoc.CloseDocument -= OnCloseDocument;
        RhinoApp.Idle -= OnIdle;
    }

    private bool Mine(RhinoDoc? doc) => doc is not null && doc.RuntimeSerialNumber == DocumentSerialNumber;

    private void OnJohoChanged(RhinoDoc doc, JohoChange change)
    {
        if (Mine(doc)) pending |= change;
    }

    private void OnLayerTable(object? sender, LayerTableEventArgs e)
    {
        if (Mine(e.Document)) layersDirty = true;
    }

    private void OnObjectCount(object? sender, Rhino.DocObjects.RhinoObjectEventArgs e)
    {
        if (Mine(e.TheObject?.Document)) layersDirty = true;
    }

    private void OnObjectAttributes(object? sender, Rhino.DocObjects.RhinoModifyObjectAttributesEventArgs e)
    {
        if (Mine(e.Document) && e.OldAttributes.LayerIndex != e.NewAttributes.LayerIndex) layersDirty = true;
    }

    private void OnCloseDocument(object? sender, DocumentEventArgs e)
    {
        if (Mine(e.Document)) Unsubscribe();
    }

    // 바뀐 것은 모아 두었다가 Rhino가 한가할 때 한 번만 다시 그린다.
    private void OnIdle(object? sender, EventArgs e)
    {
        if (pending == JohoChange.None && !layersDirty) return;
        var change = pending;
        var layers = layersDirty;
        pending = JohoChange.None;
        layersDirty = false;
        if (!Loaded) return;
        try
        {
            if (layers || (change & (JohoChange.Links | JohoChange.Standard | JohoChange.Settings)) != 0) layerTab.Reload();
            if (layers || (change & (JohoChange.Links | JohoChange.Standard | JohoChange.Settings)) != 0) classTab.Reload();
            if ((change & (JohoChange.Standard | JohoChange.Settings)) != 0) ctbTab.Reload();
            if (layers || change != JohoChange.None) drawingTab.Reload(change);
            if ((change & (JohoChange.Sections | JohoChange.Drawings | JohoChange.Settings | JohoChange.Standard)) != 0) outputTab.Reload();
        }
        catch (Exception error)
        {
            RhinoApp.WriteLine("JOHO 패널 오류: " + error.Message);
        }
    }

    // Label의 정렬은 화면에 올라올 때 다시 풀린다. 올라온 뒤에 한 번 더 맞춘다.
    protected override void OnLoadComplete(EventArgs e)
    {
        base.OnLoadComplete(e);
        UiFix.LeftAlignLabels(this);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Subscribe();
        layerTab.Reload();
        classTab.Reload();
        ctbTab.Reload();
        drawingTab.Reload(JohoChange.Sections);
        outputTab.Reload();
    }
}
