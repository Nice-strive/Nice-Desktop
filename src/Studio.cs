using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DeskHarbor {
    internal static class Studio {
        internal static void Mark(Graphics g) {
            for(int i=2;i>=0;--i) {
                var state = g.Save();
                g.TranslateTransform(0,-6+i*6); g.ScaleTransform(1,.60f); g.RotateTransform(45);
                Color start = i==0 ? Color.FromArgb(146,220,255) : i==1 ? Color.FromArgb(59,142,255) : Color.FromArgb(20,77,193);
                Color end = i==0 ? Color.FromArgb(19,92,235) : i==1 ? Color.FromArgb(18,52,158) : Color.FromArgb(7,21,86);
                using(var tile = Ui.Round(new Rectangle(-13,-13,26,26),5))
                using(var bg = new LinearGradientBrush(new Rectangle(-13,-13,26,26),start,end,22f))
                using(var rim = new Pen(Color.FromArgb(i==0 ? 205 : 120,184,224,255),1.1f)) {
                    g.FillPath(bg,tile); g.DrawPath(rim,tile);
                }
                g.Restore(state);
            }

        }
        internal static void DrawMark(Graphics g,float x,float y,float size) {
            var state=g.Save();g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TranslateTransform(x,y);g.ScaleTransform(size/36,size/36);Mark(g);g.Restore(state);
        }
        private static void Ridge(Graphics g,Color top,Color bottom,params PointF[] points) {
            using(var path=new GraphicsPath())
            using(var paint=new LinearGradientBrush(new Rectangle(0,40,720,174),top,bottom,90f)) {
                path.AddBeziers(points);path.AddLine(726,214,-6,214);path.CloseFigure();g.FillPath(paint,path);
            }
        }
        // An original little landscape, cached once per size. No wallpaper/screen capture.
        internal static Bitmap Coast(Size size) {
            var image=new Bitmap(size.Width,size.Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(image)) {
                g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(size.Width/720f,size.Height/210f);
                using(var sky=new LinearGradientBrush(new Rectangle(0,-1,720,155),Color.White,Color.White,90f)) {
                    sky.InterpolationColors=new ColorBlend {Positions=new[]{0f,.44f,.74f,1f},Colors=new[]{Color.FromArgb(81,146,218),Color.FromArgb(157,213,243),Color.FromArgb(255,223,198),Color.FromArgb(253,169,146)}};
                    g.FillRectangle(sky,0,0,720,153);
                }
                float sunWidth=57f*size.Height*720/(size.Width*210f);
                using(var sun=new SolidBrush(Color.FromArgb(255,249,219)))g.FillEllipse(sun,539-sunWidth/2,44,sunWidth,57);
                using(var haze=new Pen(Color.FromArgb(116,255,248,235),2)) {
                    g.DrawBezier(haze,385,60,437,56,461,62,490,61);
                    g.DrawBezier(haze,529,71,552,70,568,66,624,69);
                }
                Ridge(g,Color.FromArgb(140,177,221),Color.FromArgb(254,212,207),new PointF(-6,65),new PointF(135,2),new PointF(220,126),new PointF(325,85),new PointF(381,59),new PointF(403,105),new PointF(493,111),new PointF(588,120),new PointF(640,44),new PointF(726,35));
                Ridge(g,Color.FromArgb(58,125,185),Color.FromArgb(159,205,225),new PointF(-6,48),new PointF(126,27),new PointF(180,122),new PointF(370,117),new PointF(570,112),new PointF(559,147),new PointF(726,45));
                using(var sea=new LinearGradientBrush(new Rectangle(0,125,720,90),Color.FromArgb(158,222,230),Color.FromArgb(42,134,177),86f))g.FillRectangle(sea,0,126,720,85);
                using(var light=new Pen(Color.FromArgb(155,255,240,202),1.5f))for(int i=0;i<16;i++) {
                    int x=539+(i*43)%29-14; g.DrawLine(light,x-18+i,129+i*4,x+18-i,129+i*4);
                }
                Ridge(g,Color.FromArgb(21,68,134),Color.FromArgb(38,133,161),new PointF(-6,51),new PointF(104,68),new PointF(122,148),new PointF(257,147),new PointF(489,148),new PointF(589,174),new PointF(726,74));
                Ridge(g,Color.FromArgb(8,30,84),Color.FromArgb(16,76,121),new PointF(-6,99),new PointF(139,107),new PointF(147,228),new PointF(392,188),new PointF(542,175),new PointF(572,143),new PointF(726,124));
                using(var pen=new Pen(Color.FromArgb(28,77,120),1.7f))for(int i=0;i<3;i++) {
                    float x=375+i*21,y=i==1?42:51+i*3;
                    g.DrawBezier(pen,x-7,y-3,x-2,y-3,x,y,x,y+1);g.DrawBezier(pen,x,y+1,x+2,y-2,x+4,y-4,x+8,y-4);
                }
            }
            return image;
        }
    }
    internal sealed class CoastBanner : Control {
        public CoastBanner() {DoubleBuffered=ResizeRedraw=true;TabStop=false;}
        protected override void OnPaint(PaintEventArgs e) {
            if(Width<64 || Height<32)return;
            using(var clip=Ui.Round(ClientRectangle,14))
            using(var coast=Studio.Coast(Size)) {
                e.Graphics.SetClip(clip,CombineMode.Intersect);e.Graphics.DrawImageUnscaled(coast,0,0);
            }
        }
    }
    internal sealed class DockPreview : Control {
        private readonly ImageList icons;
        private readonly Tween pulse;
        private Bitmap coast;
        private Rectangle plate;
        private int hot=-1,step,count;
        internal Settings Config;
        internal int Zoom;
        internal DockPreview(ImageList icons) {
            this.icons=icons; DoubleBuffered=ResizeRedraw=true; pulse=new Tween(this);
            AccessibleName="Dock 外观预览"; AccessibleRole=AccessibleRole.Graphic; TabStop=false;
        }
        protected override void OnSizeChanged(EventArgs e) {
            base.OnSizeChanged(e);Ui.RoundControl(this,18);
            if(coast!=null) {coast.Dispose();coast=null;}
        }
        protected override void Dispose(bool disposing){if(disposing && coast!=null)coast.Dispose();base.Dispose(disposing);}
        private void Hover(int index) {
            if(hot==index || !Motion.Allowed)return;
            if(index<0) {pulse.To(0,100);return;}
            hot=index;pulse.Snap(0);pulse.To(1,145);Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);if(step==0 || !plate.Contains(e.Location)) {Hover(-1);return;}
            int i=(Config.VerticalDock?e.Y-plate.Top:e.X-plate.Left)-step/6;
            int next=i<0 || i>=step*count?-1:i/step;
            if(next==hot && hot>=0 && Motion.Allowed)pulse.To(1,145);else Hover(next);
        }
        protected override void OnMouseLeave(EventArgs e) {base.OnMouseLeave(e);Hover(-1);}
        protected override void OnPaint(PaintEventArgs e) {
            if(Width<80 || Height<60 || Config==null)return;
            var g=e.Graphics; if(coast==null)coast=Studio.Coast(Size);
            using(var clip=Ui.Round(ClientRectangle,18)) {
                g.Clear(BackColor);g.SetClip(clip,CombineMode.Intersect);g.DrawImageUnscaled(coast,0,0);
            }
            bool vertical=Config.VerticalDock;
            int extent=(vertical?Height:Width)-20;
            int first=Config.Catalog?1:0;
            count=Math.Min(Math.Max(1,extent/24),Config.Entries.Count+first);
            if(count==0)return;
            step=Math.Min(extent*3/(count*3+1),Math.Min((vertical?Width:Height)*2/3,Font.Height*34*Config.DockScale/1000));
            int length=count*step+step/3,thick=step*7/6;
            plate=vertical?new Rectangle(Width/4-thick/2,(Height-length)/2,thick,length):new Rectangle((Width-length)/2,(Height-thick)*2/3,length,thick);
            var save=g.Save();g.TranslateTransform(plate.X,plate.Y);
            Ui.PaintGlass(g,new Rectangle(Point.Empty,plate.Size),Ui.GlassStrength);
            bool motion=Motion.Allowed;
            for(int i=0;i<count;i++) {
                int along=step/6+i*step+step/2;
                int x=vertical?thick/2:along,y=vertical?along:thick/2;
                float p=hot==i && motion?(float)pulse.Value:0;
                int side=DeskHarbor.Dock.HoverSize(step*7/8,p,Zoom);
                if(i<first)Studio.DrawMark(g,x,y,side);
                else {
                    var entry=Config.Entries[i-first];
                    int index=icons.Images.IndexOfKey(entry.Id);
                    var rect=new Rectangle(x-side/2,y-side/2,side,side);
                    if(index<0)g.DrawIcon(SystemIcons.Application,rect);
                    else using(var image=icons.Images[index])g.DrawImage(image,rect);
                }
            }
            g.Restore(save);
        }
    }
    // Keep the native trackbar's keyboard and accessibility behavior, replace its track and thumb.
    internal sealed class Level : TrackBar {
        public Level(int maximum,string label) {
            Maximum=maximum;TickStyle=TickStyle.None;AutoSize=false;AccessibleName=label;
            BackColor=Ui.Surface; Cursor=Cursors.Hand; Margin=Padding.Empty;Dock=DockStyle.Fill;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            ValueChanged+=delegate{Invalidate();};
        }
        private int Radius {get{return Math.Max(4,Math.Min(Height/3,Ui.Body.Height/2));}}
        private void SetPoint(int x) {
            int inset=Radius+3;
            Value=Math.Min(Maximum,Math.Max(Minimum,Minimum+(int)Math.Round((double)(x-inset)*(Maximum-Minimum)/Math.Max(1,Width-2*inset))));
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==0x201 || m.Msg==0x203) {Focus(); Capture=true;SetPoint((short)m.LParam.ToInt64());return;}
            if(Capture && (m.Msg==0x200 || m.Msg==0x202)) {SetPoint((short)m.LParam.ToInt64()); if(m.Msg==0x202)Capture=false;return;}
            base.WndProc(ref m);
        }
        protected override void OnPaint(PaintEventArgs e) {
            int r=Radius,inset=r+3,mid=Height/2,span=Width-2*inset;if(span<=0)return;
            int x=inset+span*(Value-Minimum)/Math.Max(1,Maximum-Minimum);
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var track=new Pen(Ui.Line,6){StartCap=LineCap.Round,EndCap=LineCap.Round}) {
                g.DrawLine(track,inset,mid,Width-inset,mid);
                track.Color=Enabled?Ui.Blue:Ui.Muted;
                if(x>inset)g.DrawLine(track,inset,mid,x,mid);
            }
            using(var shadow=new SolidBrush(Color.FromArgb(28,Ui.Ink)))g.FillEllipse(shadow,x-r-1,mid-r,2*r+2,2*r+3);
            g.FillEllipse(Brushes.White,x-r,mid-r,2*r,2*r);
            using(var edge=new Pen(Focused?Ui.Blue:Ui.Line,Focused?2:1))g.DrawEllipse(edge,x-r,mid-r,2*r,2*r);
        }
    }

    internal sealed class Steps : Control {
        private readonly Tween progress;
        internal Steps() {
            DoubleBuffered=ResizeRedraw=true; TabStop=false; AccessibleRole=AccessibleRole.ProgressBar;
            progress=new Tween(this);
        }
        internal void ShowStep(int index,int count) {
            AccessibleName=(index+1)+" / "+count;
            progress.To((index+1)/(double)count,220);
        }
        protected override void OnPaint(PaintEventArgs e) {
            if(Width<16)return;
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var pen=new Pen(Ui.Line,4){StartCap=LineCap.Round,EndCap=LineCap.Round}) {
                g.DrawLine(pen,3,Height/2,Width-4,Height/2);
                pen.Color=Ui.Blue;g.DrawLine(pen,3,Height/2,3+(int)((Width-7)*progress.Value),Height/2);
            }
        }
    }
}
