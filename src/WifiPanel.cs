using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.Devices.WiFi;

namespace DeskHarbor {
    internal sealed partial class QuickControls {
        private readonly Tile[] wifiRows=new Tile[5];
        private Devices.WifiNetwork[] networks=new Devices.WifiNetwork[0];
        private Tile wifiRefresh,wifiPrev,wifiNext,wifiSettings,wifiSystem;
        private int wifiOffset,wifiRequest;
        private bool wifiBusy,wifiScanning,wifiPermission;
        private string wifiNote,wifiError;
        private Devices.WifiNetwork joining,failed;
        private FrameTimer wifiMotion;
        private TextBox wifiPassword;
        private Control[] editor;

        private void ShowWifi(){
            wifiRefresh=Make("","\uE72C",Box(265,11,36,36));
            wifiRefresh.AccessibleName="刷新 Wi-Fi 网络";wifiRefresh.Click+=delegate{ScanWifi(false);};
            for(int i=0;i<wifiRows.Length;i++){
                var row=Make("","",Box(16,81+52*i,328,49));row.Visible=false;
                row.Click+=delegate{SelectWifi(row.Network);};wifiRows[i]=row;
            }
            wifiPrev=Make("","\uE76B",Box(16,350,42,46));wifiPrev.AccessibleName="上一页";
            wifiNext=Make("","\uE76C",Box(118,350,42,46));wifiNext.AccessibleName="下一页";
            wifiPrev.Click+=delegate{TurnWifi(-1);};wifiNext.Click+=delegate{TurnWifi(1);};
            wifiSettings=ActionTile("Wi-Fi 设置","\uE713",Box(177,350,167,46),delegate{if(wifiPermission)Open("ms-settings:privacy-location");else Settings(0);});
            wifiSystem=ActionTile("系统连接","\uE8A7",Box(177,350,167,46),()=>Open("ms-availablenetworks:"));
            wifiSystem.Visible=false;
            wifiMotion=new FrameTimer();
            long lastPaint=0;
            wifiMotion.Tick+=delegate{
                if(Motion.Milliseconds(lastPaint)<16)return;
                lastPaint=Motion.Now;
                if(joining!=null){foreach(var r in wifiRows)if(r.Network==joining)r.Invalidate();}
                else if(wifiScanning)Invalidate(Box(16,52,328,27));
            };
            ScanWifi(true);
        }
        private void LeaveWifi(){
            ++wifiRequest;
            if(wifiMotion!=null){wifiMotion.Dispose();wifiMotion=null;}
            if(wifiPassword!=null && !wifiPassword.IsDisposed)wifiPassword.Clear();
            wifiPassword=null;editor=null;wifiRefresh=null;networks=new Devices.WifiNetwork[0];
            wifiOffset=0;joining=failed=null;wifiBusy=wifiScanning=false;wifiNote=wifiError=null;
        }
        private bool CurrentWifi(int request){return !Gone && !retracting && page==3 && request==wifiRequest;}
        private async void ScanWifi(bool initial){
            if(wifiBusy || wifiScanning || editor!=null)return;
            int request=++wifiRequest;wifiScanning=true;wifiPermission=false;wifiError=null;failed=null;UpdateWifi();
            try{
                if(initial){
                    // Show Windows' last report without waiting for a new radio scan.
                    try{
                        var cached=await Task.Run(()=>Devices.Networks(false));
                        if(!CurrentWifi(request))return;
                        networks=cached;UpdateWifi();
                    }catch(Exception){if(!CurrentWifi(request))return;}
                }
                var query=Task.Run(()=>Devices.Networks(true));
                if(await Task.WhenAny(query,Task.Delay(9000))!=query){Devices.Observe(query);throw new TimeoutException();}
                var results=await query;
                if(!CurrentWifi(request))return;
                networks=results;
            }catch(Exception ex){
                if(!CurrentWifi(request))return;
                wifiError=ex is TimeoutException?"扫描超时，请点右上角刷新":ex is UnauthorizedAccessException?"请允许位置访问以查找附近网络":"暂时无法扫描，请刷新或检查 Wi-Fi 设置";
                wifiPermission=ex is UnauthorizedAccessException;
            }finally{if(CurrentWifi(request)){wifiScanning=false;UpdateWifi();}}
        }
        private void TurnWifi(int direction){
            if(wifiBusy || editor!=null)return;
            wifiOffset+=direction*wifiRows.Length;UpdateWifi();
        }
        private void SelectWifi(Devices.WifiNetwork network){
            if(network==null || network.Connected || wifiBusy || changingRadio || editor!=null)return;
            ++wifiRequest;wifiScanning=false;wifiError=null;failed=null;
            if(network.Personal && !network.Saved)AskPassword(network,null);
            else JoinWifi(network,null);
        }
        private void AskPassword(Devices.WifiNetwork network,string message){
            joining=network;wifiError=message;
            var field=new Ui.TextSurface{Dock=DockStyle.None,Bounds=Box(18,176,324,40),BackColor=Color.White};
            using(var shape=Ui.Round(field.ClientRectangle,Px(11)))field.Region=new Region(shape);
            wifiPassword=new TextBox{UseSystemPasswordChar=true,AccessibleName="网络密码",Font=Ui.Body,BorderStyle=BorderStyle.None,ForeColor=Ui.Ink,MaxLength=64};
            wifiPassword.SetBounds(Px(12),(field.Height-wifiPassword.PreferredHeight)/2,field.Width-Px(24),wifiPassword.PreferredHeight);
            field.Controls.Add(wifiPassword);Controls.Add(field);
            field.Click+=delegate{wifiPassword.Focus();};
            var cancel=ActionTile("取消","\uE711",Box(16,231,157,45),ClosePassword);
            var submit=ActionTile("连接","\uE73E",Box(183,231,161,45),delegate{
                if(wifiPassword.TextLength==0)return;
                string password=wifiPassword.Text;ClearPassword();JoinWifi(network,password);
            });
            submit.Active=true;submit.Enabled=false;
            editor=new Control[]{field,cancel,submit};
            wifiPassword.TextChanged+=delegate{submit.Enabled=wifiPassword.TextLength!=0;};
            wifiPassword.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;submit.PerformClick();}};
            UpdateWifi();wifiPassword.Focus();
        }
        private void ClearPassword(){
            wifiPassword.Clear();wifiPassword=null;
            foreach(var c in editor)c.Dispose();editor=null;
        }
        private void ClosePassword(){ClearPassword();joining=null;wifiError=null;UpdateWifi();back.Focus();}
        private async void JoinWifi(Devices.WifiNetwork network,string password){
            int request=++wifiRequest;joining=network;wifiBusy=true;wifiError=null;failed=null;UpdateWifi();
            bool supplied=password!=null;
            WiFiConnectionStatus result;
            try{result=await Task.Run(()=>network.Join(password));}
            catch(UnauthorizedAccessException){result=WiFiConnectionStatus.AccessRevoked;}
            catch(Exception){result=WiFiConnectionStatus.UnspecifiedFailure;}
            if(!CurrentWifi(request))return;
            wifiBusy=false;joining=null;
            if(result==WiFiConnectionStatus.Success){
                foreach(var n in networks)n.Connected=n==network;
                networks=Devices.SortNetworks(networks);wifiOffset=0;
                radioButtons[0].UpdateState(network.Name);UpdateWifi();return;
            }
            if(network.Personal && (result==WiFiConnectionStatus.InvalidCredential || result==WiFiConnectionStatus.UnspecifiedFailure)){
                AskPassword(network,result==WiFiConnectionStatus.InvalidCredential && supplied?"密码不正确，请重新输入":supplied?"连接失败，请检查密码或使用系统连接":"请输入此网络的密码");return;
            }
            failed=network;
            switch(result){
                case WiFiConnectionStatus.NetworkNotAvailable:wifiError="网络已不在范围内，请刷新列表";break;
                case WiFiConnectionStatus.Timeout:wifiError="连接超时，请重试";break;
                case WiFiConnectionStatus.AccessRevoked:wifiError="Windows 限制了访问，请使用系统连接";break;
                case WiFiConnectionStatus.UnsupportedAuthenticationProtocol:
                case WiFiConnectionStatus.InvalidCredential:wifiError="该网络需要通过 Windows 验证";break;
                default:wifiError="连接失败，请重试或使用系统连接";break;
            }
            UpdateWifi();
        }
        protected override void OnMouseWheel(MouseEventArgs e){
            if(page==3 && wifiRefresh!=null && e.Delta!=0)TurnWifi(e.Delta>0?-1:1);
            else base.OnMouseWheel(e);
        }
        private void UpdateWifi(){
            int count=networks.Length,limit=wifiRows.Length;
            wifiOffset=Math.Max(0,Math.Min(wifiOffset,Math.Max(0,(count-1)/limit*limit)));
            bool editing=editor!=null;
            wifiRefresh.Enabled=!wifiBusy && !wifiScanning && !editing;
            wifiPrev.Visible=wifiNext.Visible=!editing && count>limit;
            wifiPrev.Enabled=!wifiBusy && wifiOffset>0;wifiNext.Enabled=!wifiBusy && wifiOffset+limit<count;
            wifiSettings.Visible=!editing && failed==null;wifiSystem.Visible=editing || failed!=null;
            wifiSettings.Text=wifiSettings.AccessibleName=wifiPermission?"位置设置":"Wi-Fi 设置";
            if(Motion.Allowed && (wifiScanning || wifiBusy))wifiMotion.Start();else wifiMotion.Stop();
            for(int i=0;i<limit;i++){
                var row=wifiRows[i];var n=editing?(i==0?joining:null):wifiOffset+i<count?networks[wifiOffset+i]:null;
                row.Network=n;row.Visible=n!=null;if(n==null)continue;
                row.Active=n.Connected || n==joining;
                row.Enabled=!wifiBusy && !editing && !n.Connected;
                row.AccessibleName=n.Name;row.AccessibleDescription=n.Details+"，"+n.Bars+" 格信号，"+row.WifiAction;
                row.Invalidate();
            }
            wifiNote=wifiError??(editing?"连接到网络":wifiBusy?"正在连接，请稍候…":wifiScanning?"正在更新附近网络…":count==0?"未找到网络，请点右上角刷新":"附近网络  ·  "+count);
            Invalidate();
        }
        private void PaintWifiPanel(Graphics g){
            if(wifiRefresh==null)return;
            bool scan=wifiScanning && Motion.Allowed;
            if(scan)DrawProgress(g,28,65);
            Material.Text(g,wifiNote??"",Ui.Small,wifiError==null?Quiet:Color.FromArgb(146,40,43),Box(scan?41:20,51,scan?302:323,28));
            if(wifiPrev.Visible)Material.Text(g,(wifiOffset/5+1)+" / "+((networks.Length+4)/5),Ui.Small,Quiet,Box(58,350,60,46),true);
            if(editor!=null)Material.Text(g,"网络密码",Ui.Body,Ui.Ink,Box(20,147,300,24));
            if(editor!=null)using(var border=Ui.Round(Box(17,175,326,42),Px(12)))
                using(var line=new Pen(Color.FromArgb(135,Ui.Blue),Px(2)))g.DrawPath(line,border);
        }
        private void DrawProgress(Graphics g,int x,int y){
            using(var pen=new Pen(Ui.Blue,Px(2)){StartCap=LineCap.Round,EndCap=LineCap.Round})
                g.DrawArc(pen,Box(x-6,y-6,12,12),Motion.Allowed?(Environment.TickCount & 0x7fffffff)%900*.4f:0,245);
        }
        private sealed partial class Tile {
            internal Devices.WifiNetwork Network;
            internal string WifiAction {get{return Network.Connected?"已连接":Network==owner.joining?owner.wifiBusy?"连接中":"待连接":Network==owner.failed?"重试":"连接";}}
            private void PaintWifi(Graphics g){
                var n=Network;var ink=Active?Ui.Accent:Ui.Ink;
                var state=g.Save();g.TranslateTransform(owner.Px(25),Height/2);g.ScaleTransform(owner.scale,owner.scale);
                DockStatus.DrawWifi(g,0,0,n.Bars,ink);g.Restore(state);
                Material.Text(g,n.Name,Ui.Bold,ink,owner.Box(47,3,194,23));
                Material.Text(g,n.Details+(n.Saved && !n.Connected?"  ·  已保存":""),Ui.Small,Quiet,owner.Box(47,24,200,21));
                if(n==owner.joining && owner.wifiBusy)owner.DrawProgress(g,253,24);
                else if(n.Connected || n.Secure)Material.Text(g,n.Connected?"\uE73E":"\uE72E",SmallGlyph,n.Connected?Ui.Accent:Quiet,owner.Box(243,0,20,49),true);
                Material.Text(g,WifiAction,Ui.Body,Enabled || Active?Ui.Accent:Quiet,owner.Box(263,0,58,49),true);
            }
        }
    }
}
