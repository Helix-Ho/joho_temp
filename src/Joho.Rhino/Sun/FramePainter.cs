#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using D=System.Drawing;

namespace Joho.Sun {
    public static class FramePainter {
        // 맑은 고딕은 Windows의 글꼴이다. Mac에서는 운영체제의 한글 글꼴을 쓴다.
        static readonly string MainName=OperatingSystem.IsMacOS()?"Apple SD Gothic Neo":"Malgun Gothic",LightName=OperatingSystem.IsMacOS()?"Apple SD Gothic Neo Light":"Malgun Gothic Semilight";
        static readonly D.Color Bg=D.Color.FromArgb(16,24,32),Ink=D.Color.FromArgb(238,243,247),Muted=D.Color.FromArgb(157,177,192),Accent=D.Color.FromArgb(103,205,239),Pause=D.Color.FromArgb(255,193,102);
        static void Text(D.Graphics g,string value,D.RectangleF area,float size,D.Color color,D.StringAlignment align,bool bold=false){
            using(var f=new D.Font(MainName,size,D.FontStyle.Regular,D.GraphicsUnit.Pixel))
            using(var brush=new D.SolidBrush(color))using(var format=(D.StringFormat)D.StringFormat.GenericTypographic.Clone()) {
                format.Alignment=align;format.LineAlignment=D.StringAlignment.Near;format.Trimming=D.StringTrimming.EllipsisCharacter;format.FormatFlags|=D.StringFormatFlags.NoWrap;
                if(bold){
                    // A small outline around regular glyphs gives a lighter semibold
                    // title than the heavy font face, at exactly the coordinate size.
                    using(var path=new D.Drawing2D.GraphicsPath())using(var pen=new D.Pen(color,Math.Max(.12f,size*.022f))){
                        path.AddString(value??"",f.FontFamily,(int)D.FontStyle.Regular,size,area,format);
                        var smooth=g.SmoothingMode;g.SmoothingMode=D.Drawing2D.SmoothingMode.AntiAlias;g.FillPath(brush,path);g.DrawPath(pen,path);g.SmoothingMode=smooth;
                    }
                }else g.DrawString(value??"",f,brush,area,format);
            }
        }
        static D.FontFamily LightFamily(){try{return new D.FontFamily(LightName);}catch{return new D.FontFamily(MainName);}}
        static void Primary(D.Graphics g,string first,string second,bool stacked,D.RectangleF area,D.Color color){
            var paths=new List<D.Drawing2D.GraphicsPath>();var bounds=new List<D.RectangleF>();
            try{using(var main=new D.FontFamily(MainName))using(var light=LightFamily()){
                string[] values={first,second};D.FontFamily[] families={main,light};
                for(int i=0;i<2;i++){var path=new D.Drawing2D.GraphicsPath();paths.Add(path);path.AddString(values[i],families[i],(int)D.FontStyle.Regular,i==0?100:90,D.PointF.Empty,D.StringFormat.GenericTypographic);bounds.Add(path.GetBounds());}
                float gap=stacked?18:52;
                float width=stacked?Math.Max(bounds[0].Width,bounds[1].Width):bounds[0].Width+bounds[1].Width+gap;
                float height=stacked?bounds[0].Height+bounds[1].Height+gap:Math.Max(bounds[0].Height,bounds[1].Height);
                // Fit around the left/vertical-center anchor using equal-size reference
                // bounds so the smaller fixed item does not enlarge the varying item.
                float fitWidth=stacked?Math.Max(bounds[0].Width,bounds[1].Width/.9f):bounds[0].Width+bounds[1].Width/.9f+40;
                float fitHeight=stacked?bounds[0].Height+bounds[1].Height/.9f+12:Math.Max(bounds[0].Height,bounds[1].Height/.9f);
                float scale=.90f*Math.Min(area.Width/Math.Max(1,Math.Max(width,fitWidth)),area.Height/Math.Max(1,Math.Max(height,fitHeight)));
                float x=area.X,y=area.Y+(area.Height-height*scale)*.5f;
                var smooth=g.SmoothingMode;g.SmoothingMode=D.Drawing2D.SmoothingMode.AntiAlias;
                using(var brush=new D.SolidBrush(color))for(int i=0;i<2;i++){
                    var b=bounds[i];float top=stacked?y:y+(height-b.Height)*scale;
                    using(var transform=new D.Drawing2D.Matrix(scale,0,0,scale,x-b.X*scale,top-b.Y*scale)){paths[i].Transform(transform);g.FillPath(brush,paths[i]);}
                    if(stacked)y+=(b.Height+gap)*scale;else x+=(b.Width+gap)*scale;
                }
                g.SmoothingMode=smooth;
            }}finally{foreach(var path in paths)path.Dispose();}
        }
        static void Rect(D.Graphics g,D.Color c,float x,float y,float w,float h){using(var b=new D.SolidBrush(c))g.FillRectangle(b,x,y,w,h);}
        public static string FormatCoordinates(double latitude,double longitude) {
            return string.Format(CultureInfo.InvariantCulture,"{0:0.0000}° {1} · {2:0.0000}° {3}",Math.Abs(latitude),latitude<0?"S":"N",Math.Abs(longitude),longitude<0?"W":"E");
        }
        public static D.Bitmap Footer(int w,int h,MotionPlan plan,MotionFrame frame,double latitude,double longitude) {
            var bmp=new D.Bitmap(w,h);using(var g=D.Graphics.FromImage(bmp)) {
                g.Clear(Bg);g.TextRenderingHint=D.Text.TextRenderingHint.AntiAliasGridFit;
                bool hasTitle=!string.IsNullOrWhiteSpace(plan.Options.FooterTitle);
                var layout=new FooterLayout(w,h,hasTitle);float scale=layout.Scale;
                Text(g,plan.Options.FooterTitle,new D.RectangleF(layout.TextX,layout.HeaderY,layout.TitleWidth,h*.36f),layout.HeaderSize,Ink,D.StringAlignment.Near,true);
                string coordinates=FormatCoordinates(latitude,longitude);
                Text(g,coordinates,new D.RectangleF(layout.CoordinateX,layout.HeaderY,layout.CoordinateWidth,h*.36f),layout.HeaderSize,Muted,D.StringAlignment.Far);
                string date=frame.When.ToString("yyyy.MM.dd",CultureInfo.InvariantCulture),time=frame.When.ToString("HH:mm",CultureInfo.InvariantCulture);
                bool timeChanges=plan.Options.Mode==MotionMode.TimeOfDay;
                Primary(g,timeChanges?time:date,timeChanges?date:time,!hasTitle,new D.RectangleF(layout.TextX,layout.TextY,layout.TextWidth,layout.TextHeight),frame.IsHold?Pause:Ink);
                float x0=layout.BarX,x1=x0+layout.BarWidth,y=layout.BarY;
                Rect(g,D.Color.FromArgb(65,81,93),x0,y,x1-x0,Math.Max(1,2*scale));
                float x=x0+(x1-x0)*(float)plan.Fraction(frame.When);Rect(g,Accent,x0,y,Math.Max(scale,x-x0),Math.Max(1,2*scale));
                foreach(var item in plan.HoldFrames) {
                    float px=x0+(x1-x0)*(float)plan.Fraction(item.When);Rect(g,Pause,px-scale,y-2*scale,2*scale,6*scale);
                }
                Rect(g,frame.IsHold?Pause:Accent,x-2*scale,y-3*scale,4*scale,8*scale);
                string format=plan.Options.Mode==MotionMode.TimeOfDay?"HH:mm":(plan.Start.Year==plan.End.Year?"MM.dd":"yy.MM.dd");
                float half=layout.BarWidth/2,labelHeight=h-layout.LabelY;
                Text(g,plan.Start.ToString(format,CultureInfo.InvariantCulture),new D.RectangleF(x0,layout.LabelY,half,labelHeight),layout.LabelSize,Muted,D.StringAlignment.Near);
                Text(g,plan.End.ToString(format,CultureInfo.InvariantCulture),new D.RectangleF(x0+half,layout.LabelY,half,labelHeight),layout.LabelSize,Muted,D.StringAlignment.Far);
            }return bmp;
        }
        // The capture belongs to the caller; add the footer without copying the full frame.
        public static void Paint(D.Bitmap capture,MotionPlan plan,MotionFrame frame,double latitude,double longitude) {
            int w=capture.Width,h=capture.Height,footer=OutputSize.Footer(h,plan.Options.FooterPercent);
            if(footer==0)return;
            using(var g=D.Graphics.FromImage(capture))using(var strip=Footer(w,footer,plan,frame,latitude,longitude)) {
                g.DrawImageUnscaled(strip,0,h-footer);
            }
        }
    }
}
