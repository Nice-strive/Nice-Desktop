using System;
using System.Diagnostics;
using System.Windows.Forms;

namespace DeskHarbor {
    // All tracks use elapsed time, including when a frame is missed or direction changes.
    internal static class Motion {
        internal static bool Enabled=true;
        internal static bool Allowed { get { return Enabled && SystemInformation.IsMenuAnimationEnabled && !SystemInformation.HighContrast; } }
        internal static long Now { get { return Stopwatch.GetTimestamp(); } }
        internal static double Milliseconds(long start) { return (Now-start)*(1000.0/Stopwatch.Frequency); }
        internal static double Ease(double t) { double u=1-t; return 1-u*u*u; }
        // Critically damped spring, normalized to arrive exactly at the deadline.
        internal static double Spring(double t) { return (1-(1+7*t)*Math.Exp(-7*t))/(1-8*Math.Exp(-7)); }
        internal static double Reveal(double from,bool closing,double t) {
            return closing ? from*(1-t*(.42+.58*t)) : from+(1-from)*Ease(t);
        }
    }

    // A timer exists only for controls which have actually animated. No idle ticks.
    internal sealed class Tween : IDisposable {
        private readonly Control owner;
        private readonly Action redraw;
        private Timer timer;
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
            if(timer==null) {timer=new Timer { Interval=15 }; timer.Tick+=Tick;}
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
