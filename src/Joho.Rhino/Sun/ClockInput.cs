#nullable disable
using System;
using System.Globalization;
using Eto.Forms;
using Eto.Drawing;
namespace Joho.Sun {
    public sealed class ClockInput : Panel {
        public const int InputWidth=129;
        readonly NumericStepper hours = new NumericStepper { MinValue=0, MaxValue=23, DecimalPlaces=0, Increment=1, Width=58 };
        readonly NumericStepper minutes = new NumericStepper { MinValue=0, MaxValue=59, DecimalPlaces=0, Increment=1, Width=58 };
        bool setting;
        public event EventHandler ValueChanged;
        public ClockInput() {
            Width=InputWidth;
            Content = new StackLayout { Orientation=Orientation.Horizontal, Spacing=5, VerticalContentAlignment=VerticalAlignment.Center,
                Items={hours,new Label {Text=":",Width=3,VerticalAlignment=VerticalAlignment.Center},minutes} };
            hours.ValueChanged += Changed; minutes.ValueChanged += Changed;
        }
        void Changed(object sender,EventArgs e) { if(!setting && ValueChanged!=null)ValueChanged(this,EventArgs.Empty); }
        public string ClockText {
            get { return string.Format(CultureInfo.InvariantCulture,"{0:00}:{1:00}",(int)hours.Value,(int)minutes.Value); }
            set { int time=Timeline.ParseClock(value);setting=true;hours.Value=time/60;minutes.Value=time%60;setting=false; }
        }
    }
}
