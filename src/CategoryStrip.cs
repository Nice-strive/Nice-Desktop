using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DeskHarbor {
    // One accessible radio button per category. Page by whole tabs so no name or drop
    // target is split by the edge of the strip. No scroll timer while idle.
    internal sealed class CategoryStrip : Panel {
        private readonly Func<int,bool> highlight;
        private readonly ToolTip tips=new ToolTip();
        private readonly Button previous=Ui.Button("‹",false), next=Ui.Button("›",false);
        private Tab[] tabs=new Tab[0];
        private int start,end,current=-1;
        internal LibraryCategory[] Items=new LibraryCategory[0];
        internal event EventHandler SelectedIndexChanged;
        internal Action ResetFilters;
        internal LibraryCategory SelectedItem {get{return current<0?null:Items[current];}}
        internal int SelectedIndex {
            get{return current;}
            set {
                if(value<0 || value>=tabs.Length)return;
                if(current==value)return;
                if(current>=0)tabs[current].Checked=false;
                current=value;tabs[current].Checked=true;
                if(value<start || value>=end)Arrange();
                if(SelectedIndexChanged!=null)SelectedIndexChanged(this,EventArgs.Empty);
            }
        }
        internal CategoryStrip(Func<int,bool> highlight) {
            this.highlight=highlight;DoubleBuffered=true;Dock=DockStyle.Fill;AccessibleName="分类";
            foreach(var b in new[]{previous,next}) {
                b.AutoSize=false;b.MinimumSize=Size.Empty;b.Padding=Padding.Empty;b.Font=Ui.Title;Controls.Add(b);
            }
            previous.AccessibleName="向左浏览分类";next.AccessibleName="向右浏览分类";
            previous.Click+=delegate{Page(-1);};next.Click+=delegate{Page(1);};
            Paint+=delegate(object sender,PaintEventArgs e){Material.Chrome(this,e.Graphics);};
            Disposed+=delegate{tips.Dispose();};
        }
        internal void Bind(LibraryCategory[] items,LibraryCategory selection) {
            SuspendLayout();
            try {
                tips.RemoveAll();foreach(var old in tabs)old.Dispose();
                Items=items;current=-1;start=0;tabs=new Tab[items.Length];
                for(int i=0;i<items.Length;i++) {
                    int index=i;
                    var tab=new Tab(this,index,items[i].Name);
                    tabs[i]=tab;Controls.Add(tab);tips.SetToolTip(tab,tab.Text);
                    tab.ContextMenuStrip=ContextMenuStrip;
                    tab.MouseDown+=delegate(object s,MouseEventArgs e){if(e.Button==MouseButtons.Right)SelectedIndex=index;};
                    tab.Click+=delegate{if(index==0 && ResetFilters!=null)ResetFilters();else SelectedIndex=index;};
                    tab.AllowDrop=true;
                    tab.DragEnter+=delegate(object s,DragEventArgs e){OnDragEnter(e);};
                    tab.DragOver+=delegate(object s,DragEventArgs e){OnDragOver(e);};
                    tab.DragLeave+=delegate{OnDragLeave(EventArgs.Empty);};
                    tab.DragDrop+=delegate(object s,DragEventArgs e){OnDragDrop(e);};
                }
                Arrange();SelectedIndex=Array.IndexOf(items,selection);
            } finally {ResumeLayout();}
        }
        internal int IndexFromPoint(Point point) {
            for(int i=start;i<end;i++)if(tabs[i].Bounds.Contains(point))return i;
            return -1;
        }
        protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);if(tabs!=null)Arrange();}
        private void Page(int direction) {
            int i=direction>0?end:start-1;
            if(i>=0 && i<tabs.Length){SelectedIndex=i;tabs[i].Focus();}
        }
        private void Arrange() {
            if(tabs.Length==0 || Height<8)return;
            int gap=4,arrow=Math.Min(Height,Ui.Body.Height*2),total=0;
            foreach(var tab in tabs)total+=tab.Natural+gap;
            bool overflow=total>Width;
            start=0;
            int x=overflow?arrow+gap:0,limit=Width-x,space=Math.Max(1,limit-x);
            previous.SetBounds(0,2,arrow,Height-4);next.SetBounds(Width-arrow,2,arrow,Height-4);
            // Keep the current tab in view when the window shrinks.
            int used=Math.Min(space,tabs[start].Natural);
            for(int j=1;j<=current;j++) {
                used+=gap+Math.Min(space,tabs[j].Natural);
                while(used>space && start<j)used-=gap+Math.Min(space,tabs[start++].Natural);
            }
            end=start;
            for(int i=0;i<tabs.Length;i++) {
                var tab=tabs[i];int width=Math.Min(space,tab.Natural);
                if(i==end && (i==start || x+width<=limit)) {
                    tab.SetBounds(x,2,width,Math.Max(1,Height-4));tab.Visible=true;end++;x+=width+gap;
                } else tab.Visible=false;
            }
            next.Visible=previous.Visible=overflow;previous.Enabled=start>0;next.Enabled=end<tabs.Length;
        }
        private sealed class Tab : RadioButton {
            private readonly CategoryStrip strip;
            private readonly int index;
            private readonly Tween hover;
            internal readonly int Natural;
            internal Tab(CategoryStrip strip,int index,string text) {
                this.strip=strip;this.index=index;AutoCheck=false;Appearance=Appearance.Button;FlatStyle=FlatStyle.Flat;
                Text=AccessibleName=text;UseMnemonic=false;DoubleBuffered=true;Cursor=Cursors.Hand;Font=Ui.Bold;
                Natural=Math.Min(Font.Height*9,TextRenderer.MeasureText(text,Font).Width+Font.Height+6);
                hover=new Tween(this);
            }
            protected override bool IsInputKey(Keys key){return key==Keys.Left || key==Keys.Right || key==Keys.Home || key==Keys.End || base.IsInputKey(key);}
            protected override void OnKeyDown(KeyEventArgs e) {
                int i=e.KeyCode==Keys.Left?index-1:e.KeyCode==Keys.Right?index+1:e.KeyCode==Keys.Home?0:e.KeyCode==Keys.End?strip.Items.Length-1:-1;
                if(i>=0 && i<strip.Items.Length){strip.SelectedIndex=i;strip.tabs[i].Focus();e.SuppressKeyPress=true;return;}
                base.OnKeyDown(e);
            }
            protected override void OnMouseWheel(MouseEventArgs e){strip.Page(e.Delta>0?-1:1);}
            protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover.To(1,120);}
            protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover.To(0,110);}
            protected override void OnPaint(PaintEventArgs e){
                if(SystemInformation.HighContrast || Width<8 || Height<8){base.OnPaint(e);return;}
                var g=e.Graphics;Material.Chrome(this,g);g.SmoothingMode=SmoothingMode.AntiAlias;
                bool drop=strip.highlight(index),active=Checked || drop;
                var rect=Rectangle.Inflate(ClientRectangle,-1,-1);
                using(var path=Ui.Round(rect,Math.Min(rect.Width,rect.Height)/2)) {
                    if(active)using(var fill=new LinearGradientBrush(rect,drop?Ui.Blue:Color.FromArgb(23,128,249),drop?Ui.Blue:Color.FromArgb(0,94,210),90f))g.FillPath(fill,path);
                    else if(hover.Value>0)using(var white=new SolidBrush(Color.FromArgb((int)(150*hover.Value),Color.White)))g.FillPath(white,path);
                    if(Focused && ShowFocusCues)using(var pen=new Pen(Ui.Blue,2))g.DrawPath(pen,path);
                }
                g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using(var ink=new SolidBrush(active?Color.White:Ui.Ink))
                using(var fmt=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap})
                    g.DrawString(Text,Font,ink,Rectangle.Inflate(rect,-4,0),fmt);
            }
        }
    }
}
