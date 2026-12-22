using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace DeskHarbor {
    // One window for the viewport. Never ask the shell or measure offscreen items while painting.
    internal sealed class IconGrid : Control {
        private readonly bool multi;
        private readonly VScrollBar bar=new VScrollBar { Dock=DockStyle.Right, TabStop=false, Visible=false };
        private readonly ToolTip tips=new ToolTip { InitialDelay=550, ReshowDelay=200 };
        private readonly int side,cellWidth,cellHeight,labelHeight;
        private int columns=1,offset,hot=-1,current=-1,anchor=-1,wheel;
        private readonly Tween lift,arrival;
        private string emptyHint;
        internal string EmptyHint {set {if(emptyHint==value)return;emptyHint=value;if(Count==0)Invalidate();}}
        // Only category changes get a stagger. Search and scrolling always paint at rest.
        internal void RevealGroup() {
            if(!Visible || Count==0 || !Motion.Allowed)return;
            arrival.Snap(0);arrival.To(1,235);
        }
        private bool sizing;
        private IconItem[] rows=new IconItem[0];
        private readonly SortedSet<int> selected=new SortedSet<int>();
        public event EventHandler SelectedIndexChanged;
        internal Action<Point> MenuRequested;
        internal Action<LibraryItem> DesktopDrop;
        internal Func<Point,bool> IsDesktop=Windows.OnDesktop;
        private LibraryItem dragItem;
        private Rectangle dragThreshold;
        private bool dragging;
        private Cursor dragCursor;
        private IntPtr dragIcon;
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
        internal int Count {get{return rows.Length;}}
        internal int SelectionCount {get{return selected.Count;}}
        internal int FirstSelected {get{return selected.Count==0 ? -1 : selected.Min;}}
        internal bool IsSelected(int i){return selected.Contains(i);}
        internal IconItem ItemAt(int i){return rows[i];}
        internal IEnumerable<IconItem> Selection {get{return selected.Select(i=>rows[i]);}}
        protected override Size DefaultSize { get { return new Size(320,240); } }
        public IconGrid(bool multi):this(multi,item=>Windows.GetIcon(item.Shell,item.Path,true)){}
        internal IconGrid(bool multi,Func<IconItem,Bitmap> extract) {
            this.multi=multi; this.extract=extract;
            lift=new Tween(this,delegate {if(hot>=0 && hot<Count)Invalidate(GetItemRect(hot));});
            arrival=new Tween(this,delegate {Invalidate(new Rectangle(0,0,ViewWidth,Math.Min(Height,cellHeight*3)));});
            arrival.Snap(1);
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.Selectable|ControlStyles.StandardDoubleClick,true);
            Font=Ui.Body; BackColor=Ui.Surface; ForeColor=Ui.Ink; TabStop=true;
            Dock=DockStyle.Fill; Margin=new Padding(0,3,0,7); AccessibleRole=AccessibleRole.List;
            var metric=Ui.Scale(this,new Size(48,96));side=metric.Width;cellWidth=metric.Height;
            labelHeight=2*Font.Height+2;cellHeight=side+labelHeight-2+side/3;
            Controls.Add(bar); bar.ValueChanged+=delegate { if(!sizing) ScrollTo(bar.Value); };
            queue.Tick+=ApplyIcons;
        }
        private static object SelectionKey(IconItem item) {
            var entry=item.Value as LibraryItem;
            return entry==null ? item.Value : entry.Key;
        }
        internal void SetItems(IEnumerable<IconItem> entries) {
            CancelDrag();
            arrival.Snap(1);
            var keep=new HashSet<object>(Selection.Select(SelectionKey));
            var next=entries.ToArray();
            bool same=rows.Length==next.Length && rows.Select(SelectionKey).SequenceEqual(next.Select(SelectionKey));
            SetHot(-1); selected.Clear(); rows=next;first=last=-1;
            if(keep.Count>0) for(int i=0;i<Count;i++) if(keep.Contains(SelectionKey(rows[i]))) selected.Add(i);
            if(!multi && selected.Count==0 && Count>0) selected.Add(0);
            current=anchor=FirstSelected;
            if(!same) offset=0;
            LayoutGrid(); SelectionChanged();
        }
        private int ViewWidth {get{return Math.Max(1,ClientSize.Width-(hasBar?bar.Width:0));}}
        private bool hasBar;
        private int MaxOffset {get{return Math.Max(0,((Count+columns-1)/columns)*cellHeight-ClientSize.Height);}}
        private int Start {get{return (offset/cellHeight)*columns;}}
        private int End {get{return Math.Min(Count,((offset+Height+cellHeight-1)/cellHeight)*columns);}}
        protected override void OnSizeChanged(EventArgs e) {base.OnSizeChanged(e);if(cellWidth>0 && !closed) { LayoutGrid();UpdateGlass(); }}
        protected override void OnLocationChanged(EventArgs e){base.OnLocationChanged(e);UpdateGlass();}
        private IntPtr materialOwner;
        private bool translucent;
        internal bool Native {get{return translucent;}}
        internal void UpdateGlass() {
            if(closed || !IsHandleCreated || !Visible || Width<2 || Height<2)return;
            var form=FindForm();
            if(!(form is Catalog) || !form.IsHandleCreated || form.Disposing)return;
            bool enable=Ui.GlassStrength>0 && !SystemInformation.HighContrast;
            if(enable==translucent && (!enable || form.Handle==materialOwner))return;
            materialOwner=form.Handle;
            translucent=Material.Apply(form,enable);
        }
        private void LayoutGrid() {
            sizing=true;
            try {
                columns=Math.Max(1,ClientSize.Width/cellWidth);
                hasBar=MaxOffset>0;
                columns=Math.Max(1,ViewWidth/cellWidth);
                offset=Math.Min(offset,MaxOffset);
                bar.Visible=hasBar; bar.Maximum=MaxOffset+Math.Max(0,Height-1);
                bar.LargeChange=Math.Max(1,Height);bar.SmallChange=cellHeight;bar.Value=offset;
            } finally { sizing=false; }
            RequestVisible(); Invalidate();
        }
        internal Rectangle GetItemRect(int i) {
            int col=i%columns, w=ViewWidth;
            return Rectangle.FromLTRB(col*w/columns,i/columns*cellHeight-offset,(col+1)*w/columns,(i/columns+1)*cellHeight-offset);
        }
        internal int IndexAt(Point pt) {
            if(!ClientRectangle.Contains(pt)||pt.X>=ViewWidth) return -1;
            int i=(pt.Y+offset)/cellHeight*columns+((pt.X+1)*columns-1)/ViewWidth;
            return i<Count?i:-1;
        }
        internal void EnsureVisible(int i) {
            if(i<0 || i>=Count) return;
            var r=GetItemRect(i);
            if(r.Top<0) ScrollTo(offset+r.Top); else if(r.Bottom>Height) ScrollTo(offset+r.Bottom-Height);
        }
        private void ScrollTo(int y) {
            y=Math.Max(0,Math.Min(MaxOffset,y)); if(y==offset) return;
            offset=y;bar.Value=y;arrival.Snap(1);SetHot(-1);RequestVisible();Invalidate();
        }
        protected override void OnMouseWheel(MouseEventArgs e) {
            wheel+=e.Delta*cellHeight;ScrollTo(offset-wheel/120);wheel%=120;
            base.OnMouseWheel(e);
        }
        private void SelectionChanged() {
            Invalidate(); if(SelectedIndexChanged!=null) SelectedIndexChanged(this,EventArgs.Empty);
            if(IsHandleCreated && current>=0) AccessibilityNotifyClients(AccessibleEvents.Selection,current);
        }
        protected override AccessibleObject CreateAccessibilityInstance(){return new GridAccessibility(this);}
        private sealed class GridAccessibility : ControlAccessibleObject {
            private readonly IconGrid grid;
            internal GridAccessibility(IconGrid grid):base(grid){this.grid=grid;}
            public override int GetChildCount(){return grid.Count;}
            public override AccessibleObject GetChild(int i){return i>=0 && i<grid.Count?new TileAccessibility(grid,i):null;}
            public override AccessibleObject GetSelected(){return GetChild(grid.FirstSelected);}
            public override AccessibleObject GetFocused(){return grid.Focused?GetChild(grid.current):null;}
            public override AccessibleObject HitTest(int x,int y){return GetChild(grid.IndexAt(grid.PointToClient(new Point(x,y))))??this;}
        }
        private sealed class TileAccessibility : AccessibleObject {
            private readonly IconGrid grid;private readonly int index;private readonly IconItem item;
            internal TileAccessibility(IconGrid grid,int index){this.grid=grid;this.index=index;this.item=grid.rows[index];}
            private bool Valid {get{return !grid.IsDisposed && index<grid.Count && grid.rows[index]==item;}}
            public override AccessibleObject Parent {get{return grid.AccessibilityObject;}}
            public override AccessibleRole Role {get{return AccessibleRole.ListItem;}}
            public override string Name {get{return item.Name;}set{}}
            public override string Description {get{return item.Hint;}}
            public override Rectangle Bounds {get{return Valid?grid.RectangleToScreen(grid.GetItemRect(index)):Rectangle.Empty;}}
            public override AccessibleStates State {get{
                if(!Valid)return AccessibleStates.Unavailable;
                var state=AccessibleStates.Selectable|AccessibleStates.Focusable;
                if(index<grid.Start || index>=grid.End)state|=AccessibleStates.Offscreen;
                if(grid.IsSelected(index))state|=AccessibleStates.Selected;
                if(grid.Focused && grid.current==index)state|=AccessibleStates.Focused;
                return state;
            }}
            public override string DefaultAction {get{return "打开";}}
            public override void DoDefaultAction(){if(Valid){grid.EnsureVisible(index);grid.SelectIndex(index,false,false);grid.OnDoubleClick(EventArgs.Empty);}}
        }
        internal void ClearSelection(){if(selected.Count==0)return;selected.Clear();current=anchor=-1;SelectionChanged();}
        internal void SelectAllItems(){if(!multi)return;selected.UnionWith(Enumerable.Range(0,Count));SelectionChanged();}
        internal void SelectIndex(int i,bool ctrl,bool shift) {
            if(i<0||i>=Count) return;
            if(!multi || !ctrl) selected.Clear();
            if(multi && shift && anchor>=0) selected.UnionWith(Enumerable.Range(Math.Min(anchor,i),Math.Abs(i-anchor)+1));
            else {anchor=i;if(!multi||!ctrl||!selected.Remove(i)) selected.Add(i);}
            current=i;SelectionChanged();
        }
        private void SetHot(int i) {
            if(hot==i)return;
            if(hot>=0) Invalidate(GetItemRect(hot)); hot=i;
            lift.Snap(0);
            if(i>=0) {Invalidate(GetItemRect(i));if(Motion.Allowed)lift.To(1,110);}
            tips.SetToolTip(this,i<0?null:rows[i].Name+"\n"+rows[i].Hint);
        }
        internal bool CancelDrag() {
            bool active=dragItem!=null;
            dragItem=null;
            if(dragging){dragging=false;Cursor=Cursors.Default;}
            if(dragCursor!=null){dragCursor.Dispose();dragCursor=null;}
            if(dragIcon!=IntPtr.Zero){DestroyIcon(dragIcon);dragIcon=IntPtr.Zero;}
            return active;
        }
        protected override void OnMouseCaptureChanged(EventArgs e){if(!Capture)CancelDrag();base.OnMouseCaptureChanged(e);}
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);
            if(dragItem!=null && Capture && (dragging || !dragThreshold.Contains(e.Location))) {
                if(!dragging){
                    dragging=true;SetHot(-1);
                    Bitmap image;
                    if(current>=0 && cache.TryGetValue(rows[current].Key,out image) && image!=null){
                        try{dragIcon=image.GetHicon();dragCursor=new Cursor(dragIcon);}catch(System.Runtime.InteropServices.ExternalException){}
                    }
                }
                bool desktop=IsDesktop(PointToScreen(e.Location));
                var next=desktop || ClientRectangle.Contains(e.Location)?dragCursor??Cursors.Hand:Cursors.No;
                if(Cursor!=next)Cursor=next;
                Cursor.Current=next;
                return;
            }
            SetHot(IndexAt(e.Location));
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            var dropped=dragging && Capture && e.Button==MouseButtons.Left && IsDesktop(PointToScreen(e.Location))?dragItem:null;
            CancelDrag();base.OnMouseUp(e);
            if(dropped!=null && DesktopDrop!=null)DesktopDrop(dropped);
        }
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);SetHot(-1);}
        protected override void OnMouseDown(MouseEventArgs e) {
            CancelDrag();
            base.OnMouseDown(e);Focus();int i=IndexAt(e.Location);
            if(e.Button==MouseButtons.Left) {
                if(i<0) ClearSelection(); else SelectIndex(i,(ModifierKeys&Keys.Control)!=0,(ModifierKeys&Keys.Shift)!=0);
                if(i>=0 && DesktopDrop!=null && ModifierKeys==Keys.None && e.Clicks==1) {
                    dragItem=rows[i].Value as LibraryItem;
                    var size=SystemInformation.DragSize;
                    dragThreshold=new Rectangle(e.X-size.Width/2,e.Y-size.Height/2,size.Width,size.Height);
                }
            } else if(e.Button==MouseButtons.Right && i>=0 && !IsSelected(i)) SelectIndex(i,false,false);
        }
        protected override void OnDoubleClick(EventArgs e){
            var mouse=e as MouseEventArgs;
            if((mouse==null || mouse.Button==MouseButtons.Left) && current>=0 && selected.Count==1)base.OnDoubleClick(e);
        }
        private bool printing;
        protected override void WndProc(ref Message m) {
            // WM_PRINT/WM_PRINTCLIENT use an RGB surface without wallpaper behind the glass.
            if(m.Msg==0x317 || m.Msg==0x318) {
                bool previous=printing;printing=true;
                try {base.WndProc(ref m);} finally {printing=previous;}
                return;
            }
            if(m.Msg==0x7b && MenuRequested!=null) {
                int pos=unchecked((int)m.LParam.ToInt64());SetHot(-1);
                MenuRequested(new Point((short)pos,(short)(pos>>16)));return;
            }
            base.WndProc(ref m);
        }
        protected override bool IsInputKey(Keys key) {
            switch(key&Keys.KeyCode) {
                case Keys.Left:case Keys.Right:case Keys.Up:case Keys.Down:case Keys.Home:case Keys.End:
                case Keys.PageUp:case Keys.PageDown:case Keys.Space:return true;
            }
            return base.IsInputKey(key);
        }
        protected override void OnKeyDown(KeyEventArgs e) {
            base.OnKeyDown(e);if(e.Handled || Count==0)return;
            int i=current, page=Math.Max(1,Height/cellHeight)*columns;
            switch(e.KeyCode) {
                case Keys.Home:i=0;break;case Keys.End:i=Count-1;break;
                case Keys.Up:i-=columns;break;case Keys.Down:i+=columns;break;
                case Keys.Left:i--;break;case Keys.Right:i++;break;
                case Keys.PageUp:i-=page;break;case Keys.PageDown:i+=page;break;
                case Keys.Space:break;
                case Keys.A:if(e.Control) {SelectAllItems();e.SuppressKeyPress=true;}return;
                default:return;
            }
            if(current<0 && e.KeyCode!=Keys.End)i=0;
            i=Math.Min(Count-1,Math.Max(0,i));EnsureVisible(i);SelectIndex(i,e.Control,e.Shift);e.SuppressKeyPress=true;
        }
        protected override void OnPaintBackground(PaintEventArgs e) {
            if(Ui.GlassStrength==0 || Width<2 || Height<2) {base.OnPaintBackground(e);return;}
            PaintTint(e.Graphics,e.ClipRectangle,translucent && !printing);
        }
        private void PaintTint(Graphics g,Rectangle bounds,bool useAlpha) {
            if(FindForm() is Catalog)Material.Chrome(this,g,!useAlpha);
            else Material.Frost(g,ClientRectangle,Ui.GlassStrength,false);
        }
        protected override void OnPaint(PaintEventArgs e) {
            if(closed || cellHeight==0)return;
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            if(Count==0 && !string.IsNullOrEmpty(emptyHint)) {
                int y=Height/2;var lines=emptyHint.Split('\n');
                if(Height>Ui.Title.Height*5)Studio.DrawMark(g,Width/2,y-Ui.Title.Height*1.4f,Ui.Title.Height*1.5f);
                using(var brush=new SolidBrush(Ui.Ink))
                using(var center=new StringFormat {Alignment=StringAlignment.Center}) {
                    g.DrawString(lines[0],Ui.Bold,brush,Width/2,y,center);
                    brush.Color=Ui.Muted;
                    if(lines.Length>1)g.DrawString(lines[1],Ui.Body,brush,Width/2,y+Ui.Bold.Height+7,center);
                }
                return;
            }
            int end=End;
            using(var ink=new SolidBrush(ForeColor))
            using(var format=new StringFormat{Alignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.LineLimit})
            for(int i=Start;i<end;i++) {
                var r=GetItemRect(i);if(!e.ClipRectangle.IntersectsWith(r))continue;
                bool chosen=selected.Contains(i);
                if(chosen) {
                    var card=Rectangle.Inflate(r,-3,-3);
                    if(card.Width>20)using(var shape=Ui.Round(card,14))
                    using(var brush=new SolidBrush(SystemInformation.HighContrast?SystemColors.Highlight:Color.FromArgb(190,220,255))) g.FillPath(brush,shape);
                }
                var item=rows[i];Bitmap image;
                int x=r.X+(r.Width-side)/2,y=r.Top+side/8;
                int row=(i-Start)/columns;
                int shift=0;
                if(arrival.Value<1 && row<3) {
                    double delay=row*.15+Math.Abs(i%columns-(columns-1)*.5)*.032;
                    shift=(int)Math.Round(side*.18*Math.Min(1,(1-arrival.Value)/Math.Max(.38,1-delay)));
                }
                x+=(int)Math.Round(shift*((columns-1)*.5-i%columns)*.16);
                int iconY=y+shift-(i==hot?(int)Math.Round(lift.Value*side/13):0);
                if(cache.TryGetValue(item.Key,out image) && image!=null) g.DrawImageUnscaled(image,x,iconY);
                else if(item.Folder)g.FillRectangle(Brushes.Gold,x+3,iconY+8,side-6,side-16);
                else g.DrawIcon(SystemIcons.Application,new Rectangle(x,iconY,side,side));
                var label=new Rectangle(r.Left+3,y+side+2+shift,Math.Max(1,r.Width-6),labelHeight);
                g.DrawString(item.Name,Font,chosen && SystemInformation.HighContrast?SystemBrushes.HighlightText:ink,label,format);
                if(i==current && Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(r,-3,-3));
            }
        }
        private sealed class Work {
            internal IconItem Item; internal int Generation; internal Bitmap Image;
        }
        private readonly Func<IconItem,Bitmap> extract;
        private readonly Dictionary<string,Bitmap> cache=new Dictionary<string,Bitmap>(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<string> order=new Queue<string>();
        private readonly Queue<Work> pending=new Queue<Work>(),completed=new Queue<Work>();
        private readonly object gate=new object();
        private readonly Timer queue=new Timer {Interval=16};
        private Work active;
        private bool running,closed;
        private int generation,first=-1,last=-1;
        private readonly HashSet<string> wanted=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal bool HasIcon(int i){Bitmap b;return cache.TryGetValue(rows[i].Key,out b)&&b!=null;}
        internal int CachedCount {get{return cache.Count;}}
        internal void PaintPreview(Graphics g) {
            g.SetClip(ClientRectangle);
            PaintTint(g,ClientRectangle,false);
            using(var paint=new PaintEventArgs(g,ClientRectangle))OnPaint(paint);
        }
        internal void ResetIcons(){
            lock(gate){generation++; pending.Clear();while(completed.Count>0)DisposeImage(completed.Dequeue().Image);}
            foreach(var b in cache.Values)DisposeImage(b);cache.Clear();order.Clear();first=last=-1;
        }
        private static void DisposeImage(Bitmap image){if(image!=null)image.Dispose();}
        protected override void OnHandleCreated(EventArgs e){
            base.OnHandleCreated(e);
            lock(gate)if(!closed && completed.Count!=0)ScheduleApply();
        }
        protected override void OnVisibleChanged(EventArgs e){
            base.OnVisibleChanged(e);if(closed || cellHeight==0)return;
            if(Visible) { UpdateGlass();RequestVisible(); }
            else {
                first=last=-1;SetHot(-1);arrival.Snap(1);queue.Stop();
                lock(gate) {
                    ++generation;pending.Clear();
                    while(completed.Count>0)DisposeImage(completed.Dequeue().Image);
                }
                // Keep only the visible page for a quick reopen. Do not wait for shell I/O.
                TrimCache(wanted.Count);
            }
        }
        private void RequestVisible(){
            if(closed || !Visible || Height==0)return;
            int from=Start,to=End;if(first==from && last==to)return;
            first=from;last=to;wanted.Clear();
            lock(gate){
                pending.Clear();
                var busy=new HashSet<string>(completed.Select(w=>w.Item.Key),StringComparer.OrdinalIgnoreCase);
                if(active!=null && active.Generation==generation) busy.Add(active.Item.Key);
                for(int i=from;i<to;i++) {
                    var item=rows[i];string key=item.Key;
                    if(wanted.Add(key) && !cache.ContainsKey(key) && !busy.Contains(key))pending.Enqueue(new Work{Item=item,Generation=generation});
                }
                StartWorker();
            }
        }
        private void StartWorker(){
            if(pending.Count==0 || closed)return;
            if(running)return;
            running=true;Windows.StartShellWorker(ReadIcons);
        }
        private void ReadIcons(){
            while(true){
                Work w;
                // Only visible cells are queued. Reuse one STA until the page is complete.
                lock(gate){if(closed||pending.Count==0){running=false;return;}active=w=pending.Dequeue();}
                try {using(var source=extract(w.Item))if(source!=null){
                    var b=new Bitmap(side,side,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);w.Image=b;
                    using(var g=Graphics.FromImage(b)){g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.DrawImage(source,0,0,side,side);}
                    Ui.ImproveContrast(b,false);
                }}catch{DisposeImage(w.Image);w.Image=null;}
                lock(gate){
                    active=null;
                    if(closed || w.Generation!=generation)DisposeImage(w.Image);
                    else {
                        bool notify=completed.Count==0;
                        completed.Enqueue(w);
                        if(notify)try{BeginInvoke((Action)ScheduleApply);}catch(InvalidOperationException){}
                    }
                }
            }
        }
        private void ScheduleApply(){if(!closed && Visible && !queue.Enabled)queue.Start();}
        private void ApplyIcons(object sender,EventArgs e){
            queue.Stop();
            bool changed=false;
            lock(gate){
                while(completed.Count>0){var w=completed.Dequeue();string key=w.Item.Key;
                    if(cache.ContainsKey(key)){DisposeImage(w.Image);continue;}
                    cache.Add(key,w.Image);order.Enqueue(key);changed|=wanted.Contains(key);
                }
            }
            TrimCache(wanted.Count+12);
            if(changed && Visible)Invalidate();
        }
        private void TrimCache(int limit){
            while(order.Count>limit){string key=order.Dequeue();if(wanted.Contains(key)){order.Enqueue(key);continue;}
                DisposeImage(cache[key]);cache.Remove(key);
            }
        }
        protected override void Dispose(bool disposing){
            if(disposing&&!closed){CancelDrag();lock(gate)closed=true;queue.Dispose();tips.Dispose();ResetIcons();}
            base.Dispose(disposing);
        }
    }
}
