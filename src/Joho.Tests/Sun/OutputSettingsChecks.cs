#nullable disable
using System;
using System.IO;
using Joho.Sun;
namespace Joho.Sun.Checks;
// SunMotion 0.1.1의 tests/OutputSettingsTests.cs. 그림(Bitmap)을 쓰는 검사는 Rhino 안의 시험(Joho.SunChecks)으로 옮겼다.
internal static class OutputSettingsChecks {
    static int count;
    static void Check(bool pass,string message){count++;if(!pass)throw new Exception(message);}
    static void Invalid(Action action){bool threw=false;try{action();}catch(ArgumentException){threw=true;}Check(threw,"Expected rejected setting");}
    public static int Run(){count=0;
        var zero=OutputSize.Calculate(1280,1920,1080,0);Check(zero.Height==720&&zero.FooterHeight==0,"0% means no footer");
        Check(OutputSize.Footer(383,0)==0,"0% stays absent even for an odd source bitmap");
        var half=OutputSize.Calculate(1280,1920,1080,50);Check(half.Height==720&&half.FooterHeight==360,"Footer stays inside the final viewport-ratio frame");
        for(int percent=0;percent<=50;percent++)foreach(int width in new[]{320,640,1280,1920}) {
            var size=OutputSize.Calculate(width,1920,1080,percent);
            Check(size.Height%2==0,"H264 even dimensions");
            Check(Math.Abs(size.FooterHeight-size.Height*percent/100.0)<=1.1,"Percent within pixel rounding");
            Check(OutputSize.Footer(size.Height,percent)==size.FooterHeight,"Painter and export sizes agree");
        }
        Check(OutputSize.Calculate(4096,16,9,0).Width==4096,"Custom large width");
        Invalid(()=>OutputSize.Calculate(1281,16,9,5));Invalid(()=>OutputSize.Calculate(4096,1,1,50));Invalid(()=>OutputSize.Calculate(4096,1,1,0));Invalid(()=>OutputSize.Calculate(1280,16,9,51));
        var custom=OutputSize.Calculate(720,1280,false,1920,1080,10);
        Check(custom.Width==720&&custom.Height==1280&&custom.FooterHeight==128,"Custom dimensions include the footer");
        Invalid(()=>OutputSize.Calculate(720,1281,false,1920,1080,10));
        foreach(var source in new[]{new[]{1920,1080},new[]{1080,1920},new[]{1375,769}})
        foreach(var target in new[]{new[]{720,1280},new[]{1280,720},new[]{640,640},new[]{4096,2160}}) {
            var r=OutputGeometry.CenterCrop(source[0],source[1],target[0],target[1]);
            Check(r.X<.001||r.Y<.001,"Never trim both axes");
            Check(Math.Abs(r.Left-(source[0]-r.Right))<.001&&Math.Abs(r.Top-(source[1]-r.Bottom))<.001,"Symmetric center crop");
            Check(Math.Abs(r.Width/r.Height-target[0]/(double)target[1])<.00001,"Crop has target aspect without stretching");
            Check(r.Left>=0&&r.Top>=0&&r.Right<=source[0]+.001&&r.Bottom<=source[1]+.001,"Crop stays inside source");
            var full=OutputGeometry.Frame(source[0],source[1],target[0],target[1],true);
            Check(full.Width==source[0]&&full.Height==source[1],"Viewport ratio keeps full source");
        }
        var date=new DateTime(2026,11,13,9,8,7);
        Check(OutputNaming.Name("",date)=="JohoSun_20261113_090807","Automatic name is preserved");
        Check(OutputNaming.Name("작업실_동지",date)=="작업실_동지","Unicode name");
        foreach(string name in new[]{"..","../escape","a\\b","a:b","a*","CON","nul.txt","LPT1","trailing."})Invalid(()=>OutputNaming.Name(name,date));
        string root=Path.Combine(Path.GetTempPath(),"JohoSunNamingTest-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try{Directory.CreateDirectory(Path.Combine(root,"study"));File.WriteAllText(Path.Combine(root,"study_1"),"test");Check(OutputNaming.AvailableFolder(root,"study")==Path.Combine(root,"study_2"),"Never overwrite prior files or folders");
            File.WriteAllText(Path.Combine(root,"study.mp4"),"existing video");Directory.CreateDirectory(Path.Combine(root,"study_1.mp4"));
            Check(OutputNaming.AvailableVideo(root,"study")==Path.Combine(root,"study_2.mp4"),"Video-only export skips both existing files and directories");
            Check(File.ReadAllText(Path.Combine(root,"study.mp4"))=="existing video","Existing video is preserved");
            Check(OutputNaming.AvailableVideo(root,"작업실")==Path.Combine(root,"작업실.mp4"),"Unicode standalone video name");
            File.Delete(Path.Combine(root,"study.mp4"));Directory.Delete(Path.Combine(root,"study_1.mp4"));}
        finally{File.Delete(Path.Combine(root,"study_1"));Directory.Delete(Path.Combine(root,"study"));Directory.Delete(root);}
        return count;
    }
}
