#nullable disable
using System;
using Rhino;
using Rhino.Display;
using System.Drawing;

namespace Joho.Sun {
 // Temporary display-only settings. No layers, objects or camera settings change.
 public sealed class SolarDisplayScope : IDisposable {
  readonly RhinoDoc doc;readonly RhinoView view;readonly Guid original;readonly bool skylight,ground,grid,axes,worldAxes;readonly double skylightIntensity,edgeScale;
  static Guid sharedMode;internal const string ModeName="JOHO Sun Diagram";
  Guid temporary;bool disposed,diagramActive;NeutralSun neutral;
  Rhino.Render.Skylight Sky { get {
   return doc.RenderSettings.Skylight;
  } }
  Rhino.Render.GroundPlane Ground { get {
   return doc.RenderSettings.GroundPlane;
  } }
  // edgeScale: 뷰보다 큰 그림을 바로 찍을 때 외곽선도 같은 비율로 굵게 한다(원본은 뷰의 화면을 늘려서 선도 함께 굵어졌다).
  public SolarDisplayScope(RhinoDoc document,RhinoView target,MotionOptions options,double edgeScale=1) {
   doc=document;view=target;this.edgeScale=edgeScale;using(var mode=view.ActiveViewport.DisplayMode)original=mode.Id;skylight=Sky.Enabled;skylightIntensity=Sky.ShadowIntensity;ground=Ground.Enabled;
   grid=view.ActiveViewport.ConstructionGridVisible;axes=view.ActiveViewport.ConstructionAxesVisible;worldAxes=view.ActiveViewport.WorldAxesVisible;
   try {UpdateDisplay(options);}catch{Dispose();throw;}
  }
  public bool Matches(RhinoDoc document,RhinoView target){return !disposed&&document!=null&&target!=null&&doc.RuntimeSerialNumber==document.RuntimeSerialNumber&&view.ActiveViewport.Id==target.ActiveViewport.Id;}
  public void UpdateDisplay(MotionOptions options) {
   if(disposed)throw new ObjectDisposedException("SolarDisplayScope");
   if(options.UseCurrentDisplay){
    using(var mode=DisplayModeDescription.GetDisplayMode(original)) {
     if(mode==null)throw new InvalidOperationException("원래 표시 모드를 찾을 수 없습니다.");
     if(mode.EnglishName.IndexOf("Raytraced",StringComparison.OrdinalIgnoreCase)>=0)throw new InvalidOperationException("현재 표시 모드는 실시간 뷰포트만 지원합니다. 단색 다이어그램을 선택하세요.");
    }
    RestoreDiagram();doc.Views.Redraw();return;
   }
   temporary=DiagramModeId();int edgeWidth=options.EdgeWidth>0?Math.Max(1,(int)Math.Round(options.EdgeWidth*edgeScale)):0;
    using(var mode=DisplayModeDescription.GetDisplayMode(temporary)) {
    var a=mode.DisplayAttributes;
    a.LightingScheme=DisplayPipelineAttributes.LightingSchema.SceneLighting;a.ShadingEnabled=true;a.ShadowsOn=true;a.CastShadows=true;
    a.ShadowMemoryUsage=options.ShadowResolution;a.ShadowIntensity=options.ShadowStrength;a.ShadowBiasX=2;a.ShadowSoftEdgeQuality=0;a.ShadowEdgeBlur=0;a.ShadowClippingRadius=0;
    a.AmbientLightingColor=options.AmbientShadows?Color.Black:Color.FromArgb(options.DarkBrightness,options.DarkBrightness,options.DarkBrightness);a.DisableConduits=false;a.IgnoreHighlights=true;a.UseLightColor=false;a.ShadeVertexColors=false;
    a.LinearWorkflowUsage=DisplayPipelineAttributes.LinearWorkflowUsages.Custom;a.PreProcessColors=false;a.PreProcessTextures=false;a.PreProcessGamma=1;a.PostProcessFrameBuffer=false;a.PostProcessGamma=false;
    var face=ColorTranslator.FromHtml(options.SurfaceColor);var edge=ColorTranslator.FromHtml(options.EdgeColor);
    a.UseAssignedObjectMaterial=false;a.UseCustomObjectColor=true;a.UseCustomObjectMaterial=true;a.FrontOverrideObjectColor=true;a.ObjectColor=face;a.FrontDiffuse=face;
    a.UseCustomObjectColorBackfaces=true;a.UseCustomObjectMaterialBackfaces=true;a.BackMaterialDiffuseColor=face;a.FrontMaterialShine=0;a.BackMaterialShine=0;
    a.DisableTransparency=false;
    var transparency=a.GetType().GetProperty("FrontOverrideObjectTransparency");if(transparency!=null)transparency.SetValue(a,false,null);
    transparency=a.GetType().GetProperty("BackOverrideObjectTransparency");if(transparency!=null)transparency.SetValue(a,false,null);
    a.ShowIsoCurves=false;a.ShowTangentEdges=false;a.ShowTangentSeams=false;
    var seams=a.GetType().GetProperty("ShowSeams");if(seams!=null)seams.SetValue(a,false,null);
    a.ShowSurfaceEdges=edgeWidth>0;a.ShowSurfaceEdge=edgeWidth>0;a.SurfaceEdgeColorUsage=DisplayPipelineAttributes.SurfaceEdgeColorUse.SingleColorForAll;
    a.SurfaceEdgeColor=edge;a.SurfaceEdgeThickness=edgeWidth;a.SetSurfaceEdgeThicknessUsage(DisplayPipelineAttributes.SurfaceThicknessUse.Pixels);
    a.SurfaceEdgeColorReductionPercent=0;a.SurfaceNakedEdgeColorUsage=DisplayPipelineAttributes.SurfaceNakedEdgeColorUse.SingleColorForAll;a.SurfaceNakedEdgeColor=edge;a.SurfaceNakedEdgeColorReductionPercent=0;
    a.ShowMeshEdges=false;a.ShowMeshNakedEdges=edgeWidth>0;a.MeshNakedEdgeColor=edge;a.MeshNakedEdgeThickness=edgeWidth;
    a.MeshNakedEdgeColorReduction=0;a.MeshSpecificAttributes.AllMeshWiresColor=edge;
    a.UseSingleCurveColor=true;a.CurveColor=edge;a.CurveThickness=edgeWidth;a.ShowCurves=edgeWidth>0;
    a.FillMode=DisplayPipelineAttributes.FrameBufferFillMode.SolidColor;a.SetFill(Color.FromArgb(247,248,250));a.SkylightShadowQuality=5;
    // Rhino may return false for an unchanged profile. Verify stored values,
    // rather than treating an idempotent update as a failure.
    DisplayModeDescription.UpdateDisplayMode(mode);
    using(var stored=DisplayModeDescription.GetDisplayMode(temporary)) {
     var saved=stored.DisplayAttributes;
     if(saved.SurfaceEdgeColor.ToArgb()!=edge.ToArgb()||saved.FrontDiffuse.ToArgb()!=face.ToArgb()||saved.SurfaceEdgeThickness!=edgeWidth)
      throw new InvalidOperationException("Rhino did not retain the diagram colors or thickness.");
    }
    }
    if(neutral==null){neutral=new NeutralSun(doc);neutral.Update(doc.Lights.Sun.Intensity>0?doc.Lights.Sun.Intensity:1);}
    diagramActive=true;
    Sky.Enabled=options.AmbientShadows;Sky.ShadowIntensity=options.ShadowStrength/100.0;Ground.Enabled=false;
    view.ActiveViewport.ConstructionGridVisible=false;view.ActiveViewport.ConstructionAxesVisible=false;view.ActiveViewport.WorldAxesVisible=false;
    SetViewMode(temporary);doc.Views.Redraw();
  }
  static Guid DiagramModeId() {
   if(sharedMode!=Guid.Empty)using(var existing=DisplayModeDescription.GetDisplayMode(sharedMode))
    if(existing!=null&&existing.Id==sharedMode)return sharedMode;
   using(var existing=DisplayModeDescription.FindByName(ModeName))if(existing!=null)return sharedMode=existing.Id;
   using(var basis=DisplayModeDescription.FindByName("Rendered")) {
    if(basis==null)throw new InvalidOperationException("Rendered display mode is unavailable.");
    sharedMode=DisplayModeDescription.CopyDisplayMode(basis.Id,ModeName);
   }
   if(sharedMode==Guid.Empty)throw new InvalidOperationException("Cannot create the JOHO Sun display mode.");
   return sharedMode;
  }
  // 원본은 만든 표시 모드 하나를 남겨 두고 다시 썼다. JOHO는 끝나면 지운다(문서와 Rhino를 시작 전과 같게).
  void DeleteMode(){
   if(sharedMode==Guid.Empty)return;var id=sharedMode;sharedMode=Guid.Empty;
   try{DisplayModeDescription.DeleteDisplayMode(id);}catch{}
  }
  /// <summary>지금 다이어그램을 보이고 있으면 그 표시 모드의 id. 현재 표시 모드를 쓰면 비어 있다.</summary>
  public Guid DiagramMode {get{return diagramActive?temporary:Guid.Empty;}}
  void SetViewMode(Guid id){using(var mode=DisplayModeDescription.GetDisplayMode(id)){if(mode!=null)view.ActiveViewport.DisplayMode=mode;}}
  public void UpdateSun(double intensity){if(neutral!=null)neutral.Update(intensity);}
  void RestoreDiagram(){if(neutral!=null){neutral.Dispose();neutral=null;}if(!diagramActive)return;using(var mode=view.ActiveViewport.DisplayMode)if(mode.Id==temporary)SetViewMode(original);Sky.Enabled=skylight;Sky.ShadowIntensity=skylightIntensity;Ground.Enabled=ground;view.ActiveViewport.ConstructionGridVisible=grid;view.ActiveViewport.ConstructionAxesVisible=axes;view.ActiveViewport.WorldAxesVisible=worldAxes;diagramActive=false;}
  public void Dispose(){if(disposed)return;disposed=true;try{RestoreDiagram();doc.Views.Redraw();}finally{DeleteMode();}}
 }
}
