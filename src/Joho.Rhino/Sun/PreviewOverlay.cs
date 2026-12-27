#nullable disable
using System;
using System.Drawing;
using Rhino;
using Rhino.Display;

namespace Joho.Sun {
    sealed class PreviewOverlay : DisplayConduit {
        readonly PreviewPlayer player;readonly RhinoDoc doc;
        DisplayBitmap bitmap,guide;Bitmap source,guideSource;
        int footerWidth,footerHeight,footerIndex;string footerTitle;
        double latitude,longitude;
        Size guideSize;RectangleF guideFrame;Color guideBackground;
        public PreviewOverlay(PreviewPlayer value,RhinoDoc document){player=value;doc=document;}
        public void Release(){Enabled=false;ClearFooter();ClearGuide();}
        void ClearFooter(){if(bitmap!=null){bitmap.Dispose();bitmap=null;}if(source!=null){source.Dispose();source=null;}}
        void ClearGuide(){if(guide!=null){guide.Dispose();guide=null;}if(guideSource!=null){guideSource.Dispose();guideSource=null;}}
        static Color Background(RhinoViewport viewport){
            using(var mode=viewport.DisplayMode) {
                var attributes=mode.DisplayAttributes;
                if(attributes.FillMode==DisplayPipelineAttributes.FrameBufferFillMode.SolidColor){Color tl,bl,tr,br;attributes.GetFill(out tl,out bl,out tr,out br);return tl;}
            }
            return Rhino.ApplicationSettings.AppearanceSettings.ViewportBackgroundColor;
        }
        protected override void DrawForeground(DrawEventArgs e) {
            if(player.Index<0||doc.Views.ActiveView==null||e.Viewport.Id!=doc.Views.ActiveView.ActiveViewport.Id)return;
            var size=e.Viewport.Size;if(size.Width<1||size.Height<1)return;var options=player.Plan.Options;
            var frame=OutputGeometry.Frame(size.Width,size.Height,options.Width,options.Height,options.ViewportRatio);
            int w=Math.Max(1,(int)Math.Round(frame.Width)),h=OutputSize.Footer((int)Math.Round(frame.Height),options.FooterPercent);
            if(h<1)ClearFooter();else{
                var sun=doc.Lights.Sun;
                double lat=sun.Latitude,lon=sun.Longitude;
                if(bitmap==null||footerWidth!=w||footerHeight!=h||footerIndex!=player.Index||footerTitle!=options.FooterTitle||latitude!=lat||longitude!=lon){
                    ClearFooter();source=FramePainter.Footer(w,h,player.Plan,player.Plan.Frames[player.Index],lat,lon);bitmap=new DisplayBitmap(source);
                    footerWidth=w;footerHeight=h;footerIndex=player.Index;footerTitle=options.FooterTitle;latitude=lat;longitude=lon;
                }
                e.Display.DrawBitmap(bitmap,(int)Math.Round(frame.Left),(int)Math.Round(frame.Bottom)-h);
            }
            if(options.ViewportRatio||(frame.X<=.5f&&frame.Y<=.5f)){ClearGuide();return;}
            Color background=Background(e.Viewport);
            if(guide==null||guideSize!=size||guideFrame!=frame||guideBackground.ToArgb()!=background.ToArgb()){
                ClearGuide();guideSource=FrameCrop.Guide(size.Width,size.Height,frame,background);guide=new DisplayBitmap(guideSource);
                guideSize=size;guideFrame=frame;guideBackground=background;
            }
            e.Display.DrawBitmap(guide,0,0);
        }
    }
}
