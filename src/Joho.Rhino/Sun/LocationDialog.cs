#nullable disable
using System;
using Eto.Forms;
using Eto.Drawing;
using Rhino;
namespace Joho.Sun {
    public sealed class LocationDialog : Dialog<bool> {
        readonly NumericStepper latitude=Number(-90,90,6),longitude=Number(-180,180,6),north=Number(0,360,3),zone=Number(-12,14,2);
        readonly CheckBox dst=new CheckBox {Text="서머타임"};
        readonly NumericStepper dstMinutes=Number(0,120,0);
        readonly Label timeHint=new Label();
        internal static bool CheckKoreanTime(double latitude,double longitude,double zone,bool daylightSaving) {
            // Approximate extent only. The project location and civil time zone are user choices.
            return latitude>=33 && latitude<=38.7 && longitude>=124.5 && longitude<=132 &&
                   (Math.Abs(zone-9)>.001 || daylightSaving);
        }
        void UpdateTimeHint() {
            timeHint.Text=CheckKoreanTime(latitude.Value,longitude.Value,zone.Value,dst.Checked==true)
                ? "한국 현장이라면 한국 표준시간(UTC+9)을 선택하세요."
                : "설정은 현재 Rhino 문서에 적용됩니다.";
        }
        static NumericStepper Number(double min,double max,int decimals){return new NumericStepper {MinValue=min,MaxValue=max,DecimalPlaces=decimals,Increment=decimals>2?.1:1,Width=170};}
        public LocationDialog(RhinoDoc doc) {
            Title="위치 · 북쪽 설정";Padding=new Padding(20);Resizable=false;
            var sun=doc.Lights.Sun;latitude.Value=sun.Latitude;longitude.Value=sun.Longitude;north.Value=sun.North;zone.Value=sun.TimeZone;dst.Checked=sun.DaylightSavingOn;dstMinutes.Value=sun.DaylightSavingMinutes;
            var top=new Button {Text="Top 위쪽을 정북으로 (90°)"};top.Click+=(s,e)=>north.Value=90;
            var korea=new Button {Text="한국 표준시간 (UTC+9)"};korea.Click+=(s,e)=>{zone.Value=9;dst.Checked=false;};
            var apply=new Button {Text="적용"};apply.Click+=(s,e)=>Close(true);
            var cancel=new Button {Text="취소"};cancel.Click+=(s,e)=>Close(false);DefaultButton=apply;AbortButton=cancel;
            // Mac에서는 정렬을 정하지 않은 Label이 오른쪽에 붙는다(UiFix).
            LoadComplete+=(s,e)=>UI.UiFix.LeftAlignLabels(this);
            var layout=new DynamicLayout {Spacing=new Size(12,10)};
            layout.AddRow(new Label {Text="위도 (북위 +)"},latitude);
            layout.AddRow(new Label {Text="경도 (동경 +)"},longitude);
            layout.AddRow(new Label {Text="정북 방향 (°)"},north);
            layout.AddRow(null,top);
            layout.AddRow(new Label {Text="시간대 (UTC)"},zone);
            layout.AddRow(null,korea);
            layout.AddRow(dst,dstMinutes);
            layout.AddRow(new Label {Text="서머타임 보정값은 분 단위입니다."});
            layout.AddRow(new Label {Text="정북: +X=0° · +Y=90° · −X=180° · −Y=270°"});
            layout.AddRow(timeHint);
            latitude.ValueChanged+=(s,e)=>UpdateTimeHint();longitude.ValueChanged+=(s,e)=>UpdateTimeHint();
            zone.ValueChanged+=(s,e)=>UpdateTimeHint();dst.CheckedChanged+=(s,e)=>UpdateTimeHint();UpdateTimeHint();
            layout.AddRow(cancel,apply);Content=layout;
        }
        public SunSite Site {get{return new SunSite(latitude.Value,longitude.Value,north.Value,zone.Value,dst.Checked==true,(int)dstMinutes.Value);}}
        public void Apply(RhinoDoc doc) {SunLocation.Write(doc,Site);}
    }
}
