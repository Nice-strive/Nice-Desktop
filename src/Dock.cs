using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DeskHarbor {
    internal sealed partial class Dock : Form {
        private readonly Harbor app;
        private readonly Windows.WindowMotion windowMotion=new Windows.WindowMotion();
        private readonly ToolTip tips = new ToolTip { InitialDelay = 290, ReshowDelay = 110, AutoPopDelay = 3500, ShowAlways = true };
        private readonly Popup menu = Ui.Menu();
        private readonly List<Chip> chips = new List<Chip>();
        private readonly FrameTimer animation = new FrameTimer();
        private int step, side, height, pad,liftDirection;
        private bool vertical;
        internal bool OnTaskbar {get;private set;}
        private int page;
        private int glass;
        private int nextSlot;
        private Bitmap plate, idle;
        private bool dragDirty;
        private void ClearFrames() {
            if (idle != null) idle.Dispose();
            if (plate != null) plate.Dispose();
            idle = plate = null;
        }
        internal void ApplyGlass(int strength) {
            if (glass == strength) return;
            if(center!=null)center.ApplyGlass(strength);
            glass = strength; ClearFrames(); if(Visible)RenderLayer();
        }

        internal sealed class LayoutInfo {
            public readonly int Step, Side, Pad, PageSize, Pages;
            public readonly Size Size;
            public LayoutInfo(Settings c,int percent,int workWidth,Size basis,int currentPage,bool vertical=false,int temporary=0) {
                int fixedCount = c.Catalog?1:0;
                var status=DockStatus.Kinds(c);
                int items=c.Entries.Count+(c.ShowRunning?temporary:0)+c.DockActions.Length;
                Pad = (9*percent+50)/100;
                int room=Math.Max(1,workWidth-2*Pad);
                int s=Math.Min((basis.Width*percent+50)/100,Math.Max(1,room/(fixedCount+3)));
                int end;
                do{
                    end=status.Sum(kind=>DockStatus.Width(kind,s,vertical));
                    if(s==1 || end+(fixedCount+3)*s<=room)break;
                    --s;
                }while(true);
                Step=s;
                // A short screen may shrink the spacing to fit the launcher and both
                // page arrows. Reserve enough space for the largest hover glyph too.
                Side = Math.Min((int)Math.Floor(Step/1.104),(basis.Height*percent+50)/100);
                int capacity = Math.Max(fixedCount+3,(room-end)/Step);
                int arrows = items + fixedCount > capacity ? 2 : 0;
                PageSize = capacity-fixedCount-arrows;
                Pages = Math.Max(1,(items+PageSize-1)/PageSize);
                int count = Math.Min(PageSize,items-Math.Min(currentPage,Pages-1)*PageSize);
                int cross=Math.Max(Side+(16*percent+50)/100,HoverSize(Side,1.06f,Settings.MaxZoom));
                Size = new Size(Math.Max(Step,(count+fixedCount+arrows)*Step+end)+2*Pad,cross);
                if(vertical)Size=new Size(Size.Height,Size.Width);
            }
        }

        public Dock(Harbor app) {
            this.app = app;
            Disposed+=delegate{windowMotion.Dispose();};
            statusTimer.Tick+=delegate{SyncStatus();};
            tasksChanged.Tick+=SyncTasks;
            lateWindow.Tick+=delegate{lateWindow.Stop();QueueTasks();};
            menu.Closed+=delegate{if(rescan)QueueTasks();};
            animation.Tick += delegate {
                if(dragging && EscapeDown(27)<0){CancelDrag();return;}
                bool active = false;
                foreach (var chip in chips) active |= chip.Advance();
                if(!dragging || dragDirty){dragDirty=false;RenderLayer();}
                if (!active && !dragging) animation.Stop();
            };
            VisibleChanged += delegate { if (Visible) {RenderLayer();QueueTasks();} else { CloseTray();if(center!=null)center.Close();CancelDrag();tasksChanged.Stop();animation.Stop();ClearFrames();foreach (var chip in chips) chip.ResetMotion(); } };
            VisibleChanged += delegate{WatchStatus();};
            Text = Store.Product + " Dock";
            ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None; BackColor = Ui.Paper;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            menu.Add("\uE713","打开控制面板", delegate { app.ShowSettings(); });
            var showBar=menu.Add("\uE7F4","临时显示任务栏 · 15 秒",delegate{app.PeekTaskbar();});
            var restoreBar=menu.Add("\uE73E","恢复系统任务栏",delegate{Ui.Try(this,()=>app.Set("HideTaskbar",false));});
            menu.Opening+=delegate{showBar.Available=restoreBar.Available=app.Store.Config.HideTaskbar;};
            var direction=menu.Add("\uE7AD","切换为竖版",delegate {
                var c=app.Store.Config;
                Ui.Try(this,()=>app.SetDockLayout(vertical?c.DockX:c.VerticalX,vertical?c.DockY:c.VerticalY,c.DockScale,!vertical,c.AlignTaskbar));
            });
            menu.Opening+=delegate {direction.Text=vertical?"切换为横版":"切换为竖版";};
            menu.Add("\uE769","一键停用美化", delegate { Ui.Try(this, () => app.Set("Enabled",false)); });
            menu.Divide();
            menu.Add("\uE7E8","退出程序（保留收纳）", delegate { app.ExitThread(); });
            ContextMenuStrip = menu; AllowDrop = true; DragEnter += ControlPanel.DragInto; DragDrop += DropPaths;
            MouseWheel += delegate(object sender, MouseEventArgs e) { if (e.Delta != 0) Turn(e.Delta < 0 ? 1 : -1); };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        private Rectangle LauncherAnchor() {
            return LauncherAnchor(Bounds,chips[0].RectangleToScreen(chips[0].ClientRectangle),vertical);
        }
        internal static Rectangle LauncherAnchor(Rectangle dock,Rectangle icon,bool vertical) {
            return vertical ? new Rectangle(dock.Left,icon.Top,dock.Width,icon.Height) : new Rectangle(icon.Left,dock.Top,icon.Width,dock.Height);
        }
        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80 | 0x80000; return cp; } }
        private void DropPaths(object sender, DragEventArgs e) {
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths != null) Ui.Try(this,()=>app.AddPaths(paths));
        }
        public void Build() {
            CloseTray();
            if(center!=null)center.Close();
            CancelDrag();
            animation.Stop();
            ClearFrames();
            SuspendLayout();
            foreach (var chip in chips) { tips.SetToolTip(chip,null); Controls.Remove(chip); chip.Dispose(); }
            chips.Clear();
            var screen=Screen.PrimaryScreen;
            var work = Windows.LiveArea(screen);
            var config = app.Store.Config;
            if(vertical!=config.VerticalDock)page=0;
            vertical=config.VerticalDock;
            OnTaskbar=TaskbarHeight(screen.Bounds,work,vertical,config.AlignTaskbar)>0;
            var layout = new LayoutInfo(config,config.DockScale,vertical?work.Height:work.Width,Ui.Scale(this,new Size(57,50)),page,vertical,running.Count);
            step = layout.Step; side = layout.Side; height = vertical?layout.Size.Width:layout.Size.Height; pad = layout.Pad;
            nextSlot=pad;
            int pageSize = layout.PageSize, pages = layout.Pages;
            page = Math.Min(page,pages-1);
            if (config.Catalog) AddChip("应用与文件 · 搜索和分类", null, "catalog", false,
                () => app.ToggleLauncher(LauncherAnchor()));
            if (pages > 1) AddChip("上一页（" + (page+1) + "/" + pages + "）", null, "left", false, () => Turn(-1));
            Entry previous = null;
            int first=page*pageSize,limit=first+pageSize;
            foreach (var e in config.Entries.Skip(first).Take(pageSize)) {
                var entry = e;
                var index=chips.Count;
                AddChip(e.Name + " · " + (e.Group ?? (e.Folder ? "文件夹" : "应用"))+(e.Folder?"  ·  Shift + 单击预览":""), Windows.GetIcon(e,HoverSize(side,1,Settings.MaxZoom)), e.Folder ? "folder" : "app",
                    previous != null && !String.Equals(e.Group,previous.Group,StringComparison.CurrentCultureIgnoreCase), delegate {
                        if(entry.Folder && !entry.ShellApp && ModifierKeys==Keys.Shift) {
                            var chip=chips[index];var anchor=LauncherAnchor(Bounds,chip.RectangleToScreen(chip.ClientRectangle),vertical);
                            new FolderFan(Store.LaunchPath(entry),anchor,vertical).Show(this);
                        } else {
                            if(entry.Folder || ModifierKeys==Keys.Shift){Windows.Open(entry);return;}
                            HashSet<string> keys;
                            if(groups==null || entry.Id==null || !groups.TryGetValue(entry.Id,out keys))keys=Windows.PinnedTargets(new[]{entry});
                            BeginWindowMotion(chips[index]);
                            if(Windows.SwitchPin(keys,windowMotion))return;
                            windowMotion.Launch();
                            try{Windows.Open(entry);}catch{windowMotion.Dispose();throw;}
                        }
                    },entry);
                previous = e;
            }
            if(config.ShowRunning)for(int i=Math.Max(first,config.Entries.Count);i<Math.Min(limit,config.Entries.Count+running.Count);i++) {
                var task=running[i-config.Entries.Count];
                int taskIndex=chips.Count;
                AddChip(task.Name+" · 正在运行",task.Icon==null?null:(Bitmap)task.Icon.Clone(),"task",i==Math.Max(first,config.Entries.Count) && chips.Count>0,
                    delegate{BeginWindowMotion(chips[taskIndex]);if(!Windows.SwitchTask(task,windowMotion))QueueTasks();});
            }
            int start=config.Entries.Count+(config.ShowRunning?running.Count:0);
            var commands=config.DockActions;
            for(int i=Math.Max(start,first);i<Math.Min(limit,start+commands.Length);i++){
                var command=commands[i-start];
                AddChip(command.Label(config.HideTaskbar),null,command.Icon,i==start && chips.Count>0,()=>command.Run(app.PeekTaskbar,config.HideTaskbar));
            }
            if (pages > 1) AddChip("下一页（" + (page+1) + "/" + pages + "）", null, "right", false, () => Turn(1));
            bool firstStatus=true;
            foreach(var kind in DockStatus.Kinds(config)){
                Chip button=null;bool divider=firstStatus && chips.Count>0;
                if(kind=="controls")button=AddChip("控制中心 · 网络、音量、电源",null,kind,divider,()=>ToggleCenter(button),statusChip:true);
                else if(kind=="tray")button=AddChip("显示隐藏的托盘图标",null,kind,divider,()=>ToggleTray(StatusAnchor(button)),statusChip:true);
                else button=AddChip("日期与日历",null,kind,divider,()=>Windows.Shortcut(Keys.LWin,Keys.N),statusChip:true);
                firstStatus=false;
            }
            Size = layout.Size;
            Reposition();
            ResumeLayout();ResetStatusWatch();if(Visible)RenderLayer();
        }
        public void ShowAtDesktopLayer() {
            UpdateLayer();
            Show();
            UpdateLayer();
        }
        internal void UpdateLayer() {
            if(OnTaskbar && (app.Bars==null || !app.Bars.Active))Windows.PlaceOnTaskbar(Handle);
            else Windows.PlaceAboveDesktop(Handle);
        }
        internal void LowerForTaskbar(){if(Visible)Windows.PlaceAboveDesktop(Handle);}
        internal void HideForWindow() {
            Hide();
            if(IsHandleCreated)Windows.PlaceAboveDesktop(Handle);
        }
        internal static int TaskbarHeight(Rectangle monitor,Rectangle work,bool vertical,bool align) {
            int gap=monitor.Bottom-work.Bottom;
            return !vertical && align && gap>=28 ? gap : 0;
        }
        public void Reposition() {
            var c=app.Store.Config;var screen=Screen.PrimaryScreen;
            var work=Windows.LiveArea(screen);
            bool flush=c.AlignTaskbar && c.HideTaskbar && work.Bottom==screen.Bounds.Bottom;
            Location=Position(work,Size,c.OffsetX,c.OffsetY,vertical,TaskbarHeight(screen.Bounds,work,vertical,c.AlignTaskbar),flush);
            liftDirection=(vertical?Left+Width/2<screen.Bounds.Left+screen.Bounds.Width/2:Top+Height/2<screen.Bounds.Top+screen.Bounds.Height/2)?1:-1;
        }
        internal static Point Position(Rectangle work, Size size, int x, int y,bool vertical=false,int taskbarHeight=0,bool flush=false) {
            int maxX = Math.Max(work.Left, work.Right - size.Width), maxY = Math.Max(work.Top, work.Bottom - size.Height);
            long left = (vertical ? work.Left+9 : work.Left + (work.Width-size.Width)/2) + (long)x;
            long top = (vertical ? work.Top+(work.Height-size.Height)/2 : work.Bottom - size.Height - 9) + (long)y;
            if(!vertical && (taskbarHeight>0 || flush))top=maxY=work.Bottom+taskbarHeight-size.Height;
            return new Point((int)Math.Max(work.Left,Math.Min(maxX,left)), (int)Math.Max(work.Top,Math.Min(maxY,top)));
        }
        private void Turn(int delta) {
            if(dragging)return;
            int old = page;
            page = Math.Max(0,page+delta);
            if (old != page) Build();
        }
        private void BeginWindowMotion(Chip chip){
            var box=chip.RectangleToScreen(chip.ClientRectangle);
            int size=Math.Min(box.Width,box.Height);
            windowMotion.Begin(new Rectangle(box.X+(box.Width-size)/2,box.Y+(box.Height-size)/2,size,size),vertical,chip.Image);
        }
        private Chip AddChip(string tooltip, Bitmap bitmap, string kind, bool divider, Action run,Entry entry=null,bool statusChip=false) {
            if(bitmap!=null && kind!="task")using(var raw=bitmap)bitmap=Ui.DockIcon(raw);
            int along=nextSlot,across=(height-side)/2,extent=statusChip?DockStatus.Width(kind,step,vertical):step;
            nextSlot+=extent;
            var chip = new Chip(bitmap,kind,divider,!statusChip && app.Store.Config.AnimateDock ? animation : null,statusChip) { Bounds = vertical?new Rectangle(across,along,side,extent):new Rectangle(along,across,extent,side), ContextMenuStrip = menu, AllowDrop = true, AccessibleName = tooltip, AccessibleRole = AccessibleRole.PushButton };
            chip.DragEnter += ControlPanel.DragInto; chip.DragDrop += DropPaths;
            chip.Pin=entry;
            chip.MouseDown+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left){pressed=chip;startPoint=chip.PointToScreen(e.Location);}};
            chip.MouseMove+=DragPin;
            chip.MouseClick += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left && pressed==chip && !dragging) Ui.Try(this,run); };
            chip.MouseUp+=ReleasePin;
            chip.MouseCaptureChanged+=delegate {if(!chip.Capture && pressed==chip)CancelDrag();};
            tips.SetToolTip(chip,tooltip); chips.Add(chip); Controls.Add(chip);return chip;
        }
        private QuickControls center;
        private IntPtr trayFlyout;
        private int trayRevision;
        private bool trayPending;
        private Rectangle StatusAnchor(Control button){return LauncherAnchor(Bounds,button.RectangleToScreen(button.ClientRectangle),vertical);}
        private void CloseTray(){++trayRevision;Windows.CloseTray(trayFlyout);trayFlyout=IntPtr.Zero;}
        private async void ToggleTray(Rectangle anchor){
            var open=Windows.TrayFlyout();
            if(open!=IntPtr.Zero && (open==trayFlyout || trayPending)){trayFlyout=open;CloseTray();return;}
            if(trayPending){CloseTray();return;}
            if(center!=null)center.Close();
            if(open!=IntPtr.Zero){trayFlyout=open;Windows.PositionTray(open,anchor,vertical);return;}
            int revision=++trayRevision;trayPending=true;
            try{
                using(var opening=new Windows.TrayOpening(anchor,vertical)){
                    int owner=app.Bars==null?0:app.Bars.HiddenOwner;
                    bool invoked=await System.Threading.Tasks.Task.Run(()=>Windows.InvokeTray(owner));
                    if(invoked){
                        opening.Finish(Windows.TrayFlyout());
                        var ready=opening.Ready.Task;
                        if(await System.Threading.Tasks.Task.WhenAny(ready,System.Threading.Tasks.Task.Delay(450))!=ready)
                            opening.Finish(Windows.TrayFlyout());
                        if(ready.IsCompleted){
                            open=ready.Result;
                            if(IsDisposed || !Visible || revision!=trayRevision)Windows.CloseTray(open);
                            else trayFlyout=open;
                            return;
                        }
                    }
                    if(!IsDisposed && Visible && revision==trayRevision){
                        var chip=chips.FirstOrDefault(c=>c.StatusChip && c.Kind=="tray");
                        if(chip!=null)tips.Show("Windows 没有可用的隐藏托盘面板",chip,0,-28,2400);
                    }
                }
            }catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
            finally{trayPending=false;}
        }
        private void ToggleCenter(Chip button) {
            if(center!=null){center.Dismiss();return;}
            CloseTray();
            var anchor=StatusAnchor(button);
            var popup=new QuickControls(anchor,vertical);
            popup.ShowBar=app.PeekTaskbar;
            popup.ShowTray=()=>ToggleTray(anchor);
            popup.BarHidden=app.Bars!=null && app.Bars.Active;
            popup.Configure(app.Store.Config);
            center=popup;
            popup.Disposed+=delegate{if(center==popup)center=null;if(rescan)QueueTasks();};
            Windows.Present(popup);
        }

        [DllImport("user32.dll",EntryPoint="GetAsyncKeyState")] private static extern short EscapeDown(int key);
        private Chip pressed;
        private Point startPoint,dragPoint;
        private bool dragging;
        private int dropIndex=-1;
        private int DropAt(Point pt) {
            if(!ClientRectangle.Contains(pt))return -1;
            int along=vertical?pt.Y:pt.X;
            if(along<pad)return -1;
            int index=(along-pad)/step;
            return index<chips.Count && chips[index].Pin!=null?index:-1;
        }
        private void DragPin(object sender,MouseEventArgs e) {
            if(pressed!=sender || pressed.Pin==null || !app.Store.Config.DragPins || (e.Button&MouseButtons.Left)==0)return;
            Point point=pressed.PointToScreen(e.Location);
            if(!dragging) {
                var threshold=SystemInformation.DragSize;
                if(Math.Abs(point.X-startPoint.X)<threshold.Width && Math.Abs(point.Y-startPoint.Y)<threshold.Height)return;
                dragging=true;tips.Active=false;animation.Start();
            }
            dragPoint=PointToClient(point);dropIndex=DropAt(dragPoint);dragDirty=true;
        }
        private void CancelDrag() {
            var chip=pressed;pressed=null;
            if(dragging){dragging=false;dropIndex=-1;tips.Active=true;if(Visible && !Disposing)RenderLayer();}
            if(chip!=null && !chip.IsDisposed && chip.Capture)chip.Capture=false;
            if(rescan)QueueTasks();
        }
        private void ReleasePin(object sender,MouseEventArgs e) {
            if(pressed!=sender || e.Button!=MouseButtons.Left)return;
            var moved=pressed.Pin;
            int target=dragging && EscapeDown(27)>=0?DropAt(PointToClient(pressed.PointToScreen(e.Location))):-1;
            int delta=target<0?0:target-chips.IndexOf(pressed);
            CancelDrag();
            if(delta!=0)Ui.Try(this,()=>app.Reorder(moved,delta));
        }
        private Bitmap DragFrame() {
            var result=(Bitmap)plate.Clone();int start=chips.IndexOf(pressed);
            using(var g=Graphics.FromImage(result)) {
                for(int i=0;i<chips.Count;i++) {
                    if(i==start && dropIndex>=0)continue;
                    int at=i;
                    if(dropIndex>=0 && i>start && i<=dropIndex)at--;
                    if(dropIndex>=0 && i<start && i>=dropIndex)at++;
                    var slot=chips[at];var s=g.Save();g.TranslateTransform(slot.Left,slot.Top);
                    chips[i].Draw(g,0,false);g.Restore(s);
                }
                if(dropIndex>=0) {
                    var target=chips[dropIndex];
                    using(var rim=new Pen(Color.FromArgb(210,205,241,255),2.4f){StartCap=LineCap.Round,EndCap=LineCap.Round}) {
                        if(vertical)g.DrawLine(rim,Width-6,target.Top+step/3,Width-6,target.Bottom-step/3);
                        else g.DrawLine(rim,target.Left+step/3,Height-6,target.Right-step/3,Height-6);
                    }
                    g.TranslateTransform(vertical?pressed.Left:dragPoint.X-pressed.Width/2,vertical?dragPoint.Y-pressed.Height/2:pressed.Top);
                    pressed.Draw(g,app.Store.Config.HoverZoom,false);
                }
            }
            return result;
        }
        // A premultiplied surface lets the wallpaper show through the plate without fading the icons.
        internal Bitmap Frame() {
            if (plate == null || plate.Size != Size) {
                ClearFrames();
                plate = new Bitmap(Width,Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(plate)){
                    Ui.PaintGlass(g,ClientRectangle,glass,chips.Any(c=>c.StatusChip));
                }
            }
            if(idle==null){
                idle = (Bitmap)plate.Clone();
                using (var g = Graphics.FromImage(idle)) foreach (var chip in chips) {
                    var state = g.Save(); g.TranslateTransform(chip.Left,chip.Top); chip.Draw(g,0); g.Restore(state);
                }
            }
            if(dragging)return DragFrame();
            var image = (Bitmap)idle.Clone();
            using (var g = Graphics.FromImage(image)) {
                foreach (var chip in chips) {
                    if (!chip.Enlarged) continue;
                    var state = g.Save();
                    var strip = vertical?new Rectangle(0,chip.Top,Width,chip.Height):new Rectangle(chip.Left,0,chip.Width,Height);
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImage(plate,strip,strip,GraphicsUnit.Pixel);
                    g.CompositingMode = CompositingMode.SourceOver;
                    g.TranslateTransform(chip.Left,chip.Top); chip.Draw(g,app.Store.Config.HoverZoom); g.Restore(state);
                }
            }
            return image;
        }
        [DllImport("user32.dll",SetLastError=true)] private static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr dst,ref Point pos,ref Size size,IntPtr src,ref Point origin,int key,ref uint blend,int flags);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc,IntPtr value);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr value);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        internal bool RenderLayer() {
            if (!IsHandleCreated || IsDisposed) return false;
            if(chips.Count==0) {
                // With only temporary tasks enabled, clear the last closed app
                // without hiding the window that receives shell notifications.
                using(var empty=new Bitmap(1,1))return PresentLayer(this,empty);
            }
            using (var frame = Frame())return PresentLayer(this,frame);
        }
        internal static bool PresentLayer(Form host,Bitmap frame) {
                var bitmap = frame.GetHbitmap(Color.FromArgb(0));
                var dc = CreateCompatibleDC(IntPtr.Zero); var previous = SelectObject(dc,bitmap);
                try {
                    var pos = host.Location; var size = frame.Size; var origin = Point.Empty;
                    uint blend = 0x01ff0000; // AC_SRC_OVER, 255, AC_SRC_ALPHA
                    return UpdateLayeredWindow(host.Handle,IntPtr.Zero,ref pos,ref size,dc,ref origin,0,ref blend,2);
                } finally { SelectObject(dc,previous); DeleteObject(bitmap); DeleteDC(dc); }
        }
        protected override void Dispose(bool disposing) { if (disposing) { CloseTray();statusTimer.Dispose();if(center!=null)center.Dispose();DisposeIcons(running);running.Clear();tasksChanged.Dispose();lateWindow.Dispose();animation.Dispose(); ClearFrames(); tips.Dispose(); menu.Dispose(); } base.Dispose(disposing); }

        internal static int HoverSize(int side,float progress,int zoom) {
            return (int)Math.Round(side*.72*(1+progress*zoom/100));
        }
        private sealed class Chip : Control {
            internal Entry Pin;
            private readonly Bitmap bitmap;
            internal Bitmap Image {get{return bitmap;}}
            private readonly string kind;
            internal string Kind {get{return kind;}}
            internal readonly bool StatusChip;
            private readonly bool divider;
            private readonly Color light = Ui.Ink;
            private readonly FrameTimer motion;
            private HoverSpring spring;
            public bool Enlarged { get { return spring.Active; } }
            public Chip(Bitmap bitmap, string kind, bool divider, FrameTimer motion,bool statusChip) {
                StatusChip=statusChip;
                this.motion = motion; this.bitmap = bitmap; this.kind = kind; this.divider = divider;
                // Two quick presses should minimize and restore, not swallow the second click.
                if(kind=="app" || kind=="task")SetStyle(ControlStyles.StandardDoubleClick,false);
                Cursor = Cursors.Hand; SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint,true);
                BackColor = Color.Transparent;
            }

            private void Aim(float value) {
                var dock=Parent as Dock;
                if(motion==null || dock==null || !Visible || dock.app.Store.Config.HoverZoom==0 || !Motion.Allowed) {
                    ResetMotion();return;
                }
                if(spring.Aim(value))motion.Start();
            }
            public void ResetMotion(){spring=new HoverSpring();}
            public bool Advance(){return spring.Advance();}
            protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);Aim(1);}
            protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);Aim(0);}
            public void Draw(Graphics g,int zoom,bool separators=true) {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                var dock=(Dock)Parent;bool vertical=dock.vertical;
                spring.DrawDrop(g,Width/2,Height/2,dock.height,zoom,vertical,dock.liftDirection);
                var icon=spring.IconBounds(Width/2,Height/2,Math.Min(Width,Height),zoom,vertical,dock.liftDirection,dock.height);
                if (divider && separators) using(var pen = new Pen(Color.FromArgb(kind=="task"?130:56,28,45,78),kind=="task"?2f:1f)) {
                    if(vertical)g.DrawLine(pen,Width/5,0,Width*4/5,0);else g.DrawLine(pen,0,Height/5,0,Height*4/5);
                }
                if(StatusChip){var snapshot=dock.status;snapshot.Draw(g,kind,ClientRectangle);return;}
                if(kind=="task" || Pin!=null && dock.OpenPins.Contains(Pin.Id))Studio.RunningFilm(g,ClientRectangle);
                if (bitmap != null) {g.PixelOffsetMode=PixelOffsetMode.Half;g.DrawImage(bitmap,icon);}
                else { var state = g.Save();g.TranslateTransform(icon.Left+icon.Width*.5f,icon.Top+icon.Height*.5f);g.ScaleTransform(icon.Width/36f,icon.Height/36f); DrawSymbol(g,0,0); g.Restore(state); }
            }
            private void DrawSymbol(Graphics g,int x,int y) {
                using(var brush = new SolidBrush(light)) using(var pen = new Pen(light,2) { StartCap = LineCap.Round,EndCap = LineCap.Round }) {
                    if (kind == "catalog") {
                        Studio.Mark(g);
                    }
                    else if(kind.Length==1)SystemAction.Draw(g,kind);
                    else if(kind == "left" || kind == "right") {
                        if(((Dock)Parent).vertical)g.RotateTransform(90);
                        int dir = kind == "left" ? -1 : 1; g.DrawLines(pen,new[] { new Point(x-dir*3,y-6),new Point(x+dir*3,y),new Point(x-dir*3,y+6) });
                    } else if(kind == "folder") {
                        using (var gold = new SolidBrush(Color.FromArgb(255,190,105))) { g.FillRectangle(gold,x-13,y-9,11,4); using(var p = Ui.Round(new Rectangle(x-13,y-6,26,16),3)) g.FillPath(gold,p); }
                    } else { using(var p = Ui.Round(new Rectangle(x-11,y-11,22,22),4)) g.DrawPath(pen,p); g.DrawLine(pen,x-9,y-5,x+9,y-5); }
                }
            }
            protected override void Dispose(bool disposing) { if (disposing && bitmap != null) bitmap.Dispose(); base.Dispose(disposing); }
        }
    }
}
