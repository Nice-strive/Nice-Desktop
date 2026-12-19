using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace DeskHarbor {
    internal sealed partial class Catalog {
        private Rectangle sourceIcon, destination;
        private readonly Control content;
        private Bloom bloom;
        private bool clipped;
        private Timer transition;
        private int frameRun;
        private int framePending;
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")] private static extern int DwmFlush();
        private Timer release;
        private readonly Stopwatch clock = new Stopwatch();
        private bool retracting;
        private int modalDepth, focusRevision;
        internal bool HasDialog { get { return modalDepth != 0 || !Enabled || IsHandleCreated && !Windows.IsWindowEnabled(Handle); } }
        private DialogResult WithDialog(Func<DialogResult> show) {
            ++modalDepth; ++focusRevision;
            try {
                if (IsLauncher && (retracting || amount < 1)) FinishOpening();
                return show();
            }
            finally { --modalDepth; ++focusRevision; }
        }
        private void FinishOpening() {
            StopFrames(); retracting = false; amount=1;
            ShowContent();
            ReleaseBloom();
            RefreshAfterOpening();
        }
        private bool refreshOnOpen;
        private void RefreshAfterOpening() {
            if (!refreshOnOpen || IsDisposed || !Visible) return;
            refreshOnOpen = false;
            if (revision==0 || loadFailed) RefreshContents(false,true);
        }
        private double amount, from;
        internal void ApplyGlass(int strength) {
            Ui.Glass(this,strength);
            grid.UpdateGlass();
            categories.BackColor = BackColor;
        }
        internal bool IsLauncher { get { return !sourceIcon.IsEmpty; } }

        internal static Rectangle LauncherBounds(Rectangle work,Rectangle icon,Size desired,bool vertical=false) {
            if(vertical) {
                var rotated=LauncherBounds(new Rectangle(work.Top,work.Left,work.Height,work.Width),new Rectangle(icon.Top,icon.Left,icon.Height,icon.Width),new Size(desired.Height,desired.Width));
                return new Rectangle(rotated.Y,rotated.X,rotated.Height,rotated.Width);
            }
            int margin = 14, gap = 20;
            int above = icon.Top-work.Top-margin-gap, below = work.Bottom-icon.Bottom-margin-gap;
            int width = Math.Min(work.Width-2*margin,desired.Width);
            int height = Math.Min(work.Height-2*margin,Math.Min(desired.Height,Math.Max(1,Math.Max(above,below))));
            int x = icon.Left+icon.Width/2-width/2;
            int y = above >= below ? icon.Top-gap-height : icon.Bottom+gap;
            return new Rectangle(Math.Max(work.Left+margin,Math.Min(work.Right-margin-width,x)),
                Math.Max(work.Top+margin,Math.Min(work.Bottom-margin-height,y)),width,height);
        }
        private void ConfigureLauncher(Rectangle anchor) {
            sourceIcon = anchor;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            MinimumSize = Size.Empty; DoubleBuffered = true;
            transition = new Timer { Interval = 50 };
            transition.Tick += delegate {if(clock.ElapsedMilliseconds-lastFrame>=35)Step();};
            release = new Timer { Interval = 18000 };
            release.Tick += delegate { release.Stop(); if (!Visible && !IsDisposed) Close(); };
            Disposed += delegate { StopFrames();transition.Dispose(); release.Dispose(); ReleaseBloom(); };
            Activated += delegate { ++focusRevision; };
            Deactivate += delegate {
                if (IsDisposed || Disposing || retracting || HasDialog || !IsHandleCreated || !Visible) return;
                // Focus can switch briefly while presenting the animation or an IME.
                // An outside click is an explicit dismissal; losing focus alone isn't.
                var pointer=Cursor.Position;
                if (sourceIcon.Contains(pointer) || Bounds.Contains(pointer) || !Windows.PointerPressed()) return;
                int request = ++focusRevision;
                BeginInvoke((Action)delegate {
                    if (request != focusRevision || IsDisposed || Disposing || !Visible || HasDialog || ContainsFocus || ActiveForm == this) return;
                    if (OwnedForms.Length > (bloom==null?0:1)) return;
                    if (filters.Visible || extras.Visible || categories.ContextMenuStrip.Visible) return;
                    Dismiss();
                });
            };
            PositionLauncher(anchor);
        }
        private void PositionLauncher(Rectangle anchor) {
            sourceIcon = anchor;
            destination = LauncherBounds(Screen.FromRectangle(anchor).WorkingArea,anchor,Ui.Scale(this,new Size(940,655)),app.Store.Config.VerticalDock);
            Bounds=destination;
            StageLauncher();
        }
        private void StageLauncher() {
            amount=MotionEnabled?0:1;
            if(amount==0)ClipContent();else {Ui.RoundControl(this,28);clipped=false;}
        }
        private void ClipContent() {
            if(clipped)return;
            var previous=Region; Region=new Region(Rectangle.Empty);
            if(previous!=null)previous.Dispose();
            clipped=true;
        }
        private void ShowContent() {
            if(!clipped)return;
            Ui.RoundControl(this,28);clipped=false;
            if(Visible) {grid.UpdateGlass();Update();}
        }
        private void ReleaseBloom() {
            if(bloom!=null){bloom.Dispose();bloom=null;}
        }
        internal void Prepare() {
            // Created on deliberate hover only. No file moves or desktop collection on hover.
            release.Start();
            foreach(Control child in Controls) PrepareHandles(child);
            RefreshContents();
        }
        private static void PrepareHandles(Control control) {
            var handle=control.Handle;
            foreach(Control child in control.Controls)PrepareHandles(child);
        }
        internal void Reopen(Rectangle anchor) {
            release.Stop(); StopFrames(); ++focusRevision; retracting = false;
            PositionLauncher(anchor);
            bool wasShown=shownOnce;
            Windows.Present(this);
            if (wasShown) Reveal();
        }
        internal void Toggle(Rectangle anchor) {
            if (!Visible) { Reopen(anchor); return; }
            if (!retracting) { Dismiss(); return; }
            ++focusRevision; retracting=false; from=amount;
            search.Focus();StartFrames();
        }
        private void Park() {
            StopFrames(); ++focusRevision;
            Hide();ReleaseBloom(); amount=0; retracting = false; release.Start();
            // Reset filters after hiding, not on the first frame of the next click.
            grid.ClearSelection(); ShowAll();
        }
        private bool MotionEnabled { get { return app.Store.Config.AnimateDock && Motion.Allowed; } }
        private bool shownOnce;
        private void Reveal() {
            if (!Visible || IsDisposed) return;
            shownOnce=true;from=0;amount=0;
            search.Focus();refreshOnOpen=true;
            // Start the asynchronous lookup now, without waiting for the animation to end.
            if(revision==0)RefreshAfterOpening();
            if (!MotionEnabled || !StartBloom()) { FinishOpening(); return; }
            StartFrames();
        }
        private bool refreshIcons;
        private bool StartBloom() {
            if(bloom!=null)return true;
            if(destination.Width<100 || destination.Height<100 || (long)Width*Height>4600000)return false;
            try {
                bloom=new Bloom(destination,sourceIcon,app.Store.Config.VerticalDock);
                refreshIcons=grid.Count==0 || !grid.HasIcon(0);
                bloom.CaptureContent(content,BackColor);
                bloom.MouseDown+=delegate {if(!retracting)FinishOpening();};
                if(!bloom.PresentFrame(amount))return false;
                bloom.Show(this);
                ClipContent();
                return true;
            } catch(Exception ex) {
                Debug.WriteLine(ex);return false;
            }
        }
        internal void Dismiss() {
            if (IsDisposed || Disposing || !Visible || retracting || HasDialog) return;
            if (!IsLauncher) { Close(); return; }
            if (!MotionEnabled || amount <= 0 || !StartBloom()) { Park(); return; }
            retracting = true; from = amount;
            StartFrames();
        }
        private long lastFrame;
        private void StopFrames() {
            System.Threading.Interlocked.Increment(ref frameRun);
            transition.Stop();clock.Stop();
        }
        private void StartFrames() {
            lastFrame=0;clock.Restart();
            if(transition.Enabled)return;
            transition.Start(); // fallback if composition stalls
            int run=System.Threading.Interlocked.Increment(ref frameRun);
            Action present=delegate {
                System.Threading.Interlocked.Exchange(ref framePending,0);
                if(run==frameRun && !IsDisposed)Step();
            };
            // Never block input on vsync. Keep only one frame queued, even during a slow load.
            System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                while(System.Threading.Volatile.Read(ref frameRun)==run) {
                    long start=Motion.Now;
                    int result=DwmFlush();
                    if(result!=0 || Motion.Milliseconds(start)<2)System.Threading.Thread.Sleep(10);
                    if(System.Threading.Volatile.Read(ref frameRun)!=run)return;
                    if(System.Threading.Interlocked.Exchange(ref framePending,1)!=0)continue;
                    try { BeginInvoke(present); } catch(InvalidOperationException){return;}
                }
            });
        }
        private void Step() {
            if (IsDisposed || !transition.Enabled) return;
            lastFrame=clock.ElapsedMilliseconds;
            if (HasDialog) { FinishOpening(); return; }
            double distance = retracting ? from : 1-from;
            double duration = (retracting ? 147 : 242)*Math.Max(.36,Math.Sqrt(distance));
            double t = Motion.Enabled ? Math.Min(1,clock.Elapsed.TotalMilliseconds/duration) : 1;
            amount=Motion.Reveal(from,retracting,t);
            if (t<1 && bloom!=null) {
                try {
                    // At most one refresh, for a first launch that had no cached items.
                    if(refreshIcons && !retracting && grid.Count>0 && t>.32 && t<.84 && (grid.CachedCount>0 || t>.62)) {
                        refreshIcons=false; bloom.RefreshIcons(grid,PointToClient(grid.PointToScreen(Point.Empty)));
                    }
                    if(bloom.PresentFrame(amount))return;
                } catch(Exception ex){Debug.WriteLine(ex);}
            }
            if (retracting) Park(); else FinishOpening();
        }
    }
}
