using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskHarbor {
    // A session-only switch target. Never turn a window into a file or a saved pin.
    internal sealed class RunningApp {
        internal string Path,AppId,Name;
        internal string Key { get {return AppId??Path;} }
        internal Bitmap Icon;
    }

    internal static partial class Windows {
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hwnd);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd,StringBuilder text,int length);
        [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd,ref Guid iid,out PropertyStore store);
        [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropertyValue value);
        [StructLayout(LayoutKind.Sequential)] private struct PropertyKey {public Guid Format;public uint Index;}
        [StructLayout(LayoutKind.Explicit,Size=24)] private struct PropertyValue {[FieldOffset(0)]public ushort Kind;[FieldOffset(8)]public IntPtr Text;}
        [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface PropertyStore {void Count();void At();[PreserveSig]int GetValue(ref PropertyKey key,out PropertyValue value);}
        private static string FrameAppId(IntPtr hwnd) {
            var iid=typeof(PropertyStore).GUID;PropertyStore store;
            if(SHGetPropertyStoreForWindow(hwnd,ref iid,out store)!=0 || store==null)return null;
            try {
                var key=new PropertyKey{Format=new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),Index=5};
                PropertyValue value;
                if(store.GetValue(ref key,out value)!=0)return null;
                try{return value.Kind==31?Marshal.PtrToStringUni(value.Text):null;}finally{PropVariantClear(ref value);}
            } finally {Release(store);}
        }
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
        [DllImport("user32.dll")] private static extern IntPtr GetLastActivePopup(IntPtr hwnd);

        internal static HashSet<string> PinnedTargets(Entry[] pins) {return ResolvePins(pins,null);}
        internal static HashSet<string> ResolvePins(Entry[] pins,Dictionary<string,HashSet<string>> groups) {
            var result=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            object links=null,shell=null,apps=null;
            try {
                foreach(var e in pins) {
                    if(e.Folder)continue;
                    var targets=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    try {
                        var path=e.ShellApp?e.Target:Store.LaunchPath(e);
                        if(String.IsNullOrEmpty(path))continue;
                        targets.Add(path);
                        if(e.ShellApp) {
                            if(path.Contains("!"))continue;
                            if(Store.Same(path,"MSEdge"))targets.Add("msedge.exe");
                            if(shell==null){shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));apps=ShellCall(shell,"NameSpace","shell:AppsFolder");}
                            var item=ShellCall(apps,"ParseName",path);
                            try {path=ShellCall(item,"ExtendedProperty","System.Link.TargetParsingPath") as string ?? KnownFolderTarget(path);}
                            finally {Release(item);}
                        }
                        if(Store.Same(Path.GetExtension(path),".lnk")) {
                            if(links==null)links=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                            path=ReadLink(links,path)??PackagedLinkId(path);
                        }
                        if(!String.IsNullOrEmpty(path))targets.Add(path);
                    } catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
                    finally{result.UnionWith(targets);if(groups!=null && e.Id!=null)groups[e.Id]=targets;}
                }
            } finally {Release(links);Release(apps);Release(shell);}
            return result;
        }

        private static RunningApp TaskWindow(IntPtr hwnd,uint self) {
            uint pid;GetWindowThreadProcessId(hwnd,out pid);
            if(pid==self || pid==0 || !IsWindowVisible(hwnd))return null;
            int flags=GetWindowLong(hwnd,-20);
            bool explicitApp=(flags&0x40000)!=0;
            if(!explicitApp && ((flags&0x08000080)!=0 || GetWindow(hwnd,4)!=IntPtr.Zero))return null;
            int cloaked;
            if(DwmGetWindowAttribute(hwnd,14,out cloaked,4)==0 && cloaked!=0 || !explicitApp && GetWindowTextLength(hwnd)==0)return null;
            var kind=new StringBuilder(80);GetClassName(hwnd,kind,80);
            uint owner=pid;
            switch(kind.ToString()) {
                case "Progman":case "WorkerW":case "Shell_TrayWnd":case "Shell_SecondaryTrayWnd":case "#32768":
                case "TopLevelWindowForOverflowXamlIsland":case "NotifyIconOverflowWindow":
                case "Xaml_WindowedPopupClass":case "Windows.UI.Composition.DesktopWindowContentBridge":return null;
                case "ApplicationFrameWindow":
                    EnumChildWindows(hwnd,delegate(IntPtr child,IntPtr arg){
                        uint sub;GetWindowThreadProcessId(child,out sub);
                        if(sub!=0 && sub!=owner){pid=sub;return false;}return true;
                    },IntPtr.Zero);break;
            }
            IntPtr process=OpenProcess(0x1000,false,pid);
            if(process==IntPtr.Zero)return null;
            try {
                int n=1024;var path=new StringBuilder(n);
                if(!QueryFullProcessImageName(process,0,path,ref n))return null;
                string file=path.ToString(),name=Path.GetFileNameWithoutExtension(file);
                if(Store.Same(name,"ShellExperienceHost") || Store.Same(name,"StartMenuExperienceHost") || Store.Same(name,"SearchHost") || Store.Same(name,"TextInputHost"))return null;
                var id=new StringBuilder(256);uint len=256;
                string appId=GetApplicationUserModelId(process,ref len,id)==0 && id.Length>0?id.ToString():null;
                if(kind.ToString()=="ApplicationFrameWindow") {
                    if(appId==null)appId=FrameAppId(hwnd);
                    var title=new StringBuilder(160);GetWindowText(hwnd,title,title.Capacity);
                    if(title.Length>0)name=title.ToString();
                }
                return new RunningApp{Path=file,AppId=appId,Name=Store.Same(name,"explorer")?"文件资源管理器":name};
            } finally {CloseHandle(process);}
        }

        internal static List<RunningApp> OpenTasks(HashSet<string> pinned,string[] prior,HashSet<string> opened=null,bool includeTemporary=true) {
            var active=new Dictionary<string,RunningApp>(StringComparer.OrdinalIgnoreCase);
            uint self=GetCurrentProcessId();
            EnumWindows(delegate(IntPtr window,IntPtr arg) {
                var task=TaskWindow(window,self);
                if(task!=null){
                    if(opened!=null){opened.Add(task.Path);opened.Add(task.Key);opened.Add(Path.GetFileName(task.Path));}
                    if(includeTemporary && !pinned.Contains(task.Path) && !pinned.Contains(task.Key) && !pinned.Contains(Path.GetFileName(task.Path)) && !active.ContainsKey(task.Key))active.Add(task.Key,task);
                }
                return true;
            },IntPtr.Zero);
            var ordered=new List<RunningApp>();
            foreach(var key in prior){RunningApp item;if(active.TryGetValue(key,out item)){ordered.Add(item);active.Remove(key);}}
            foreach(var item in active.Values){
                item.Icon=(item.AppId==null?null:GetIcon(true,item.AppId,true))??GetIcon(false,item.Path,true);
                if(item.Icon!=null)using(var raw=item.Icon)item.Icon=Ui.DockIcon(raw);
                ordered.Add(item);
            }
            return ordered;
        }

        internal static bool MatchesPin(RunningApp task,HashSet<string> keys){return keys.Contains(task.Key) || keys.Contains(task.Path) || keys.Contains(Path.GetFileName(task.Path));}
        internal static bool SwitchTask(RunningApp task,WindowMotion motion) {return ActivateTask(t=>Store.Same(t.Key,task.Key),motion);}
        internal static bool SwitchPin(HashSet<string> keys,WindowMotion motion){return ActivateTask(t=>MatchesPin(t,keys),motion);}
        private static bool ActivateTask(Func<RunningApp,bool> match,WindowMotion motion) {
            // Choose the frontmost surviving window from the group, even if the
            // previous one closed between the shell event and this click.
            uint self=GetCurrentProcessId();
            var target=GetAncestor(GetForegroundWindow(),3); // GA_ROOTOWNER
            var active=target==IntPtr.Zero?null:TaskWindow(target,self);
            if(active!=null && match(active) && !IsIconic(target)){
                if(IsWindowEnabled(target) && (GetWindowLong(target,-16)&0x20000)!=0)
                    motion.Minimize(target);
                else motion.Dispose();
                return true;
            }
            target=IntPtr.Zero;
            EnumWindows(delegate(IntPtr window,IntPtr unused){
                var t=TaskWindow(window,self);
                if(t==null || !match(t))return true;
                target=window;return false;
            },IntPtr.Zero);
            if(target==IntPtr.Zero)return false;
            if(IsIconic(target)){motion.Restore(target);return true;}
            motion.Dispose();
            var popup=GetLastActivePopup(target);
            SetForegroundWindow(popup!=IntPtr.Zero && IsWindowVisible(popup)?popup:target);
            // Denied foreground activation is not a reason to launch another instance.
            return true;
        }
    }

    internal sealed partial class Dock {
        [DllImport("user32.dll")] private static extern bool RegisterShellHookWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern bool DeregisterShellHookWindow(IntPtr window);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
        private static readonly int ShellMessage=RegisterWindowMessage("SHELLHOOK");
        private static readonly int TaskbarCreated=RegisterWindowMessage("TaskbarCreated");
        private readonly Timer tasksChanged=new Timer{Interval=110},lateWindow=new Timer{Interval=950};
        private List<RunningApp> running=new List<RunningApp>();
        internal IList<RunningApp> Tasks{get{return running;}}
        private HashSet<string> openPins=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal HashSet<string> OpenPins{get{return openPins;}}
        private Dictionary<string,HashSet<string>> groups;
        private HashSet<string> pinnedTargets;
        private bool listening,scanning,rescan;
        private int pinRevision;
        protected override void WndProc(ref Message m) {
            if(m.Msg==TaskbarCreated && app!=null && !Disposing){
                if(app.Bars!=null)app.Bars.Refresh();
                if(listening)DeregisterShellHookWindow(Handle);
                listening=false;WatchApps();
            }
            if(listening && m.Msg==ShellMessage) {
                int change=(int)m.WParam & 0x7fff;
                if(change==1 || change==2 || change==4 || change==13 || change==14)QueueTasks();
                if((change==1 || change==13) && Visible){lateWindow.Stop();lateWindow.Start();}
            }
            base.WndProc(ref m);
        }
        protected override void OnHandleDestroyed(EventArgs e) {
            if(listening)DeregisterShellHookWindow(Handle);
            listening=false;base.OnHandleDestroyed(e);
        }
        internal void WatchApps() {
            ++pinRevision;pinnedTargets=null;groups=null;
            if(!TracksTasks){
                if(listening)DeregisterShellHookWindow(Handle);
                listening=false;tasksChanged.Stop();lateWindow.Stop();DisposeIcons(running);running.Clear();return;
            }
            if(!listening)listening=RegisterShellHookWindow(Handle);
            QueueTasks();
        }
        private bool TracksTasks {get{return app.Store.Config.ShowRunning || app.Store.Config.Entries.Any(e=>!e.Folder);}}
        internal void QueueTasks() {
            if(IsDisposed || Disposing || (!Visible && !app.PreviewVisible) || !TracksTasks)return;
            if(scanning || pressed!=null || center!=null || menu.Visible){rescan=true;return;}
            if(!tasksChanged.Enabled)tasksChanged.Start();
        }
        private static void DisposeIcons(IEnumerable<RunningApp> tasks){foreach(var t in tasks)if(t.Icon!=null)t.Icon.Dispose();}
        private async void SyncTasks(object sender,EventArgs args) {
            tasksChanged.Stop();
            if((!Visible && !app.PreviewVisible) || IsDisposed || !TracksTasks)return;
            if(scanning || pressed!=null || center!=null || menu.Visible){rescan=true;return;}
            scanning=true;rescan=false;
            var previous=running.Select(t=>t.Key).ToArray();
            var pins=app.Store.Config.Entries.ToArray();var keys=pinnedTargets;int version=pinRevision;bool temporary=app.Store.Config.ShowRunning;
            var byPin=groups??new Dictionary<string,HashSet<string>>();
            var opened=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<RunningApp> next=null;
            try {
                next=await Task.Run(()=>{
                    if(keys==null)keys=Windows.ResolvePins(pins,byPin);
                    return Windows.OpenTasks(keys,previous,opened,temporary);
                });
                if(IsDisposed || Disposing || (!Visible && !app.PreviewVisible) || version!=pinRevision)return;
                pinnedTargets=keys;groups=byPin;
                if(previous.SequenceEqual(next.Select(t=>t.Key),StringComparer.OrdinalIgnoreCase)){
                    if(UpdateOpenPins(byPin,opened)){StatusChanged();app.TasksUpdated();}return;
                }
                if(pressed!=null || center!=null || menu.Visible){rescan=true;return;}
                UpdateOpenPins(byPin,opened);
                foreach(var t in next) {
                    var old=running.FirstOrDefault(o=>Store.Same(o.Key,t.Key));
                    if(old!=null){t.Icon=old.Icon;old.Icon=null;}
                }
                DisposeIcons(running);running=next;next=null;
                Build();app.TasksUpdated();
            }catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
            finally {if(next!=null)DisposeIcons(next);scanning=false;if(rescan)QueueTasks();}
        }
        private bool UpdateOpenPins(Dictionary<string,HashSet<string>> byPin,HashSet<string> opened){
            var next=new HashSet<string>(byPin.Where(p=>p.Value.Overlaps(opened)).Select(p=>p.Key),StringComparer.OrdinalIgnoreCase);
            if(openPins.SetEquals(next))return false;
            openPins=next;return true;
        }
    }
}
