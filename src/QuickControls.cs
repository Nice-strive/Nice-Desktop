using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.Devices.Radios;

namespace DeskHarbor {
    internal sealed partial class QuickControls : Form {
        private static readonly Color Card=Ui.Surface,Quiet=Ui.Muted,Blue=Ui.Blue;
        internal Action ShowBar;
        internal Action ShowTray;
        internal bool BarHidden;
        private Control[] home;
        private Tile close,back;
        private int page,revision;
        private string heading="控制中心";
        private readonly Timer clock=new Timer{Interval=30000};
        private Tile time,taskButton;
        private Settings config=new Settings();
        internal void Configure(Settings settings){
            config=settings;
            bool actions=SystemAction.All.Any(a=>config.Placement(a)==1);
            time.Visible=!config.HideClock;taskButton.Visible=actions;
            if(config.HideClock){clock.Stop();taskButton.Bounds=Box(16,347,328,50);}
            if(!actions)time.Bounds=Box(16,347,328,50);
            home=Controls.Cast<Control>().Where(c=>c!=back && c!=close && (c!=time || !config.HideClock) && (c!=taskButton || actions)).ToArray();
        }
        private static readonly Font Glyph=new Font("Segoe MDL2 Assets",13f),Heading=new Font("Microsoft YaHei UI",13f,FontStyle.Bold);
        private readonly Rectangle anchor,destination;
        private readonly bool vertical;
        private readonly Tween reveal;
        private Bloom water;
        private bool retracting,printing,frameDirty;
        private static Devices.Sound? lastSound;
        private static int? lastLight;
        private readonly float scale;
        private readonly Tile[] radioButtons=new Tile[2];
        private readonly Tile mute,display;
        private readonly Level sound,light;
        private readonly Timer change=new Timer{Interval=55};
        private Radio[] radios=new Radio[2];
        private bool reading,muted,changingRadio,native;
        private int? volumeRequest,lightRequest;
        private bool? muteRequest;
        private bool audioBusy,lightBusy;
        private int Px(int n){return (int)Math.Round(n*scale);}
        private Rectangle Box(int x,int y,int w,int h){return new Rectangle(Px(x),Px(y),Px(w),Px(h));}
        private static readonly string[] DevicePages={"ms-settings:network-wifi","ms-settings:bluetooth","ms-settings:sound","ms-settings:display"};
        internal QuickControls(Rectangle anchor,bool vertical) {
            var audio=Task.Run(()=>Devices.Audio());var brightness=Task.Run(()=>Devices.Brightness());
            this.anchor=anchor;this.vertical=vertical;
            AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;
            StartPosition=FormStartPosition.Manual;Text=AccessibleName="控制中心";DoubleBuffered=true;
            BackColor=Ui.Paper;ForeColor=Ui.Ink;Font=Ui.Body;
            var work=Windows.LiveArea(Screen.FromRectangle(anchor));
            scale=Ui.Scale(this,new Size(100,0)).Width/100f;
            var location=Catalog.LauncherBounds(work,anchor,new Size(Px(360),Px(414)),vertical);
            // Use the entire work area if the Dock has been placed at screen center.
            if(location.Width<Px(360) || location.Height<Px(414)) {
                location.Size=new Size(Math.Min(work.Width,Px(360)),Math.Min(work.Height,Px(414)));
                location.X=Math.Max(work.Left,Math.Min(work.Right-location.Width,location.X));
                location.Y=Math.Max(work.Top,Math.Min(work.Bottom-location.Height,location.Y));
            }
            destination=location;
            reveal=new Tween(this,Animate);
            if(Motion.Allowed)Bloom.Stage(this,destination);else Bounds=destination;
            for(int i=0;i<2;i++) {
                int index=i,x=16+168*i;
                var radio=Make(i==0?"Wi-Fi":"蓝牙",i==0?"\uE701":"\uE702",Box(x,57,160,84));
                radioButtons[i]=radio;radio.Click+=delegate{Toggle(index);};
                var arrow=new Tile(this){Symbol="\uE76C",AccessibleName=i==0?"选择 Wi-Fi 网络":"选择蓝牙设备",Bounds=Box(118,8,36,68),RightEdge=true};
                radio.Controls.Add(arrow);arrow.Click+=delegate{Connect(index);};
            }
            mute=Make("音量","\uE767",Box(16,153,328,86));mute.Wide=true;mute.AccessibleName="静音或取消静音";
            display=Make("亮度","\uE706",Box(16,249,328,86));display.Wide=true;display.AccessibleName="显示设置";
            sound=Slider("音量",198);light=Slider("亮度",294);
            var outputs=new Tile(this){Symbol="\uE76C",Bounds=Box(274,41,42,36),OutputButton=true,AccessibleName="选择声音输出设备"};
            mute.Controls.Add(outputs);
            outputs.Click+=delegate{ShowOutputs();};
            var preferences=Make("","\uE713",Box(265,11,36,36));preferences.AccessibleName="Windows 设置";
            preferences.Click+=delegate{Open("ms-settings:");};
            time=ActionTile("","\uE787",Box(16,347,160,50),()=>KeysPanel(Keys.N));
            time.AccessibleName="通知和日历";UpdateTime();clock.Tick+=delegate{UpdateTime();};clock.Start();
            taskButton=ActionTile("任务栏","\uE7F4",Box(184,347,160,50),ShowTasks);
            home=Controls.Cast<Control>().ToArray();
            back=Make("","\uE72B",Box(16,11,36,36));back.AccessibleName="返回控制中心";back.Visible=false;
            back.Click+=delegate{Page(0,"控制中心");};
            close=Make("","\uE711",Box(308,11,36,36));close.AccessibleName="关闭控制中心";
            close.Click+=delegate{Dismiss();};
            display.Click+=delegate{Settings(3);};
            mute.Click+=delegate{
                if(!sound.Enabled){Settings(2);return;}
                muteRequest=muted=!muted;UpdateSound();FlushSound();
            };
            sound.ValueChanged+=delegate{
                if(reading)return;
                volumeRequest=sound.Value;if(muted && sound.Value>0)muteRequest=muted=false;
                UpdateSound();change.Start();
            };
            light.ValueChanged+=delegate{if(!reading){lightRequest=light.Value;display.UpdateState(light.Value+"%");change.Start();}};
            change.Tick+=delegate{Flush();};
            sound.MouseUp+=delegate{Flush();};light.MouseUp+=delegate{Flush();};
            FormClosing+=delegate{Flush();};
            if(lastSound.HasValue)PaintSound(lastSound.Value,false);
            if(lastLight.HasValue)PaintLight(lastLight.Value,false);
            ReadSound(audio);ReadLight(brightness);ReadRadios();
        }
        private Tile Make(string label,string icon,Rectangle bounds) {
            var t=new Tile(this){Text=label,AccessibleName=label,Symbol=icon,Bounds=bounds};Controls.Add(t);return t;
        }
        private Tile ActionTile(string text,string icon,Rectangle bounds,Action action){
            var tile=Make(text,icon,bounds);tile.Row=true;tile.Click+=delegate{action();};return tile;
        }
        private void UpdateTime(){time.Text=DateTime.Now.ToString("MM/dd  HH:mm");time.Invalidate();}
        private void Open(string path){Close();Ui.Try(null,()=>Windows.Run(path,""));}
        private void KeysPanel(params Keys[] keys){
            Close();Ui.Try(null,()=>Windows.Shortcut(new[]{Keys.LWin}.Concat(keys).ToArray()));
        }
        private void Page(int next,string title){
            if(page==3)LeaveWifi();
            ++revision;page=next;heading=title;SuspendLayout();
            foreach(var c in Controls.Cast<Control>().ToArray()){
                if(c==close || c==back || c==time && config.HideClock || c==taskButton && !home.Contains(c))continue;
                if(home.Contains(c))c.Visible=next==0;else c.Dispose();
            }
            back.Visible=next!=0;ResumeLayout();Invalidate(true);
            if(next!=0)back.Focus();else time.Focus();
        }
        private void ShowTasks(){
            Page(1,"任务栏");
            int i=0;
            foreach(var item in SystemAction.All.Where(s=>config.Placement(s)==1)){
                var action=item;
                ActionTile(action.Label(BarHidden),action.Icon,Box(16+i%2*168,55+i/2*43,160,39),delegate{
                    Close();Ui.Try(null,()=>{if(action.Id=="tray"){if(ShowTray!=null)ShowTray();}else action.Run(ShowBar,BarHidden);});
                });i++;
            }
        }
        private async void ShowOutputs(){
            Flush();Page(2,"声音输出");int ticket=revision;
            var loading=ActionTile("正在读取设备…","\uE767",Box(16,57,328,50),()=>Settings(2));
            Devices.Output[] devices;
            try{devices=await Task.Run(()=>Devices.Outputs());}catch(Exception){devices=new Devices.Output[0];}
            if(Gone || ticket!=revision)return;
            loading.Dispose();OutputPage(devices,0);
        }
        private void OutputPage(Devices.Output[] devices,int offset){
            Page(2,"声音输出");
            if(devices.Length==0)ActionTile("未找到设备 · 检查声音设置","\uE767",Box(16,57,328,50),()=>Settings(2));
            int i=0;
            foreach(var d in devices.Skip(offset).Take(5)){
                var t=ActionTile(d.Name,d.Selected?"\uE73E":"\uE767",Box(16,57+48*i++,328,43),()=>Choose(d));
                t.Active=d.Selected;t.AccessibleDescription=d.Selected?"当前输出":"切换声音输出";
            }
            if(offset>0)ActionTile("上一页","\uE70E",Box(16,298,160,41),()=>OutputPage(devices,offset-5));
            if(offset+5<devices.Length)ActionTile("下一页","\uE70D",Box(184,298,160,41),()=>OutputPage(devices,offset+5));
            ActionTile("系统混音器","\uE9E9",Box(16,347,160,50),()=>KeysPanel(Keys.ControlKey,Keys.V));
            ActionTile("声音设置","\uE713",Box(184,347,160,50),()=>Settings(2));
        }
        private async void Choose(Devices.Output device){
            if(audioBusy || device.Selected){Page(0,"控制中心");return;}
            Page(2,"正在切换…");int ticket=revision;back.Enabled=false;
            try {
                await Task.Run(()=>Devices.SelectOutput(device.Id));
                if(!Gone && ticket==revision){Page(0,"控制中心");sound.Enabled=false;ReadSound();}
            }catch(Exception){if(!Gone && ticket==revision)Settings(2);}
            finally{if(!Gone)back.Enabled=true;}
        }
        private Level Slider(string label,int y) {
            var slider=new Level(100,label){Dock=DockStyle.None,Bounds=Box(31,y,y==198?249:298,30),BackColor=Card,Enabled=false};
            var parent=y==198?mute:display;
            slider.Location=new Point(slider.Left-parent.Left,slider.Top-parent.Top);
            slider.DrawSurface=g=>parent.PaintSurface(g,slider.Left,slider.Top);
            parent.Controls.Add(slider);return slider;
        }
        private void Settings(int page) {Close();Ui.Try(null,()=>Windows.Run(DevicePages[page],""));}
        private static string RadioTitle(int index){return index==0?"Wi-Fi 网络":"蓝牙设备";}
        private void RadioFooter(int index){
            ActionTile("刷新","\uE72C",Box(16,347,160,50),()=>Connect(index));
            ActionTile(index==0?"Wi-Fi 设置":"蓝牙设置","\uE713",Box(184,347,160,50),()=>Settings(index));
        }
        private async void Connect(int index){
            Flush();Page(3+index,RadioTitle(index));int ticket=revision;
            var glyph=index==0?"\uE701":"\uE702";
            var loading=ActionTile(index==0?"正在查找网络…":"正在查找设备…",glyph,Box(16,57,328,50),()=>{});loading.Enabled=false;
            try{
                var available=await Devices.Radios();
                if(Gone || ticket!=revision)return;
                radios=available;ShowRadio(index);
                if(radios[index]==null){loading.Text="未检测到适配器";RadioFooter(index);return;}
                if(radios[index].State!=RadioState.On){
                    loading.Text=index==0?"Wi-Fi 已关闭 · 点击开启":"蓝牙已关闭 · 点击开启";
                    loading.Enabled=true;loading.Click+=async delegate{
                        loading.Enabled=false;changingRadio=true;
                        try{if(radios[index].State!=RadioState.On)await Devices.Toggle(radios[index]);}
                        catch(Exception){ }finally{changingRadio=false;}
                        if(Gone || ticket!=revision)return;
                        if(radios[index].State==RadioState.On)Connect(index);else{loading.Text="请在系统设置中开启";loading.Enabled=true;}
                    };RadioFooter(index);return;
                }
                if(index==0){loading.Dispose();ShowWifi();return;}
                var query=Task.Run(()=>Devices.BluetoothDevices());
                if(await Task.WhenAny(query,Task.Delay(9000))!=query){
                    Devices.Observe(query);if(Gone || ticket!=revision)return;
                    loading.Text="查找超时，请刷新重试";RadioFooter(index);return;
                }
                var result=await query;
                if(!Gone && ticket==revision)RadioList(index,result,0);
            }catch(Exception ex){
                if(Gone || ticket!=revision)return;
                loading.Text=index==0 && ex is UnauthorizedAccessException?"请允许位置访问以显示附近网络":"无法读取列表，请检查系统设置";
                RadioFooter(index);
                if(index==0 && ex is UnauthorizedAccessException)ActionTile("位置隐私设置","\uE707",Box(16,114,328,43),()=>Open("ms-settings:privacy-location"));
            }
        }
        private void RadioList(int index,Devices.Choice[] choices,int offset){
            Page(3+index,RadioTitle(index));int i=0;
            if(choices.Length==0)ActionTile("未找到设备，点击刷新","\uE72C",Box(16,57,328,50),()=>Connect(index));
            foreach(var choice in choices.Skip(offset).Take(5)){
                var t=ActionTile(choice.Name,choice.Connected?"\uE73E":"\uE702",Box(16,57+48*i++,328,43),()=>SelectRadio(index,choice,choices,offset));
                t.Active=choice.Connected;t.Badge=t.AccessibleDescription=choice.Status;
            }
            if(offset>0)ActionTile("上一页","\uE70E",Box(16,298,160,41),()=>RadioList(index,choices,offset-5));
            if(offset+5<choices.Length)ActionTile("下一页","\uE70D",Box(184,298,160,41),()=>RadioList(index,choices,offset+5));
            RadioFooter(index);
        }
        private async void SelectRadio(int index,Devices.Choice choice,Devices.Choice[] choices,int offset){
            if(choice.Connected){Page(0,"控制中心");return;}
            Page(3+index,RadioTitle(index));int ticket=revision;
            var action=ActionTile(choice.Name,"\uE702",Box(16,57,328,48),()=>{});action.Enabled=false;
            var status=ActionTile("正在配对…","\uE895",Box(16,112,328,44),()=>{});status.Enabled=false;
            if(choice.Join!=null){
                changingRadio=true;bool ok=false;
                try{ok=await choice.Join();}catch(Exception){ }finally{changingRadio=false;}
                if(Gone || ticket!=revision)return;
                if(ok){Connect(index);return;}
            }
            status.Text=choice.Paired?"此设备需通过系统重新连接":"未能配对，请检查设备是否可发现";
            ActionTile("返回列表","\uE72B",Box(16,347,160,50),()=>RadioList(index,choices,offset));
            ActionTile("系统连接","\uE713",Box(184,347,160,50),()=>Open(DevicePages[1]));
        }
        private bool Gone {get{return IsDisposed || Disposing;}}
        internal void ApplyGlass(int value){
            if(Gone)return;
            if(native!=(value>0))native=Material.Apply(this,value>0);
            Invalidate(true);
        }
        protected override void OnShown(EventArgs e) {
            base.OnShown(e);if(Gone)return;
            ApplyGlass(Ui.GlassStrength);
            Activate();Refresh();
            if(Motion.Allowed && StartWater())reveal.To(1,245);else Finish();
        }
        private void Snapshot(){
            printing=true;
            try{water.CaptureContent(this,Ui.Paper);frameDirty=false;}finally{printing=false;}
        }
        protected override void WndProc(ref Message m){
            // WM_PRINT and WM_PRINTCLIENT have no live acrylic surface behind them.
            if(m.Msg!=0x317 && m.Msg!=0x318){base.WndProc(ref m);return;}
            bool prior=printing;printing=true;
            try{base.WndProc(ref m);}finally{printing=prior;}
        }
        private bool StartWater(){
            if(water!=null)return true;
            try {
                water=new Bloom(destination,anchor,vertical);
                Snapshot();
                if(!water.PresentFrame(reveal.Value))return false;
                water.Show(this);
                if(Bounds==destination)Bloom.Stage(this,destination);
                return true;
            }catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);return false;}
        }
        private void Animate(){
            if(Gone || water==null)return;
            try {
                if(frameDirty && !retracting)Snapshot();
                if(reveal.Value>0 && reveal.Value<1 && water.PresentFrame(reveal.Value))return;
            }
            catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
            Finish();
        }
        private void Finish(){
            if(retracting){Close();return;}
            reveal.Snap(1);Bloom.Restore(this,destination);
            if(water!=null){water.Dispose();water=null;}
        }
        internal void Dismiss(){
            if(Gone || retracting)return;
            Flush();retracting=true;
            if(Motion.Allowed && reveal.Value>0 && StartWater())reveal.To(0,155);else Close();
        }
        private async void ReadRadios() {
            try{radios=await Devices.Radios();}catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
            if(!Gone)for(int i=0;i<2;i++)ShowRadio(i);
        }
        private void ShowRadio(int i) {
            frameDirty=true;
            var state=radios[i]==null?RadioState.Unknown:radios[i].State;
            radioButtons[i].Active=state==RadioState.On;
            radioButtons[i].UpdateState(state==RadioState.On?"已开启":state==RadioState.Off?"已关闭":"系统设置");
            radioButtons[i].Invalidate(true);
        }
        private async void Toggle(int i) {
            if(changingRadio)return;
            if(radios[i]==null || radioButtons[i].Detail=="系统设置"){Settings(i);return;}
            changingRadio=true;radioButtons[i].UpdateState("切换中…");bool allowed=false;
            try{allowed=await Devices.Toggle(radios[i]);}catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
            changingRadio=false;
            if(Gone)return;
            if(!allowed){radios[i]=null;ShowRadio(i);return;}
            ShowRadio(i);ReadRadios();
        }
        private void PaintSound(Devices.Sound result,bool ready){
            reading=true;sound.Value=result.Level;muted=result.Muted;sound.Enabled=ready;sound.Visible=true;UpdateSound();reading=false;frameDirty=true;
        }
        private void PaintLight(int value,bool ready){
            reading=true;light.Value=value;light.Enabled=ready;display.UpdateState(value+"%");reading=false;frameDirty=true;
        }
        private async void ReadSound(Task<Devices.Sound> request=null) {
            try {
                var result=await (request??Task.Run(()=>Devices.Audio()));if(Gone)return;
                lastSound=result;PaintSound(result,true);
            } catch(Exception){if(!Gone){lastSound=null;Unavailable(mute,sound);frameDirty=true;}}finally{reading=false;}
        }
        private async void ReadLight(Task<int> request) {
            try {
                int value=await request;if(Gone)return;
                if(value<0){lastLight=null;Unavailable(display,light);frameDirty=true;return;}
                lastLight=value;PaintLight(value,true);
            } catch(Exception){if(!Gone){lastLight=null;Unavailable(display,light);frameDirty=true;}}finally{reading=false;}
        }
        private static void Unavailable(Tile tile,Level slider){slider.Enabled=slider.Visible=false;tile.UpdateState("系统设置");}
        private void UpdateSound(){mute.Symbol=muted?"\uE74F":"\uE767";mute.UpdateState(muted?"已静音":sound.Value+"%");}
        private void Flush(){change.Stop();FlushSound();FlushLight();}
        // Coalesce slider input and serialize hardware writes. Release always
        // commits the last position, including when the user closes mid-drag.
        private async void FlushSound(){
            if(audioBusy)return;audioBusy=true;
            try {
                while(volumeRequest.HasValue || muteRequest.HasValue){
                    var value=volumeRequest;var silence=muteRequest;volumeRequest=null;muteRequest=null;
                    lastSound=await Task.Run(()=>Devices.Audio(value,silence));
                }
            }catch(Exception){if(!Gone)Unavailable(mute,sound);}finally{audioBusy=false;}
        }
        private async void FlushLight(){
            if(lightBusy)return;lightBusy=true;
            try {
                while(lightRequest.HasValue){
                    var value=lightRequest;lightRequest=null;
                    if(await Task.Run(()=>Devices.Brightness(value))>=0)lastLight=value;else if(!Gone)Unavailable(display,light);
                }
            }catch(Exception){if(!Gone)Unavailable(display,light);}finally{lightBusy=false;}
        }
        protected override void OnDeactivate(EventArgs e){
            base.OnDeactivate(e);
            if(!Gone && !changingRadio && !anchor.Contains(Cursor.Position))Dismiss();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key){if(key==Keys.Escape){if(page==3 && wifiPassword!=null){ClosePassword();return true;}if(page!=0 && back.Enabled)Page(0,"控制中心");else Dismiss();return true;}return base.ProcessCmdKey(ref msg,key);}
        protected override void Dispose(bool disposing){if(disposing){LeaveWifi();clock.Dispose();change.Dispose();if(water!=null)water.Dispose();}base.Dispose(disposing);}
        protected override void OnPaint(PaintEventArgs e){PaintPanel(e.Graphics);}
        private void PaintPanel(Graphics g){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            Material.Frost(g,ClientRectangle,Ui.GlassStrength,native && !printing);
            Material.Text(g,heading,Heading,Ui.Ink,Box(page==0?20:62,9,204,40));
            if(page==3)PaintWifiPanel(g);
        }
        private sealed partial class Tile : Button {
            internal string Symbol,Badge,Detail="读取中…";
            internal bool Active,RightEdge,Wide,Row,OutputButton;
            private readonly QuickControls owner;
            private bool hot;
            internal Tile(QuickControls owner){
                this.owner=owner;DoubleBuffered=true;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
                Cursor=Cursors.Hand;UseVisualStyleBackColor=false;BackColor=Card;ForeColor=Ui.Ink;
            }
            internal void UpdateState(string status){Detail=AccessibleDescription=status;Invalidate();}
            protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hot=true;Invalidate();}
            protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hot=false;Invalidate();}
            internal void PaintSurface(Graphics g,int dx,int dy){
                var canvas=g.Save();g.TranslateTransform(-Left-dx,-Top-dy);
                owner.PaintPanel(g);g.Restore(canvas);
                var b=new Rectangle(-dx,-dy,Width,Height);
                Material.Pane(g,b,owner.Px(15),Ui.GlassStrength,hot && !Wide && Controls.Count==0);
                if(!Active && !(Focused && ShowFocusCues))return;
                using(var shape=Ui.Round(new Rectangle(1-dx,1-dy,Width-3,Height-3),owner.Px(15)))
                using(var tint=new SolidBrush(Color.FromArgb(30,Blue)))
                using(var rim=new Pen(Focused && ShowFocusCues?Blue:Color.FromArgb(46,Blue))){
                    if(Active)g.FillPath(tint,shape);g.DrawPath(rim,shape);
                }
            }
            protected override void OnPaint(PaintEventArgs e){
                var g=e.Graphics;var b=ClientRectangle;g.SmoothingMode=SmoothingMode.AntiAlias;
                if(RightEdge){
                    var radio=(Tile)Parent;
                    radio.PaintSurface(g,Left,Top);
                    if(hot || Focused && ShowFocusCues)using(var p=Ui.Round(Rectangle.Inflate(b,-1,-1),owner.Px(10)))using(var tint=new SolidBrush(Color.FromArgb(95,Color.White)))g.FillPath(tint,p);
                    Material.Text(g,Symbol,SmallGlyph,Ui.Ink,b,true);return;
                }
                if(OutputButton){
                    owner.mute.PaintSurface(g,Left,Top);
                    if(hot || Focused && ShowFocusCues)using(var p=Ui.Round(Rectangle.Inflate(b,-1,-1),owner.Px(11)))using(var tint=new SolidBrush(Ui.Raised))g.FillPath(tint,p);
                    Material.Text(g,"\uE9E9",Glyph,Ui.Ink,owner.Box(0,0,25,36),true);
                    Material.Text(g,Symbol,SmallGlyph,Ui.Muted,owner.Box(25,0,16,36),true);return;
                }
                bool compact=Text.Length==0;
                PaintSurface(g,0,0);
                if(Network!=null){PaintWifi(g);return;}
                if(Row){
                    if(Symbol=="\uE782"){
                        var state=g.Save();g.TranslateTransform(owner.Px(24),Height/2);g.ScaleTransform(owner.scale*.64f,owner.scale*.64f);SystemAction.Draw(g,Symbol);g.Restore(state);
                    }else Material.Text(g,Symbol,Glyph,Active?Ui.Accent:Ui.Ink,new Rectangle(owner.Px(8),0,owner.Px(32),Height),true);
                    if(Badge!=null)Material.Text(g,Badge,Ui.Small,Active?Ui.Accent:Ui.Muted,new Rectangle(Width-owner.Px(80),0,owner.Px(74),Height),true);
                    Material.Text(g,Text,Ui.Body,Ui.Ink,new Rectangle(owner.Px(45),0,Width-owner.Px(Badge==null?52:126),Height));return;
                }
                if(compact){Material.Text(g,Symbol,Glyph,Enabled?Quiet:Color.FromArgb(120,Quiet),b,true);return;}
                if(Wide){
                    Material.Text(g,Symbol,Glyph,Ui.Accent,owner.Box(13,9,30,30),true);
                    Material.Text(g,Text,Ui.Bold,Ui.Ink,owner.Box(49,9,115,30));
                    Material.Text(g,Detail,Ui.Body,Quiet,owner.Box(232,9,84,30),true);
                }else{
                    using(var stroke=new Pen(Color.FromArgb(36,Ui.Ink)))g.DrawLine(stroke,owner.Px(116),owner.Px(24),owner.Px(116),owner.Px(60));
                    var badge=owner.Box(12,12,32,32);
                    using(var fill=new SolidBrush(Active?Blue:Color.FromArgb(110,123,148)))g.FillEllipse(fill,badge);
                    Material.Text(g,Symbol,Glyph,Color.White,badge,true);
                    Material.Text(g,Text,Ui.Bold,Ui.Ink,owner.Box(49,13,70,30));
                    Material.Text(g,Detail,Ui.Body,Quiet,owner.Box(13,47,106,26));
                }
            }
        }
        private static readonly Font SmallGlyph=new Font("Segoe MDL2 Assets",9f);
    }
}
