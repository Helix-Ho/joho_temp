#nullable disable
using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace Joho.Sun {
    public sealed class OutputSize {
        public int Width,Height,FooterHeight;
        public static OutputSize Calculate(int width,int viewWidth,int viewHeight,int percent) {
            return Calculate(width,720,true,viewWidth,viewHeight,percent);
        }
        public static OutputSize Calculate(int width,int requestedHeight,bool viewportRatio,int viewWidth,int viewHeight,int percent) {
            if(width<320||width>4096||width%2!=0||viewWidth<1||viewHeight<1||percent<0||percent>50)
                throw new ArgumentException("영상 크기 또는 하단 정보 비율을 확인하세요.");
            int height=viewportRatio?Math.Max(2,(int)Math.Round(width*(double)viewHeight/viewWidth/2)*2):requestedHeight;
            if(height<2||height>4096||height%2!=0)throw new ArgumentException("영상 세로 크기는 2–4096 px 사이의 짝수로 설정하세요.");
            if((long)width*height>4096L*2304)throw new ArgumentException("최종 영상이 4K급 크기를 초과합니다. 가로 또는 세로 크기를 줄여 주세요.");
            return new OutputSize{Width=width,Height=height,FooterHeight=Footer(height,percent)};
        }
        public static int Footer(int height,int percent) {return Math.Max(0,(int)Math.Round(height*percent/100.0));}
    }
    public static class OutputGeometry {
        // Maximal centered rectangle: exactly one axis can be trimmed.
        public static System.Drawing.RectangleF CenterCrop(int sourceWidth,int sourceHeight,int targetWidth,int targetHeight) {
            if(sourceWidth<1||sourceHeight<1||targetWidth<1||targetHeight<1)throw new ArgumentException("프레임 크기를 확인하세요.");
            double ratio=targetWidth/(double)targetHeight,w=sourceWidth,h=sourceHeight;
            if(sourceWidth/(double)sourceHeight>ratio)w=sourceHeight*ratio;else h=sourceWidth/ratio;
            return new System.Drawing.RectangleF((float)((sourceWidth-w)/2),(float)((sourceHeight-h)/2),(float)w,(float)h);
        }
        public static System.Drawing.RectangleF Frame(int sourceWidth,int sourceHeight,int targetWidth,int targetHeight,bool viewportRatio) {
            return viewportRatio?new System.Drawing.RectangleF(0,0,sourceWidth,sourceHeight):CenterCrop(sourceWidth,sourceHeight,targetWidth,targetHeight);
        }
    }
    public static class OutputNaming {
        // Mac의 GetInvalidFileNameChars는 '/'뿐이다. 어느 컴퓨터로 옮겨도 열리는 이름만 받는다(원본은 Windows의 목록).
        static readonly char[] InvalidCharacters=Path.GetInvalidFileNameChars().Concat("<>:\"/\\|?*").Concat(Enumerable.Range(1,31).Select(c=>(char)c)).Distinct().ToArray();
        public static string Name(string input,DateTime now) {
            if(string.IsNullOrWhiteSpace(input))return "JohoSun_"+now.ToString("yyyyMMdd_HHmmss",CultureInfo.InvariantCulture);
            string name=input.Trim();
            if(name.Length>100||name=="."||name==".."||name.EndsWith(".")||name.IndexOfAny(InvalidCharacters)>=0||Regex.IsMatch(name,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",RegexOptions.IgnoreCase))
                throw new ArgumentException("저장 이름에 사용할 수 없는 이름이나 문자가 있습니다.");
            return name;
        }
        public static string AvailableFolder(string parent,string name) {
            string root=Path.GetFullPath(parent),path=Path.Combine(root,name);int n=1;
            while(Directory.Exists(path)||File.Exists(path))path=Path.Combine(root,name+"_"+(n++));
            return path;
        }
        public static string AvailableVideo(string parent,string name) {
            string root=Path.GetFullPath(parent),path=Path.Combine(root,name+".mp4");int n=1;
            while(File.Exists(path)||Directory.Exists(path))path=Path.Combine(root,name+"_"+(n++)+".mp4");
            return path;
        }
    }
    // One layout and renderer are shared by viewport preview and exported frames.
    public sealed class FooterLayout {
        public float Scale,TextX,TextY,BarX,BarY,BarWidth,LabelY,LabelSize;
        public float HeaderY,HeaderSize,TitleWidth,CoordinateX,CoordinateWidth,TextHeight,TextWidth;
        public FooterLayout(int width,int height,bool hasTitle=true) {
            Scale=Math.Max(.05f,Math.Min(height/64f,width/1280f));
            float margin=Math.Max(1,width*.018f);
            TextX=margin;TextY=height*(hasTitle?.60f:.12f);
            TextHeight=height*.92f-TextY;TextWidth=width*.38f-margin-width*.02f;
            HeaderY=height*.12f;HeaderSize=Math.Max(1,Math.Min(height*.19f,width*.015f));
            TitleWidth=width*.52f-margin;
            CoordinateX=width*.54f;CoordinateWidth=width-margin-CoordinateX;
            BarX=width*.38f;BarY=height*.60f;BarWidth=width-margin-BarX;
            LabelSize=Math.Max(1,Math.Min(height*.18f,width*.013f));
            LabelY=height*.73f;
        }
    }
}
