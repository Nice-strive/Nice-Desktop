using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DeskHarbor {
    internal static class Studio {
        internal static void RunningFilm(Graphics g,Rectangle cell) {
            int side=(int)(Math.Min(cell.Width,cell.Height)*.89f);
            if(side<8)return;
            var inset=new Rectangle(cell.X+(cell.Width-side)/2,cell.Y+(cell.Height-side)/2,side,side);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            // Keep the gradient seam outside the antialiased edge of the film.
            using(var path=Ui.Round(inset,side/4))
            using(var film=new LinearGradientBrush(Rectangle.Inflate(inset,1,1),Color.FromArgb(112,243,251,255),Color.FromArgb(86,50,116,211),90f))
                g.FillPath(film,path);
        }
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
        // Cache the wallpaper at preview size so hovering only moves the foreground.
        private static Color Tone(int rgb,int opacity=255) {return Color.FromArgb(opacity,Color.FromArgb(rgb));}
        private static void Fold(Graphics g,int[] points,float angle,params Color[] colors) {
            using(var sheet=new GraphicsPath()) {
                for(int i=0;i<points.Length-2;i+=6)sheet.AddBezier(points[i],points[i+1],points[i+2],points[i+3],points[i+4],points[i+5],points[i+6],points[i+7]);
                sheet.AddLine(760,290,-50,290);sheet.CloseFigure();
                using(var paint=new LinearGradientBrush(new Rectangle(-2,-2,724,264),Color.White,Color.White,angle))
                using(var rim=new Pen(Color.FromArgb(46,255,255,255),1f)) {
                    var stops=new float[colors.Length];for(int i=0;i<colors.Length;i++)stops[i]=(float)i/(colors.Length-1);
                    paint.InterpolationColors=new ColorBlend{Positions=stops,Colors=colors};
                    g.FillPath(paint,sheet);g.DrawPath(rim,sheet);
                }
            }
        }
        internal static Bitmap Coast(Size size) {
            var image=new Bitmap(size.Width,size.Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(image)) {
                g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(size.Width/720f,size.Height/260f);
                using(var sky=new LinearGradientBrush(new Rectangle(-1,-1,722,262),Color.White,Color.White,23f)) {
                    sky.InterpolationColors=new ColorBlend{Positions=new[]{0f,.4f,.7f,1f},Colors=new[]{Tone(0xa9c9f4),Tone(0xdce6f9),Tone(0xf6e3dd),Tone(0xffecdc)}};
                    g.FillRectangle(sky,-1,-1,722,262);
                }
                Fold(g,new[]{-50,154,178,174,272,-60,402,31,548,134,633,18,760,3},30,Tone(0x92b9dd),Tone(0xb9b3da),Tone(0xe0cee5),Tone(0xffeedf),Tone(0xe2bec1));
                Fold(g,new[]{-50,17,134,-22,241,180,453,82,586,21,656,9,760,83},35,Tone(0x5d84bf),Tone(0x7daee1),Tone(0xbfdaed),Tone(0xe7dded),Tone(0xf2c9c4));
                Fold(g,new[]{-50,63,164,76,237,282,478,138,600,44,650,43,760,56},28,Tone(0x436eac),Tone(0x79a4ce),Tone(0x8abdd7),Tone(0xd2d7e6),Tone(0xf6dbcc));
                Fold(g,new[]{-50,123,115,103,255,361,510,188,624,109,673,104,760,108},50,Tone(0xa2cbe4),Tone(0x6592c9),Tone(0x6581b6),Tone(0xa9a9ce),Tone(0xf0dbd9));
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
                e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                using(var texture=new TextureBrush(coast,WrapMode.Clamp))e.Graphics.FillPath(texture,clip);
            }
        }
    }
    internal sealed class DockPreview : Control {
        private readonly ImageList icons;
        private readonly FrameTimer animation=new FrameTimer();
        private HoverSpring[] springs=new HoverSpring[0];
        private int hot=-1;
        private Bitmap coast;
        private Rectangle plate;
        private int step,count;
        internal Settings Config;
        internal System.Collections.Generic.IList<RunningApp> Tasks;
        internal System.Collections.Generic.HashSet<string> OpenPins;
        internal int Zoom;
        internal DockPreview(ImageList icons) {
            this.icons=icons; DoubleBuffered=ResizeRedraw=true; animation.Tick+=delegate{
                bool active=false;
                for(int i=0;i<springs.Length;i++)active|=springs[i].Advance();
                if(!active)animation.Stop();Invalidate(plate);
            };
            VisibleChanged+=delegate{if(!Visible){animation.Stop();hot=-1;Array.Clear(springs,0,springs.Length);}};
            AccessibleName="Dock 外观预览"; AccessibleRole=AccessibleRole.Graphic; TabStop=false;
        }
        protected override void OnSizeChanged(EventArgs e) {
            base.OnSizeChanged(e);
            if(coast!=null) {coast.Dispose();coast=null;}
        }
        protected override void Dispose(bool disposing){if(disposing){animation.Dispose();if(coast!=null)coast.Dispose();}base.Dispose(disposing);}
        private void Hover(int index) {
            if(index==hot)return;
            if(hot>=0)springs[hot].Aim(0);
            hot=index;
            if(hot>=0)springs[hot].Aim(1);
            animation.Start();
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if(step==0 || !plate.Contains(e.Location) || !Motion.Allowed || Zoom==0){Hover(-1);return;}
            int point=(Config.VerticalDock?e.Y-plate.Top:e.X-plate.Left)-step/6;
            Hover(point<0 || point>=count*step?-1:point/step);
        }
        protected override void OnMouseLeave(EventArgs e) {base.OnMouseLeave(e);Hover(-1);}
        protected override void OnPaint(PaintEventArgs e) {
            if(Width<80 || Height<60 || Config==null)return;
            var g=e.Graphics; if(coast==null)coast=Studio.Coast(Size);
            using(var clip=Ui.Round(ClientRectangle,18)) {
                Material.Chrome(this,g);g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var texture=new TextureBrush(coast,WrapMode.Clamp))g.FillPath(texture,clip);
            }
            bool vertical=Config.VerticalDock;
            int extent=(vertical?Height:Width)-20;
            int first=Config.Catalog?1:0;
            int tasks=Config.ShowRunning && Tasks!=null?Tasks.Count:0;
            int taskStart=Config.Entries.Count+first,commandStart=taskStart+tasks;
            var actions=Config.DockActions;
            var statusKinds=DockStatus.Kinds(Config);
            int minimumEnd=0;
            foreach(var kind in statusKinds)minimumEnd+=DockStatus.Width(kind,24,vertical);
            count=Math.Min(Math.Max(first,(extent-minimumEnd)/24),commandStart+actions.Length);
            if(count!=springs.Length){springs=new HoverSpring[count];hot=-1;}
            if(count==0 && statusKinds.Length==0){step=0;return;}
            step=Math.Min((vertical?Width:Height)*2/3,Font.Height*34*Config.DockScale/1000);
            int length;
            do{
                length=count*step+step/3;
                foreach(var kind in statusKinds)length+=DockStatus.Width(kind,step,vertical);
                if(length<=extent || step<=1)break;
                --step;
            }while(true);
            int thick=step*7/6;
            plate=vertical?new Rectangle(Width/4-thick/2,(Height-length)/2,thick,length):new Rectangle((Width-length)/2,(Height-thick)*2/3,length,thick);
            var save=g.Save();g.TranslateTransform(plate.X,plate.Y);
            for(int n=10;n>=0;n-=2){
                using(var shade=new SolidBrush(Color.FromArgb(6+(10-n),25,45,109)))
                using(var layer=Ui.Round(new Rectangle(-n,4-n,plate.Width+2*n,plate.Height+2*n),thick*39/100+n))g.FillPath(shade,layer);
            }
            Ui.PaintGlass(g,new Rectangle(Point.Empty,plate.Size),Ui.GlassStrength,statusKinds.Length>0);
            bool motion=Motion.Allowed;
            for(int i=0;i<count;i++) {
                int along=step/6+i*step+step/2;
                int x=vertical?thick/2:along,y=vertical?along:thick/2;
                if(motion)springs[i].DrawDrop(g,x,y,thick,Zoom,vertical,vertical?1:-1);
                var rect=springs[i].IconBounds(x,y,step*7/8,motion?Zoom:0,vertical,vertical?1:-1,thick);
                if((i>=taskStart && i<commandStart) || (i>=first && i<taskStart && OpenPins!=null && OpenPins.Contains(Config.Entries[i-first].Id)))
                    Studio.RunningFilm(g,new Rectangle(x-step/2,y-step/2,step,step));
                if(i<first){
                    var icon=g.Save();g.TranslateTransform(rect.Left+rect.Width*.5f,rect.Top+rect.Height*.5f);g.ScaleTransform(rect.Width/36f,rect.Height/36f);
                    Studio.Mark(g);g.Restore(icon);
                }
                else if(i>=commandStart){
                    var icon=g.Save();g.TranslateTransform(rect.Left+rect.Width*.5f,rect.Top+rect.Height*.5f);g.ScaleTransform(rect.Width/36f,rect.Height/36f);
                    SystemAction.Draw(g,actions[i-commandStart].Icon);g.Restore(icon);
                }else if(i>=taskStart){
                    if(i==taskStart && i>0)using(var pen=new Pen(Ui.Muted,2)){
                        if(vertical)g.DrawLine(pen,thick/4,y-step/2,thick*3/4,y-step/2);else g.DrawLine(pen,x-step/2,thick/4,x-step/2,thick*3/4);
                    }
                    var image=Tasks[i-taskStart].Icon;if(image==null)g.DrawIcon(SystemIcons.Application,rect);else g.DrawImage(image,rect);
                }else {
                    var entry=Config.Entries[i-first];
                    int index=icons.Images.IndexOfKey(entry.Id);
                    if(index<0)g.DrawIcon(SystemIcons.Application,rect);
                    else using(var image=icons.Images[index])g.DrawImage(image,rect);
                }
            }
            if(statusKinds.Length>0){
                int start=step/6+count*step;
                if(count>0)using(var line=new Pen(Color.FromArgb(56,28,45,78))) {
                    if(vertical)g.DrawLine(line,thick/5,start,thick*4/5,start);else g.DrawLine(line,start,thick/5,start,thick*4/5);
                }
                var sample=new DockStatus{Network=4,Volume=75,Battery=100,Plugged=true,Time="09:41",Date="2026/12/22"};
                foreach(var kind in statusKinds){
                    int span=DockStatus.Width(kind,step,vertical);
                    sample.Draw(g,kind,vertical?new Rectangle(0,start,thick,span):new Rectangle(start,0,span,thick));
                    start+=span;
                }
            }
            g.Restore(save);
        }
    }
    // Keep the native trackbar's keyboard and accessibility behavior, replace its track and thumb.
    internal sealed class Level : TrackBar {
        internal Action<Graphics> DrawSurface;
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
            if(DrawSurface!=null)DrawSurface(g);else if(FindForm() is ControlPanel)Material.Chrome(this,g);
            using(var track=new Pen(Ui.Line,DrawSurface!=null?9:6){StartCap=LineCap.Round,EndCap=LineCap.Round}) {
                g.DrawLine(track,inset,mid,Width-inset,mid);
                track.Color=Enabled?Ui.Blue:Ui.Muted;
                if(x>inset)g.DrawLine(track,inset,mid,x,mid);
            }
            using(var shadow=new SolidBrush(Color.FromArgb(40,Color.Black)))g.FillEllipse(shadow,x-r-1,mid-r,2*r+2,2*r+3);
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
