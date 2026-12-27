#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Eto.Drawing;
using Eto.Forms;

namespace Joho.Sun {
    using Pen=Eto.Drawing.Pen;
    // A borderless, focusable hit target: only the icon is visible at rest.
    public sealed class TransportButton : Drawable {
        Image image;bool pressed,keyboard;
        public event EventHandler Click;
        public Image Image {get{return image;}set{if(ReferenceEquals(image,value))return;image=value;Invalidate();}}
        public TransportButton(){
            Width=26;Height=26;CanFocus=true;
            Paint+=(s,e)=>{if(image!=null)e.Graphics.DrawImage(image,(Width-16)/2f,(Height-16)/2f+(pressed?1:0),16,16);if(HasFocus){using(var pen=new Pen(Colors.Gray,1))e.Graphics.DrawLine(pen,8,Height-2,Width-8,Height-2);}};
            MouseDown+=(s,e)=>{if(Enabled&&(e.Buttons&MouseButtons.Primary)!=0){Focus();pressed=true;Invalidate();e.Handled=true;}};
            MouseUp+=(s,e)=>{bool fire=pressed;pressed=false;Invalidate();if(fire&&e.Location.X>=0&&e.Location.X<Width&&e.Location.Y>=0&&e.Location.Y<Height)PerformClick();};
            MouseLeave+=(s,e)=>{pressed=false;Invalidate();};
            KeyDown+=(s,e)=>{if(e.Key==Keys.Space||e.Key==Keys.Enter){if(Enabled){keyboard=true;pressed=true;Invalidate();}e.Handled=true;}};
            KeyUp+=(s,e)=>{if(e.Key==Keys.Space||e.Key==Keys.Enter){bool fire=keyboard;keyboard=false;pressed=false;Invalidate();if(fire)PerformClick();e.Handled=true;}};
            GotFocus+=(s,e)=>Invalidate();LostFocus+=(s,e)=>{keyboard=false;pressed=false;Invalidate();};EnabledChanged+=(s,e)=>{if(!Enabled){keyboard=false;pressed=false;}Invalidate();};
        }
        public void PerformClick(){if(Enabled&&Click!=null)Click(this,EventArgs.Empty);}
    }
    public sealed class TimelineTicks : Drawable {
        sealed class Mark {public int Index,Row=-1;public float Anchor,Left,Width;public string Text,Full;}
        readonly Font font=new Font(SystemFont.Default,8);readonly List<Mark> marks=new List<Mark>();
        MotionPlan plan;float rowHeight;int rows=1;
        public IEnumerable<string> Labels {get{return marks.Where(m=>m.Row>=0).Select(m=>m.Text);}}
        public TimelineTicks(){Width=640;Height=22;SizeChanged+=(s,e)=>Arrange();Paint+=(s,e)=>Draw(e.Graphics);
            MouseMove+=(s,e)=>{Mark nearest=null;float distance=25;foreach(var mark in marks){float d=Math.Abs(mark.Anchor-e.Location.X);if(d<distance){distance=d;nearest=mark;}}string tip=nearest==null?null:nearest.Full;if(ToolTip!=tip)ToolTip=tip;};
        }
        public void SetPlan(MotionPlan value){plan=value;marks.Clear();if(plan!=null){
            string format=plan.Options.Mode==MotionMode.TimeOfDay?"HH:mm":(plan.Start.Year==plan.End.Year?"MM.dd":"yyyy.MM.dd");
            for(int i=0;i<plan.Frames.Count;i++)if(i==0||i==plan.Frames.Count-1||plan.Frames[i].IsHold){var t=plan.Frames[i].When;marks.Add(new Mark{Index=i,Text=t.ToString(format,CultureInfo.InvariantCulture),Full=t.ToString("yyyy.MM.dd HH:mm",CultureInfo.InvariantCulture)});}
        }Arrange();}
        void Arrange(){
            if(Width<=0)return;rowHeight=(float)Math.Ceiling(font.MeasureString("2026.12.22").Height)+2;rows=1;
            var occupied=new[]{new List<RectangleF>(),new List<RectangleF>()};float inset=5.5f,last=Width-inset;
            foreach(var m in marks){m.Row=-1;m.Width=(float)Math.Ceiling(font.MeasureString(m.Text).Width)+1;m.Anchor=inset+(last-inset)*m.Index/Math.Max(1,plan.Frames.Count-1);m.Left=Math.Max(inset,Math.Min(last-m.Width,m.Anchor-m.Width/2));}
            // Reserve both ends before placing hold labels. Every hold keeps its
            // tick/hover date even when a very dense cluster cannot fit two rows.
            foreach(var m in EndpointsFirst()) {
                for(int row=0;row<2;row++){var r=new RectangleF(m.Left-4,0,m.Width+8,1);if(occupied[row].Any(x=>x.Right>r.Left&&x.Left<r.Right))continue;m.Row=row;occupied[row].Add(r);rows=Math.Max(rows,row+1);break;}
            }
            int height=(int)Math.Ceiling(6+rows*rowHeight);if(Height!=height)Height=height;Invalidate();
        }
        IEnumerable<Mark> EndpointsFirst(){if(marks.Count==0)yield break;yield return marks[0];if(marks.Count>1)yield return marks[marks.Count-1];for(int i=1;i<marks.Count-1;i++)yield return marks[i];}
        void Draw(Graphics g){using(var pen=new Pen(Color.FromArgb(125,125,125),1))foreach(var m in marks){g.DrawLine(pen,m.Anchor,0,m.Anchor,3);if(m.Row>=0)g.DrawText(font,SystemColors.ControlText,m.Left,5+m.Row*rowHeight,m.Text);}}
        public void Release(){font.Dispose();}
    }
}
