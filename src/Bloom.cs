using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DeskHarbor {
    // A short-lived non-activating overlay. Render the app's own controls once, then
    // stretch one cached surface; the real search field retains keyboard focus.
    internal sealed class Bloom : Form {
        private readonly Rectangle destination,anchor;
        private readonly bool vertical;
        private readonly bool reverse;
        private readonly bool windowFlight;
        private readonly int gap;
        private readonly Bitmap surface;
        private readonly Graphics graphics;
        private readonly IntPtr memory,bitmap,previous;
        private bool released;
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window,int key,ref int value,int size);
        // An empty window region hides child controls but not the compositor's
        // acrylic backdrop. Stage the entire HWND off all monitors instead. The
        // window keeps focus and its normal client size for IME and rendering.
        internal static void Stage(Form host,Rectangle target) {
            int disable=1;
            DwmSetWindowAttribute(host.Handle,3,ref disable,4); // no shell transition on top of ours
            var work=SystemInformation.VirtualScreen;
            int x=work.Left-target.Width-128;
            if(x < -32000)x=work.Right+128;
            host.Bounds=new Rectangle(x,work.Top,target.Width,target.Height);
        }
        internal static void Restore(Form host,Rectangle target) {
            host.Bounds=target;
            if(host.Visible)host.Refresh();
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Header {
            internal int size,width,height;
            internal ushort planes,bits;
            internal int compression,bytes,x,y,used,important;
        }
        [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc,ref Header info,uint usage,out IntPtr pixels,IntPtr section,uint offset);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr window,IntPtr screen,ref Point point,ref Size size,IntPtr source,ref Point origin,uint key,ref uint blend,uint flags);
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {
            get {var p=base.CreateParams;p.ExStyle|=0x08080080;if(windowFlight)p.ExStyle|=0x20;return p;} // window flights pass mouse input through
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==0x21) {m.Result=new IntPtr(3);return;} // MA_NOACTIVATE
            base.WndProc(ref m);
        }
        internal static Rectangle BoundsAt(Rectangle target,Rectangle icon,bool vertical,double progress) {
            // Start just clear of the invoking button, even when it is at a corner.
            // Unfold away from the Dock before the sides spread. Reverse along
            // exactly the same path, including when the user clicks mid-flight.
            double along=(1-progress)*(.84+.18*progress),across=(1-progress)*(.83-.16*progress);
            int width=(int)Math.Round(target.Width*(1-(vertical?across:along)));
            int height=(int)Math.Round(target.Height*(1-(vertical?along:across)));
            int x=vertical?(target.Right<=icon.Left?target.Right-width:target.Left):target.X+(int)Math.Round((icon.Left+icon.Width*.5-target.Left)*along);
            int y=!vertical?(target.Bottom<=icon.Top?target.Bottom-height:target.Top):target.Y+(int)Math.Round((icon.Top+icon.Height*.5-target.Top)*along);
            return new Rectangle(Math.Max(target.X,Math.Min(target.Right-width,x)),Math.Max(target.Y,Math.Min(target.Bottom-height,y)),width,height);
        }
        // Unlike the launcher, an application can be anywhere relative to its icon.
        internal static Rectangle FlightBounds(Rectangle target,Rectangle icon,bool vertical,double p){
            double along=p*(.66+.34*p),across=p*(1.15-.15*p);
            double x=vertical?across:along,y=vertical?along:across;
            return new Rectangle((int)Math.Round(icon.X+(target.X-icon.X)*x),(int)Math.Round(icon.Y+(target.Y-icon.Y)*y),
                (int)Math.Round(icon.Width+(target.Width-icon.Width)*x),(int)Math.Round(icon.Height+(target.Height-icon.Height)*y));
        }
        internal Bloom(Rectangle target,Rectangle icon,bool vertical,bool flight=false) {
            windowFlight=flight;
            this.destination=target;this.anchor=icon;this.vertical=vertical;
            reverse=vertical?icon.Right<=target.Left:icon.Bottom<=target.Top;
            if(flight)reverse=vertical?icon.Left+icon.Width/2<target.Left+target.Width/2:icon.Top+icon.Height/2<target.Top+target.Height/2;
            int clearance=vertical?(reverse?target.Left-icon.Right:icon.Left-target.Right):(reverse?target.Top-icon.Bottom:icon.Top-target.Bottom);
            gap=!flight && clearance>0 && clearance<=40?clearance:0;
            FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
            AutoScaleMode=AutoScaleMode.None;Bounds=target;
            try {
                var header=new Header {size=40,width=target.Width+(vertical?gap:0),height=-target.Height-(vertical?0:gap),planes=1,bits=32};
                IntPtr pixels;
                memory=CreateCompatibleDC(IntPtr.Zero);
                bitmap=CreateDIBSection(memory,ref header,0,out pixels,IntPtr.Zero,0);
                if(memory==IntPtr.Zero || bitmap==IntPtr.Zero || pixels==IntPtr.Zero)throw new ExternalException();
                previous=SelectObject(memory,bitmap);
                if(previous==IntPtr.Zero)throw new ExternalException();
                surface=new Bitmap(header.width,-header.height,header.width*4,PixelFormat.Format32bppPArgb,pixels);
                graphics=Graphics.FromImage(surface);
                graphics.CompositingMode=CompositingMode.SourceCopy;
                graphics.InterpolationMode=InterpolationMode.Bilinear;graphics.PixelOffsetMode=PixelOffsetMode.Half;
            } catch {Dispose();throw;}
        }
        private Bitmap frame;
        private Rectangle lastBounds;
        internal void WindowFrame(Bitmap image){frame=image;}
        internal void CaptureContent(Control body,Color background) {
            // DrawToBitmap uses WM_PRINT, not desktop capture. RGB flattens GDI text's zero alpha.
            using(var content=new Bitmap(destination.Width,destination.Height,PixelFormat.Format32bppRgb)) {
                var catalog=body.FindForm() as Catalog;
                using(var canvas=Graphics.FromImage(content))canvas.Clear(background);
                if(catalog!=null)catalog.Printing=true;
                try {body.DrawToBitmap(content,body is Form?body.ClientRectangle:body.Bounds);}finally{if(catalog!=null)catalog.Printing=false;}
                if(frame==null)frame=new Bitmap(destination.Width,destination.Height,PixelFormat.Format32bppPArgb);
                using(var g=Graphics.FromImage(frame)) {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    using(var path=Ui.Round(new Rectangle(Point.Empty,frame.Size),9))
                    using(var image=new TextureBrush(content,WrapMode.Clamp))g.FillPath(image,path);
                }
            }
        }
        internal void RefreshIcons(IconGrid grid,Point offset) {
            using(var g=Graphics.FromImage(frame)) {
                g.TranslateTransform(offset.X,offset.Y);
                grid.PaintPreview(g);
            }
        }
        // The free edge unfurls first, while the lip closest to the Dock stays
        // tethered to the actual icon. Use one-pixel slices to avoid band seams.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static uint Mix(uint a,uint b,uint t) {
            const uint mask=0x00ff00ff;
            return ((((a&mask)*(256-t)+(b&mask)*t)>>8)&mask) |
                   ((((a>>8&mask)*(256-t)+(b>>8&mask)*t))&0xff00ff00);
        }
        internal static void PaintWarp(Bitmap target,Bitmap source,Size size,double p,bool vertical,bool reverse,double center) {
            PaintSlice(target,source,size,p,vertical,reverse,center,Point.Empty);
        }
        private static unsafe void PaintSlice(Bitmap target,Bitmap source,Size size,double p,bool vertical,bool reverse,double center,Point offset) {
            int length=vertical?size.Width:size.Height,span=vertical?size.Height:size.Width;
            if(length<=0 || span<=0 || size.Width>target.Width || size.Height>target.Height || p<0 || p>1 || double.IsNaN(p) || double.IsNaN(center))throw new ArgumentOutOfRangeException();
            double pinch=.94*Math.Pow(1-p,1.45);
            center=Math.Max(0,Math.Min(1,center));
            var input=source.LockBits(new Rectangle(Point.Empty,source.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
            try {
                var output=target.LockBits(new Rectangle(offset,size),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
                try {
                    int sx=vertical?input.Stride/4:1,sy=vertical?1:input.Stride/4;
                    int dx=vertical?output.Stride/4:1,dy=vertical?1:output.Stride/4;
                    int cols=vertical?source.Height:source.Width,rows=vertical?source.Width:source.Height;
                    for(int i=0;i<length;i++) {
                        double t=(i+.5)/length;if(reverse)t=1-t;
                        double cut=span*pinch*t*t*t*(4-3*t),left=cut*center,right=span-cut+left;
                        int begin=Math.Max(0,(int)left),end=Math.Min(span,(int)Math.Ceiling(right));
                        int v=Math.Max(0,(int)(((i+.5)*rows/length-.5)*256));
                        uint* row=(uint*)input.Scan0+(v>>8)*sy;
                        uint* below=(v>>8)<rows-1?row+sy:row;
                        uint* dest=(uint*)output.Scan0+i*dy;
                        int j=0;
                        for(;j<begin;j++)dest[j*dx]=0;
                        double step=cols/(right-left);
                        long u=(long)(((begin+.5-left)*step-.5)*65536),du=(long)(step*65536);
                        for(;j<end;j++,u+=du) {
                            int col=(int)(u>>16);
                            if((uint)col>=(uint)(cols-1)) {
                                int k=col<0?0:(cols-1)*sx;
                                dest[j*dx]=Mix(row[k],below[k],(uint)v&255);continue;
                            }
                            int a=col*sx,b=a+sx;
                            if(row[a]==row[b] && row[a]==below[a] && row[a]==below[b]) {dest[j*dx]=row[a];continue;}
                            uint weight=((uint)u>>8)&255;
                            dest[j*dx]=Mix(Mix(row[a],row[b],weight),Mix(below[a],below[b],weight),(uint)v&255);
                        }
                        if(end>begin) {
                            dest[begin*dx]=Mix(dest[begin*dx],0,(uint)((left-begin)*256));
                            dest[(end-1)*dx]=Mix(dest[(end-1)*dx],0,(uint)((end-right)*256));
                        }
                        for(;j<span;j++)dest[j*dx]=0;
                    }
                } finally {target.UnlockBits(output);}
            } finally {source.UnlockBits(input);}
        }
        // A narrow liquid neck occupies just the gap between the menu and its
        // source. Shrink the neck to a point, then release it without a second HWND.
        private void Neck(Size frameSize,double p,double center) {
            int span=vertical?frameSize.Height:frameSize.Width;
            float link=(float)Math.Max(0,1-p/.72);
            float radius=Math.Min(span*.24f,(vertical?anchor.Height:anchor.Width)*.47f)*link;
            float mid=Math.Max(radius,Math.Min(span-radius,(float)(span*center)));
            var save=graphics.Save();
            using(var matrix=vertical?new Matrix(0,1,reverse?-1:1,0,reverse?gap:frameSize.Width,0):
                new Matrix(1,0,0,reverse?-1:1,0,reverse?gap:frameSize.Height))graphics.Transform=matrix;
            graphics.FillRectangle(Brushes.Transparent,0,0,span,gap);
            if(radius>1) {
                graphics.SmoothingMode=SmoothingMode.AntiAlias;
                float neck=radius*(.85f-(float)p*.95f);
                using(var shape=new GraphicsPath()) {
                    shape.AddBezier(mid-radius,0,mid-neck,gap*.32f,mid-neck,gap*.72f,mid-radius,gap);
                    shape.AddLine(mid-radius,gap,mid+radius,gap);
                    shape.AddBezier(mid+radius,gap,mid+neck,gap*.72f,mid+neck,gap*.32f,mid+radius,0);
                    shape.CloseFigure();
                    using(var fill=new LinearGradientBrush(new Point(0,0),new Point(0,gap),Color.FromArgb(228,230,238,255),Color.FromArgb(190,215,230,252)))
                    using(var edge=new Pen(Color.FromArgb(155,238,248,255),1.1f)) {
                        graphics.FillPath(fill,shape);graphics.DrawPath(edge,shape);
                    }
                }
            }
            graphics.Restore(save);graphics.Flush(FlushIntention.Sync);
        }
        internal bool PresentFrame(double p,double fade=1) {
            var bounds=windowFlight?FlightBounds(destination,anchor,vertical,p):BoundsAt(destination,anchor,vertical,p);
            bool settled=windowFlight && p==1 && bounds==lastBounds;
            if(bounds==lastBounds && fade==1 && !settled)return true;
            lastBounds=bounds;
            var point=bounds.Location;var size=bounds.Size;
            double center=vertical?(anchor.Top+anchor.Height*.5-point.Y)/size.Height:(anchor.Left+anchor.Width*.5-point.X)/size.Width;
            int extra=p<.72 && Ui.GlassStrength>0?gap:0;
            var offset=reverse?new Point(vertical?extra:0,vertical?0:extra):Point.Empty;
            // Settle the warp sooner on very large displays, then let GDI scale the last frames.
            double warp=p*Math.Max(1,Math.Sqrt(destination.Width*destination.Height/1700000.0));
            if(settled && fade<1)return PresentSurface(point,size,fade);
            else if(warp<.987)PaintSlice(surface,frame,size,warp,vertical,reverse,center,offset);
            else {
                graphics.DrawImage(frame,new Rectangle(offset,size),0,0,frame.Width,frame.Height,GraphicsUnit.Pixel);
                graphics.Flush(FlushIntention.Sync);
            }
            if(extra>0) {
                Neck(size,p,center);point.Offset(-offset.X,-offset.Y);
                if(vertical)size.Width+=extra;else size.Height+=extra;
            }
            return PresentSurface(point,size,Math.Min(1,p*2.25)*fade);
        }
        private bool PresentSurface(Point point,Size size,double alpha){
            var zero=Point.Empty;
            uint opacity=(uint)Math.Round(255*alpha);
            uint blend=0x01000000|(opacity<<16);
            return UpdateLayeredWindow(Handle,IntPtr.Zero,ref point,ref size,memory,ref zero,0,ref blend,2);
        }
        protected override void Dispose(bool disposing) {
            if(disposing && !released) {
                released=true;
                if(frame!=null)frame.Dispose();if(graphics!=null)graphics.Dispose();if(surface!=null)surface.Dispose();
                if(previous!=IntPtr.Zero)SelectObject(memory,previous);
                if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);if(memory!=IntPtr.Zero)DeleteDC(memory);
            }
            base.Dispose(disposing);
        }
    }
}
