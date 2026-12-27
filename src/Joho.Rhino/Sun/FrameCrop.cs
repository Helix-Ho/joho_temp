#nullable disable
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
namespace Joho.Sun {
    using Pen=System.Drawing.Pen;
    public static class FrameCrop {
        public static Bitmap Resize(Bitmap source,int width,int height,bool viewportRatio) {
            var crop=OutputGeometry.Frame(source.Width,source.Height,width,height,viewportRatio);
            var result=new Bitmap(width,height);
            using(var g=Graphics.FromImage(result)) {
                g.CompositingMode=CompositingMode.SourceCopy;g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                var target=new Rectangle(0,0,width,height);
                // Mac의 System.Drawing(Rhino가 싣고 있는 것)에는 SetWrapMode가 없다.
                if(OperatingSystem.IsWindows())DrawTiled(g,source,target,crop);else g.DrawImage(source,target,crop,GraphicsUnit.Pixel);
            }return result;
        }
        // 없는 메서드는 그것을 담은 메서드를 부를 때 오류가 난다. 그래서 따로 둔다.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void DrawTiled(Graphics g,Bitmap source,Rectangle target,RectangleF crop) {
            using(var attributes=new ImageAttributes()){attributes.SetWrapMode(WrapMode.TileFlipXY);g.DrawImage(source,target,crop.X,crop.Y,crop.Width,crop.Height,GraphicsUnit.Pixel,attributes);}
        }
        static void Mask(Graphics g,Brush hatch,Color background,RectangleF area){using(var fill=new SolidBrush(Color.FromArgb(255,background)))g.FillRectangle(fill,area);g.FillRectangle(hatch,area);}
        public static Bitmap Guide(int width,int height,RectangleF frame,Color background) {
            var bitmap=new Bitmap(width,height,PixelFormat.Format32bppArgb);
            using(var g=Graphics.FromImage(bitmap)) {
                g.Clear(Color.Transparent);
                var contrast=background.GetBrightness()>.5f?Color.Black:Color.White;
                using(var hatch=new HatchBrush(HatchStyle.ForwardDiagonal,Color.FromArgb(65,contrast),Color.FromArgb(255,background)))using(var boundary=new Pen(Color.Black,4)) {
                    if(frame.X>.5f){
                        Mask(g,hatch,background,new RectangleF(0,0,frame.Left,height));Mask(g,hatch,background,new RectangleF(frame.Right,0,width-frame.Right,height));
                        g.DrawLine(boundary,frame.Left,0,frame.Left,height);g.DrawLine(boundary,frame.Right,0,frame.Right,height);
                    }else if(frame.Y>.5f){
                        Mask(g,hatch,background,new RectangleF(0,0,width,frame.Top));Mask(g,hatch,background,new RectangleF(0,frame.Bottom,width,height-frame.Bottom));
                        g.DrawLine(boundary,0,frame.Top,width,frame.Top);g.DrawLine(boundary,0,frame.Bottom,width,frame.Bottom);
                    }
                }
            }return bitmap;
        }
    }
}
