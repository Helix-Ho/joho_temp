#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Joho.Sun {
    public enum MotionMode { TimeOfDay, Calendar }
    public sealed class MotionOptions {
        public MotionMode Mode=MotionMode.TimeOfDay;
        public DateTime FixedDate=DateTime.Today, StartDate=new DateTime(DateTime.Today.Year,1,1), EndDate=new DateTime(DateTime.Today.Year,12,31);
        public string StartClock="08:00", EndClock="21:00", FixedClock="12:00";
        public int StepMinutes=10, StepDays=1, FramesPerSecond=10, Width=1280, Height=720;
        public string TimeHolds="09:00, 12:00, 15:00, 18:00", DateHolds="";
        public double HoldSeconds=2;
        public string OutputFolder="";
        public string OutputName="", FooterTitle="Daylight Analysis";
        public bool SaveFrames=false, ViewportRatio=true;
        public int FooterPercent=5, ShadowResolution=8192;
        public bool UseCurrentDisplay=false, AmbientShadows=false;
        public string SurfaceColor="#FFFFFF", EdgeColor="#35414B";
        public int EdgeWidth=1;
        public int ShadowStrength=85, DarkBrightness=160;
        public MotionOptions Clone() { return (MotionOptions)MemberwiseClone(); }
    }
    public sealed class MotionFrame {
        public DateTime When {get;private set;} public bool IsHold {get;private set;} public int PlaybackFrames {get;private set;}
        internal MotionFrame(DateTime when,bool hold,int frames){When=when;IsHold=hold;PlaybackFrames=frames;}
    }
    public sealed class MotionPlan {
        public MotionOptions Options;
        public DateTime Start, End;
        readonly List<MotionFrame> frames=new List<MotionFrame>(),holds=new List<MotionFrame>();
        public IReadOnlyList<MotionFrame> Frames {get;private set;}
        public IReadOnlyList<MotionFrame> HoldFrames {get;private set;}
        public MotionPlan(){Frames=frames.AsReadOnly();HoldFrames=holds.AsReadOnly();}
        internal void Add(MotionFrame frame){frames.Add(frame);if(frame.IsHold)holds.Add(frame);TotalPlaybackFrames+=frame.PlaybackFrames;}
        public int IgnoredHolds;
        public long TotalPlaybackFrames {get;private set;}
        public int HoldCount { get { return holds.Count; } }
        public double DurationSeconds { get { return TotalPlaybackFrames/(double)Options.FramesPerSecond; } }
        public double Fraction(DateTime when) { return End==Start?0:Math.Max(0,Math.Min(1,(when-Start).TotalSeconds/(End-Start).TotalSeconds)); }
    }
    public static class Timeline {
        public static int ParseClock(string input) {
            var s=(input??"").Trim(); if(Regex.IsMatch(s,@"^\d{1,2}$"))s+=":00";
            if(!Regex.IsMatch(s,@"^\d{1,2}:\d{2}$"))throw new ArgumentException("시각은 HH:mm 형식으로 입력하세요. 예: 08:00");
            var p=s.Split(':');int h=int.Parse(p[0]),m=int.Parse(p[1]);
            if(h>23||m>59)throw new ArgumentException("시각 범위는 00:00–23:59입니다.");
            return h*60+m;
        }
        public static MotionPlan Build(MotionOptions o) {
            if(o==null)throw new ArgumentNullException("o");
            if(o.Mode!=MotionMode.TimeOfDay&&o.Mode!=MotionMode.Calendar)throw new ArgumentException("변화 방식을 확인하세요.");
            if(o.FramesPerSecond<1||o.FramesPerSecond>60)throw new ArgumentException("초당 장수는 1–60으로 설정하세요.");
            if(o.HoldSeconds<0||o.HoldSeconds>600||double.IsNaN(o.HoldSeconds))throw new ArgumentException("추가 정지 시간은 0–600초로 설정하세요.");
            if(o.StepMinutes<1||o.StepDays<1)throw new ArgumentException("촬영 간격은 1 이상이어야 합니다.");
            if(o.ShadowStrength<0||o.ShadowStrength>100||o.DarkBrightness<0||o.DarkBrightness>255)throw new ArgumentException("그림자 농도 또는 어두운 면 밝기를 확인하세요.");
            if(o.EdgeWidth<0||o.EdgeWidth>10)throw new ArgumentException("외곽선 두께는 0–10 px입니다.");
            if(o.FooterPercent<0||o.FooterPercent>50)throw new ArgumentException("하단 정보 높이는 0–50%입니다.");
            if(o.Width<320||o.Width>4096||o.Width%2!=0)throw new ArgumentException("영상 가로 크기는 320–4096 px 사이의 짝수로 설정하세요.");
            if(!o.ViewportRatio&&(o.Height<2||o.Height>4096||o.Height%2!=0))throw new ArgumentException("영상 세로 크기는 2–4096 px 사이의 짝수로 설정하세요.");
            if(!new[]{1024,2048,4096,8192,16384}.Contains(o.ShadowResolution))throw new ArgumentException("그림자 해상도를 확인하세요.");
            if(!Regex.IsMatch(o.SurfaceColor??"",@"^#[0-9a-fA-F]{6}$")||!Regex.IsMatch(o.EdgeColor??"",@"^#[0-9a-fA-F]{6}$"))throw new ArgumentException("면 색과 외곽선 색을 확인하세요.");
            o=o.Clone();o.FixedDate=DateTime.SpecifyKind(o.FixedDate.Date,DateTimeKind.Unspecified);o.StartDate=DateTime.SpecifyKind(o.StartDate.Date,DateTimeKind.Unspecified);o.EndDate=DateTime.SpecifyKind(o.EndDate.Date,DateTimeKind.Unspecified);
            var plan=new MotionPlan {Options=o};
            if(o.Mode==MotionMode.TimeOfDay) {
                plan.Start=o.FixedDate.Date.AddMinutes(ParseClock(o.StartClock));
                plan.End=o.FixedDate.Date.AddMinutes(ParseClock(o.EndClock));
                if(plan.End<plan.Start)plan.End=plan.End.AddDays(1);
            } else {
                int clock=ParseClock(o.FixedClock);
                plan.Start=o.StartDate.Date.AddMinutes(clock);plan.End=o.EndDate.Date.AddMinutes(clock);
                if(plan.End<plan.Start)throw new ArgumentException("종료 날짜는 시작 날짜보다 빠를 수 없습니다.");
            }
            var stamps=new SortedSet<DateTime>();var holds=new HashSet<DateTime>();
            TimeSpan step=o.Mode==MotionMode.TimeOfDay?TimeSpan.FromMinutes(o.StepMinutes):TimeSpan.FromDays(o.StepDays);
            for(var t=plan.Start;t<=plan.End;t=t.Add(step)) {
                stamps.Add(t);if(stamps.Count>20000)throw new ArgumentException("20,000장을 초과합니다. 촬영 간격을 늘려 주세요.");
                if(plan.End-t<step)break;
            }
            stamps.Add(plan.End);
            string raw=o.Mode==MotionMode.TimeOfDay?o.TimeHolds:o.DateHolds;
            foreach(string token in Regex.Split(raw??"",@"[,;\s]+").Where(x=>x.Length>0).Distinct()) {
                bool added=false;
                if(o.Mode==MotionMode.TimeOfDay) {
                    int clock=ParseClock(token);
                    for(DateTime date=plan.Start.Date;;date=date.AddDays(1)) {
                        DateTime t=date.AddMinutes(clock);if(t>=plan.Start&&t<=plan.End){holds.Add(t);added=true;}
                        if(date>=plan.End.Date)break;
                    }
                } else {
                    DateTime value;
                    if(DateTime.TryParseExact(token,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out value)) {
                        var t=value.Date.Add(plan.Start.TimeOfDay);if(t>=plan.Start&&t<=plan.End){holds.Add(t);added=true;}
                    } else {
                        var p=token.Split('-');int month,day;
                        if(p.Length!=2||!int.TryParse(p[0],out month)||!int.TryParse(p[1],out day)||month<1||month>12||day<1||day>DateTime.DaysInMonth(2000,month))throw new ArgumentException("멈출 날짜는 MM-dd 또는 yyyy-MM-dd 형식입니다.");
                        for(int y=plan.Start.Year;y<=plan.End.Year;y++)if(day<=DateTime.DaysInMonth(y,month)) {
                            var t=new DateTime(y,month,day).Add(plan.Start.TimeOfDay);if(t>=plan.Start&&t<=plan.End){holds.Add(t);added=true;}
                        }
                    }
                }
                if(!added)plan.IgnoredHolds++;
            }
            stamps.UnionWith(holds);
            if(stamps.Count>20000)throw new ArgumentException("최대 촬영 장수는 20,000장입니다.");
            int extra=(int)Math.Round(o.HoldSeconds*o.FramesPerSecond,MidpointRounding.AwayFromZero);
            foreach(var t in stamps){bool hold=holds.Contains(t);plan.Add(new MotionFrame(t,hold,1+(hold?extra:0)));}
            return plan;
        }
        public static string Duration(double seconds) {
            int minutes=(int)(seconds/60);double remaining=seconds-minutes*60;
            return minutes>0?string.Format(CultureInfo.InvariantCulture,"{0}분 {1:0.00}초",minutes,remaining):seconds.ToString("0.00",CultureInfo.InvariantCulture)+"초";
        }
    }
    // Meeus season polynomials + periodic correction; dates, not ephemeris output.
    // TT converted to UTC using the Espenak/Meeus delta-T approximation.
    public static class Seasons {
        static readonly double[,] Coeff={{2451623.80984,365242.37404,.05169,-.00411,-.00057},{2451716.56767,365241.62603,.00325,.00888,-.00030},{2451810.21715,365242.01767,-.11575,.00337,.00078},{2451900.05952,365242.74049,-.06223,-.00823,.00032}};
        static readonly double[,] Terms={{485,324.96,1934.136},{203,337.23,32964.467},{199,342.08,20.186},{182,27.85,445267.112},{156,73.14,45036.886},{136,171.52,22518.443},{77,222.54,65928.934},{74,296.72,3034.906},{70,243.58,9037.513},{58,119.81,33718.147},{52,297.17,150.678},{50,21.02,2281.226},{45,247.54,29929.562},{44,325.15,31555.956},{29,60.93,4443.417},{18,155.12,67555.328},{17,288.79,4562.452},{16,198.04,62894.029},{14,199.76,31436.921},{12,95.39,14577.848},{12,287.11,31931.756},{12,320.81,34777.259},{9,227.73,1222.114},{8,15.45,16859.074}};
        static double Cos(double d){return Math.Cos(d*Math.PI/180);}
        static double DeltaT(double y) {
            double t;
            if(y<1920){t=y-1900;return -2.79+1.494119*t-.0598939*t*t+.0061966*Math.Pow(t,3)-.000197*Math.Pow(t,4);}
            if(y<1941){t=y-1920;return 21.20+.84493*t-.0761*t*t+.0020936*Math.Pow(t,3);}
            if(y<1961){t=y-1950;return 29.07+.407*t-t*t/233+Math.Pow(t,3)/2547;}
            if(y<1986){t=y-1975;return 45.45+1.067*t-t*t/260-Math.Pow(t,3)/718;}
            if(y<2005){t=y-2000;return 63.86+.3345*t-.060374*t*t+.0017275*Math.Pow(t,3)+.000651814*Math.Pow(t,4)+.00002373599*Math.Pow(t,5);}
            if(y<2050){t=y-2000;return 62.92+.32217*t+.005589*t*t;}
            t=(y-1820)/100;return -20+32*t*t-.5628*(2150-y);
        }
        public static DateTime Utc(int year,int quarter) {
            if(year<1900||year>2100)throw new ArgumentException("계절 빠른 선택은 1900–2100년을 지원합니다.");
            if(quarter<0||quarter>3)throw new ArgumentException("Invalid season index.");
            double y=(year-2000)/1000.0,j=0;
            for(int i=0;i<5;i++)j+=Coeff[quarter,i]*Math.Pow(y,i);
            double t=(j-2451545)/36525.0,w=35999.373*t-2.47,s=0;
            for(int i=0;i<24;i++)s+=Terms[i,0]*Cos(Terms[i,1]+Terms[i,2]*t);
            j+=.00001*s/(1+.0334*Cos(w)+.0007*Cos(2*w));
            return new DateTime(2000,1,1,12,0,0,DateTimeKind.Utc).AddDays(j-2451545).AddSeconds(-DeltaT(year+(quarter*3+2.5)/12));
        }
        public static DateTime LocalDate(int year,int season,double utcOffset,double latitude) {
            int q=latitude<0?(season+2)%4:season;
            return DateTime.SpecifyKind(Utc(year,q).AddHours(utcOffset).Date,DateTimeKind.Unspecified);
        }
    }
}
