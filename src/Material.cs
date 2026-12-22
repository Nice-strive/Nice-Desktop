using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Runtime.InteropServices;

namespace DeskHarbor {
    internal sealed partial class ControlPanel {
        protected override CreateParams CreateParams {get{var p=base.CreateParams;p.Style&=~0x00c00000;return p;}}
        private const int NcCalcSize=0x83, NcHitTest=0x84, HtCaption=2, HtTop=12;
        [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp);
        private bool restoringFrame;
        // After Windows has already restored the outer bounds, WinForms tries to
        // inflate the client rect a second time, using a standard caption.
        protected override void SetBoundsCore(int x,int y,int width,int height,BoundsSpecified specified) {
            if(restoringFrame && WindowState==FormWindowState.Normal && width==Width && height==base.SizeFromClientSize(ClientSize).Height)
                height=Height;
            base.SetBoundsCore(x,y,width,height,specified);
        }

        // Keep WS_THICKFRAME and the system menu. Only reclaim the caption;
        // the invisible resize borders also determine the maximized work area.
        protected override void WndProc(ref Message m) {
            if(m.Msg==0x24 && m.LParam!=IntPtr.Zero){
                base.WndProc(ref m);
                var screen=Screen.FromHandle(m.HWnd);var work=Windows.LiveArea(screen);
                int inset=Math.Max(0,-Marshal.ReadInt32(m.LParam,16));
                Marshal.WriteInt32(m.LParam,8,work.Width+2*inset);Marshal.WriteInt32(m.LParam,12,work.Height+2*inset);
                Marshal.WriteInt32(m.LParam,16,work.Left-screen.Bounds.Left-inset);Marshal.WriteInt32(m.LParam,20,work.Top-screen.Bounds.Top-inset);return;
            }
            if(m.Msg==0x47 && WindowState!=FormWindowState.Normal && !restoringFrame) { // WM_WINDOWPOSCHANGED
                restoringFrame=true;
                try {base.WndProc(ref m);} finally {restoringFrame=false;}
                return;
            }
            if(m.Msg==NcCalcSize && m.LParam!=IntPtr.Zero) {
                int left=Marshal.ReadInt32(m.LParam),top=Marshal.ReadInt32(m.LParam,4);
                base.WndProc(ref m);
                int inset=IsZoomed(m.HWnd)?Marshal.ReadInt32(m.LParam)-left:0;
                Marshal.WriteInt32(m.LParam,4,top+inset);
                m.Result=IntPtr.Zero;return;
            }
            if(m.Msg==NcHitTest && scaleFactor>0) {
                var pt=PointToClient(new Point(unchecked((int)m.LParam.ToInt64())));
                if(ClientRectangle.Contains(pt)) {
                    int hit=1;
                    if(pt.Y<Px(6) && !IsZoomed(Handle))
                        hit=pt.X<Px(8)?13:pt.X>=ClientSize.Width-Px(8)?14:HtTop;
                    else if(pt.Y<Px(72))hit=HtCaption;
                    m.Result=(IntPtr)hit;return;
                }
            }
            base.WndProc(ref m);
        }
        // WinForms panels have their own HWNDs. Let just the blank parts of
        // the toolbar and brand pass through to the native move/resize loop.
        private sealed class DragSpace : NativeWindow {
            private readonly int height;
            internal DragSpace(Control target,int height) {
                this.height=height;
                target.HandleCreated+=delegate{AssignHandle(target.Handle);};
                target.HandleDestroyed+=delegate{ReleaseHandle();};
                if(target.IsHandleCreated)AssignHandle(target.Handle);
            }
            protected override void WndProc(ref Message m) {
                if(m.Msg==NcHitTest) {
                    var c=Control.FromHandle(Handle);
                    if(c!=null && c.PointToClient(new Point(unchecked((int)m.LParam.ToInt64()))).Y<height) {
                        m.Result=(IntPtr)(-1);return;
                    }
                }
                base.WndProc(ref m);
            }
        }
        private void IntegrateTitleBar(Control pad,TableLayoutPanel header,Control shortcuts) {
            foreach(var c in new Control[]{pad,nav,header,shortcuts,summary})new DragSpace(c,Px(72));
            var buttons=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Anchor=AnchorStyles.Left,Margin=Padding.Empty};
            var minimize=new CaptionButton("最小化","\uE921",Px(44),Px(36));
            var maximize=new CaptionButton("最大化","\uE922",Px(44),Px(36));
            var close=new CaptionButton("关闭","\uE8BB",Px(44),Px(36));
            minimize.Click+=delegate{SystemCommand(0xF020);};
            maximize.Click+=delegate{SystemCommand(IsZoomed(Handle)?0xF120:0xF030);};
            close.Click+=delegate{Close();};
            Resize+=delegate{
                if(WindowState==FormWindowState.Minimized)return;
                bool full=WindowState==FormWindowState.Maximized;
                maximize.AccessibleName=full?"还原":"最大化";
                maximize.Text=full?"\uE923":"\uE922";
            };
            buttons.Controls.AddRange(new Control[]{minimize,maximize,close});
            header.Controls.Add(buttons,2,0);
        }
        private void SystemCommand(int command){SendMessage(Handle,0x112,(IntPtr)command,IntPtr.Zero);}
        private sealed class CaptionButton : Button {
            private static readonly Font Glyph=new Font("Segoe MDL2 Assets",9f);
            private bool hover;
            internal CaptionButton(string name,string symbol,int width,int height) {
                AccessibleName=name;Text=symbol;Font=Glyph;Size=new Size(width,height);
                DoubleBuffered=true;Margin=Padding.Empty;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
            }
            protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
            protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
            protected override void OnPaint(PaintEventArgs e){
                if(SystemInformation.HighContrast){base.OnPaint(e);return;}
                var g=e.Graphics;Material.Chrome(this,g);g.SmoothingMode=SmoothingMode.AntiAlias;
                bool danger=hover && Text=="\uE8BB";
                if(hover || (Focused && ShowFocusCues)) {
                    using(var shape=Ui.Round(Rectangle.Inflate(ClientRectangle,-2,-1),Height/4))
                    using(var fill=new SolidBrush(danger?Color.FromArgb(201,42,54):Capture?Ui.Line:Ui.Raised))g.FillPath(fill,shape);
                }
                Material.Text(g,Text,Font,danger?Color.White:Ui.Ink,ClientRectangle,true);

            }
        }
    }

    internal static class Material {
        [StructLayout(LayoutKind.Sequential)] private struct Margins { internal int Left,Right,Top,Bottom; }
        [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr h,ref Margins margins);
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h,int key,ref int value,int size);
        [StructLayout(LayoutKind.Sequential)] private struct Accent {internal int State,Flags,Tint,Animation;}
        [StructLayout(LayoutKind.Sequential)] private struct Attribute {internal int Key;internal IntPtr Value;internal UIntPtr Size;}
        [DllImport("user32.dll")] private static extern bool SetWindowCompositionAttribute(IntPtr h,ref Attribute data);
        private static unsafe bool Acrylic(IntPtr hwnd,bool enable){
            // Applying a second full-client DWM frame over this acrylic hides the live background.
            var policy=new Accent{State=enable?4:0,Flags=2,Tint=0x20fffaf6};
            var data=new Attribute{Key=19,Value=(IntPtr)(&policy),Size=(UIntPtr)sizeof(Accent)};
            try{return SetWindowCompositionAttribute(hwnd,ref data);}catch(EntryPointNotFoundException){return false;}
        }
        // No screen capture or background polling. Prefer live acrylic, with the
        // documented system backdrop as fallback when the accent API is unavailable.
        internal static bool Apply(Form form,bool enable) {
            if(!form.IsHandleCreated || form.Disposing || Environment.OSVersion.Version.Build<22621)return false;
            int type=1,round=2,dark=0;
            DwmSetWindowAttribute(form.Handle,20,ref dark,4);
            var m=new Margins();
            DwmSetWindowAttribute(form.Handle,33,ref round,4);
            DwmSetWindowAttribute(form.Handle,38,ref type,4);
            DwmExtendFrameIntoClientArea(form.Handle,ref m);
            if(Acrylic(form.Handle,enable) || !enable)return enable;
            type=3;m.Left=-1;
            if(DwmSetWindowAttribute(form.Handle,38,ref type,4)!=0)return false;
            return DwmExtendFrameIntoClientArea(form.Handle,ref m)==0 && enable;
        }
        internal sealed class Group : Panel {internal Group(){DoubleBuffered=ResizeRedraw=true;}}
        internal static void Chrome(Control c,Graphics g,bool printing=false) {
            Control root=c;int x=0,y=0;
            Rectangle group=Rectangle.Empty;int sidebarEdge=-1;
            while(root.Parent!=null){
                if(root is Group)group=new Rectangle(-x,-y,root.Width,root.Height);
                if(root is Sidebar)sidebarEdge=root.Width-x-1;
                x+=root.Left;y+=root.Top;root=root.Parent;
            }
            var catalog=root as Catalog;var panel=root as ControlPanel;
            if(catalog==null && panel==null){g.Clear(c.Parent==null?c.BackColor:c.Parent.BackColor);return;}
            bool native=catalog!=null?catalog.Native:panel.NativeGlass;
            var canvas=new Rectangle(-x,-y,root.ClientSize.Width,root.ClientSize.Height);
            Frost(g,canvas,Ui.GlassStrength,native && !printing,sidebarEdge>=0);
            if(sidebarEdge>=0)using(var line=new Pen(Color.FromArgb(30,20,54,96)))g.DrawLine(line,sidebarEdge,-y,sidebarEdge,canvas.Bottom);
            if(!group.IsEmpty)Pane(g,group,18,Ui.GlassStrength);
        }
        internal static void Pane(Graphics g,Rectangle rect,int radius,int strength,bool hover=false){
            if(rect.Width<8 || rect.Height<8)return;
            var saved=g.Save();g.SmoothingMode=SmoothingMode.AntiAlias;
            radius=Math.Min(radius,(Math.Min(rect.Width,rect.Height)-4)/2);
            rect.Inflate(-1,-1);rect.Width--;rect.Height--;
            using(var p=Ui.Round(rect,radius))
            using(var fill=new LinearGradientBrush(rect,Color.FromArgb(255-strength*(hover?6:10)/10,Color.White),Color.FromArgb(255-strength*(hover?9:15)/10,250,252,255),83f))
            using(var outer=new Pen(Color.FromArgb(32,42,63,99),2.2f))
            using(var rim=new LinearGradientBrush(rect,Color.White,Color.FromArgb(95,Color.White),75f))
            using(var edge=new Pen(rim,1.05f)){
                g.DrawPath(outer,p);g.FillPath(fill,p);g.DrawPath(edge,p);
            }
            g.Restore(saved);
        }
        internal static void Frost(Graphics g,Rectangle rect,int strength,bool native,bool sidebar=false) {
            if(rect.Width<=0 || rect.Height<=0)return;
            var saved=g.Save();g.CompositingMode=CompositingMode.SourceCopy;
            int a=native?255-(sidebar?202:145)*strength/100:255;
            using(var fill=new LinearGradientBrush(rect,Color.White,Color.White,72f)){
                fill.InterpolationColors=new ColorBlend{Positions=new[]{0f,.43f,.76f,1f},Colors=new[]{
                    Color.FromArgb(a,sidebar?207:244,235,255),Color.FromArgb(a,sidebar?232:247,sidebar?232:247,255),
                    Color.FromArgb(a,sidebar?214:236,sidebar?223:240,253),Color.FromArgb(a,sidebar?239:253,236,249)}};
                g.FillRectangle(fill,rect);
            }
            g.CompositingMode=CompositingMode.SourceOver;
            if(strength>0)using(var gleam=new LinearGradientBrush(rect,Color.FromArgb(strength,Color.White),Color.Transparent,90f)){
                gleam.Blend=new Blend{Positions=new[]{0f,.008f,.065f,.95f,1f},Factors=new[]{0f,.84f,1f,1f,.72f}};
                g.FillRectangle(gleam,rect);
            }
            g.Restore(saved);
        }
        internal static void Text(Graphics g,string title,Font font,Color color,Rectangle bounds,bool centered=false) {
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using(var ink=new SolidBrush(color))using(var fmt=new StringFormat{Alignment=centered?StringAlignment.Center:StringAlignment.Near,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter})g.DrawString(title,font,ink,bounds,fmt);
        }
    }
    // All five labels and glyphs share one buffered surface. Animate only the
    // highlight underneath; the glyph positions and opacity are invariant.
    internal sealed class Sidebar : Control {
        private readonly string[] names={"外观与动效","Dock 项目","显示规则","桌面收纳","操作说明"};
        private readonly string[] glyphs={"\uE790","\uE7F4","\uE7F8","\uE8B7","\uE82D"};
        private static readonly Font Symbols=new Font("Segoe MDL2 Assets",12f);
        private static readonly Font Brand=new Font("Segoe UI",14f,FontStyle.Bold);
        private readonly Bitmap brandIcon;
        private readonly Tween position,hover,visibility;
        private int current=-1,hot=-1;
        private readonly float scale;
        internal bool Native;
        internal string Detail;
        internal event EventHandler SelectedIndexChanged;
        private int Px(int i){return (int)Math.Round(i*scale);}
        internal int SelectedIndex {
            get{return current;}
            set{
                if(value==current || value<0 || value>=names.Length)return;
                if(current<0)position.Snap(value);else position.To(value,205);
                current=value;AccessibleName="设置 · "+names[current];Invalidate();
                if(SelectedIndexChanged!=null)SelectedIndexChanged(this,EventArgs.Empty);
                if(IsHandleCreated)AccessibilityNotifyClients(AccessibleEvents.Selection,current);
            }
        }
        internal Sidebar(float scale){
            this.scale=scale;DoubleBuffered=ResizeRedraw=true;Margin=Padding.Empty;Dock=DockStyle.Fill;
            using(var stream=typeof(Sidebar).Assembly.GetManifestResourceStream("DeskHarbor.Brand.png"))
            using(var source=Image.FromStream(stream)){
                brandIcon=new Bitmap(Px(38),Px(38),System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using(var g=Graphics.FromImage(brandIcon)){
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.Half;
                    g.DrawImage(source,new Rectangle(Point.Empty,brandIcon.Size));
                }
            }
            SetStyle(ControlStyles.Opaque|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.Selectable,true);
            TabStop=true;AccessibleRole=AccessibleRole.List;position=new Tween(this);hover=new Tween(this);visibility=new Tween(this);
        }
        protected override void Dispose(bool disposing){if(disposing && brandIcon!=null)brandIcon.Dispose();base.Dispose(disposing);}
        private Rectangle Row(double index){return new Rectangle(Px(14),Px(101)+(int)Math.Round(Px(49)*index),Width-Px(28),Px(42));}
        private int Hit(Point point){for(int i=0;i<names.Length;i++)if(Row(i).Contains(point))return i;return -1;}
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);int i=Hit(e.Location);if(hot==i)return;
            Cursor=i<0?Cursors.Default:Cursors.Hand;
            if(i>=0){if(visibility.Value==0)hover.Snap(i);else hover.To(i,135);visibility.To(1,125);}else visibility.To(0,100);
            hot=i;
        }
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hot=-1;visibility.To(0,120);}
        protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left && Hit(e.Location)>=0){Focus();SelectedIndex=Hit(e.Location);}}
        protected override bool IsInputKey(Keys key){return key==Keys.Up || key==Keys.Down || key==Keys.Home || key==Keys.End || base.IsInputKey(key);}
        protected override void OnKeyDown(KeyEventArgs e){
            base.OnKeyDown(e);if(e.KeyCode==Keys.Up)SelectedIndex--;else if(e.KeyCode==Keys.Down)SelectedIndex++;
            else if(e.KeyCode==Keys.Home)SelectedIndex=0;else if(e.KeyCode==Keys.End)SelectedIndex=names.Length-1;else return;
            e.Handled=true;
        }
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
        protected override void WndProc(ref Message m){
            if(m.Msg!=0x317 && m.Msg!=0x318){base.WndProc(ref m);return;}
            bool native=Native;Native=false;
            try{base.WndProc(ref m);}finally{Native=native;}
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;if(Width<Px(64) || Height<20)return;
            if(FindForm() is ControlPanel)Material.Chrome(this,g,!Native);else Material.Frost(g,ClientRectangle,Ui.GlassStrength,Native);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.DrawImageUnscaled(brandIcon,Px(19),Px(17));
            Material.Text(g,Store.Product,Brand,Ui.Ink,new Rectangle(Px(64),Px(14),Width-Px(66),Px(44)));
            if(visibility.Value>0)using(var path=Ui.Round(Row(hover.Value),Px(12)))using(var glow=new SolidBrush(Color.FromArgb((int)(115*visibility.Value),Color.White)))g.FillPath(glow,path);
            var active=Row(position.Value);
            using(var path=Ui.Round(active,Px(12)))using(var fill=new LinearGradientBrush(active,Color.FromArgb(23,127,249),Color.FromArgb(0,98,217),75f))
            using(var edge=new Pen(Focused && ShowFocusCues?Ui.Accent:Color.FromArgb(60,211,234,255),1.25f)){
                g.FillPath(fill,path);g.DrawPath(edge,path);
            }
            for(int i=0;i<names.Length;i++){
                var r=Row(i);var color=Math.Abs(i-position.Value)<.48?Color.White:Ui.Ink;
                Material.Text(g,glyphs[i],Symbols,color,new Rectangle(r.Left+Px(5),r.Y,Px(38),r.Height),true);
                Material.Text(g,names[i],Ui.Bold,color,new Rectangle(r.Left+Px(49),r.Y,r.Width-Px(51),r.Height));
            }
            if(Height>Px(500)){
                using(var pen=new Pen(Color.FromArgb(42,Ui.Ink)))g.DrawLine(pen,Px(23),Height-Px(145),Width-Px(23),Height-Px(145));
                Material.Text(g,"我的 Dock",Ui.Bold,Ui.Ink,new Rectangle(Px(24),Height-Px(132),Width-Px(40),Px(24)));
                Material.Text(g,Detail??"",Ui.Body,Ui.Ink,new Rectangle(Px(24),Height-Px(106),Width-Px(30),Px(23)));
            }
        }
        protected override AccessibleObject CreateAccessibilityInstance(){return new MenuAccess(this);}
        private sealed class MenuAccess : ControlAccessibleObject {
            private readonly Sidebar bar;
            internal MenuAccess(Sidebar bar):base(bar){this.bar=bar;}
            public override int GetChildCount(){return bar.names.Length+bar.Controls.Count;}
            public override AccessibleObject GetChild(int i){
                if(i<0 || i>=GetChildCount())return null;
                if(i>=bar.names.Length)return bar.Controls[i-bar.names.Length].AccessibilityObject;
                return new RowAccess(bar,i);
            }
            public override AccessibleObject GetSelected(){return GetChild(bar.current);}
            public override AccessibleObject HitTest(int x,int y){
                var point=bar.PointToClient(new Point(x,y));var child=bar.GetChildAtPoint(point);
                return child!=null?child.AccessibilityObject:GetChild(bar.Hit(point))??this;
            }
        }
        private sealed class RowAccess : AccessibleObject {
            private readonly Sidebar bar;private readonly int i;
            internal RowAccess(Sidebar bar,int i){this.bar=bar;this.i=i;}
            public override AccessibleObject Parent{get{return bar.AccessibilityObject;}}
            public override string Name{get{return bar.names[i];}set{}}
            public override Rectangle Bounds{get{return bar.RectangleToScreen(bar.Row(i));}}
            public override AccessibleRole Role{get{return AccessibleRole.ListItem;}}
            public override AccessibleStates State{get{return AccessibleStates.Selectable|(bar.current==i?AccessibleStates.Selected:0);}}
            public override string DefaultAction{get{return "切换";}}
            public override void DoDefaultAction(){bar.SelectedIndex=i;}
        }
    }
}
