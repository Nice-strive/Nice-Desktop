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
        private static readonly Color PlateTop = Color.FromArgb(250,253,255), PlateBottom = Color.FromArgb(220,232,254), Rim = Color.FromArgb(213,235,255);
        public static readonly Color Paper = Color.FromArgb(241,244,250), Surface = Color.FromArgb(252,253,255), Raised = Color.FromArgb(235,240,248), Line = Color.FromArgb(206,215,232);
        private static Color BlendColors(Color a,Color b,int percent) {
            return Color.FromArgb(a.R+(b.R-a.R)*percent/100,a.G+(b.G-a.G)*percent/100,a.B+(b.B-a.B)*percent/100);
        }
        public static readonly Color Ink = Color.FromArgb(24,30,45), Muted = Color.FromArgb(63,77,100), Blue = Color.FromArgb(0,104,226), Accent = Color.FromArgb(0,76,171);
        internal static int GlassStrength = 60;
        public static void Glass(Form form,int strength) {
            strength = SystemInformation.HighContrast ? 0 : strength;
            GlassStrength = strength;
            // Window opacity fades every child, including application icons. Let Windows
            // composite the material behind the client instead, keeping foreground pixels intact.
            form.BackColor = Paper;
            form.Invalidate(true);
        }
        private static int GlassAlpha(int strength) { return 255-162*strength/100; }
        private static void Frost(Graphics g,GraphicsPath shape,Rectangle bounds,int strength) {
            using (var fill=new LinearGradientBrush(bounds,BlendColors(Raised,Color.White,strength/10),Surface,85f))
            using (var edge=GlassEdge(bounds,strength))
            using (var pen=new Pen(edge,1f)) {
                fill.Blend=new Blend { Positions=new[]{0f,.08f,.56f,.94f,1f},Factors=new[]{0f,.15f,.88f,.48f,1f} };
                g.FillPath(fill,shape); g.DrawPath(pen,shape);
            }
        }
        private static LinearGradientBrush GlassEdge(Rectangle bounds,int glass) {
            return new LinearGradientBrush(bounds,Color.FromArgb(58+glass*19/10,Color.White),Color.FromArgb(65+glass/2,Color.White),73f);
        }
        internal static void PaintGlass(Graphics g,Rectangle bounds,int glass,bool readable=false) {
            if (bounds.Width < 16 || bounds.Height < 16) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int radius = Math.Min(bounds.Width,bounds.Height)*39/100;
            float axis=bounds.Height>bounds.Width?0f:90f;
            using (var shape = Round(new Rectangle(1,1,bounds.Width-3,bounds.Height-3),radius))
            using (var edge = GlassEdge(bounds,glass))
            using (var outline = new Pen(edge,1.15f)) {
                PaintPlate(g,bounds,shape,glass,true,axis,readable);
                if (glass > 0) {
                    using (var inner = Round(new Rectangle(2,2,bounds.Width-5,bounds.Height-5),radius-1))
                    using (var rim = new Pen(Color.FromArgb(glass/3,Color.White),1.4f)) g.DrawPath(rim,inner);
                }
                g.DrawPath(outline,shape);
            }
        }
        internal static void PaintPlate(Graphics g,Rectangle bounds,GraphicsPath shape,int glass,bool transparent,float axis,bool readable=false){
            int alpha=transparent?GlassAlpha(glass)+(readable?glass*45/100:0):255;
            using(var fill=new LinearGradientBrush(bounds,Color.FromArgb(alpha,PlateTop),Color.FromArgb(Math.Min(255,alpha+glass/4),PlateBottom),axis))g.FillPath(fill,shape);
            if(glass==0)return;
            g.CompositingMode=CompositingMode.SourceOver;
            using(var shine=new LinearGradientBrush(bounds,Color.FromArgb(glass*13/10,Color.White),Color.FromArgb(0,Color.White),axis)){
                shine.Blend=new Blend{Positions=new[]{0f,.05f,.26f,.78f,.98f,1f},Factors=new[]{0f,.72f,.97f,1f,.9f,.68f}};
                g.FillPath(shine,shape);
            }
        }
        internal sealed class GlassCard : Panel {
            public GlassCard() { DoubleBuffered=ResizeRedraw = true; BackColor = Surface; }
            protected override void OnPaint(PaintEventArgs e) {
                base.OnPaint(e);
                if (Width<68 || Height<68 || GlassStrength==0 || FindForm() is ControlPanel) return;
                Material.Frost(e.Graphics,ClientRectangle,GlassStrength,false);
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
        // Native GDI text has zero alpha. Keep entire native controls (including
        // list headers, selections and carets) on an opaque child surface.
        internal class TextSurface : Panel {
            [DllImport("user32.dll")]
            private static extern bool SetLayeredWindowAttributes(IntPtr window,uint key,byte opacity,uint flags);
            internal TextSurface(){Dock=DockStyle.Fill;Margin=Padding.Empty;BackColor=Surface;ForeColor=Ink;}
            protected override CreateParams CreateParams {
                get {var cp=base.CreateParams;cp.ExStyle|=0x80000;return cp;}
            }
            protected override void OnHandleCreated(EventArgs e) {
                base.OnHandleCreated(e);
                SetLayeredWindowAttributes(Handle,0,255,2);
            }
        }
        internal sealed class SearchField : TextSurface {
            private readonly SearchInput input;
            private readonly int inset, hintWidth;
            private static readonly Color Tint=Color.FromArgb(38,116,134,159);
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
                input.ForeColor=SystemInformation.HighContrast?SystemColors.WindowText:Ink;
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
                using(var shape=Round(new Rectangle(1,1,Width-3,Height-3),(Height-3)/2))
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
        private static readonly Color[] Tints = { Color.FromArgb(0,118,243),Color.FromArgb(111,89,216),Color.FromArgb(0,156,161),Color.FromArgb(245,135,24),Color.FromArgb(49,97,204),Color.FromArgb(231,70,99),Color.FromArgb(87,102,123),Color.FromArgb(34,161,93) };
        private static void Badge(Graphics g,Rectangle rect,int index,string symbol) {
            Color tint=Tints[index%Tints.Length];
            using (var path=Round(rect,rect.Height/4))
            using (var fill=new LinearGradientBrush(rect,BlendColors(tint,Color.White,GlassStrength/3),tint,90f)) g.FillPath(fill,path);
            Material.Text(g,symbol,Symbols,Color.White,rect,true);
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
                Material.Chrome(this,g);
                var card = new Rectangle(1,1,Width-3,Height-3);
                if(hover && Enabled)using(var frame=Round(card,12))using(var tint=new SolidBrush(Color.FromArgb(32,Blue)))g.FillPath(tint,frame);
                else using(var line=new Pen(Color.FromArgb(22,Ink)))g.DrawLine(line,12,Height-1,Width-12,Height-1);
                int h = Math.Max(14,Math.Min(Height-6,Font.Height+4)), w = h*2;
                Badge(g,new Rectangle(12,(Height-h-6)/2,h+6,h+6),BadgeIndex,Symbol);
                var rect = new Rectangle(Width-w-14,(Height-h)/2,w,h);
                using (var path = Round(rect,h/2))
                using (var fill = new SolidBrush(BlendColors(Color.FromArgb(174,185,202),Enabled?Blue:Muted,(int)Math.Round(slide.Value*100)))) {
                    g.FillPath(fill,path);
                    g.FillEllipse(Brushes.White,rect.Left+3+(float)slide.Value*(w-h),rect.Top+3,h-6,h-6);
                    if (Focused && ShowFocusCues) using (var edge = new Pen(Accent)) g.DrawPath(edge,path);
                }
                int left=h+32;

                Material.Text(g,Text,Font,Enabled?Ink:Muted,new Rectangle(left,0,rect.Left-left-6,Detail==null?Height:Height-Small.Height));
                if (Detail!=null) Material.Text(g,Detail,Small,Muted,new Rectangle(left,(Height+Font.Height-Small.Height)/2+2,rect.Left-left-6,Small.Height));
            }
        }
        public static readonly Font Body = new Font("Microsoft YaHei UI", 9F), Title = new Font("Microsoft YaHei UI", 17F, FontStyle.Bold), Small = new Font("Microsoft YaHei UI", 8.5F), Bold = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
        public static void Form(Form f, string title, int w, int h) {
            f.Text = title; f.Font = Body; f.ForeColor = Ink; f.BackColor = Paper;
            var size=Scale(f,new Size(w,h));
            if(f is ControlPanel)f.Size=size+(f.Size-f.ClientSize);else f.ClientSize=size;
            f.StartPosition = FormStartPosition.CenterScreen; f.AutoScaleMode = AutoScaleMode.None;
            f.Load += delegate {
                int dark = 0, rounded = 2, border = -2, caption = ColorTranslator.ToWin32(Paper);
                if (!SystemInformation.HighContrast) {
                    DwmSetWindowAttribute(f.Handle,20,ref dark,4);
                    DwmSetWindowAttribute(f.Handle,33,ref rounded,4);
                    DwmSetWindowAttribute(f.Handle,34,ref border,4);
                    if(f.FormBorderStyle!=FormBorderStyle.None && !(f is ControlPanel))DwmSetWindowAttribute(f.Handle,35,ref caption,4);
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
                Material.Chrome(this,g);
                Color color = !Enabled ? Raised : BlendColors(BackColor,FlatAppearance.MouseOverBackColor,(int)(100*hover.Value));
                bool sheen = Enabled && GlassStrength > 0;
                int d=down?2:1;
                using (var shape = Round(new Rectangle(d,d,Width-d*2-1,Height-d*2-1),Math.Min(14,(Height-5)/2)))
                using (var fill = new LinearGradientBrush(ClientRectangle,sheen ? BlendColors(color,Color.White,GlassStrength/8) : color,down ? ControlPaint.Dark(color,.06f) : color,90f))
                using (var stroke = new Pen(!Enabled ? Line : Focused && ShowFocusCues ? Accent : FlatAppearance.BorderColor)) {
                    if (sheen && BackColor==Raised && !down) Frost(g,shape,ClientRectangle,GlassStrength); else g.FillPath(fill,shape);
                    if(Enabled && hover.Value>0 && BackColor==Raised)using(var tint=new SolidBrush(Color.FromArgb((int)(hover.Value*26),Blue)))g.FillPath(tint,shape);
                    g.DrawPath(stroke,shape);
                }
                // GDI text zeroes alpha on a composited surface. Keep button text opaque.
                using(var ink=new SolidBrush(Enabled ? ForeColor : Color.FromArgb(110,124,145)))
                using(var format=new StringFormat { Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap }) {
                    g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.DrawString(Text,Font,ink,ClientRectangle,format);
                }
            }
        }
        public static Button Button(string text, bool main) {
            var b = new ActionButton { Text = text, AutoSize = true, MinimumSize = new Size(68, 35), Padding = new Padding(11, 2, 11, 2), FlatStyle = FlatStyle.Flat, Font = Body, BackColor = main ? Blue : Raised, ForeColor = main ? Color.White : Ink, Margin = new Padding(0, 0, 7, 5), Cursor = Cursors.Hand };
            b.FlatAppearance.BorderColor = main ? Blue : Line;
            b.FlatAppearance.MouseOverBackColor = main ? Color.FromArgb(0,84,192) : Line;
            return b;
        }
        // Normalize optical weight once, never while animating. Keep translucent
        // edge pixels and original artwork; no white dilation, mask or tile.
        internal static Bitmap DockIcon(Bitmap source){
            int w=source.Width,h=source.Height,l=w,t=h,r=-1,b=-1;long area=0,brightness=0;
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                var p=source.GetPixel(x,y);if(p.A<40)continue;
                area+=p.A;brightness+=(p.R*3+p.G*6+p.B)*p.A;
                l=Math.Min(l,x);r=Math.Max(r,x);t=Math.Min(t,y);b=Math.Max(b,y);
            }
            if(area==0)return (Bitmap)source.Clone();
            int span=Math.Max(r-l+1,b-t+1),size=Math.Max(48,Math.Max(w,h));
            double density=area/(255.0*span*span);
            float scale=(float)(size*Math.Min(.99,.88+.38*(1-density))/span);
            var result=new Bitmap(size,size,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(result)){
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.Half;
                var dst=new RectangleF((size-(l+r+1)*scale)/2,(size-(t+b+1)*scale)/2,w*scale,h*scale);
                // On near-black line art only, use a very soft local highlight.
                if(brightness<area*600){
                    using(var attr=new System.Drawing.Imaging.ImageAttributes()){
                        var m=new System.Drawing.Imaging.ColorMatrix();m.Matrix00=m.Matrix11=m.Matrix22=0;m.Matrix33=.045f;
                        m.Matrix40=m.Matrix41=m.Matrix42=1;attr.SetColorMatrix(m);
                        for(int i=0;i<8;i++){
                            double a=i*Math.PI/4;var box=Rectangle.Round(dst);box.Offset((int)Math.Round(Math.Cos(a)*size*.044),(int)Math.Round(Math.Sin(a)*size*.044));
                            g.DrawImage(source,box,0,0,w,h,GraphicsUnit.Pixel,attr);
                        }
                    }
                }
                g.DrawImage(source,dst);
            }
            return result;
        }
        public static void ImproveContrast(Bitmap bitmap,bool darkSurface=false) {
            int visible = 0, dark = 0, light=0;
            for (int x=0; x<bitmap.Width; x+=3) for (int y=0; y<bitmap.Height; y+=3) {
                var p = bitmap.GetPixel(x,y); if (p.A < 90) continue;
                visible++;float luma=(.2126f*p.R+.7152f*p.G+.0722f*p.B)/255;
                if(luma<.39f)dark++;else if(luma>.78f)light++;
            }
            bool lighten=darkSurface && dark>light;
            if (visible == 0 || (lighten?dark:light)*10 < visible*4) return;
            // Only tint the silhouette behind a difficult glyph, once at cache fill.
            // Keep the original opaque pixels at their native scale. No tile or hover ring.
            using (var glyph = (Bitmap)bitmap.Clone())
            using (var g = Graphics.FromImage(bitmap))
            using (var attr=new System.Drawing.Imaging.ImageAttributes()) {
                var matrix=new System.Drawing.Imaging.ColorMatrix();
                matrix.Matrix00=matrix.Matrix11=matrix.Matrix22=0;matrix.Matrix33=.55f;
                matrix.Matrix40=matrix.Matrix41=matrix.Matrix42=lighten?1f:.055f;
                attr.SetColorMatrix(matrix);g.Clear(Color.Transparent);
                int w=bitmap.Width,h=bitmap.Height,d=Math.Max(1,Math.Min(w,h)/42);
                for(int dx=-d;dx<=d;dx+=d)for(int dy=-d;dy<=d;dy+=d)if(Math.Abs(dx)+Math.Abs(dy)==d)
                    g.DrawImage(glyph,new Rectangle(dx,dy,w,h),0,0,w,h,GraphicsUnit.Pixel,attr);
                g.DrawImageUnscaled(glyph,0,0);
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
                Material.Chrome(this,e.Graphics);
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
                Material.Text(e.Graphics,e.Header.Text,Bold,Ink,Rectangle.Inflate(e.Bounds,-5,0));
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

    internal sealed partial class ControlPanel : Form {
        private readonly Harbor app;
        private readonly ListView items = Ui.List();
        private readonly Label status = Ui.Label("", Ui.Small, Ui.Muted);
        private readonly CheckBox dock, collect, catalog, hideForSelected, hideForMaximized, startup, animate, automatic, glass, onlySelected;
        private readonly CheckBox dragPins,showRunning,quickControls,hideBar;
        private readonly TrackBar intensity = new Level(100,"玻璃强度");
        private readonly FrameTimer materialFrame = new FrameTimer();
        private readonly Label percent = Ui.Label("",Ui.Bold,Ui.Accent);
        private readonly TrackBar zoom = new Level(Settings.MaxZoom,"悬停放大百分比");
        private readonly Label zoomValue = Ui.Label("",Ui.Bold,Ui.Accent);
        private readonly Sidebar nav;
        private readonly Label summary = Ui.Label("",Ui.Small,Ui.Muted);
        private readonly ImageList icons = new ImageList { ColorDepth = ColorDepth.Depth32Bit };
        private readonly Button master, restore, browseApps, openBox, hiddenApps;
        private bool loading;
        private Entry Selected { get { return items.SelectedItems.Count == 0 ? null : (Entry)items.SelectedItems[0].Tag; } }

        public ControlPanel(Harbor app) {
            this.app = app;
            scaleFactor=Ui.Scale(this,new Size(100,0)).Width/100.0;
            Ui.Form(this, Store.Product, 994, 688);
            Padding=Padding.Empty;DoubleBuffered=true;
            MinimumSize = Ui.Scale(this, new Size(782, 510));
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            var header = new TableLayoutPanel { Dock=DockStyle.Fill,Margin=Padding.Empty,ColumnCount=3,RowCount=1 };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,Px(154)));
            summary.Anchor=AnchorStyles.Left;summary.Font=Ui.Body;summary.Margin=new Padding(Px(32),0,0,0);
            master = Ui.Button("", false); master.Anchor = AnchorStyles.Right;
            master.Click += delegate { Ui.Try(this, () => app.Set("Enabled", !app.Store.Config.Enabled)); };
            var shortcuts=Ui.Row(); shortcuts.Dock=DockStyle.None; shortcuts.Anchor=AnchorStyles.Right;
            shortcuts.Controls.Add(master);
            openBox=AddButton(shortcuts,"打开收纳盒",true,app.OpenCatalog);
            shortcuts.Margin=new Padding(0,0,Px(9),0);
            master.Margin=new Padding(0,0,Px(8),0);openBox.Margin=Padding.Empty;
            header.Controls.Add(summary,0,0);header.Controls.Add(shortcuts,1,0);

            nav = new Sidebar((float)scaleFactor);

            var pages = Enumerable.Range(0,5).Select(i => new Ui.GlassCard { Dock = DockStyle.Fill, Padding = new Padding(Px(28),Px(12),Px(25),Px(12)), Visible = false }).ToArray();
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
            var table=new Ui.TextSurface{Margin=items.Margin};table.Controls.Add(items);body.Controls.Add(table,0,2);
            var edit = Ui.Row();
            AddButton(edit,"改名 / 分组",false,Edit); AddButton(edit,"上移",false,() => MoveItem(-1)); AddButton(edit,"下移",false,() => MoveItem(1));
            AddButton(edit,"从 Dock 移除",false,Remove); body.Controls.Add(edit,0,3);
            body.Controls.Add(status,0,4);
            var guide=Ui.Button("新手指南",false);guide.Click+=delegate {Ui.Try(this,ShowGuide);};
            var quit=Ui.Button("退出程序",false);quit.Click+=delegate {Ui.Try(this,app.ExitThread);};
            guide.AutoSize=quit.AutoSize=false;nav.Controls.AddRange(new Control[]{guide,quit});
            Action positionButtons=delegate {
                guide.SetBounds(Px(20),nav.Height-Px(56),Px(86),Px(36));
                quit.SetBounds(Px(112),nav.Height-Px(56),Px(86),Px(36));
            };
            nav.SizeChanged+=delegate{positionButtons();};positionButtons();
            manage.Controls.Add(body);

            var design=Stack(settings,"外观与动效");
            var arrange=Ui.Button("大小与位置…",false);
            arrange.Click+=delegate { Ui.Try(this,ShowPosition); };
            var heading=(Panel)design.Controls[0];
            heading.Controls.Add(arrange);arrange.Dock=DockStyle.Right;
            preview=new DockPreview(icons) { Height=Px(260),Margin=new Padding(0,Px(15),0,Px(20)) };
            design.Controls.Add(preview);
            glass = new Ui.Toggle { Text = "液态玻璃", Symbol="\uE81E", Margin=Padding.Empty };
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
            animate = Switch(null,"界面动画",null,"AnimateDock",1);
            var controls=new Panel{Margin=Padding.Empty,Height=Px(169)};
            var material=Slider(glass,"玻璃强度",intensity,percent);
            var motion=Slider(animate,"悬停放大",zoom,zoomValue);
            controls.Controls.AddRange(new[]{material,motion});
            controls.SizeChanged+=delegate {
                bool wide=controls.Width>=Px(560);int gap=Px(14),h=Px(169),w=wide?(controls.Width-gap)/2:controls.Width;
                controls.Height=wide?h:h*2+gap;
                material.SetBounds(0,0,w,h);motion.SetBounds(wide?w+gap:0,wide?0:h+gap,w,h);
                preview.Height=wide?Px(260):Px(185);
            };
            design.Controls.Add(controls);
            zoom.ValueChanged += delegate { zoomValue.Text = "+"+zoom.Value+"%"; preview.Zoom=zoom.Value;preview.Invalidate(); if (!loading && !zoom.Capture) CommitZoom(); };
            zoom.MouseCaptureChanged += delegate { if (!zoom.Capture) CommitZoom(); };
            zoom.MouseUp += delegate { CommitZoom(); }; zoom.Leave += delegate { CommitZoom(); };
            FormClosing += delegate { CommitZoom(); };
            var detail=Ui.Label("悬停图标可预览动效。玻璃强度同步应用于 Dock、收纳盒和控制中心。",Ui.Small,Ui.Muted);
            detail.Margin=new Padding(5,Px(18),0,0);design.Controls.Add(detail);
            var conditions=Stack(rules,"显示规则");
            Section(conditions,"Dock 与窗口");
            dock = Switch(conditions,"显示 Dock", "只控制 Dock 的显示，不改变桌面收纳。", "Dock",0);
            hideForMaximized = Switch(conditions,"窗口最大化或全屏时隐藏 Dock", "仅限 Dock 所在的屏幕，小窗口和右键菜单不受影响。", "HideForMaximized",6);
            hideForSelected = Switch(conditions,"在选中的软件里隐藏 Dock", "名单里的软件在前台时，即使是小窗口也隐藏。", "HideForSelected",5);
            var actions = Ui.Row(); actions.Margin=new Padding(12,10,0,0);
            hiddenApps = AddButton(actions,"",false,ShowHiddenApps);
            AddButton(actions,"大小与位置…",false,ShowPosition);
            conditions.Controls.Add(actions);
            Section(conditions,"Dock 功能");
            dragPins=Switch(conditions,"拖动固定图标排序","按住固定图标拖到新位置，松开保存。按 Esc 可取消。","DragPins",1);
            showRunning=Switch(conditions,"显示正在运行的应用","未固定的应用临时显示在分隔线后，关闭所有窗口后消失。","ShowRunning",2);
            quickControls=Switch(conditions,"控制中心","Dock 末端实时显示连接、音量和电源，点击打开控制中心。","QuickControls",0);
            hideBar=Switch(conditions,"隐藏系统任务栏","右键 Dock 可恢复。关闭 Dock、停用美化或退出时自动恢复。","HideTaskbar",6);
            var shortcutsRow=Ui.Row();shortcutsRow.Margin=new Padding(12,8,0,0);
            AddButton(shortcutsRow,"自定义任务栏入口…",true,ChooseActions);conditions.Controls.Add(shortcutsRow);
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
            AddButton(recovery,"一键卸载…",false,app.Uninstall).ForeColor = Color.FromArgb(189,31,53); switches.Controls.Add(recovery);
            var note=Ui.Label("停用美化或卸载时会恢复桌面。仅退出程序会保留收纳状态。",Ui.Small,Ui.Muted);
            note.Margin=new Padding(12,8,0,0);switches.Controls.Add(note);
            var instructions = new RichTextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, ReadOnly = true, BackColor = Ui.Paper, ForeColor = Ui.Ink, Font = Ui.Body, DetectUrls = false, ScrollBars = RichTextBoxScrollBars.Vertical };
            AddGuide(instructions,"01  添加并打开","点「添加到 Dock」就能用大图标查看桌面的文件夹和快捷方式，也可以浏览其他位置。从桌面拖进项目表或 Dock 也能添加。点击 Dock 图标即可打开项目。按住 Shift 单击文件夹，可扇形预览最多 5 项，按 Esc 收起。要打开控制面板，可在「应用与文件」或开始菜单搜索 Nice Desktop，也可双击托盘图标。");
            AddGuide(instructions,"02  区分和排序","在项目表的「类型」列可区分文件夹和应用。选中一项可改名称、分组或调整顺序。分组名称会出现在 Dock 图标提示里，相邻的不同分组之间有分隔线。");
            AddGuide(instructions,"03  挑选和分类","点击 Dock 的蓝色按钮展开收纳盒，点「＋ 挑选项目」勾选桌面项目或已安装应用。「只加入」保留桌面图标，「加入并隐藏」同时收起可隐藏的图标。按 Ctrl 多选，Shift 连选，Ctrl+A 全选当前结果。点「移动到分类…」，双击目标分类，或选中后点「保存」。也可把文件拖到顶部分类。右键分类名可左移、右移或按名称排序。「全部」和「未分类」固定在最前面。");
            AddGuide(instructions,"04  收纳与恢复","在「应用与文件」底部筛选「桌面可见」或「桌面已隐藏」，选中一项或多项，点击「从桌面隐藏」或「放回桌面」。手动放回的项目会保持可见，包括 Nice Desktop。关闭「自动隐藏桌面项目」后只手动收纳新项目。关闭「应用分类和搜索」会恢复该页收起的项目；关闭「收纳桌面项目」、停用美化或卸载会恢复全部。退出或重启会保留收纳状态。");
            AddGuide(instructions,"05  安全卸载","在「桌面收纳」点击「一键卸载」。程序先恢复收起来的项目；如果失败，会保留数据并提示。收纳目录与配置都保留在这台电脑上，即使换了安装路径也不变。");
            AddGuide(instructions,"06  游戏与位置","横版默认在任务栏上方居中。到「Dock 项目 → 大小与位置」拖动滑杆或输入 "+Settings.MinScale+"%–"+Settings.MaxScale+"% 调整大小，设置 X、Y 偏移，勾选「与任务栏重合」可贴底。右键 Dock 可切换竖版。默认在本屏有最大化或全屏窗口时隐藏，最后一个此类窗口还原、最小化或关闭后重新显示。另可在「显示规则」指定小窗口时也要隐藏 Dock 的软件。");
            AddGuide(instructions,"07  外观","「液态玻璃」同时控制窗口和 Dock，拖动强度滑杆预览透明度和高光。用「悬停放大」调整图标增幅（0%–50%，默认 35%），松开后自动保存。设为 0% 只取消图标放大；关闭「界面动画」也会取消菜单动效。");
            AddGuide(instructions,"08  拖回桌面","按住盒子里的一个图标，拖到桌面空白处松手，图标会移出盒子。按 Esc 取消。桌面被挡住时，右键选「移到桌面并移出收纳盒」。想两边都保留，点下方「放回桌面」。要重新加入，点「＋ 挑选项目」。");
            AddGuide(instructions,"09  系统图标与删除","在「＋ 挑选项目」切换到「系统图标」，可以选择此电脑、回收站等。右键文件、文件夹或桌面快捷方式，选「删除到回收站」，核对路径后确认。删除快捷方式不会卸载软件。只有安装记录的应用可从盒子移除。");
            AddGuide(instructions,"10  排序与切换","按住 Dock 上的固定图标拖动，松开即保存。拖到固定区外或按 Esc 取消。点前台应用图标，窗口缩回图标；再点展开。可在「外观与动效」关闭界面动画。后台应用点击切回，临时图标在最后一个窗口关闭后消失。");
            AddGuide(instructions,"11  控制中心","点 Dock 末端的网络和音量区，拖动滑杆调音量或亮度。点 Wi-Fi 或蓝牙卡片切换开关，点右侧箭头选择网络或设备。选择加密网络后按提示输入密码，按回车连接。特殊认证可点「系统连接」。按 Esc 取消输入或返回。");
            AddGuide(instructions,"12  Dock 状态区","点箭头在 Dock 旁打开系统托盘；隐藏的任务栏保持隐藏。点网络、音量、电源组合打开控制中心；音量条右端可选输出设备。点时间日期打开 Windows 日历。在「显示规则 → 自定义任务栏入口」可调整入口的位置。Dock 被最大化窗口挡住时按 Win+D 回到桌面。");
            AddGuide(instructions,"13  重命名","选中一个项目后按 F2，或右键选「重命名」。软件改显示名称，普通文件和文件夹会同时更改磁盘名称，文件扩展名自动保留。");
            instructions.SelectionStart = 0; instructions.ScrollToCaret();
            var guideText=new Ui.TextSurface();guideText.Controls.Add(instructions);manual.Controls.Add(guideText);
            instructions.BackColor = Ui.Surface;
            var pad=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=2,ColumnCount=2,BackColor=Ui.Surface};
            pad.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,Px(218)));pad.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            pad.RowStyles.Add(new RowStyle(SizeType.Absolute,Px(72)));pad.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var content=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty,BackColor=Ui.Surface};
            content.Controls.AddRange(pages);nav.SelectedIndex=0;
            IntegrateTitleBar(pad,header,shortcuts);
            pad.Controls.Add(nav,0,0);pad.SetRowSpan(nav,2);pad.Controls.Add(header,1,0);pad.Controls.Add(content,1,1);
            Controls.Add(pad);
            LinkGlass(pad);
            Shown+=delegate{ApplyGlass(Ui.GlassStrength);};
            UpdateView();
            var cfg = app.Store.Config;
            ApplyGlass(cfg.Enabled && cfg.Glass && !SystemInformation.HighContrast ? cfg.GlassStrength : 0);
        }
        private static void LinkGlass(Control parent){
            if(parent is Ui.TextSurface)return;
            if(parent is Panel || parent is Label)parent.Paint+=delegate(object sender,PaintEventArgs e){
                Material.Chrome(parent,e.Graphics);
                var label=parent as Label;
                if(label!=null)Material.Text(e.Graphics,label.Text,label.Font,label.ForeColor,label.ClientRectangle);
            };
            foreach(Control child in parent.Controls)LinkGlass(child);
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
            if(IsHandleCreated && Visible && (strength>0)!=backdrop)backdrop=Material.Apply(this,strength>0);nav.Native=backdrop;nav.Invalidate();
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
        private bool backdrop;
        internal bool NativeGlass {get{return backdrop;}}
        private FlowLayoutPanel Stack(Panel page,string title) {
            var viewport=new Panel {Dock=DockStyle.Fill,AutoScroll=true,BackColor=Ui.Surface};
            var stack=new FlowLayoutPanel { BackColor=Ui.Surface,FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=Padding.Empty };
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
                    stack.Size=new Size(width,stack.Controls.Cast<Control>().Sum(c=>c.Height+c.Margin.Vertical));
                } finally {stack.ResumeLayout(true);resizing=false;}
                if(viewport.IsHandleCreated && viewport.Visible && !viewport.Disposing)viewport.BeginInvoke((Action)delegate{
                    if(!viewport.IsDisposed && viewport.Visible)viewport.PerformLayout();
                });
            };
            viewport.ClientSizeChanged+=delegate {fit();};stack.ControlAdded+=delegate {fit();};
            stack.VisibleChanged+=delegate {if(stack.Visible)fit();};
            viewport.Controls.Add(stack);page.Controls.Add(viewport);fit(); return stack;
        }
        private static void Section(FlowLayoutPanel stack,string title) {
            var group=Ui.Label(title,Ui.Body,Ui.Accent);group.Margin=new Padding(12,21,0,7);stack.Controls.Add(group);
        }
        private Control Slider(CheckBox toggle,string label,TrackBar slider,Label value) {
            var card=new Material.Group{Padding=new Padding(Px(15),Px(11),Px(15),Px(12))};
            var row=new TableLayoutPanel{ColumnCount=2,RowCount=3,Dock=DockStyle.Fill,BackColor=Ui.Surface};
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.RowStyles.Add(new RowStyle(SizeType.Absolute,Px(52)));row.RowStyles.Add(new RowStyle(SizeType.Absolute,Px(54)));row.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var name=Ui.Label(label,Ui.Body,Ui.Muted);name.Anchor=AnchorStyles.Left;value.Anchor=AnchorStyles.Right;value.Font=Ui.Title;
            name.Margin=value.Margin=new Padding(10,0,10,0);toggle.Dock=DockStyle.Fill;
            row.Controls.Add(toggle,0,0);row.SetColumnSpan(toggle,2);
            row.Controls.Add(name,0,1);row.Controls.Add(value,1,1);row.Controls.Add(slider,0,2);row.SetColumnSpan(slider,2);
            card.Controls.Add(row);return card;
        }
        private CheckBox Switch(FlowLayoutPanel panel, string label, string detail, string key,int index) {
            var symbols = new[]{"\uE7F4","\uE768","\uE8B7","\uE73A","\uE890","\uE7FC","\uE740","\uE7E8"};
            var box = new Ui.Toggle { Text = label, Detail = detail, BadgeIndex=index, Symbol=symbols[index], Height=Px(66), Margin = Padding.Empty };
            box.CheckedChanged += delegate {
                if (loading) return;
                if (key=="AutoHideDesktop" && box.Checked && MessageBox.Show(this,"这会隐藏桌面上现有和以后新增的快捷方式、文件和文件夹。只想收起几项，请选「否」，再用「挑选项目」。\n\n要开启自动隐藏吗？",Store.Product,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) { UpdateView(); return; }
                Ui.Try(this, () => app.Set(key, box.Checked));
            };
            if(panel!=null)panel.Controls.Add(box);
            return box;
        }
        public void UpdateView() {
            if (IsDisposed) return;
            loading = true;
            string selected = Selected == null ? null : Selected.Id;
            var c = app.Store.Config;
            master.Text = c.Enabled ? "一键停用美化" : "重新启用美化";
            summary.Text = !c.Enabled ? "美化已停用" : !c.Dock ? "Dock 已关闭" : !app.Store.IsCollected ? "桌面收纳已暂停" : "●  美化已开启";
            summary.ForeColor=c.Enabled ? Color.FromArgb(0,100,78) : Ui.Muted;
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
            dragPins.Checked=c.DragPins;showRunning.Checked=c.ShowRunning;quickControls.Checked=c.QuickControls;
            hideBar.Checked=c.HideTaskbar;
            hideForMaximized.Checked=c.HideForMaximized;
            hiddenApps.Text = "选择软件（" + c.HiddenApps.Count + "）…";
            startup.Checked = Windows.AutoStart(); browseApps.Enabled = c.Enabled && c.Catalog; restore.Enabled = !app.Store.IsCollected || !c.Catalog && c.CatalogShortcuts.Count > 0;
            items.BeginUpdate(); items.Items.Clear();
            foreach (string key in icons.Images.Keys.Cast<string>().ToArray()) if (!c.Entries.Any(e => e.Id == key)) icons.Images.RemoveByKey(key);
            foreach (Entry e in c.Entries) {
                string position = e.Home == null ? (e.ShellApp ? "应用列表" : "原位置") : (e.MoveState == 2 ? "已收纳" : (Store.Exists(Store.LaunchPath(e)) ? "桌面" : "待检查"));
                var item = new ListViewItem(new[] { e.Name, e.Folder ? "文件夹" : "应用", e.Group ?? "", position }) { Tag = e };
                if (!icons.Images.ContainsKey(e.Id)) using (var bitmap = Windows.GetIcon(e)) {
                    if (bitmap != null)using(var normalized=Ui.DockIcon(bitmap)){var handle = icons.Handle; icons.Images.Add(e.Id,normalized);}
                }
                item.ImageKey = e.Id;
                items.Items.Add(item); if (e.Id == selected) item.Selected = true;
            }
            items.EndUpdate();
            preview.Config=c;preview.Zoom=zoom.Value;preview.Invalidate();nav.Detail=c.Entries.Count+" 项    ·    "+(c.VerticalDock?"竖向":"横向")+"    ·    "+c.DockScale+"%";nav.Invalidate();
            status.Text = c.Entries.Count + " 个项目   ·   可直接拖入快捷方式或文件夹，双击打开。";
            loading = false;
            UpdateTasks();
        }
        internal void UpdateTasks(){
            var config=app.Store.Config;preview.Tasks=config.ShowRunning?app.Tasks:null;preview.OpenPins=app.OpenPins;preview.Invalidate();
            int count=preview.Tasks==null?0:preview.Tasks.Count;
            ((Ui.Toggle)showRunning).Detail="当前 "+count+" 个未固定应用 · 点击切回，关闭最后一个窗口后消失。";showRunning.Invalidate();
            if(config.ShowRunning)nav.Detail=config.Entries.Count+" 固定   ·   "+count+" 临时   ·   "+config.DockScale+"%";nav.Invalidate();
        }
        private sealed class PlaceButton : RadioButton {
            internal PlaceButton(){Appearance=Appearance.Button;AutoSize=false;DoubleBuffered=true;Cursor=Cursors.Hand;}
            protected override void OnPaint(PaintEventArgs e){
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Ui.Paper);
                using(var p=Ui.Round(Rectangle.Inflate(ClientRectangle,-1,-1),Height/3))
                using(var bg=new SolidBrush(Checked?Ui.Blue:Ui.Surface)){
                    g.FillPath(bg,p);if(Focused && ShowFocusCues)g.DrawPath(Pens.White,p);
                }
                Material.Text(g,Text,Ui.Body,Checked?Color.White:Ui.Muted,ClientRectangle,true);
            }
        }
        private void ChooseActions(){
            var c=app.Store.Config;
            using(var dialog=new Form()){
                Ui.Form(dialog,"自定义任务栏入口",500,588);dialog.StartPosition=FormStartPosition.CenterParent;
                dialog.MinimizeBox=dialog.MaximizeBox=false;dialog.FormBorderStyle=FormBorderStyle.FixedDialog;dialog.Padding=new Padding(Px(18));
                var hint=Ui.Label("选择每个入口的位置。通知和日历共用 Windows 面板。",Ui.Body,Ui.Muted);hint.Dock=DockStyle.Top;hint.Padding=new Padding(0,0,0,Px(12));
                var list=new Panel{Dock=DockStyle.Fill,AutoScroll=true};
                var choices=new Dictionary<string,int>(c.Actions);int y=0;
                foreach(var action in SystemAction.All){
                    var title=action.Label(c.HideTaskbar);var row=new Panel{Bounds=new Rectangle(0,Px(y),Px(438),Px(42)),AccessibleName=title};
                    var label=Ui.Label(title,Ui.Bold,Ui.Ink);label.Location=new Point(Px(6),Px(10));row.Controls.Add(label);
                    choices[action.Id]=c.Placement(action);
                    for(int i=0;i<3;i++){
                        if(i==2 && action.Id=="input")continue;
                        int option=i;var caption=new[]{"隐藏","控制中心","Dock"}[i];
                        var box=new PlaceButton{AccessibleName=title+" · "+caption,Text=caption,Bounds=new Rectangle(Px(164+i*91),Px(4),Px(88),Px(34))};
                        row.Controls.Add(box);box.Checked=i==choices[action.Id];
                        box.CheckedChanged+=delegate{if(box.Checked)choices[action.Id]=option;};
                    }
                    list.Controls.Add(row);y+=42;
                }
                var footer=Ui.Row();footer.Dock=DockStyle.Bottom;footer.Padding=new Padding(0,Px(12),0,0);
                var clock=new CheckBox{AutoSize=true,Text="首页显示时钟",Checked=!c.HideClock,Margin=new Padding(0,Px(8),Px(40),0)};
                var cancel=Ui.Button("取消",false);cancel.DialogResult=DialogResult.Cancel;
                var save=Ui.Button("保存",true);save.DialogResult=DialogResult.OK;
                footer.Controls.AddRange(new Control[]{clock,cancel,save});dialog.AcceptButton=save;dialog.CancelButton=cancel;
                dialog.Controls.AddRange(new Control[]{list,footer,hint});
                if(dialog.ShowDialog(this)==DialogResult.OK)app.SetActions(choices,!clock.Checked);
            }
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
