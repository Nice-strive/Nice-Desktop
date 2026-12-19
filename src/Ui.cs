using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DeskHarbor {
    internal static class Ui {
        private static readonly Color PlateTop = Color.FromArgb(34,51,77), PlateBottom = Color.FromArgb(8,14,29), Rim = Color.FromArgb(188,225,255);
        public static readonly Color Paper = Color.FromArgb(235,242,250), Surface = Color.White, Raised = Color.FromArgb(239,245,252), Line = Color.FromArgb(215,226,239);
        private static Color BlendColors(Color a,Color b,int percent) {
            return Color.FromArgb(a.R+(b.R-a.R)*percent/100,a.G+(b.G-a.G)*percent/100,a.B+(b.B-a.B)*percent/100);
        }
        public static readonly Color Ink = Color.FromArgb(16,32,57), Muted = Color.FromArgb(79,99,125), Blue = Color.FromArgb(25,95,212), Accent = Color.FromArgb(18,80,182);
        internal static int GlassStrength = 60;
        [DllImport("user32.dll")] private static extern int FillRect(IntPtr dc,ref Rectangle bounds,IntPtr brush);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateSolidBrush(int rgb);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr value);
        // Use the same GDI background as native controls. GDI+ opaque clears leave dark blocks on acrylic.
        private static void ClearSurface(Graphics g,Rectangle bounds,Color color) {
            var rect = new Rectangle(bounds.X,bounds.Y,bounds.Right,bounds.Bottom);
            var dc = g.GetHdc(); var brush = CreateSolidBrush(ColorTranslator.ToWin32(color));
            try { FillRect(dc,ref rect,brush); } finally { DeleteObject(brush); g.ReleaseHdc(dc); }
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct BlurRegion { public int Flags,Enabled; public IntPtr Region; public int Transition; }
        [DllImport("dwmapi.dll")]
        private static extern int DwmEnableBlurBehindWindow(IntPtr window,ref BlurRegion region);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateRoundRectRgn(int left,int top,int right,int bottom,int width,int height);
        internal static bool GridMaterial(Form owner, Rectangle rect, bool enable) {
            var region=new BlurRegion{Flags=enable?3:1,Enabled=enable?1:0};
            if(enable) {
                region.Region=CreateRoundRectRgn(rect.Left,rect.Top,rect.Right+1,rect.Bottom+1,26,26);
                if(region.Region==IntPtr.Zero)return false;
            }
            try {return DwmEnableBlurBehindWindow(owner.Handle,ref region)==0 && enable;}
            finally {if(region.Region!=IntPtr.Zero)DeleteObject(region.Region);}
        }
        public static void Glass(Form form,int strength) {
            strength = SystemInformation.HighContrast ? 0 : strength;
            GlassStrength = strength;
            // Window opacity fades every child, including application icons. Let Windows
            // composite the material behind the client instead, keeping foreground pixels intact.
            form.BackColor = strength==0 ? Paper : BlendColors(Paper,Color.FromArgb(218,232,249),strength);
            form.Invalidate(true);
        }
        private static int GlassAlpha(int strength) { return 255-2*strength; }
        private static void Frost(Graphics g,GraphicsPath shape,Rectangle bounds,int strength) {
            if(strength<=0) { g.FillPath(Brushes.White,shape); return; }
            using (var fill=new LinearGradientBrush(bounds,Surface,BlendColors(Surface,Color.FromArgb(198,222,250),strength/2),85f))
            using (var edge=GlassEdge(bounds,strength))
            using (var pen=new Pen(edge,1.6f)) {
                fill.Blend=new Blend { Positions=new[]{0f,.08f,.56f,.94f,1f},Factors=new[]{0f,.15f,.88f,.48f,1f} };
                g.FillPath(fill,shape); g.DrawPath(pen,shape);
            }
        }
        private static LinearGradientBrush GlassEdge(Rectangle bounds,int glass) {
            return new LinearGradientBrush(bounds,Color.FromArgb(35+glass*2,Color.White),Color.FromArgb(22+glass/2,Rim),73f);
        }
        internal static void PaintGlass(Graphics g,Rectangle bounds,int glass) {
            if (bounds.Width < 16 || bounds.Height < 16) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int alpha = GlassAlpha(glass);
            int radius = Math.Min(32,Math.Min(bounds.Width,bounds.Height)*39/100);
            using (var shape = Round(new Rectangle(1,1,bounds.Width-3,bounds.Height-3),radius))
            using (var fill = new LinearGradientBrush(bounds,Color.FromArgb(alpha,PlateTop),Color.FromArgb(alpha+glass/4,PlateBottom),90f))
            using (var edge = GlassEdge(bounds,glass))
            using (var outline = new Pen(edge,Math.Min(bounds.Width,bounds.Height)>160 ? 2.6f : 1.4f)) {
                g.FillPath(fill,shape);
                if (glass > 0) {
                    using (var shine = new LinearGradientBrush(bounds,Color.FromArgb(glass*2/3,Color.White),Color.FromArgb(0,Color.White),90f)) {
                        shine.Blend = new Blend { Positions = new[]{0f,.14f,.52f,1f}, Factors = new[]{0f,.58f,1f,.82f} };
                        g.FillPath(shine,shape);
                    }
                    using (var inner = Round(new Rectangle(3,3,bounds.Width-7,bounds.Height-7),radius-2))
                    using (var rim = new Pen(Color.FromArgb(glass/3,Color.White),1.7f)) g.DrawPath(rim,inner);
                    using(var glint=new LinearGradientBrush(bounds,Color.Transparent,Color.White,12f)) {
                        glint.InterpolationColors=new ColorBlend { Positions=new[]{0f,.24f,.6f,1f}, Colors=new[]{Color.FromArgb(glass,192,235,255),Color.Transparent,Color.Transparent,Color.FromArgb(glass/2,153,200,255)} };
                        g.FillPath(glint,shape);
                    }
                }
                g.DrawPath(outline,shape);
            }
        }
        internal sealed class GlassCard : Panel {
            public GlassCard() { DoubleBuffered=ResizeRedraw = true; BackColor = Surface; }
            protected override void OnPaint(PaintEventArgs e) {
                base.OnPaint(e);
                if (Width<68 || Height<68 || GlassStrength==0) return;
                var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias;
                using (var shape=Round(new Rectangle(1,1,Width-3,Height-3),18))
                using (var brush=new LinearGradientBrush(ClientRectangle,Color.FromArgb(GlassStrength*2,Color.White),Color.FromArgb(GlassStrength,Color.LightSteelBlue),72f))
                using (var pen=new Pen(brush,1.5f)) {
                    using(var glow=new LinearGradientBrush(ClientRectangle,Color.Transparent,Color.White,32f)) {
                        glow.InterpolationColors=new ColorBlend{Positions=new[]{0f,.06f,.36f,.79f,1f},Colors=new[]{Color.FromArgb(GlassStrength,198,231,255),Surface,Surface,Surface,Color.FromArgb(GlassStrength,183,220,255)}};
                        g.FillPath(glow,shape);
                    }
                    g.DrawPath(pen,shape);
                }
            }
        }
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr handle,int key,ref int value,int size);
        [System.Runtime.InteropServices.DllImport("uxtheme.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr handle,string theme,string id);
        private static void Theme(Control parent) {
            foreach (Control c in parent.Controls) {
                var combo = c as ComboBox;
                if (combo != null) combo.FlatStyle = FlatStyle.Flat;
                if (c is TextBox || combo != null || c is NumericUpDown) { c.BackColor = Raised; c.ForeColor = Ink; }
                if (c is ListView || c is ListBox || c is RichTextBox || c is ScrollableControl && ((ScrollableControl)c).AutoScroll) {
                    if (c is ListView || c is ListBox && ((ListBox)c).DrawMode == DrawMode.Normal) { c.BackColor = Surface; c.ForeColor = Ink; }
                    if (!SystemInformation.HighContrast) {
                        if (c.IsHandleCreated) SetWindowTheme(c.Handle,"Explorer",null);
                        c.HandleCreated += delegate { SetWindowTheme(c.Handle,"Explorer",null); };
                    }
                }
                if (c is Panel && !(c is SearchField)) Theme(c);
            }
        }
        // The Windows cue banner always uses a dim system color. Draw only the empty
        // prompt ourselves; the native edit keeps its caret, IME and selection behavior.
        internal sealed class SearchInput : TextBox {
            private const int PaintMessage=0x0F, PrintClient=0x318, StartComposition=0x10D, EndComposition=0x10E;
            private bool composing,empty=true;
            protected override void WndProc(ref Message m) {
                if(m.Msg==StartComposition) {composing=true;Invalidate();}
                base.WndProc(ref m);
                if(m.Msg==EndComposition) {composing=false;Invalidate();}
                if((m.Msg!=PaintMessage && m.Msg!=PrintClient) || composing || !IsHandleCreated || TextLength!=0)return;
                using(var g=m.WParam==IntPtr.Zero?CreateGraphics():Graphics.FromHdc(m.WParam)) {
                    var box=ClientRectangle;
                    box.X+=2;box.Width=Math.Max(1,box.Width-2);
                    TextRenderer.DrawText(g,"搜索应用或文件",Font,box,ForeColor,TextFormatFlags.VerticalCenter|
                        TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding);
                }
            }
            protected override void OnTextChanged(EventArgs e) {
                bool nowEmpty=TextLength==0;
                if(nowEmpty!=empty) {empty=nowEmpty;Invalidate();}
                base.OnTextChanged(e);
            }
        }
        internal sealed class SearchField : Panel {
            private readonly SearchInput input;
            private readonly int inset, hintWidth;
            private static readonly Color Tint=Color.FromArgb(38,116,134,159);
            [DllImport("user32.dll")]
            private static extern bool SetLayeredWindowAttributes(IntPtr window,uint key,byte opacity,uint flags);
            // GDI edit text clears alpha in the catalog's DWM surface. Composite the
            // whole field, including the native edit and caret, as one opaque child.
            protected override CreateParams CreateParams {
                get {var cp=base.CreateParams;cp.ExStyle|=0x80000;return cp;}
            }
            protected override void OnHandleCreated(EventArgs e) {
                base.OnHandleCreated(e);
                SetLayeredWindowAttributes(Handle,0,255,2);
            }
            internal SearchField(SearchInput search) {
                input=search;
                Dock=DockStyle.Fill;Margin=new Padding(0,0,10,5);Cursor=Cursors.IBeam;
                DoubleBuffered=ResizeRedraw=true;
                input.BorderStyle=BorderStyle.None;input.Font=Bold;input.Dock=DockStyle.None;
                inset=Body.Height*2;
                hintWidth=TextRenderer.MeasureText("Ctrl+F",Small).Width+Body.Height;
                MinimumSize=new Size(0,Math.Max(34,input.PreferredHeight+14));
                Height=MinimumSize.Height;
                input.GotFocus+=delegate{Invalidate();};input.LostFocus+=delegate{Invalidate();};
                Controls.Add(input);MatchBackground();
            }
            private bool ShowHint {get{return Width>inset+hintWidth+Body.Height*7;}}
            private void MatchBackground() {
                // Native edit controls need an opaque color matching the translucent fill.
                Color bg=BackColor;
                int a=Tint.A;
                input.BackColor=SystemInformation.HighContrast?SystemColors.Window:Color.FromArgb(
                    (Tint.R*a+bg.R*(255-a)+127)/255,(Tint.G*a+bg.G*(255-a)+127)/255,(Tint.B*a+bg.B*(255-a)+127)/255);
                input.ForeColor=SystemInformation.HighContrast?SystemColors.WindowText:Color.FromArgb(10,17,28);
            }
            protected override void OnBackColorChanged(EventArgs e){base.OnBackColorChanged(e);if(input!=null)MatchBackground();}
            protected override void OnLayout(LayoutEventArgs e) {
                base.OnLayout(e);
                if(input!=null)input.SetBounds(inset,(Height-input.PreferredHeight)/2,Math.Max(1,Width-inset-(ShowHint?hintWidth:10)),input.PreferredHeight);
            }
            protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);input.Focus();}
            protected override void OnPaint(PaintEventArgs e) {
                if(Width<24 || Height<24)return;
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                bool contrast=SystemInformation.HighContrast;
                Color ink=input.ForeColor;
                using(var shape=Round(new Rectangle(1,1,Width-3,Height-3),Math.Min(Height/3,13)))
                using(var fill=new SolidBrush(contrast?SystemColors.Window:Tint))
                using(var rim=new Pen(contrast?ink:input.Focused?Color.FromArgb(135,Blue):Color.FromArgb(50,Muted),1.2f)) {
                    g.FillPath(fill,shape);g.DrawPath(rim,shape);
                }
                var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.NoPadding;
                TextRenderer.DrawText(g,"\uE721",Symbols,new Rectangle(2,0,inset-2,Height),ink,flags);
                if(ShowHint)TextRenderer.DrawText(g,"Ctrl+F",Small,new Rectangle(Width-hintWidth-2,0,hintWidth,Height),ink,flags);
            }
        }
        public static Popup Menu() { return new Popup(); }
        private static readonly Font Symbols = new Font("Segoe MDL2 Assets",10F);
        private static readonly Color[] Tints = { Color.FromArgb(0,118,238),Color.FromArgb(118,83,223),Color.FromArgb(0,151,145),Color.FromArgb(245,135,24),Color.FromArgb(49,97,204),Color.FromArgb(231,70,99),Color.FromArgb(87,102,123),Color.FromArgb(34,161,93) };
        private static void Badge(Graphics g,Rectangle rect,int index,string symbol) {
            Color tint=Tints[index%Tints.Length];
            using (var path=Round(rect,rect.Height/4))
            using (var fill=new LinearGradientBrush(rect,BlendColors(tint,Color.White,GlassStrength/3),tint,90f)) g.FillPath(fill,path);
            TextRenderer.DrawText(g,symbol,Symbols,rect,Color.White,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
        }
        internal sealed class Toggle : CheckBox {
            public int BadgeIndex;
            public string Symbol = "\uE91B";
            public string Detail;
            private readonly Tween slide;
            private bool hover;
            public Toggle() { BackColor = Surface; Cursor = Cursors.Hand; DoubleBuffered = true; Font = Bold; slide=new Tween(this); }
            protected override void OnCheckedChanged(EventArgs e) {
                base.OnCheckedChanged(e);if(slide!=null)slide.To(Checked?1:0,145);
            }
            protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
            protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
            protected override void OnPaint(PaintEventArgs e) {
                if (SystemInformation.HighContrast || Width<50 || Height<15) { base.OnPaint(e); return; }
                var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                ClearSurface(g,ClientRectangle,Surface);
                var card = new Rectangle(1,1,Width-3,Height-3);
                if(hover && Enabled)using(var frame=Round(card,12))g.FillPath(Brushes.AliceBlue,frame);
                else using(var line=new Pen(Raised))g.DrawLine(line,12,Height-1,Width-12,Height-1);
                int h = Math.Max(14,Math.Min(Height-6,Font.Height+4)), w = h*2;
                Badge(g,new Rectangle(12,(Height-h-6)/2,h+6,h+6),BadgeIndex,Symbol);
                var rect = new Rectangle(Width-w-14,(Height-h)/2,w,h);
                using (var path = Round(rect,h/2))
                using (var fill = new SolidBrush(BlendColors(Color.FromArgb(189,201,216),Enabled?Blue:Muted,(int)Math.Round(slide.Value*100)))) {
                    g.FillPath(fill,path);
                    g.FillEllipse(Brushes.White,rect.Left+3+(float)slide.Value*(w-h),rect.Top+3,h-6,h-6);
                    if (Focused && ShowFocusCues) using (var edge = new Pen(Accent)) g.DrawPath(edge,path);
                }
                int left=h+32;
                var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis;
                TextRenderer.DrawText(g,Text,Font,new Rectangle(left,0,rect.Left-left-6,Detail==null?Height:Height-Small.Height),Enabled?Ink:Muted,flags);
                if (Detail!=null) TextRenderer.DrawText(g,Detail,Small,new Rectangle(left,(Height+Font.Height-Small.Height)/2+2,rect.Left-left-6,Small.Height),Muted,flags);
            }
        }
        public static readonly Font Body = new Font("Microsoft YaHei UI", 9F), Title = new Font("Microsoft YaHei UI", 17F, FontStyle.Bold), Small = new Font("Microsoft YaHei UI", 8.5F), Bold = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
        public static void Form(Form f, string title, int w, int h) {
            f.Text = title; f.Font = Body; f.ForeColor = Ink; f.BackColor = Paper; f.ClientSize = Scale(f, new Size(w,h));
            f.StartPosition = FormStartPosition.CenterScreen; f.AutoScaleMode = AutoScaleMode.None;
            f.Load += delegate {
                int dark = 0, rounded = 2, border = -2, caption = ColorTranslator.ToWin32(Paper);
                if (!SystemInformation.HighContrast) {
                    DwmSetWindowAttribute(f.Handle,20,ref dark,4);
                    DwmSetWindowAttribute(f.Handle,33,ref rounded,4);
                    DwmSetWindowAttribute(f.Handle,34,ref border,4);
                    DwmSetWindowAttribute(f.Handle,35,ref caption,4);
                }
                Theme(f);
                Glass(f,GlassStrength);
            };
            f.Padding = new Padding(6);
        }
        public static Size Scale(Control c, Size size) { using(var g = c.CreateGraphics()) return new Size((int)Math.Round(size.Width*g.DpiX/96), (int)Math.Round(size.Height*g.DpiY/96)); }
        private sealed class ActionButton : Button {
            private bool down;
            private readonly Tween hover;
            public ActionButton(){DoubleBuffered=true;hover=new Tween(this);}
            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e);hover.To(1,110); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e);down = false;hover.To(0,125);Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); down = true; Invalidate(); }
            protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }
            protected override void OnPaint(PaintEventArgs e) {
                if (SystemInformation.HighContrast || Width < 20 || Height < 20) { base.OnPaint(e); return; }
                var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                ClearSurface(g,ClientRectangle,Parent == null ? Paper : Parent.BackColor);
                Color color = !Enabled ? Raised : BlendColors(BackColor,FlatAppearance.MouseOverBackColor,(int)(100*hover.Value));
                bool sheen = Enabled && GlassStrength > 0;
                int d=down?2:1;
                using (var shape = Round(new Rectangle(d,d,Width-d*2-1,Height-d*2-1),Math.Min(12,(Height-5)/2)))
                using (var fill = new LinearGradientBrush(ClientRectangle,sheen ? BlendColors(color,Color.White,GlassStrength/8) : color,down ? ControlPaint.Dark(color,.06f) : color,90f))
                using (var stroke = new Pen(!Enabled ? Line : Focused && ShowFocusCues ? Accent : FlatAppearance.BorderColor)) {
                    if (sheen && BackColor==Raised && !down) Frost(g,shape,ClientRectangle,GlassStrength); else g.FillPath(fill,shape);
                    if(Enabled && hover.Value>0 && BackColor==Raised)using(var tint=new SolidBrush(Color.FromArgb((int)(hover.Value*26),Blue)))g.FillPath(tint,shape);
                    g.DrawPath(stroke,shape);
                }
                // GDI text zeroes alpha on a composited surface. Keep button text opaque.
                using(var ink=new SolidBrush(Enabled ? ForeColor : Color.FromArgb(117,125,139)))
                using(var format=new StringFormat { Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap }) {
                    g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.DrawString(Text,Font,ink,ClientRectangle,format);
                }
            }
        }
        public static Button Button(string text, bool main) {
            var b = new ActionButton { Text = text, AutoSize = true, MinimumSize = new Size(65, 33), Padding = new Padding(9, 2, 9, 2), FlatStyle = FlatStyle.Flat, Font = Body, BackColor = main ? Blue : Raised, ForeColor = main ? Color.White : Ink, Margin = new Padding(0, 0, 7, 5), Cursor = Cursors.Hand };
            b.FlatAppearance.BorderColor = main ? Blue : Line;
            b.FlatAppearance.MouseOverBackColor = main ? Accent : Line;
            return b;
        }
        public static void ImproveContrast(Bitmap bitmap,bool darkSurface=false) {
            int visible = 0, dark = 0;
            for (int x=0; x<bitmap.Width; x+=3) for (int y=0; y<bitmap.Height; y+=3) {
                var p = bitmap.GetPixel(x,y); if (p.A < 90) continue;
                visible++; if (darkSurface ? p.GetBrightness() < .28f : p.GetBrightness() > .84f) dark++;
            }
            if (visible == 0 || dark*10 < visible*9) return;
            using (var glyph = (Bitmap)bitmap.Clone())
            using (var g = Graphics.FromImage(bitmap)) {
                    g.Clear(Color.Transparent); g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var bg = new SolidBrush(darkSurface ? Color.WhiteSmoke : PlateTop)) using (var tile = Round(new Rectangle(0,0,bitmap.Width,bitmap.Height),bitmap.Width/4)) g.FillPath(bg,tile);
                    g.DrawImage(glyph,Rectangle.Inflate(new Rectangle(0,0,bitmap.Width,bitmap.Height),-4,-4));
            }
        }
        public static void RoundControl(Control control,int radius) {
            if (control.Width < radius*2 || control.Height < radius*2) return;
            var old = control.Region;
            using (var path = Round(control.ClientRectangle,radius)) control.Region = new Region(path);
            if (old != null) old.Dispose();
        }
        public static ListBox Navigation(Control host,string name,Func<int,bool> highlight,bool destination=false) {
            var list = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None,
                IntegralHeight = false, Font = Bold, AccessibleName = name, DrawMode = DrawMode.OwnerDrawFixed,
                BackColor=Paper, ItemHeight = Scale(host,new Size(0,45)).Height, Cursor = Cursors.Hand };
            var symbols=highlight==null ? new[]{"\uE790","\uE7F4","\uE7F8","\uE8B7","\uE82D"} : new[]{"\uE80A","\uE8EC"};
            int hot=-1;bool inside=false;
            Action<int> redraw=i=>{if(i>=0 && i<list.Items.Count)list.Invalidate(list.GetItemRectangle(i));};
            var tint=new Tween(list,()=>redraw(hot));
            list.MouseMove+=delegate(object sender,MouseEventArgs e){
                int i=list.IndexFromPoint(e.Location);if(i==hot && inside)return;
                inside=true;
                if(i!=hot){redraw(hot);hot=i;tint.Snap(0);}tint.To(i<0?0:1,120);
            };
            list.MouseLeave+=delegate {inside=false;tint.To(0,100);};
            list.DrawItem += delegate(object sender,DrawItemEventArgs e) {
                if (e.Index < 0 || e.Index >= list.Items.Count) return;
                var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                bool selected = (e.State & DrawItemState.Selected) != 0, over = highlight != null && highlight(e.Index);
                var rect = Rectangle.Inflate(e.Bounds,-2,-3);
                using(var background=new SolidBrush(list.BackColor))g.FillRectangle(background,e.Bounds);
                if (selected || over || hot==e.Index) {
                    Color bg=over?Blue:selected?Surface:BlendColors(list.BackColor,Surface,(int)(tint.Value*65));
                    using(var shape=Round(rect,12))using(var brush=new SolidBrush(bg)){
                        if(selected && !over && GlassStrength>0)Frost(g,shape,rect,GlassStrength);else g.FillPath(brush,shape);
                        if(selected && !over)using(var pen=new Pen(Line))g.DrawPath(pen,shape);
                    }
                }
                Color ink=over?Color.White:selected?Accent:Ink;
                int side=rect.Height;
                string symbol=destination?(e.Index==0?"\uE8EC":"\uE8B7"):e.Index<symbols.Length?symbols[e.Index]:"\uE8B7";
                if((destination || highlight!=null) && e.Index>=(destination?1:2)){
                    string category=list.Items[e.Index].ToString();
                    if(category=="娱乐")symbol="\uE7FC";else if(category=="工具")symbol="\uE90F";
                }
                TextRenderer.DrawText(g,symbol,Symbols,new Rectangle(rect.Left+2,rect.Top,side,side),selected||over?ink:Muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
                if(destination && selected) {
                    TextRenderer.DrawText(g,"\uE73E",Symbols,new Rectangle(rect.Right-side,rect.Top,side,side),Blue,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
                    rect.Width-=side;
                }
                rect.X += side+4; rect.Width -= side+10;
                TextRenderer.DrawText(g,list.Items[e.Index].ToString(),selected?Bold:Body,rect,ink,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
                if((e.State & DrawItemState.Focus)!=0 && list.Focused && (e.State & DrawItemState.NoFocusRect)==0)e.DrawFocusRectangle();
            };
            return list;
        }
        internal sealed class GlassLabel : Label {
            internal GlassLabel(string text,Font font=null,Color? color=null) {
                Text=text;AutoSize=true;Font=font??Small;ForeColor=color??Muted;Margin=new Padding(0,0,0,5);
            }
            protected override void OnPaint(PaintEventArgs e) {
                if(GlassStrength==0 || SystemInformation.HighContrast){base.OnPaint(e);return;}
                e.Graphics.Clear(Parent==null?Surface:Parent.BackColor);
                e.Graphics.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using(var brush=new SolidBrush(ForeColor))e.Graphics.DrawString(Text,Font,brush,0,0);
            }
        }
        public static Label Label(string text, Font font, Color color) { return new Label { Text = text, AutoSize = true, Font = font, ForeColor = color, Margin = new Padding(0, 0, 0, 5) }; }
        public static FlowLayoutPanel Row() { return new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Dock = DockStyle.Fill, Margin = new Padding(0) }; }
        public static ListView List() {
            var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, BorderStyle = BorderStyle.None, UseCompatibleStateImageBehavior = false, Font = Body, Margin = new Padding(0, 8, 0, 7), OwnerDraw = true, HeaderStyle = ColumnHeaderStyle.Nonclickable };
            list.DrawColumnHeader += delegate(object sender,DrawListViewColumnHeaderEventArgs e) {
                using (var fill = new SolidBrush(Raised)) e.Graphics.FillRectangle(fill,e.Bounds);
                TextRenderer.DrawText(e.Graphics,e.Header.Text,Small,Rectangle.Inflate(e.Bounds,-5,0),Muted,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
            };
            list.DrawItem += delegate(object sender,DrawListViewItemEventArgs e) { e.DrawDefault = true; };
            list.DrawSubItem += delegate(object sender,DrawListViewSubItemEventArgs e) { e.DrawDefault = true; };
            return list;
        }
        public static void Try(IWin32Window owner, Action a) { try { a(); } catch (Exception e) { MessageBox.Show(owner, e.Message, Store.Product, MessageBoxButtons.OK, MessageBoxIcon.Warning); } }
        public static GraphicsPath Round(Rectangle b, int radius) {
            var p = new GraphicsPath(); int d = radius * 2;
            p.AddArc(b.Left, b.Top, d, d, 180, 90); p.AddArc(b.Right-d, b.Top, d, d, 270, 90);
            p.AddArc(b.Right-d, b.Bottom-d, d, d, 0, 90); p.AddArc(b.Left, b.Bottom-d, d, d, 90, 90); p.CloseFigure(); return p;
        }
    }

    internal sealed class ControlPanel : Form {
        private readonly Harbor app;
        private readonly ListView items = Ui.List();
        private readonly Label status = Ui.Label("", Ui.Small, Ui.Muted);
        private readonly CheckBox dock, collect, catalog, hideForSelected, hideForMaximized, startup, animate, automatic, glass, onlySelected;
        private readonly TrackBar intensity = new Level(100,"玻璃强度");
        private readonly Timer materialFrame = new Timer { Interval=16 };
        private readonly Label percent = Ui.Label("",Ui.Bold,Ui.Accent);
        private readonly TrackBar zoom = new Level(Settings.MaxZoom,"悬停放大百分比");
        private readonly Label zoomValue = Ui.Label("",Ui.Bold,Ui.Accent);
        private readonly ListBox nav;
        private readonly Label summary = Ui.Label("",Ui.Small,Ui.Muted);
        private readonly ImageList icons = new ImageList { ColorDepth = ColorDepth.Depth32Bit };
        private readonly Button master, restore, browseApps, openBox, hiddenApps;
        private bool loading;
        private Entry Selected { get { return items.SelectedItems.Count == 0 ? null : (Entry)items.SelectedItems[0].Tag; } }

        public ControlPanel(Harbor app) {
            this.app = app;
            scaleFactor=Ui.Scale(this,new Size(100,0)).Width/100.0;
            Ui.Form(this, Store.Product, 948, 682);
            MinimumSize = Ui.Scale(this, new Size(766, 510));
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            var header = new Panel { Dock = DockStyle.Top, Height = Px(82), Padding = new Padding(20, 11, 12, 6) };
            var top = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,Px(54)));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var brand=new Panel {Dock=DockStyle.Fill,Margin=Padding.Empty};
            brand.Paint+=delegate(object sender,PaintEventArgs e){Studio.DrawMark(e.Graphics,brand.Width*.4f,brand.Height*.43f,brand.Width*.79f);};
            top.Controls.Add(brand,0,0);
            var labels = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
            labels.Controls.Add(Ui.Label(Store.Product, Ui.Title, Ui.Ink));
            labels.Controls.Add(summary);
            master = Ui.Button("", false); master.Anchor = AnchorStyles.Right;
            master.Click += delegate { Ui.Try(this, () => app.Set("Enabled", !app.Store.Config.Enabled)); };
            var shortcuts=Ui.Row(); shortcuts.Dock=DockStyle.None; shortcuts.Anchor=AnchorStyles.Right;
            shortcuts.Controls.Add(master);
            openBox=AddButton(shortcuts,"打开收纳盒",true,app.OpenCatalog);
            top.Controls.Add(labels,1,0); top.Controls.Add(shortcuts,2,0); header.Controls.Add(top);

            nav = Ui.Navigation(this,"控制面板",null);
            nav.Items.AddRange(new object[] { "外观与动效", "Dock 项目", "显示规则", "桌面收纳", "操作说明" });
            var pages = Enumerable.Range(0,5).Select(i => new Ui.GlassCard { Dock = DockStyle.Fill, Padding = new Padding(Px(21),Px(16),Px(21),Px(12)), Visible = false }).ToArray();
            var manage = pages[1]; var settings = pages[0]; var rules = pages[2]; var library=pages[3]; var manual = pages[4];
            nav.SelectedIndexChanged += delegate {
                if(nav.SelectedIndex<0)return;
                for (int i = 0; i < pages.Length; i++) pages[i].Visible = nav.SelectedIndex == i;
            };
            var body = new TableLayoutPanel { ColumnCount = 1, RowCount = 6, Dock = DockStyle.Fill };
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize)); body.RowStyles.Add(new RowStyle(SizeType.AutoSize)); body.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize)); body.RowStyles.Add(new RowStyle(SizeType.AutoSize)); body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            body.Controls.Add(Ui.Label("Dock 项目", Ui.Title, Ui.Ink),0,0);
            var add = Ui.Row();
            AddButton(add,"添加到 Dock…",true,AddFromDesktop);
            AddButton(add,"大小与位置…",false,ShowPosition);
            browseApps = AddButton(add,"应用与文件",false, app.OpenCatalog);
            body.Controls.Add(add,0,1);
            icons.ImageSize = Ui.Scale(this,new Size(34,34)); items.SmallImageList = icons; items.BorderStyle = BorderStyle.None;
            Disposed += delegate { materialFrame.Dispose();icons.Dispose(); };
            items.Columns.Add("名称", 210); items.Columns.Add("类型", 85); items.Columns.Add("分组", 115); items.Columns.Add("位置", 150);
            items.SizeChanged += delegate { int w = items.ClientSize.Width; if (w > 300) {
                items.Columns[0].Width = w*42/100; items.Columns[1].Width = w*16/100; items.Columns[2].Width = w*22/100; items.Columns[3].Width = w-items.Columns[0].Width-items.Columns[1].Width-items.Columns[2].Width;
            } };
            items.AllowDrop = true; items.DragEnter += DragInto; items.DragDrop += Dropped;
            items.DoubleClick += delegate { if (Selected != null) Ui.Try(this, () => Windows.Open(Selected)); };
            body.Controls.Add(items,0,2);
            var edit = Ui.Row();
            AddButton(edit,"改名 / 分组",false,Edit); AddButton(edit,"上移",false,() => MoveItem(-1)); AddButton(edit,"下移",false,() => MoveItem(1));
            AddButton(edit,"从 Dock 移除",false,Remove); body.Controls.Add(edit,0,3);
            body.Controls.Add(status,0,4);
            var bottom = new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(6,0,0,0)};
            AddButton(bottom,"新手指南",false,ShowGuide);
            AddButton(bottom,"退出程序",false,app.ExitThread);
            manage.Controls.Add(body);

            var design=Stack(settings,"外观与动效");
            var arrange=Ui.Button("大小与位置…",false);
            arrange.Click+=delegate { Ui.Try(this,ShowPosition); };
            var heading=(Panel)design.Controls[0];
            heading.Controls.Add(arrange);arrange.Dock=DockStyle.Right;
            preview=new DockPreview(icons) { Height=Px(186),Margin=new Padding(0,12,0,12) };
            design.Controls.Add(preview);
            glass = new Ui.Toggle { Text = "液态玻璃", Symbol="\uE81E", Height=Px(50), Margin=Padding.Empty };
            design.Controls.Add(glass);
            design.Controls.Add(Slider("玻璃强度",intensity,percent));
            glass.CheckedChanged += delegate { intensity.Enabled = glass.Checked; if (!loading) CommitGlass(); };
            materialFrame.Tick+=delegate {
                materialFrame.Stop();
                if(!loading && !IsDisposed) app.SetGlass(glass.Checked,intensity.Value,false);
            };
            intensity.ValueChanged += delegate {
                percent.Text = intensity.Value+"%";
                if (!loading && intensity.Capture) materialFrame.Start();
                else if(!loading) app.SetGlass(glass.Checked,intensity.Value,false);
            };
            intensity.MouseUp += delegate { CommitGlass(); }; intensity.KeyUp += delegate { CommitGlass(); };
            intensity.MouseCaptureChanged += delegate { if (!intensity.Capture) CommitGlass(); };
            intensity.Leave += delegate { CommitGlass(); }; FormClosing += delegate { CommitGlass(); };
            intensity.MouseWheel += delegate { BeginInvoke((Action)CommitGlass); };
            animate = Switch(design,"界面动画", "控制 Dock 放大、收纳盒开合和界面过渡。", "AnimateDock",1);
            design.Controls.Add(Slider("悬停放大",zoom,zoomValue));
            zoom.ValueChanged += delegate { zoomValue.Text = "+"+zoom.Value+"%"; preview.Zoom=zoom.Value;preview.Invalidate(); if (!loading && !zoom.Capture) CommitZoom(); };
            zoom.MouseCaptureChanged += delegate { if (!zoom.Capture) CommitZoom(); };
            zoom.MouseUp += delegate { CommitZoom(); }; zoom.Leave += delegate { CommitZoom(); };
            FormClosing += delegate { CommitZoom(); };
            var detail=Ui.Label("将鼠标移到上方预览的图标上，试试放大效果。",Ui.Small,Ui.Muted);
            detail.Margin=new Padding(10,12,0,0);design.Controls.Add(detail);
            var conditions=Stack(rules,"显示规则");
            Section(conditions,"Dock 与窗口");
            dock = Switch(conditions,"显示 Dock", "只控制 Dock 的显示，不改变桌面收纳。", "Dock",0);
            hideForMaximized = Switch(conditions,"窗口最大化或全屏时隐藏 Dock", "仅限 Dock 所在的屏幕，小窗口和右键菜单不受影响。", "HideForMaximized",6);
            hideForSelected = Switch(conditions,"在选中的软件里隐藏 Dock", "名单里的软件在前台时，即使是小窗口也隐藏。", "HideForSelected",5);
            var actions = Ui.Row(); actions.Margin=new Padding(12,10,0,0);
            hiddenApps = AddButton(actions,"",false,ShowHiddenApps);
            AddButton(actions,"大小与位置…",false,ShowPosition);
            conditions.Controls.Add(actions);
            Section(conditions,"启动");
            startup = Switch(conditions,"登录 Windows 后启动", "按上次的设置显示 Dock。", "Startup",7);

            var switches=Stack(library,"桌面收纳");
            Section(switches,"收纳盒");
            catalog = Switch(switches,"应用分类和搜索", "在 Dock 中显示收纳盒入口，关闭时恢复盒子收起的项目。", "Catalog",0);
            collect = Switch(switches,"收纳桌面项目", "关闭时恢复桌面，重新开启时收起已登记的项目。", "Collect",2);
            onlySelected = Switch(switches,"只显示我挑选的项目", "开启后停止自动隐藏，已收纳的项目仍可找到。", "OnlySelected",3);
            automatic = Switch(switches,"自动隐藏桌面项目", "开启后会收起现有和新增的桌面项目。", "AutoHideDesktop",4);
            Section(switches,"恢复与卸载");
            var recovery = Ui.Row(); recovery.Margin = new Padding(12,6,0,0);
            restore = AddButton(recovery,"重试桌面恢复",false,app.RetryRestore);
            AddButton(recovery,"一键卸载…",false,app.Uninstall).ForeColor = Color.FromArgb(179,31,58); switches.Controls.Add(recovery);
            var note=Ui.Label("停用美化或卸载时会恢复桌面。仅退出程序会保留收纳状态。",Ui.Small,Ui.Muted);
            note.Margin=new Padding(12,8,0,0);switches.Controls.Add(note);
            var instructions = new RichTextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, ReadOnly = true, BackColor = Ui.Paper, ForeColor = Ui.Ink, Font = Ui.Body, DetectUrls = false, ScrollBars = RichTextBoxScrollBars.Vertical };
            AddGuide(instructions,"01  添加并打开","点「添加到 Dock」就能用大图标查看桌面的文件夹和快捷方式，也可以浏览其他位置。从桌面拖进项目表或 Dock 也能添加。点击 Dock 图标即可打开项目。要打开控制面板，可在「应用与文件」或开始菜单搜索 Nice Desktop，也可双击托盘图标。");
            AddGuide(instructions,"02  区分和排序","在项目表的「类型」列可区分文件夹和应用。选中一项可改名称、分组或调整顺序。分组名称会出现在 Dock 图标提示里，相邻的不同分组之间有分隔线。");
            AddGuide(instructions,"03  挑选和分类","点击 Dock 的蓝色按钮展开收纳盒，点「＋ 挑选项目」勾选桌面项目或已安装应用。「只加入」保留桌面图标，「加入并隐藏」同时收起可隐藏的图标。按 Ctrl 多选，Shift 连选，Ctrl+A 全选当前结果。点「移动到分类…」，双击目标分类，或选中后点「保存」。也可把文件拖到左侧分类。右键分类名可上移、下移或按名称排序。「全部」和「未分类」固定在最上方。");
            AddGuide(instructions,"04  收纳与恢复","在「应用与文件」顶部筛选「桌面可见」或「桌面已隐藏」，选中一项或多项，点击「从桌面隐藏」或「放回桌面」。手动放回的项目会保持可见，包括 Nice Desktop。关闭「自动隐藏桌面项目」后只手动收纳新项目。关闭「应用分类和搜索」会恢复该页收起的项目；关闭「收纳桌面项目」、停用美化或卸载会恢复全部。退出或重启会保留收纳状态。");
            AddGuide(instructions,"05  安全卸载","在「桌面收纳」点击「一键卸载」。程序先恢复收起来的项目；如果失败，会保留数据并提示。收纳目录与配置都保留在这台电脑上，即使换了安装路径也不变。");
            AddGuide(instructions,"06  游戏与位置","横版默认在任务栏上方居中。到「Dock 项目 → 大小与位置」调整大小和 X、Y 偏移，勾选「与任务栏重合」可贴底。右键 Dock 可切换竖版。默认在本屏有最大化或全屏窗口时隐藏，最后一个此类窗口还原、最小化或关闭后重新显示。另可在「显示规则」指定小窗口时也要隐藏 Dock 的软件。");
            AddGuide(instructions,"07  外观","「液态玻璃」同时控制窗口和 Dock，拖动强度滑杆预览透明度和高光。用「悬停放大」调整图标增幅（0%–50%，默认 35%），松开后自动保存。设为 0% 只取消图标放大；关闭「界面动画」也会取消菜单动效。");
            AddGuide(instructions,"08  拖回桌面","按住盒子里的一个图标，拖到桌面空白处松手，图标会移出盒子。按 Esc 取消。桌面被挡住时，右键选「移到桌面并移出收纳盒」。想两边都保留，点下方「放回桌面」。要重新加入，点「＋ 挑选项目」。");
            AddGuide(instructions,"09  系统图标与删除","在「＋ 挑选项目」切换到「系统图标」，可以选择此电脑、回收站等。右键文件、文件夹或桌面快捷方式，选「删除到回收站」，核对路径后确认。删除快捷方式不会卸载软件。只有安装记录的应用可从盒子移除。");
            instructions.SelectionStart = 0; instructions.ScrollToCaret(); manual.Controls.Add(instructions);
            instructions.BackColor = Ui.Surface;
            var pad = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12,6,16,16), RowCount = 2, ColumnCount = 2 };
            pad.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,Ui.Scale(this,new Size(171,0)).Width)); pad.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            pad.RowStyles.Add(new RowStyle(SizeType.Percent,100)); pad.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var content = new Panel { Dock = DockStyle.Fill, Margin = new Padding(10,0,0,0) };
            content.SizeChanged += delegate { Ui.RoundControl(content,18); };
            content.Controls.AddRange(pages); nav.SelectedIndex = 0;
            pad.Controls.Add(nav,0,0); pad.Controls.Add(bottom,0,1); pad.Controls.Add(content,1,0); pad.SetRowSpan(content,2);
            Controls.Add(pad); Controls.Add(header);
            UpdateView();
            var cfg = app.Store.Config;
            ApplyGlass(cfg.Enabled && cfg.Glass && !SystemInformation.HighContrast ? cfg.GlassStrength : 0);
        }
        private bool showingGuide;
        internal void ShowGuide() {
            if (showingGuide) return;
            showingGuide=true;
            try {
                using (var guide=new Welcome()) {
                    bool open=guide.ShowDialog(this)==DialogResult.OK;
                    if (IsDisposed) return;
                    if (app.Store.Config.ShowGuide) Ui.Try(this,()=>app.Set("ShowGuide",false));
                    if (open && openBox.Enabled) app.OpenCatalog();
                    else if (open) MessageBox.Show(this,"先启用美化，再到「桌面收纳」打开「应用分类和搜索」，就可以打开收纳盒了。",Store.Product);
                }
            } finally { showingGuide=false; }
        }
        private void CommitZoom() {
            if (!loading && !IsDisposed && !Disposing) Ui.Try(this,()=>app.SetHoverZoom(zoom.Value));
        }
        private void CommitGlass() {
            if (loading || IsDisposed || Disposing) return;
            materialFrame.Stop();
            var cfg = app.Store.Config;
            bool changed=cfg.Glass!=glass.Checked || cfg.GlassStrength!=intensity.Value;
            Ui.Try(this,()=>app.SetGlass(glass.Checked,intensity.Value,changed));
        }
        internal void ApplyGlass(int strength) {
            Ui.Glass(this,strength);
            nav.BackColor = BackColor;
        }

        private static void AddGuide(RichTextBox box, string heading, string text) {
            box.SelectionFont = Ui.Bold; box.SelectionColor = Ui.Accent; box.AppendText(heading + "\n");
            box.SelectionFont = Ui.Body; box.SelectionColor = Ui.Ink; box.AppendText(text + "\n\n");
        }
        private Button AddButton(FlowLayoutPanel row, string text, bool main, Action action) {
            var button = Ui.Button(text, main); button.Click += delegate { Ui.Try(this, action); }; row.Controls.Add(button); return button;
        }
        private int Px(int n) { return (int)Math.Round(n*scaleFactor); }
        private readonly double scaleFactor;
        private readonly DockPreview preview;
        private FlowLayoutPanel Stack(Panel page,string title) {
            var viewport=new Panel {Dock=DockStyle.Fill,AutoScroll=true,BackColor=Ui.Surface};
            var stack=new FlowLayoutPanel { BackColor=Ui.Surface,Dock=DockStyle.Top,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=Padding.Empty };
            var row=new Panel {Height=Px(39),Margin=Padding.Empty};
            var heading=Ui.Label(title,Ui.Title,Ui.Ink);heading.Dock=DockStyle.Left;row.Controls.Add(heading);
            stack.Controls.Add(row);
            bool resizing=false;
            Action fit=delegate {
                if(resizing)return;
                resizing=true;stack.SuspendLayout();
                try {
                    int width=Math.Max(Px(370),viewport.ClientSize.Width-5);
                    foreach(Control c in stack.Controls)if(!c.AutoSize)c.Width=width-c.Margin.Horizontal;
                } finally {stack.ResumeLayout();resizing=false;}
            };
            viewport.ClientSizeChanged+=delegate {fit();};stack.ControlAdded+=delegate {fit();};
            stack.VisibleChanged+=delegate {if(stack.Visible)fit();};
            viewport.Controls.Add(stack);page.Controls.Add(viewport);fit(); return stack;
        }
        private static void Section(FlowLayoutPanel stack,string title) {
            var group=Ui.Label(title,Ui.Body,Ui.Accent);group.Margin=new Padding(12,21,0,7);stack.Controls.Add(group);
        }
        private Control Slider(string label,TrackBar slider,Label value) {
            var row=new TableLayoutPanel {ColumnCount=3,RowCount=1,Height=Px(55),Margin=Padding.Empty,Padding=new Padding(Px(52),0,Px(12),0)};
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,Px(95)));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,Px(76)));
            var name=Ui.Label(label,Ui.Body,Ui.Muted);name.Anchor=AnchorStyles.Left;value.Anchor=AnchorStyles.Right;
            name.Margin=value.Margin=Padding.Empty;
            row.Controls.Add(name,0,0);row.Controls.Add(slider,1,0);row.Controls.Add(value,2,0);return row;
        }
        private CheckBox Switch(FlowLayoutPanel panel, string label, string detail, string key,int index) {
            var symbols = new[]{"\uE7F4","\uE768","\uE8B7","\uE73A","\uE890","\uE7FC","\uE740","\uE7E8"};
            var box = new Ui.Toggle { Text = label, Detail = detail, BadgeIndex=index, Symbol=symbols[index], Height=Px(66), Margin = Padding.Empty };
            box.CheckedChanged += delegate {
                if (loading) return;
                if (key=="AutoHideDesktop" && box.Checked && MessageBox.Show(this,"这会隐藏桌面上现有和以后新增的快捷方式、文件和文件夹。只想收起几项，请选「否」，再用「挑选项目」。\n\n要开启自动隐藏吗？",Store.Product,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) { UpdateView(); return; }
                Ui.Try(this, () => app.Set(key, box.Checked));
            };
            panel.Controls.Add(box);
            return box;
        }
        public void UpdateView() {
            if (IsDisposed) return;
            loading = true;
            string selected = Selected == null ? null : Selected.Id;
            var c = app.Store.Config;
            master.Text = c.Enabled ? "一键停用美化" : "重新启用美化";
            summary.Text = (c.Enabled ? "美化已启用" : "美化已停用") + "   ·   Dock " + c.DockScale + "%   ·   " + (app.Store.IsCollected ? "桌面收纳已开启" : "桌面收纳已关闭");
            animate.Checked = c.AnimateDock;
            zoom.Enabled = c.AnimateDock;
            if(!zoom.Capture)zoom.Value=c.HoverZoom;
            zoomValue.Text = "+"+zoom.Value+"%";
            glass.Checked = c.Glass; intensity.Enabled = c.Glass;
            if(!intensity.Capture)intensity.Value = c.GlassStrength;
            percent.Text = intensity.Value+"%";
            onlySelected.Checked = c.OnlySelected;
            automatic.Checked = c.AutoHideDesktop; automatic.Enabled = !c.OnlySelected;
            ((Ui.Toggle)automatic).Detail=c.OnlySelected ? "如需自动隐藏，请先关闭上面的「只显示我挑选的项目」。" : "开启后会收起现有和新增的桌面项目。";
            automatic.Invalidate();
            openBox.Enabled=c.Enabled && c.Catalog;
            dock.Checked = c.Dock; collect.Checked = c.Collect; catalog.Checked = c.Catalog; hideForSelected.Checked = c.HideForSelected;
            hideForMaximized.Checked=c.HideForMaximized;
            hiddenApps.Text = "选择软件（" + c.HiddenApps.Count + "）…";
            startup.Checked = Windows.AutoStart(); browseApps.Enabled = c.Enabled && c.Catalog; restore.Enabled = !app.Store.IsCollected || !c.Catalog && c.CatalogShortcuts.Count > 0;
            items.BeginUpdate(); items.Items.Clear();
            foreach (string key in icons.Images.Keys.Cast<string>().ToArray()) if (!c.Entries.Any(e => e.Id == key)) icons.Images.RemoveByKey(key);
            foreach (Entry e in c.Entries) {
                string position = e.Home == null ? (e.ShellApp ? "应用列表" : "原位置") : (e.MoveState == 2 ? "已收纳" : (Store.Exists(Store.LaunchPath(e)) ? "桌面" : "待检查"));
                var item = new ListViewItem(new[] { e.Name, e.Folder ? "文件夹" : "应用", e.Group ?? "", position }) { Tag = e };
                if (!icons.Images.ContainsKey(e.Id)) using (var bitmap = Windows.GetIcon(e)) {
                    if (bitmap != null) { Ui.ImproveContrast(bitmap); var handle = icons.Handle; icons.Images.Add(e.Id,bitmap); }
                }
                item.ImageKey = e.Id;
                items.Items.Add(item); if (e.Id == selected) item.Selected = true;
            }
            items.EndUpdate();
            preview.Config=c;preview.Zoom=zoom.Value;preview.Invalidate();
            status.Text = c.Entries.Count + " 个项目   ·   可直接拖入快捷方式或文件夹，双击打开。";
            loading = false;
        }
        private void AddFromDesktop() {
            using (var dialog = new ItemPicker(app.Store))
                if (dialog.ShowDialog(this) == DialogResult.OK) app.PinItems(dialog.Chosen);
        }
        private void ShowPosition() {
            using (var dialog = new PositionDialog(app.Store.Config))
                if (dialog.ShowDialog(this) == DialogResult.OK) app.SetDockLayout(dialog.X,dialog.Y,dialog.Percent,dialog.Vertical,dialog.AlignTaskbar);
        }
        private void ShowHiddenApps() {
            using (var dialog = new HiddenAppsDialog(app.Store.Config.HiddenApps))
                if (dialog.ShowDialog(this) == DialogResult.OK) app.SetHiddenApps(dialog.Rules);
        }
        private void Edit() {
            Entry e = Selected; if (e == null) return;
            using(var d = new DetailSheet("编辑 Dock 项目","修改显示名称和分组，保留原来的启动位置。",326)) {
                var name = new TextBox { Text = e.Name, MaxLength = 80, Dock = DockStyle.Fill };
                var group = new ComboBox { Text = e.Group, MaxLength = 40, Dock = DockStyle.Fill };
                group.Items.AddRange(app.Store.Config.Entries.Select(x => x.Group).Concat(new[] { "应用", "文件夹" }).Where(x => !String.IsNullOrWhiteSpace(x)).Distinct().Cast<object>().ToArray());
                d.AddInput("显示名称",name);d.AddInput("分组",group);
                name.TextChanged+=delegate{d.SaveButton.Enabled=name.Text.Trim().Length>0;};
                if (d.ShowDialog(this) != DialogResult.OK) return;
                if (String.IsNullOrWhiteSpace(name.Text)) throw new IOException("名称不能为空。");
                app.Edit(e, name.Text.Trim(), String.IsNullOrWhiteSpace(group.Text) ? (e.Folder ? "文件夹" : "应用") : group.Text.Trim());
            }
        }
        private void MoveItem(int step) { if (Selected != null) app.Reorder(Selected,step); }
        private void Remove() {
            Entry e = Selected; if (e == null) return;
            if (MessageBox.Show(this,"从 Dock 移除「" + e.Name + "」？"+(e.FromCatalog?"收纳盒里的项目会保留。":"已收起来的项目会先恢复到桌面。"),Store.Product,MessageBoxButtons.YesNo,MessageBoxIcon.Question) == DialogResult.Yes) app.Remove(e);
        }
        internal static void DragInto(object sender, DragEventArgs e) { e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None; }
        private void Dropped(object sender, DragEventArgs e) { var paths = e.Data.GetData(DataFormats.FileDrop) as string[]; if (paths != null) Ui.Try(this,()=>app.AddPaths(paths)); }
    }

}
