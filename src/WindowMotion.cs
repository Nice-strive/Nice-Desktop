using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskHarbor {
    internal static partial class Windows {
        internal sealed class WindowMotion : IDisposable {
            [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr w,IntPtr dc,uint flags);
            [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(IntPtr w,out uint affinity);
            [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr w);
            [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr w,int attribute,ref int v,int bytes);
            [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")] private static extern int FrameBounds(IntPtr w,int key,out Edges rect,int bytes);
            private Rectangle icon;
            private bool vertical,closing,disabledTransition;
            private Bitmap badge;
            private Bloom overlay;
            private Rectangle recentBounds;
            private IntPtr target;
            private uint owner;
            private bool launching,restorePending;
            private long handedOff,fadeStart;
            private Rectangle workArea,display,normal;
            private bool maximized;
            private FrameTimer timer;
            private int revision;
            private long start;
            private static int capturing;
            // One small, short-lived image lets a restore start before Windows paints the HWND.
            private Bitmap recent;
            private IntPtr recentWindow;
            private uint recentOwner;
            private Timer expiry;
            private void Forget(){
                if(expiry!=null){expiry.Dispose();expiry=null;}
                if(recent!=null){recent.Dispose();recent=null;}
            }
            private void Remember(Bitmap image,Rectangle bounds){
                Forget();
                var screen=Screen.FromHandle(target);
                display=screen.Bounds;workArea=screen.WorkingArea;maximized=IsZoomed(target);
                normal=NormalBounds(target);
                double ratio=Math.Min(1,720.0/Math.Max(image.Width,image.Height));
                recent=new Bitmap(Math.Max(1,(int)(image.Width*ratio)),Math.Max(1,(int)(image.Height*ratio)),PixelFormat.Format32bppPArgb);
                using(var g=Graphics.FromImage(recent))g.DrawImage(image,new Rectangle(Point.Empty,recent.Size));
                recentWindow=target;recentOwner=owner;recentBounds=bounds;
                expiry=new Timer{Interval=12000};expiry.Tick+=delegate{Forget();};expiry.Start();
            }
            private static Rectangle NormalBounds(IntPtr window){
                var placement=new Placement{Length=Marshal.SizeOf(typeof(Placement))};
                return GetWindowPlacement(window,ref placement)?Rect(placement.Normal):Rectangle.Empty;
            }
            private bool PlacementMatches(IntPtr window){
                var screen=Screen.FromRectangle(recentBounds);
                return screen.Bounds==display && (!maximized || screen.WorkingArea==workArea) &&
                    (maximized || (normal!=Rectangle.Empty && normal==NormalBounds(window)));
            }

            internal void Begin(Rectangle source,bool upright,Bitmap image){
                Finish();icon=source;vertical=upright;
                if(Motion.Allowed && image!=null)badge=(Bitmap)image.Clone();
            }
            // A cold launch has no usable window image yet. Animate only the icon,
            // never hide or replay a window that Windows has already presented.
            internal void Launch(){
                if(!Motion.Allowed || badge==null){Finish();return;}
                try{
                    var screen=Screen.FromRectangle(icon).Bounds;
                    int side=Math.Min(120,icon.Width*2);
                    int x=icon.Left+icon.Width/2,y=icon.Top+icon.Height/2;
                    if(vertical)x+=x<screen.Left+screen.Width/2?side:-side;
                    else y+=y<screen.Top+screen.Height/2?side:-side;
                    var bounds=new Rectangle(x-side/2,y-side/2,side,side);
                    launching=true;closing=false;
                    overlay=new Bloom(bounds,icon,vertical,true);
                    overlay.WindowFrame(badge);badge=null;
                    if(!overlay.PresentFrame(0)){Finish();return;}
                    overlay.Show();StartFrames();
                }catch(Exception){Finish();}
            }
            private void StartFrames(){
                start=Motion.Now;timer=new FrameTimer();timer.Tick+=Step;timer.Start();
            }
            private bool SameWindow(){
                uint pid;return target!=IntPtr.Zero && GetWindowThreadProcessId(target,out pid)!=0 && pid==owner;
            }
            private void Prepare(IntPtr w,bool change){
                target=w;GetWindowThreadProcessId(w,out owner);
                if(change){
                    int disable=1;disabledTransition=DwmSetWindowAttribute(w,3,ref disable,4)==0;
                }
            }
            internal void Restore(IntPtr w){
                Prepare(w,false);
                uint affinity;
                if(!Motion.Allowed || recent==null || recentWindow!=w || recentOwner!=owner || IsHungAppWindow(w) ||
                    !GetWindowDisplayAffinity(w,out affinity) || affinity!=0 || !PlacementMatches(w) || !Screen.FromRectangle(icon).Bounds.IntersectsWith(recentBounds)){
                    RestoreNow(w);Dispose();return;
                }
                // Keep the real window minimized until the handoff. Its region, focus
                // and client area are never borrowed for the effect.
                restorePending=true;closing=false;
                try{
                    overlay=new Bloom(recentBounds,icon,vertical,true){TopMost=true};
                    overlay.WindowFrame(recent);recent=null;Forget();
                    if(!overlay.PresentFrame(0)){Finish();return;}
                    overlay.Show();StartFrames();
                }catch(Exception){Finish();}
            }
            private static void RestoreNow(IntPtr w){
                if(IsIconic(w))ShowWindowAsync(w,9);
                var popup=GetLastActivePopup(w);
                SetForegroundWindow(popup!=IntPtr.Zero && IsWindowVisible(popup)?popup:w);
            }
            internal async void Minimize(IntPtr w){
                if(!Motion.Allowed){ShowWindowAsync(w,6);Dispose();return;}
                int ticket=revision;Prepare(w,false);
                try{await Collapse(w,ticket);}
                catch(Exception){if(ticket==revision){if(SameWindow())ShowWindowAsync(w,6);Dispose();}}
            }
            private static bool Measure(IntPtr w,out Rectangle outer,out Rectangle bounds){
                Edges rect,visible;outer=bounds=Rectangle.Empty;
                if(!GetWindowRect(w,out rect) || IsHungAppWindow(w))return false;
                outer=Rect(rect);bounds=FrameBounds(w,9,out visible,16)==0?Rectangle.Intersect(outer,Rect(visible)):outer;
                return bounds.Width>=110 && bounds.Height>=80 && (long)outer.Width*outer.Height<=4600000;
            }
            // Only ask the target window to render. Never read the desktop behind it.
            private static Bitmap Snapshot(IntPtr w,Rectangle outer,Rectangle bounds){
                try{
                    uint affinity;if(!GetWindowDisplayAffinity(w,out affinity) || affinity!=0)return null;
                    using(var rgb=new Bitmap(outer.Width,outer.Height,PixelFormat.Format32bppRgb)){
                        using(var g=Graphics.FromImage(rgb)){
                            var dc=g.GetHdc();try{if(!PrintWindow(w,dc,2))return null;}finally{g.ReleaseHdc(dc);}
                        }
                        bool content=false;
                        for(int i=1;i<8;i++)if((rgb.GetPixel(rgb.Width*i/8,rgb.Height/2).ToArgb()&0xffffff)!=0){content=true;break;}
                        if(!content)return null;
                        var result=new Bitmap(bounds.Width,bounds.Height,PixelFormat.Format32bppPArgb);
                        using(var g=Graphics.FromImage(result))g.DrawImageUnscaled(rgb,outer.Left-bounds.Left,outer.Top-bounds.Top);
                        return result;
                    }
                }catch(Exception){return null;}
                finally{System.Threading.Interlocked.Exchange(ref capturing,0);}
            }
            private async Task Collapse(IntPtr w,int ticket){
                Rectangle outer,bounds;
                if(!Measure(w,out outer,out bounds) || !Screen.FromRectangle(icon).Bounds.IntersectsWith(bounds)){
                    ShowWindowAsync(w,6);Dispose();return;
                }
                Bitmap frame=null;
                try{
                    if(System.Threading.Interlocked.CompareExchange(ref capturing,1,0)==0){
                        var read=Task.Run(()=>Snapshot(w,outer,bounds));
                        if(await Task.WhenAny(read,Task.Delay(75))==read)frame=await read;
                        else ReleaseLateFrame(read);
                    }
                    if(ticket!=revision)return;
                    if(!SameWindow() || IsIconic(w) || !IsWindowVisible(w) || GetAncestor(GetForegroundWindow(),3)!=w){Dispose();return;}
                    if(!Motion.Allowed || IsHungAppWindow(w)){ShowWindowAsync(w,6);Dispose();return;}
                    if(frame==null){ShowWindowAsync(w,6);Dispose();return;}
                    Remember(frame,bounds);closing=true;
                    overlay=new Bloom(bounds,icon,vertical,true){TopMost=true};
                    overlay.WindowFrame(frame);frame=null;
                    if(!overlay.PresentFrame(1)){ShowWindowAsync(w,6);Dispose();return;}
                    overlay.Show();Prepare(w,true);ShowWindowAsync(w,6);StartFrames();
                }finally{if(frame!=null)frame.Dispose();}
            }
            private static async void ReleaseLateFrame(Task<Bitmap> read){
                using(await read.ConfigureAwait(false)){}
            }
            private void Step(object sender,EventArgs e){
                if(sender!=timer)return;
                try{
                    double t=Motion.Milliseconds(start)/(launching?175:closing?Motion.CollapseMs:Motion.ExpandMs);
                    if(!launching && (!SameWindow() || restorePending && !IsIconic(target))){
                        restorePending=false;Finish();return;
                    }
                    if(!Motion.Enabled){Finish();return;}
                    if(!launching && !closing){RestoreFrame(t);return;}
                    if(t>=1 || !overlay.PresentFrame(Motion.Reveal(closing?1:0,closing,t),launching?1-t*t:1))Finish();
                }catch(Exception){Dispose();}
            }
            private void RestoreFrame(double t){
                if(restorePending){
                    // Finish geometry before showing the HWND, even if a tick was skipped.
                    double progress=Motion.Ease(Math.Min(1,t/.78));
                    if(!overlay.PresentFrame(progress)){Finish();return;}
                    if(progress>=1){handedOff=Motion.Now;Handoff();}
                    return;
                }
                // SW_RESTORE is asynchronous. Hold at the endpoint for the compositor,
                // but never leave a topmost bitmap over a slow or redirected window.
                if(Motion.Milliseconds(handedOff)>190){Finish();return;}
                if(fadeStart==0){
                    if(IsIconic(target) || !IsWindowVisible(target))return;
                    Rectangle outer,actual;
                    if(!Measure(target,out outer,out actual))return;
                    // The first restored frame can still include the invisible resize border.
                    if(actual!=recentBounds && Motion.Milliseconds(handedOff)<80)return;
                    fadeStart=Motion.Now;return;
                }
                double fade=Motion.Milliseconds(fadeStart)/58;
                if(fade>=1 || !overlay.PresentFrame(1,1-fade*fade*(3-2*fade)))Finish();
            }
            private void Handoff(){
                restorePending=false;
                if(!SameWindow() || !IsIconic(target))return;
                Prepare(target,true);RestoreNow(target);
            }
            public void Dispose(){Finish();Forget();}
            private void Finish(){
                ++revision;
                if(timer!=null){timer.Dispose();timer=null;}
                if(restorePending)Handoff();
                if(disabledTransition && SameWindow()){int enable=0;DwmSetWindowAttribute(target,3,ref enable,4);}
                handedOff=fadeStart=0;launching=disabledTransition=false;target=IntPtr.Zero;
                if(overlay!=null){overlay.Dispose();overlay=null;}
                if(badge!=null){badge.Dispose();badge=null;}
            }
        }
    }
}
