using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.Networking.Connectivity;

namespace DeskHarbor {
    internal struct DockStatus {
        internal int Network,Volume,Battery;
        internal bool Muted,Charging,Plugged;
        internal string Time,Date;
        internal static DockStatus Empty {get{return new DockStatus{Network=-1,Volume=-1,Battery=-1};}}

        internal static DockStatus ReadDevices(){
            var state=Empty;
            try{
                var profile=NetworkInformation.GetInternetConnectionProfile() ?? NetworkInformation.GetConnectionProfiles().FirstOrDefault(p=>p.GetNetworkConnectivityLevel()!=NetworkConnectivityLevel.None);
                state.Network=profile==null?0:profile.IsWlanConnectionProfile?Math.Max(1,Math.Min(4,(int)(profile.GetSignalBars()??4))):5;
            }catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
            try{var sound=Devices.Audio();state.Volume=sound.Level;state.Muted=sound.Muted;}catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
            var power=SystemInformation.PowerStatus;var charge=power.BatteryChargeStatus;
            state.Charging=(charge&BatteryChargeStatus.Charging)!=0 && charge!=BatteryChargeStatus.Unknown;
            state.Plugged=power.PowerLineStatus==PowerLineStatus.Online;
            if(charge!=BatteryChargeStatus.Unknown && (charge&BatteryChargeStatus.NoSystemBattery)==0 && power.BatteryLifePercent>=0 && power.BatteryLifePercent<=1)
                state.Battery=(int)Math.Round(power.BatteryLifePercent*100);
            return state;
        }

        internal static int Width(string kind,int step,bool vertical){
            if(!vertical && (kind=="controls" || kind=="calendar"))return (step*10+4)/8;
            if(kind=="tray")return (step*5+4)/8;
            return step;
        }
        internal static string[] Kinds(Settings config){
            var visible=config.StatusActions;
            return visible.Where(a=>a.Id=="tray").Select(a=>a.Id)
                .Concat(config.QuickControls?new[]{"controls"}:new string[0])
                .Concat(visible.Where(a=>a.Id=="calendar").Select(a=>a.Id)).ToArray();
        }
        private static readonly Font Digit=new Font("Segoe UI",9f,FontStyle.Regular,GraphicsUnit.Pixel);
        private static readonly Font Clock=new Font("Segoe UI",11f,FontStyle.Bold,GraphicsUnit.Pixel);
        private static readonly Font Symbols=new Font("Segoe MDL2 Assets",15f,FontStyle.Regular,GraphicsUnit.Pixel);
        internal void Draw(Graphics g,string kind,Rectangle bounds){
            if(bounds.Width<=0 || bounds.Height<=0)return;
            var saved=g.Save();g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TranslateTransform(bounds.X+bounds.Width/2f,bounds.Y+bounds.Height/2f);
            float size=Math.Min(bounds.Width/(kind=="calendar"?50f:kind=="controls"?46f:23f),bounds.Height/40f);
            if(kind=="calendar")size=Math.Min(size,(bounds.Width-4)/58f);
            if(size<=0){g.Restore(saved);return;}
            g.ScaleTransform(size,size);
            if(kind=="calendar"){
                Material.Text(g,Time??"—",Clock,Ui.Ink,new Rectangle(-32,-15,64,15),true);
                Material.Text(g,Date??"—",Digit,Ui.Ink,new Rectangle(-32,0,64,15),true);
            }else if(kind=="tray"){
                using(var pen=Stroke(Ui.Ink,1.85f))g.DrawLines(pen,new[]{new Point(-5,2),new Point(0,-3),new Point(5,2)});
            }else{
                DrawSmall(g,-11);DrawSmall(g,11);
                DrawPower(g,9);
            }
            g.Restore(saved);
        }
        private void DrawSmall(Graphics g,int x){
            var saved=g.Save();g.TranslateTransform(x,-9);g.ScaleTransform(.78f,.78f);
            if(x<0)DrawNetwork(g,0,0);else DrawVolume(g,0,0);
            g.Restore(saved);
        }
        private static Pen Stroke(Color color,float thickness){return new Pen(color,thickness){StartCap=LineCap.Round,EndCap=LineCap.Round};}
        private void DrawNetwork(Graphics g,float x,float y){
            if(Network<=0 || Network==5){Material.Text(g,Network==5?"\uE839":"\uE774",Symbols,Ui.Ink,new Rectangle((int)x-9,(int)y-10,18,20),true);return;}
            DrawWifi(g,x,y,Network,Ui.Ink);
        }
        internal static void DrawWifi(Graphics g,float x,float y,int bars,Color ink){
            using(var pen=Stroke(ink,1.7f)){
                for(int i=1;i<=3;i++){
                    float r=3+i*2.6f;pen.Color=bars<=i?Color.FromArgb(115,ink):ink;
                    g.DrawArc(pen,x-r,y+6-r,2*r,2*r,228,84);
                }
            }
            using(var fill=new SolidBrush(ink))g.FillEllipse(fill,x-1.2f,y+4.45f,2.4f,2.4f);
        }
        private void DrawVolume(Graphics g,float x,float y){
            string glyph=Volume<0?"\uE767":Muted?"\uE74F":Volume==0?"\uE992":Volume<34?"\uE993":Volume<68?"\uE994":"\uE995";
            Material.Text(g,glyph,Symbols,Ui.Ink,new Rectangle((int)x-10,(int)y-9,20,18),true);
        }
        private void DrawPower(Graphics g,int y){
            if(Battery<0){if(Plugged)Material.Text(g,"\uE945",Symbols,Ui.Ink,new Rectangle(-10,y-8,20,16),true);else Material.Text(g,"\uE83F",Symbols,Ui.Ink,new Rectangle(-10,y-8,20,16),true);return;}
            using(var body=Ui.Round(new Rectangle(-20,y-4,14,8),2))
            using(var pen=Stroke(Ui.Ink,1.35f))
            using(var fill=new SolidBrush(Charging?Color.FromArgb(17,107,72):Battery<=12?Color.FromArgb(156,31,55):Ui.Ink)){
                g.DrawPath(pen,body);g.DrawLine(pen,-4,y-1,-4,y+1);
                if(Battery>0)g.FillRectangle(fill,-18,y-2,Math.Max(1,10*Battery/100f),4);
                if(Charging)g.DrawLines(pen,new[]{new PointF(-9,y-7),new PointF(-12,y-3),new PointF(-8,y-3),new PointF(-11,y+1)});
            }
            Material.Text(g,Battery+"%",Digit,Ui.Ink,new Rectangle(-3,y-8,32,16),true);
        }
    }

    internal sealed partial class Dock {
        private DockStatus status=DockStatus.Empty;
        private readonly Timer statusTimer=new Timer{Interval=1000};
        private bool statusBusy;
        private long deviceRead;
        private bool showDevices,showClock;
        private void ResetStatusWatch(){
            showDevices=chips.Any(c=>c.Kind=="controls");showClock=chips.Any(c=>c.Kind=="calendar");
            WatchStatus();
        }
        private void WatchStatus(){
            if(Disposing || IsDisposed)return;
            statusTimer.Stop();deviceRead=0;
            if(!Visible || !(showDevices || showClock))return;
            SyncStatus();
        }
        private void StatusChanged(){
            if(idle!=null){idle.Dispose();idle=null;}
            if(Visible && !Disposing && !IsDisposed)RenderLayer();
        }
        private async void SyncStatus(){
            if(!Visible || Disposing || IsDisposed || (!showClock && !showDevices))return;
            var now=DateTime.Now;var time=showClock?now.ToString("HH:mm"):null;var date=showClock?now.ToString("yyyy/M/d",CultureInfo.InvariantCulture):null;
            if(time!=status.Time || date!=status.Date){status.Time=time;status.Date=date;StatusChanged();}
            int untilMinute=60020-now.Second*1000-now.Millisecond;
            int untilDevices=(int)Math.Max(0,2000-Motion.Milliseconds(deviceRead));
            bool read=showDevices && (deviceRead==0 || untilDevices==0) && !statusBusy;
            if(read)deviceRead=Motion.Now;
            int delay=showDevices?(read || statusBusy?2000:untilDevices):60000;
            statusTimer.Interval=showClock?Math.Min(delay,untilMinute):delay;
            statusTimer.Start();
            if(!read)return;
            statusBusy=true;
            try{
                var next=await Task.Run(()=>DockStatus.ReadDevices());
                if(!Visible || Disposing || IsDisposed || !showDevices)return;
                next.Time=status.Time;next.Date=status.Date;
                if(!next.Equals(status)){status=next;StatusChanged();}
            }catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
            finally{statusBusy=false;}
        }
    }
}
