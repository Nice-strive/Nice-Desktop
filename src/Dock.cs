using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DeskHarbor {
    internal sealed class Dock : Form {
        private readonly Harbor app;
        private readonly ToolTip tips = new ToolTip { InitialDelay = 290, ReshowDelay = 110, AutoPopDelay = 3500, ShowAlways = true };
        private readonly Popup menu = Ui.Menu();
        private readonly List<Chip> chips = new List<Chip>();
        private readonly Timer animation = new Timer { Interval = 16 };
        private readonly Timer prepare = new Timer { Interval = 80 };
        private int step, side, height, pad;
        private bool vertical;
        internal bool OnTaskbar {get;private set;}
        private int page;
        private int glass;
        private Bitmap plate, idle;
        private void ClearFrames() {
            if (idle != null) idle.Dispose();
            if (plate != null) plate.Dispose();
            idle = plate = null;
        }
        internal void ApplyGlass(int strength) {
            if (glass == strength) return;
            glass = strength; ClearFrames(); RenderLayer();
        }

        internal sealed class LayoutInfo {
            public readonly int Step, Side, Pad, PageSize, Pages;
            public readonly Size Size;
            public LayoutInfo(Settings c,int percent,int workWidth,Size basis,int currentPage,bool vertical=false) {
                int fixedCount = c.Catalog ? 1 : 0;
                Pad = (9*percent+50)/100;
                Step = Math.Min((basis.Width*percent+50)/100,Math.Max(1,(workWidth-2*Pad)/(fixedCount+3)));
                Side = Math.Min(Step,(basis.Height*percent+50)/100);
                int capacity = Math.Max(fixedCount+3,(workWidth-2*Pad)/Step);
                int arrows = c.Entries.Count + fixedCount > capacity ? 2 : 0;
                PageSize = capacity-fixedCount-arrows;
                Pages = Math.Max(1,(c.Entries.Count+PageSize-1)/PageSize);
                int count = Math.Min(PageSize,c.Entries.Count-Math.Min(currentPage,Pages-1)*PageSize);
                Size = new Size(Math.Max(1,count+fixedCount+arrows)*Step+2*Pad,Side+(16*percent+50)/100);
                if(vertical)Size=new Size(Size.Height,Size.Width);
            }
        }

        public Dock(Harbor app) {
            this.app = app;
            prepare.Tick+=delegate {
                prepare.Stop();
                if(!Visible || chips.Count==0 || !app.Store.Config.Catalog)return;
                var icon=LauncherAnchor();
                if(icon.Contains(Cursor.Position))app.PrepareLauncher(icon);
            };
            animation.Tick += delegate {
                bool active = false;
                foreach (var chip in chips) active |= chip.Advance();
                RenderLayer();
                if (!active) animation.Stop();
            };
            VisibleChanged += delegate { if (Visible) RenderLayer(); else { animation.Stop(); foreach (var chip in chips) chip.ResetMotion(); } };
            Text = Store.Product + " Dock";
            ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None; BackColor = Ui.Paper;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            menu.Add("\uE713","打开控制面板", delegate { app.ShowSettings(); });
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
            animation.Stop(); prepare.Stop();
            ClearFrames();
            SuspendLayout();
            foreach (var chip in chips) { tips.SetToolTip(chip,null); Controls.Remove(chip); chip.Dispose(); }
            chips.Clear();
            var screen=Screen.PrimaryScreen;
            var work = screen.WorkingArea;
            var config = app.Store.Config;
            if(vertical!=config.VerticalDock)page=0;
            vertical=config.VerticalDock;
            OnTaskbar=TaskbarHeight(screen.Bounds,work,vertical,config.AlignTaskbar)>0;
            var layout = new LayoutInfo(config,config.DockScale,vertical?work.Height:work.Width,Ui.Scale(this,new Size(57,50)),page,vertical);
            step = layout.Step; side = layout.Side; height = vertical?layout.Size.Width:layout.Size.Height; pad = layout.Pad;
            int pageSize = layout.PageSize, pages = layout.Pages;
            page = Math.Min(page,pages-1);
            if (config.Catalog) AddChip("应用与文件 · 搜索和分类", null, "catalog", false,
                () => app.ToggleLauncher(LauncherAnchor()));
            if (pages > 1) AddChip("上一页（" + (page+1) + "/" + pages + "）", null, "left", false, () => Turn(-1));
            Entry previous = null;
            foreach (var e in config.Entries.Skip(page*pageSize).Take(pageSize)) {
                var entry = e;
                AddChip(e.Name + " · " + (e.Group ?? (e.Folder ? "文件夹" : "应用")), Windows.GetIcon(e), e.Folder ? "folder" : "app",
                    previous != null && !String.Equals(e.Group,previous.Group,StringComparison.CurrentCultureIgnoreCase), () => Windows.Open(entry));
                previous = e;
            }
            if (pages > 1) AddChip("下一页（" + (page+1) + "/" + pages + "）", null, "right", false, () => Turn(1));
            Size = layout.Size;
            Reposition();
            ResumeLayout(); RenderLayer();
        }
        public void ShowAtDesktopLayer() {
            UpdateLayer();
            Show();
            UpdateLayer();
        }
        internal void UpdateLayer() {
            if(OnTaskbar)Windows.PlaceOnTaskbar(Handle);
            else Windows.PlaceAboveDesktop(Handle);
        }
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
            Location=Position(screen.WorkingArea,Size,c.OffsetX,c.OffsetY,vertical,TaskbarHeight(screen.Bounds,screen.WorkingArea,vertical,c.AlignTaskbar));
        }
        internal static Point Position(Rectangle work, Size size, int x, int y,bool vertical=false,int taskbarHeight=0) {
            int maxX = Math.Max(work.Left, work.Right - size.Width), maxY = Math.Max(work.Top, work.Bottom - size.Height);
            long left = (vertical ? work.Left+9 : work.Left + (work.Width-size.Width)/2) + (long)x;
            long top = (vertical ? work.Top+(work.Height-size.Height)/2 : work.Bottom - size.Height - 9) + (long)y;
            if(!vertical && taskbarHeight>0)top=maxY=work.Bottom+taskbarHeight-size.Height;
            return new Point((int)Math.Max(work.Left,Math.Min(maxX,left)), (int)Math.Max(work.Top,Math.Min(maxY,top)));
        }
        private void Turn(int delta) {
            int old = page;
            page = Math.Max(0,page+delta);
            if (old != page) Build();
        }
        private void AddChip(string tooltip, Bitmap bitmap, string kind, bool divider, Action run) {
            if (bitmap != null) Ui.ImproveContrast(bitmap,true);
            int along=pad+chips.Count*step, across=(height-side)/2;
            var chip = new Chip(bitmap,kind,divider,app.Store.Config.AnimateDock ? animation : null) { Bounds = vertical?new Rectangle(across,along,side,step):new Rectangle(along,across,step,side), ContextMenuStrip = menu, AllowDrop = true, AccessibleName = tooltip, AccessibleRole = AccessibleRole.PushButton };
            chip.DragEnter += ControlPanel.DragInto; chip.DragDrop += DropPaths;
            if(kind=="catalog") {
                chip.MouseEnter+=delegate { prepare.Start(); };
                chip.MouseLeave+=delegate { prepare.Stop(); };
                chip.MouseDown+=delegate { prepare.Stop(); };
            }
            chip.MouseClick += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Ui.Try(this,run); };
            tips.SetToolTip(chip,tooltip); chips.Add(chip); Controls.Add(chip);
        }
        // A premultiplied surface lets the wallpaper show through the plate without fading the icons.
        internal Bitmap Frame() {
            if (plate == null || plate.Size != Size) {
                ClearFrames();
                plate = new Bitmap(Width,Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(plate)) Ui.PaintGlass(g,ClientRectangle,glass);
                idle = (Bitmap)plate.Clone();
                using (var g = Graphics.FromImage(idle)) foreach (var chip in chips) {
                    var state = g.Save(); g.TranslateTransform(chip.Left,chip.Top); chip.Draw(g,0); g.Restore(state);
                }
            }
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
            if (!IsHandleCreated || chips.Count == 0 || IsDisposed) return false;
            using (var frame = Frame()) {
                var bitmap = frame.GetHbitmap(Color.FromArgb(0));
                var dc = CreateCompatibleDC(IntPtr.Zero); var previous = SelectObject(dc,bitmap);
                try {
                    var pos = Location; var size = Size; var origin = Point.Empty;
                    uint blend = 0x01ff0000; // AC_SRC_OVER, 255, AC_SRC_ALPHA
                    return UpdateLayeredWindow(Handle,IntPtr.Zero,ref pos,ref size,dc,ref origin,0,ref blend,2);
                } finally { SelectObject(dc,previous); DeleteObject(bitmap); DeleteDC(dc); }
            }
        }
        protected override void Dispose(bool disposing) { if (disposing) { prepare.Dispose(); animation.Dispose(); ClearFrames(); tips.Dispose(); menu.Dispose(); } base.Dispose(disposing); }

        internal static int HoverSize(int side,float progress,int zoom) {
            return (int)Math.Round(side*.72*(1+progress*zoom/100));
        }
        private sealed class Chip : Control {
            private readonly Bitmap bitmap;
            private readonly string kind;
            private readonly bool divider;
            private readonly Color light = Color.FromArgb(225,237,253);
            private readonly Timer motion;
            private float progress, goal, origin;
            private long started;
            public bool Enlarged { get { return progress > 0; } }
            public Chip(Bitmap bitmap, string kind, bool divider, Timer motion) {
                this.motion = motion; this.bitmap = bitmap; this.kind = kind; this.divider = divider;
                Cursor = Cursors.Hand; SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint,true);
                BackColor = Color.Transparent;
            }
            private void Aim(float value) {
                if(goal==value)return;
                origin=progress; goal=value; started=Motion.Now;
                var dock = Parent as Dock;
                if (motion != null && dock != null && dock.app.Store.Config.HoverZoom > 0 && Motion.Allowed && Visible) motion.Start();
                else ResetMotion();
            }
            public void ResetMotion() { goal = progress = 0; }
            public bool Advance() {
                if (progress == goal) return false;
                double t=Motion.Milliseconds(started)/(goal>origin?155:115);
                progress = t>=1 ? goal : origin+(goal-origin)*(float)Motion.Spring(t);
                return progress != goal;
            }
            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Aim(1); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Aim(0); }
            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if(e.Button==MouseButtons.Left)Aim(.48f); }
            protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if(!IsDisposed)Aim(ClientRectangle.Contains(e.Location)?1:0); }
            public void Draw(Graphics g,int zoom) {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                bool vertical=((Dock)Parent).vertical;
                int cx = Width / 2, iconSize = HoverSize(Math.Min(Width,Height),progress,zoom);
                int cy = Height / 2, top = cy-iconSize/2;
                if (divider) using(var pen = new Pen(Color.FromArgb(113,136,173))) {
                    if(vertical)g.DrawLine(pen,10,0,Width-10,0);else g.DrawLine(pen,0,10,0,Height-10);
                }
                if (bitmap != null) g.DrawImage(bitmap,cx-iconSize/2,top,iconSize,iconSize);
                else { var state = g.Save(); g.TranslateTransform(cx,cy); g.ScaleTransform(iconSize/36f,iconSize/36f); DrawSymbol(g,0,0); g.Restore(state); }
            }
            private void DrawSymbol(Graphics g,int x,int y) {
                using(var brush = new SolidBrush(light)) using(var pen = new Pen(light,2) { StartCap = LineCap.Round,EndCap = LineCap.Round }) {
                    if (kind == "catalog") {
                        Studio.Mark(g);
                    }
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
