using System;
using System.Diagnostics;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;

namespace DeskHarbor {
    internal sealed class SystemAction {
        internal readonly string Id,Title,Icon;
        internal int StatusOrder {get{return Id=="tray"?0:Id=="calendar"?1:-1;}}
        internal bool StatusEntry {get{return StatusOrder>=0;}}
        private static readonly Font Glyph=new Font("Segoe MDL2 Assets",23f,FontStyle.Regular,GraphicsUnit.Pixel);
        internal static void Draw(Graphics g,string symbol){
            if(symbol!="\uE782"){Material.Text(g,symbol,Glyph,Ui.Ink,new Rectangle(-18,-18,36,36),true);return;}
            using(var ink=new SolidBrush(Ui.Ink))for(int i=0;i<4;i++)g.FillRectangle(ink,-12+i%2*13,-12+i/2*13,11,11);
        }
        private readonly Keys[] chord;
        private readonly string path;
        private SystemAction(string id,string title,string icon,params Keys[] keys){Id=id;Title=title;Icon=icon;chord=keys;}
        private SystemAction(string id,string title,string icon,string uri):this(id,title,icon){path=uri;}
        internal static readonly SystemAction[] All={
            new SystemAction("start","开始","\uE782"),new SystemAction("search","搜索","\uE721",Keys.S),
            new SystemAction("view","任务视图","\uE7C4",Keys.Tab),new SystemAction("desktop","显示桌面","\uE770",Keys.D),
            new SystemAction("notify","通知","\uE91C",Keys.N),new SystemAction("calendar","日期与日历","\uE787",Keys.N),
            new SystemAction("quick","快速设置","\uE713",Keys.A),new SystemAction("input","切换输入法","\uE765",Keys.Space),
            new SystemAction("widgets","小组件","\uECA5",Keys.W),new SystemAction("manager","任务管理器","\uE9D9",System.IO.Path.Combine(Environment.SystemDirectory,"Taskmgr.exe")),
            new SystemAction("menu","系统菜单","\uE7E8",Keys.X),new SystemAction("power","电源和电池","\uE83F","ms-settings:powersleep"),
            new SystemAction("tray","系统托盘","\uE70E",Keys.B),new SystemAction("access","辅助功能","\uE776",Keys.U),
            new SystemAction("bar","任务栏设置","\uE7F4","ms-settings:taskbar"),new SystemAction("mixer","混音器","\uE9E9",Keys.ControlKey,Keys.V)
        };
        internal void Run(Action peek,bool hidden){
            if(hidden && Id=="bar" && peek!=null){peek();return;}
            if(Id=="tray")return; // The host supplies a Dock anchor for this action.
            if(path!=null){Windows.Run(path,"");return;}
            var keys=new Keys[chord.Length+1];keys[0]=Keys.LWin;chord.CopyTo(keys,1);Windows.Shortcut(keys);
        }
        internal string Label(bool hidden){return hidden && Id=="bar"?"显示栏 15 秒":Title;}
    }
    internal static partial class Windows {
        // Only tag Explorer windows that we actually hide. The tag is destroyed
        // with the HWND, so it cannot transfer to a newly created taskbar.
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern bool SetProp(IntPtr hwnd,string name,IntPtr value);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr GetProp(IntPtr hwnd,string name);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr RemoveProp(IntPtr hwnd,string name);
        private const string BarOwner="NiceDesktop.Taskbar.Owner";
        private const string Reserved="NiceDesktop.Taskbar.Reserved";
        [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo {public int Size;public Edges Bounds,Work;public uint Flags;}
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor,ref MonitorInfo info);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern bool SystemParametersInfo(uint action,uint param,ref Edges rect,uint flags);
        // Only borrow a band actually occupied by Explorer. Keep third-party appbars,
        // other monitor edges and a user's existing auto-hide policy untouched.
        internal static int ReservedHeight(Rectangle bounds,Rectangle work,Rectangle bar){
            int gap=bounds.Bottom-work.Bottom;
            if(gap<=0 || gap>bounds.Height/3 || bar.Width<bounds.Width/2 || bar.Left>=bounds.Right || bar.Right<=bounds.Left)return 0;
            return Math.Abs(bar.Top-work.Bottom)<=2 && Math.Abs(bar.Bottom-bounds.Bottom)<=2 ? gap : 0;
        }
        private static Rectangle Rect(Edges e){return Rectangle.FromLTRB(e.Left,e.Top,e.Right,e.Bottom);}
        // Screen.WorkingArea can retain the old bounds after a session-only change.
        internal static Rectangle LiveArea(Screen screen){
            var info=new MonitorInfo{Size=Marshal.SizeOf(typeof(MonitorInfo))};
            return GetMonitorInfo(MonitorFromPoint(screen.Bounds.Location,0),ref info)?Rect(info.Work):screen.WorkingArea;
        }
        private static void WorkArea(IntPtr h,bool expand){
            var info=new MonitorInfo{Size=Marshal.SizeOf(typeof(MonitorInfo))};Edges bar;
            if(!GetMonitorInfo(MonitorFromWindow(h,0),ref info) || !GetWindowRect(h,out bar))return;
            var area=info.Work;
            if(expand){
                int reserved=ReservedHeight(Rect(info.Bounds),Rect(area),Rect(bar));
                if(reserved==0 || !SetProp(h,Reserved,(IntPtr)reserved))return;
                area.Bottom=info.Bounds.Bottom;
            }else{
                int reserved=(int)GetProp(h,Reserved);
                if(reserved<=0 || reserved>Rect(info.Bounds).Height/3 || area.Bottom!=info.Bounds.Bottom)return;
                area.Bottom-=reserved;
            }
            // SPIF_SENDCHANGE makes Explorer immediately reserve the hidden bar again.
            // Only change the live work area; USER32 reflows maximized windows.
            if(!SystemParametersInfo(0x002F,0,ref area,0) && expand)RemoveProp(h,Reserved);
        }
        private static IEnumerable<IntPtr> Taskbars() {
            uint shell;GetWindowThreadProcessId(GetShellWindow(),out shell);
            if(shell==0)yield break;
            foreach(var kind in new[]{"Shell_TrayWnd","Shell_SecondaryTrayWnd"}) {
                var h=IntPtr.Zero;
                while((h=FindWindowEx(IntPtr.Zero,h,kind,null))!=IntPtr.Zero) {
                    uint pid;GetWindowThreadProcessId(h,out pid);if(pid==shell)yield return h;
                }
            }
        }
        private sealed class TrayButton {
            internal IntPtr Bar;
            internal InvokePattern Invoke;
        }
        private static volatile TrayButton trayButton;
        private static TrayButton ResolveTrayButton(IntPtr bar){
            var cached=trayButton;
            if(cached!=null && cached.Bar==bar)return cached;
            var found=FindTrayButton(bar);
            if(found!=null)trayButton=found;
            return found;
        }
        private static TrayButton FindTrayButton(IntPtr hwnd){
            try{
                var root=AutomationElement.FromHandle(hwnd);
                var chevron=root.FindFirst(TreeScope.Descendants,new OrCondition(
                    new PropertyCondition(AutomationElement.AutomationIdProperty,"SystemTrayIconChevron"),
                    new AndCondition(new PropertyCondition(AutomationElement.AutomationIdProperty,"SystemTrayIcon"),new OrCondition(
                        new PropertyCondition(AutomationElement.NameProperty,"显示隐藏的图标"),
                        new PropertyCondition(AutomationElement.NameProperty,"Show hidden icons",PropertyConditionFlags.IgnoreCase),
                        new PropertyCondition(AutomationElement.NameProperty,"隱藏的圖示"),
                        new PropertyCondition(AutomationElement.NameProperty,"顯示隱藏的圖示")))));
                object pattern;
                if(chevron==null || !chevron.TryGetCurrentPattern(InvokePattern.Pattern,out pattern))return null;
                return new TrayButton{Bar=hwnd,Invoke=(InvokePattern)pattern};
            }catch(Exception ex){Debug.WriteLine(ex);return null;}
        }
        internal static void RememberTray(){
            var bar=Taskbars().FirstOrDefault();
            var cached=trayButton;
            if(bar==IntPtr.Zero || cached!=null && cached.Bar==bar || !IsWindowVisible(bar))return;
            // Resolve the provider while Explorer's tray is visible. Its Invoke
            // action remains available after the XAML subtree goes offscreen.
            var read=Task.Run(()=>{
                for(int i=0;i<4 && IsWindowVisible(bar);i++){
                    if(ResolveTrayButton(bar)!=null)return;
                    Thread.Sleep(25);
                }
            });
            read.Wait(350);
        }
        internal static bool InvokeTray(int owner){
            var hwnd=Taskbars().FirstOrDefault();
            if(hwnd==IntPtr.Zero)return false;
            var button=IsWindowVisible(hwnd)?ResolveTrayButton(hwnd):trayButton;
            if(button!=null && button.Bar==hwnd && InvokeButton(button))return true;
            if(IsWindowVisible(hwnd))return InvokeButton(ResolveTrayButton(hwnd));
            if(owner==0 || GetProp(hwnd,BarOwner)!=(IntPtr)owner)return false;
            // A cold or replaced Explorer provider only exposes the button while its
            // bar is shown. Clip the bar during the lookup so it cannot flash.
            using(var clip=WindowClip.TryHide(hwnd)){
                if(clip==null)return false;
                try{
                    ShowWindow(hwnd,8);
                    button=null;
                    for(int i=0;i<4 && button==null;i++){
                        button=ResolveTrayButton(hwnd);
                        if(button==null && i<3)Thread.Sleep(25);
                    }
                }finally{if(GetProp(hwnd,BarOwner)==(IntPtr)owner){ShowWindow(hwnd,0);WorkArea(hwnd,true);}}
            }
            return InvokeButton(button);
        }
        private static bool InvokeButton(TrayButton button){
            if(button==null)return false;
            try{button.Invoke.Invoke();return true;}
            catch(Exception ex){Debug.WriteLine(ex);if(trayButton==button)trayButton=null;return false;}
        }
        internal static IntPtr TrayFlyout(bool visible=true){
            uint shell;GetWindowThreadProcessId(GetShellWindow(),out shell);
            if(shell==0)return IntPtr.Zero;
            foreach(var kind in new[]{"TopLevelWindowForOverflowXamlIsland","NotifyIconOverflowWindow"}){
                var h=IntPtr.Zero;
                while((h=FindWindowEx(IntPtr.Zero,h,kind,null))!=IntPtr.Zero){
                    uint pid;GetWindowThreadProcessId(h,out pid);
                    if(pid==shell && (!visible || IsWindowVisible(h)))return h;
                }
            }
            return IntPtr.Zero;
        }
        internal static bool PositionTray(IntPtr h,Rectangle anchor,bool vertical){
            Edges edges;if(!GetWindowRect(h,out edges) || edges.Right<=edges.Left || edges.Bottom<=edges.Top)return false;
            var area=LiveArea(Screen.FromRectangle(anchor));
            var bounds=TrayBounds(area,anchor,Rect(edges).Size,vertical);
            return edges.Left==bounds.Left && edges.Top==bounds.Top || SetWindowPos(h,IntPtr.Zero,bounds.X,bounds.Y,0,0,0x15);
        }
        private sealed class WindowClip:IDisposable {
            [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int a,int b,int c,int d);
            [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr region);
            [DllImport("user32.dll")] private static extern int GetWindowRgn(IntPtr h,IntPtr region);
            [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr h,IntPtr region,bool redraw);
            private readonly IntPtr window;
            private IntPtr original;
            private WindowClip(IntPtr h,IntPtr region){window=h;original=region;}
            internal static WindowClip TryHide(IntPtr h){
                var previous=CreateRectRgn(0,0,0,0);
                if(previous==IntPtr.Zero)return null;
                if(GetWindowRgn(h,previous)==0){DeleteObject(previous);previous=IntPtr.Zero;}
                var empty=CreateRectRgn(0,0,0,0);
                if(empty!=IntPtr.Zero){
                    if(SetWindowRgn(h,empty,true)!=0)return new WindowClip(h,previous);
                    DeleteObject(empty);
                }
                if(previous!=IntPtr.Zero)DeleteObject(previous);
                return null;
            }
            public void Dispose(){
                if(SetWindowRgn(window,original,true)==0 && original!=IntPtr.Zero)DeleteObject(original);
                original=IntPtr.Zero;
            }
        }
        internal sealed class TrayOpening:IDisposable {
            private readonly EventProc callback;
            private readonly IntPtr hook;
            private readonly Rectangle anchor;
            private readonly bool vertical;
            private IntPtr staged;
            private WindowClip clip;
            internal readonly TaskCompletionSource<IntPtr> Ready=new TaskCompletionSource<IntPtr>();
            internal TrayOpening(Rectangle anchor,bool vertical){
                this.anchor=anchor;this.vertical=vertical;callback=Changed;
                uint shell;GetWindowThreadProcessId(GetShellWindow(),out shell);
                if(shell!=0)hook=SetWinEventHook(0x8000,0x8003,IntPtr.Zero,callback,shell,0,0);
                // Explorer may reuse a hidden overflow window. Stage it before invoking the chevron.
                var existing=TrayFlyout(false);
                if(existing!=IntPtr.Zero && !IsWindowVisible(existing))Stage(existing);
            }
            private void Stage(IntPtr h){
                if(h==staged)return;
                Reveal();
                clip=WindowClip.TryHide(h);staged=h;
            }
            private void Changed(IntPtr source,uint evt,IntPtr h,int obj,int child,uint thread,uint time){
                if(Ready.Task.IsCompleted || obj!=0 || child!=0 || h==IntPtr.Zero || evt>0x8002 || evt==0x8001)return;
                var kind=new System.Text.StringBuilder(48);
                GetClassName(h,kind,kind.Capacity);
                string name=kind.ToString();
                if(name!="TopLevelWindowForOverflowXamlIsland" && name!="NotifyIconOverflowWindow")return;
                Stage(h);
                if(IsWindowVisible(h))Finish(h);
            }
            internal void Finish(IntPtr h){
                if(h==IntPtr.Zero || Ready.Task.IsCompleted || !PositionTray(h,anchor,vertical))return;
                Reveal();
                Ready.TrySetResult(h);
            }
            private void Reveal(){
                if(clip!=null){clip.Dispose();clip=null;}
                staged=IntPtr.Zero;
            }
            public void Dispose(){
                if(hook!=IntPtr.Zero)UnhookWinEvent(hook);
                Reveal();
            }
        }
        internal static Rectangle TrayBounds(Rectangle work,Rectangle anchor,Size size,bool vertical){
            const int gap=9;
            int x=anchor.Left+(anchor.Width-size.Width)/2,y=anchor.Top-gap-size.Height;
            if(vertical){
                x=work.Right-anchor.Right>=anchor.Left-work.Left?anchor.Right+gap:anchor.Left-gap-size.Width;
                y=anchor.Top+(anchor.Height-size.Height)/2;
            }else if(y<work.Top && work.Bottom-anchor.Bottom>anchor.Top-work.Top)y=anchor.Bottom+gap;
            return new Rectangle(Math.Max(work.Left,Math.Min(work.Right-size.Width,x)),Math.Max(work.Top,Math.Min(work.Bottom-size.Height,y)),size.Width,size.Height);
        }
        internal static void CloseTray(IntPtr h){if(h!=IntPtr.Zero && h==TrayFlyout())ShowWindow(h,0);}
        internal static void SetBars(int owner,bool hide,bool peek=false) {
            foreach(var h in Taskbars()) {
                var tag=GetProp(h,BarOwner);
                if(hide && (tag==(IntPtr)owner || tag==IntPtr.Zero && IsWindowVisible(h) && SetProp(h,BarOwner,(IntPtr)owner))){
                    if(IsWindowVisible(h))ShowWindow(h,0);
                    if(!IsWindowVisible(h))WorkArea(h,true);
                }
                if(!hide && tag==(IntPtr)owner){
                    ShowWindow(h,8);
                    if(!peek){WorkArea(h,false);RemoveProp(h,Reserved);RemoveProp(h,BarOwner);}
                }
            }
        }
        [StructLayout(LayoutKind.Sequential)] private struct Input {internal uint Type;internal Data Value;}
        [StructLayout(LayoutKind.Explicit)] private struct Data {
            [FieldOffset(0)] internal ushort Key;[FieldOffset(4)] internal uint Flags;
            [FieldOffset(0)] internal MouseData Mouse;
        }
        [StructLayout(LayoutKind.Sequential)] private struct MouseData {internal int X,Y;internal uint Data,Flags,Time;internal UIntPtr Extra;}
        [DllImport("user32.dll")] private static extern uint SendInput(uint count,Input[] events,int size);
        internal static void Shortcut(params Keys[] chord) {
            foreach(var k in new[]{Keys.ControlKey,Keys.ShiftKey,Keys.Menu,Keys.LWin,Keys.RWin})
                if(GetAsyncKeyState((int)k)<0)throw new InvalidOperationException("请先松开键盘上的组合键。");
            var events=new Input[chord.Length*2];
            for(int i=0;i<chord.Length;i++) {
                var key=new Input{Type=1,Value=new Data{Key=(ushort)chord[i],Flags=chord[i]==Keys.LWin?1u:0u}};
                events[i]=key;key.Value.Flags|=2;events[events.Length-i-1]=key;
            }
            if(SendInput((uint)events.Length,events,Marshal.SizeOf(typeof(Input)))!=events.Length)
                throw new InvalidOperationException("Windows 未能打开此系统面板。");
        }
    }

    // No persistent changes to Explorer, auto-hide or the monitor work area.
    // A sleeping companion only exists while the user opts in. It restores
    // tagged bars if the main process crashes or is terminated externally.
    internal sealed class TaskbarSession : IDisposable {
        private readonly int pid=Process.GetCurrentProcess().Id;
        private readonly System.Windows.Forms.Timer resume=new System.Windows.Forms.Timer{Interval=15000};
        private EventWaitHandle stop;
        private Process guard;
        internal Action OnResume;
        internal bool Active {get{return guard!=null && !guard.HasExited;}}
        internal bool Peeking {get{return resume.Enabled;}}
        internal int HiddenOwner {get{return Active && !Peeking?pid:0;}}
        internal TaskbarSession(){resume.Tick+=delegate{resume.Stop();Refresh();if(OnResume!=null)OnResume();};}
        private static string Channel(int id){return @"Local\NiceDesktop.Bar."+id;}
        internal static int Guard(string arg) {
            int id;if(!int.TryParse(arg,out id) || id<=0)return 1;
            try {
                using(var parent=Process.GetProcessById(id))
                using(var done=EventWaitHandle.OpenExisting(Channel(id)))
                using(var ready=EventWaitHandle.OpenExisting(Channel(id)+".Ready"))
                using(var exited=new ManualResetEvent(false)) {
                    exited.SafeWaitHandle=new Microsoft.Win32.SafeHandles.SafeWaitHandle(parent.Handle,false);
                    ready.Set();WaitHandle.WaitAny(new WaitHandle[]{exited,done});
                    Windows.SetBars(id,false);
                }
                return 0;
            }catch(Exception){return 1;}
        }
        internal void Set(bool hide) {
            if(!hide){Stop();return;}
            if(!Active){
                Stop();stop=new EventWaitHandle(false,EventResetMode.ManualReset,Channel(pid));
                try {
                    using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,Channel(pid)+".Ready")) {
                        guard=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--restore-taskbar "+pid){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden});
                        if(!ready.WaitOne(2500) || !Active)throw new InvalidOperationException("任务栏恢复保护未启动，已保留系统任务栏。");
                    }
                }catch{Stop();throw;}
            }
            Refresh();
        }
        internal void Refresh(){if(Active && !Peeking){Windows.RememberTray();Windows.SetBars(pid,true);}}
        internal void Peek(){if(!Active)return;resume.Stop();resume.Start();Windows.SetBars(pid,false,true);}
        private void Stop(){
            resume.Stop();if(stop==null)return;
            Windows.SetBars(pid,false);stop.Set();
            if(guard!=null){guard.WaitForExit(2000);guard.Dispose();guard=null;}
            stop.Dispose();stop=null;
        }
        public void Dispose(){Stop();resume.Dispose();}
    }
}
