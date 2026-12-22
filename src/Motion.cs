using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DeskHarbor {
    // All tracks use elapsed time, including when a frame is missed or direction changes.
    internal static class Motion {
        internal const int ExpandMs=286,CollapseMs=206;
        internal static bool Enabled=true;
        internal static bool Allowed { get { return Enabled && SystemInformation.IsMenuAnimationEnabled && !SystemInformation.HighContrast; } }
        internal static long Now { get { return Stopwatch.GetTimestamp(); } }
        internal static double Milliseconds(long start) { return (Now-start)*(1000.0/Stopwatch.Frequency); }
        internal static double Ease(double t) { double u=1-t; return 1-u*u*u; }
        internal static double Reveal(double from,bool closing,double t) {
            return closing ? from*(1-t*(.42+.58*t)) : from+(1-from)*Ease(t);
        }
    }

    // One track per hit target. A damped spring peaks once (~5% overshoot)
    // and reverses from the displayed size, never from a neighbouring icon.
    internal struct HoverSpring {
        private float origin,target,startDrop;
        private long start;
        private bool moving;
        internal float Value {get;private set;}
        internal float Drop {get;private set;}
        internal bool Active {get{return moving || Value!=0;}}
        internal bool Aim(float value) {
            if(target==value)return false;
            origin=Value;startDrop=Drop;target=value;start=Motion.Now;moving=true;return true;
        }
        internal bool Advance() {return moving && Sample(Motion.Milliseconds(start));}
        internal bool Sample(double milliseconds) {
            if(!moving)return false;
            double t=milliseconds/(target>origin?240:200);
            if(t>=1){Value=target;Drop=0;moving=false;return false;}
            double x=7.4*t;
            double response=1-Math.Exp(-.95*x)*(Math.Cos(x)+.95*Math.Sin(x));
            Value=(float)(origin+(target-origin)*response);
            // Surface tension: compress, stretch towards the free edge, then
            // settle. A reversal retains both the displayed size and the shape.
            double impulse=-Math.Sin(3.6*Math.PI*t)*Math.Exp(-2.9*t)*(1-t);
            Drop=(float)(startDrop*(1-response)+impulse*(target-origin));return true;
        }
        internal Rectangle IconBounds(int x,int y,int side,int zoom,bool vertical,int direction,int thickness) {
            int size=Dock.HoverSize(side,Value,zoom);
            float k=zoom/(float)Settings.MaxZoom;
            int stretch=(int)Math.Round(size*Drop*.32f*k);
            int along=Math.Min((int)(side*1.10),size-stretch/2);
            int across=Math.Min(thickness-4,Math.Min((int)(side*1.17),size+stretch));
            int room=Math.Max(0,(thickness-across)/2-2);
            int lift=direction*Math.Min(room,Math.Max(-room,(int)Math.Round(side*k*(Value*.044f+Drop*.115f))));
            return vertical?new Rectangle(x+lift-across/2,y-along/2,across,along):new Rectangle(x-along/2,y+lift-across/2,along,across);
        }
        // A fleeting meniscus behind the glyph, not a tile over its artwork.
        // It vanishes at both end points, even when a pointer stays over a pin.
        internal void DrawDrop(Graphics g,int x,int y,int thickness,int zoom,bool vertical,int direction) {
            if(zoom==0 || !moving || Ui.GlassStrength==0)return;
            float t=Math.Max(0,Math.Min(1,Value)),weight=4*t*(1-t)*zoom/Settings.MaxZoom;
            if(weight<.03f)return;
            var state=g.Save();g.SmoothingMode=SmoothingMode.AntiAlias;g.TranslateTransform(x,y);
            if(vertical)g.RotateTransform(-90);
            float scale=thickness/70f;g.ScaleTransform(scale,-direction*scale);
            float neck=3+6*(1-t),width=17*weight+4;
            using(var drop=new GraphicsPath()) {
                drop.AddBezier(-width,33,-neck,31,-neck,22,-12,10);
                drop.AddBezier(-12,10,-14,-6,14,-6,12,10);
                drop.AddBezier(12,10,neck,22,neck,31,width,33);
                drop.CloseFigure();
                using(var fill=new LinearGradientBrush(new Point(0,5),new Point(0,34),Color.FromArgb((int)(weight*180),171,222,255),Color.FromArgb((int)(weight*42),150,191,235)))
                using(var edge=new Pen(Color.FromArgb((int)(weight*168),230,250,255),1.15f)) {
                    g.FillPath(fill,drop);g.DrawPath(edge,drop);
                }
            }
            g.Restore(state);
        }
    }

    // One compositor wait for every active track on this UI thread. Only the
    // UI thread edits subscribers; stale posts cannot tick a restarted clock.
    internal sealed class FrameTimer : IDisposable {
        [ThreadStatic] private static Pump shared;
        private sealed class Pump {
            private readonly Timer fallback=new Timer{Interval=48};
            private readonly System.Threading.SynchronizationContext ui;
            private Action tracks;
            private volatile int generation;
            private long last;
            private bool dispatching;
            [System.Runtime.InteropServices.DllImport("dwmapi.dll")] private static extern int DwmFlush();
            internal Pump(){
                ui=System.Threading.SynchronizationContext.Current as WindowsFormsSynchronizationContext ?? new WindowsFormsSynchronizationContext();
                fallback.Tick+=delegate{if(Motion.Milliseconds(last)>32)Dispatch();};
            }
            private void Dispatch(){
                var frame=tracks;
                if(dispatching || frame==null || Motion.Milliseconds(last)<4)return;
                last=Motion.Now;dispatching=true;
                try{frame();}finally{dispatching=false;}
            }
            internal void Add(Action tick){
                bool running=tracks!=null;tracks+=tick;if(running)return;
                int run=++generation,pending=0;last=0;fallback.Start();
                System.Threading.SendOrPostCallback render=delegate{
                    try{if(run==generation)Dispatch();}
                    finally{System.Threading.Interlocked.Exchange(ref pending,0);}
                };
                System.Threading.ThreadPool.QueueUserWorkItem(delegate{
                    while(run==generation){
                        long start=Motion.Now;
                        try{if(DwmFlush()!=0 || Motion.Milliseconds(start)<2)System.Threading.Thread.Sleep(8);}
                        catch(EntryPointNotFoundException){return;}catch(DllNotFoundException){return;}
                        if(run!=generation || System.Threading.Interlocked.Exchange(ref pending,1)!=0)continue;
                        try{ui.Post(render,null);}catch(InvalidOperationException){return;}
                    }
                });
            }
            internal void Remove(Action tick){tracks-=tick;if(tracks==null){++generation;fallback.Stop();}}
        }
        internal event EventHandler Tick;
        internal bool Enabled{get;private set;}
        private bool disposed;
        private void Fire(){if(Enabled && Tick!=null)Tick(this,EventArgs.Empty);}
        internal void Start(){if(disposed || Enabled)return;if(shared==null)shared=new Pump();Enabled=true;shared.Add(Fire);}
        internal void Stop(){if(!Enabled)return;Enabled=false;shared.Remove(Fire);}
        public void Dispose(){Stop();disposed=true;Tick=null;}
    }

    internal sealed class Tween : IDisposable {
        private readonly Control owner;
        private readonly Action redraw;
        private FrameTimer timer;
        private long start;
        private int duration;
        private double origin,target;
        internal double Value {get;private set;}
        internal Tween(Control owner, Action redraw=null) {
            this.owner=owner; this.redraw=redraw??owner.Invalidate;
            owner.Disposed+=delegate { Dispose(); };
            owner.VisibleChanged+=delegate { if(!owner.Visible && timer!=null) Snap(target); };
        }
        internal void Snap(double value) {
            if(timer!=null)timer.Stop();
            Value=target=value;
        }
        internal void To(double value,int ms) {
            if(owner.IsDisposed || owner.Disposing)return;
            if(!owner.Visible || !owner.IsHandleCreated || !Motion.Allowed) { Snap(value);redraw();return; }
            if(target==value)return;
            if(timer==null) {timer=new FrameTimer(); timer.Tick+=Tick;}
            origin=Value; target=value; start=Motion.Now;duration=ms;
            timer.Start();
        }
        private void Tick(object sender,EventArgs e) {
            double t=Motion.Milliseconds(start)/duration;
            if(t>=1 || !Motion.Enabled)Snap(target);
            else Value=origin+(target-origin)*Motion.Ease(t);
            redraw();
        }
        public void Dispose(){if(timer!=null)timer.Dispose();timer=null;}
    }
}
