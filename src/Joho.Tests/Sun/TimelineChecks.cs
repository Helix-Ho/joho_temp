#nullable disable
using System;
using System.Linq;
using Joho.Sun;
namespace Joho.Sun.Checks;
// SunMotion 0.1.1의 tests/TimelineTests.cs. 이름공간과 부르는 법만 바꿨다.
internal static class TimelineChecks {
 static int count;
 static void Check(bool pass,string name){count++;if(!pass)throw new Exception(name);}
 static void Near(double actual,double expected,double tolerance,string name){Check(Math.Abs(actual-expected)<=tolerance,name+" actual="+actual+" expected="+expected);}
 static void Invalid(Action action,string name){bool threw=false;try{action();}catch(ArgumentException){threw=true;}Check(threw,name);}
 public static int Run(){count=0;Checks();return count;}
 static void Checks(){
  Invalid(()=>Timeline.Build(null),"null options rejected");
  Invalid(()=>Timeline.Build(new MotionOptions {Mode=(MotionMode)99}),"unknown mode rejected");
  var last=Timeline.Build(new MotionOptions {FixedDate=new DateTime(9999,12,31),StartClock="08:00",EndClock="08:00",TimeHolds="08:00"});
  Check(last.HoldCount==1&&last.HoldFrames.Count==1,"last supported day hold does not overflow");
  var origin=new MotionOptions();var isolated=Timeline.Build(origin);origin.FramesPerSecond=60;
  Check(isolated.Options.FramesPerSecond==10,"plan owns option snapshot");
  Check(isolated.HoldFrames.All(x=>x.IsHold),"cached holds contain only anchors");
  Check(isolated.TotalPlaybackFrames==isolated.Frames.Sum(x=>(long)x.PlaybackFrames),"cached totals match frames");

  foreach(var kind in new[]{DateTimeKind.Utc,DateTimeKind.Local,DateTimeKind.Unspecified}) {
   var civil=new MotionOptions{FixedDate=new DateTime(2026,3,20,0,0,0,kind),StartClock="20:00",EndClock="20:00",TimeHolds=""};
   var civilPlan=Timeline.Build(civil);
   Check(civilPlan.Frames[0].When.Hour==20&&civilPlan.Frames[0].When.Day==20,"20:00 is a civil wall time: "+kind);
   Check(civilPlan.Frames[0].When.Kind==DateTimeKind.Unspecified,"timeline strips instant kind: "+kind);
   civil.Mode=MotionMode.Calendar;civil.StartDate=civil.FixedDate;civil.EndDate=civil.FixedDate;civil.FixedClock="20:00";
   Check(Timeline.Build(civil).Frames[0].When.Kind==DateTimeKind.Unspecified,"calendar strips UTC kind: "+kind);
  }
  for(int season=0;season<4;season++)Check(Seasons.LocalDate(2026,season,9,37).Kind==DateTimeKind.Unspecified,"season buttons return civil dates");
  var o=new MotionOptions {FixedDate=new DateTime(2026,6,21)};var p=Timeline.Build(o);
  Check(p.Frames.Count==79,"inclusive 08–21 samples");Check(p.HoldCount==4,"four holds");Near(p.DurationSeconds,15.9,1e-8,"duration includes holds");
  o.StepMinutes=7;p=Timeline.Build(o);Check(p.Frames.Count==116,"off-grid holds inserted once");Check(p.Frames.Last().When.Hour==21,"end included");Near(p.DurationSeconds,19.6,1e-8,"off-grid duration");
  o.TimeHolds="09:00,9, 21:00, 07:00";p=Timeline.Build(o);Check(p.HoldCount==2,"duplicate clocks deduplicated");Check(p.IgnoredHolds==1,"outside range reported");
  o.StartClock="22:00";o.EndClock="02:00";o.StepMinutes=60;o.TimeHolds="23:00,01:00";p=Timeline.Build(o);Check(p.Frames.Count==5&&p.End.Day==22,"overnight range");Check(p.HoldCount==2,"overnight holds mapped");
  o.StartClock="08:00";o.EndClock="08:00";o.TimeHolds="";o.FramesPerSecond=24;p=Timeline.Build(o);Check(p.Frames.Count==1,"single instant");Near(p.DurationSeconds,1/24.0,1e-10,"one frame duration");
  o.Mode=MotionMode.Calendar;o.StartDate=new DateTime(2024,1,1);o.EndDate=new DateTime(2024,12,31);o.FixedClock="15:30";o.DateHolds="02-29";o.FramesPerSecond=10;p=Timeline.Build(o);Check(p.Frames.Count==366,"leap year");Check(p.HoldCount==1,"leap hold");Check(p.Frames.All(x=>x.When.Hour==15&&x.When.Minute==30),"clock fixed");
  o.StepDays=100;o.DateHolds="02-29,2024-06-21";p=Timeline.Build(o);Check(p.Frames.Count==7,"calendar anchors and final date");Check(p.HoldCount==2,"calendar holds");
  o.StartDate=new DateTime(2025,12,1);o.EndDate=new DateTime(2027,1,31);o.StepDays=40;o.DateHolds="01-01";p=Timeline.Build(o);Check(p.HoldCount==2,"annual month-day holds");
  o.StartDate=new DateTime(2025,1,1);o.EndDate=new DateTime(2025,12,31);o.DateHolds="02-29";p=Timeline.Build(o);Check(p.IgnoredHolds==1,"non-leap hold ignored");
  Invalid(()=>Timeline.ParseClock("24:00"),"24h invalid");Invalid(()=>Timeline.ParseClock("12:60"),"minute invalid");Invalid(()=>Timeline.ParseClock("garbage"),"clock invalid");
  o.DateHolds="2025-02-30";Invalid(()=>Timeline.Build(o),"invalid calendar date");o.DateHolds="";o.EndDate=new DateTime(2024,1,1);Invalid(()=>Timeline.Build(o),"reversed date range");
  o.EndDate=o.StartDate;o.FramesPerSecond=0;Invalid(()=>Timeline.Build(o),"zero fps");o.FramesPerSecond=60;o.StepDays=0;Invalid(()=>Timeline.Build(o),"zero interval");
  var utc2026=new[]{new DateTime(2026,3,20,14,46,0),new DateTime(2026,6,21,8,24,0),new DateTime(2026,9,23,0,5,0),new DateTime(2026,12,21,20,50,0)};
  var utc2027=new[]{new DateTime(2027,3,20,20,25,0),new DateTime(2027,6,21,14,11,0),new DateTime(2027,9,23,6,2,0),new DateTime(2027,12,22,2,42,0)};
  for(int i=0;i<4;i++){Near((Seasons.Utc(2026,i)-utc2026[i]).TotalSeconds,0,120,"USNO 2026 season "+i);Near((Seasons.Utc(2027,i)-utc2027[i]).TotalSeconds,0,120,"USNO 2027 season "+i);}
  Check(Seasons.LocalDate(2026,3,9,37).Date==new DateTime(2026,12,22),"KST winter date");Check(Seasons.LocalDate(2027,0,9,37).Date==new DateTime(2027,3,21),"year-dependent spring date");Check(Seasons.LocalDate(2026,0,10,-33).Month==9,"southern hemisphere spring");
  for(int fps=1;fps<=60;fps++)for(int step=1;step<=60;step+=7){var a=new MotionOptions{FixedDate=new DateTime(2026,6,21),FramesPerSecond=fps,StepMinutes=step};var b=Timeline.Build(a);Check(b.Frames.First().When==b.Start&&b.Frames.Last().When==b.End,"range coverage");Check(b.Frames.Select(x=>x.When).Distinct().Count()==b.Frames.Count,"no duplicates");Check(b.Frames.All(x=>x.PlaybackFrames>=1),"positive frames");Check(b.HoldCount==4,"hold count invariant");Near(b.DurationSeconds,(b.Frames.Count+4*2*fps)/(double)fps,1e-9,"duration identity");}
 }
}
