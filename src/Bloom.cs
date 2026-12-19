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
        private readonly Bitmap surface;
        private readonly Graphics graphics;
        private readonly IntPtr memory,bitmap,previous;
        private bool released;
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
            get {var p=base.CreateParams;p.ExStyle|=0x08080080;return p;} // no activate, layered, tool window
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==0x21) {m.Result=new IntPtr(3);return;} // MA_NOACTIVATE
            base.WndProc(ref m);
        }
        internal static Rectangle BoundsAt(Rectangle target,Rectangle icon,bool vertical,double progress) {
            // Start just clear of the invoking button, even when it is at a corner.
            double left=1-progress;
            int width=(int)Math.Round(target.Width*(1-.77*left));
            int height=(int)Math.Round(target.Height*(1-.77*left));
            int x=vertical?(target.Right<=icon.Left?target.Right-width:target.Left):target.X+(int)Math.Round((icon.Left+icon.Width*.5-target.Left)*.77*left);
            int y=!vertical?(target.Bottom<=icon.Top?target.Bottom-height:target.Top):target.Y+(int)Math.Round((icon.Top+icon.Height*.5-target.Top)*.77*left);
            return new Rectangle(Math.Max(target.X,Math.Min(target.Right-width,x)),Math.Max(target.Y,Math.Min(target.Bottom-height,y)),width,height);
        }
        internal Bloom(Rectangle target,Rectangle icon,bool vertical) {
            this.destination=target;this.anchor=icon;this.vertical=vertical;
            FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
            AutoScaleMode=AutoScaleMode.None;Bounds=target;
            try {
                var header=new Header {size=40,width=target.Width,height=-target.Height,planes=1,bits=32};
                IntPtr pixels;
                memory=CreateCompatibleDC(IntPtr.Zero);
                bitmap=CreateDIBSection(memory,ref header,0,out pixels,IntPtr.Zero,0);
                if(memory==IntPtr.Zero || bitmap==IntPtr.Zero || pixels==IntPtr.Zero)throw new ExternalException();
                previous=SelectObject(memory,bitmap);
                if(previous==IntPtr.Zero)throw new ExternalException();
                surface=new Bitmap(target.Width,target.Height,target.Width*4,PixelFormat.Format32bppPArgb,pixels);
                graphics=Graphics.FromImage(surface);
                graphics.CompositingMode=CompositingMode.SourceCopy;
                graphics.InterpolationMode=InterpolationMode.Bilinear;graphics.PixelOffsetMode=PixelOffsetMode.Half;
            } catch {Dispose();throw;}
        }
        private Bitmap frame;
        private Rectangle lastBounds;
        internal void CaptureContent(Control body,Color background) {
            // DrawToBitmap uses WM_PRINT, not desktop capture. RGB flattens GDI text's zero alpha.
            using(var content=new Bitmap(body.Width,body.Height,PixelFormat.Format32bppRgb)) {
                body.DrawToBitmap(content,body.ClientRectangle);
                if(frame==null)frame=new Bitmap(destination.Width,destination.Height,PixelFormat.Format32bppPArgb);
                using(var g=Graphics.FromImage(frame)) {
                    g.Clear(Color.Transparent);
                    using(var path=Ui.Round(new Rectangle(Point.Empty,frame.Size),28)) {
                        g.SetClip(path);
                        using(var fill=new SolidBrush(background))g.FillRectangle(fill,0,0,frame.Width,frame.Height);
                        g.DrawImageUnscaled(content,body.Left,body.Top);
                    }
                }
            }
        }
        internal void RefreshIcons(IconGrid grid,Point offset) {
            using(var g=Graphics.FromImage(frame)) {
                g.TranslateTransform(offset.X,offset.Y);
                grid.PaintPreview(g);
            }
        }
        internal bool PresentFrame(double p) {
            var bounds=BoundsAt(destination,anchor,vertical,p);
            if(bounds==lastBounds)return true;
            lastBounds=bounds;
            var point=bounds.Location;var size=bounds.Size;var zero=Point.Empty;
            graphics.DrawImage(frame,new Rectangle(zero,size),0,0,frame.Width,frame.Height,GraphicsUnit.Pixel);
            graphics.Flush(FlushIntention.Sync);
            uint opacity=(uint)Math.Round(255*Math.Min(1,p*1.52));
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
