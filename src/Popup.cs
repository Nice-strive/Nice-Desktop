using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DeskHarbor {
    // Keep the native menu message loop, accessibility, arrow keys and Escape handling.
    internal sealed class Popup : ContextMenuStrip {
        private static readonly Font Glyphs=new Font("Segoe MDL2 Assets",12f);
        private static readonly Font Caption=new Font("Microsoft YaHei UI",9.75f);
        private static readonly Color Red=Color.FromArgb(178,47,65);
        private static readonly Color Quiet=Color.FromArgb(133,148,171);
        private readonly int pad;
        private static int Px(int value) {return (int)Math.Round(value*Ui.Body.Height/16.0);}
        internal Popup() {
            Font=Caption;ShowImageMargin=false;ShowCheckMargin=false;ShowItemToolTips=false;
            DropShadowEnabled=true;AutoSize=false;pad=Px(7);Padding=new Padding(pad);
            Renderer=new Background();BackColor=Ui.Surface;ForeColor=Ui.Ink;
        }
        internal ToolStripMenuItem Add(string glyph,string text,EventHandler click,string hint=null,bool danger=false) {
            var item=new Command(glyph,text,hint,danger);
            item.Click+=click;Items.Add(item);return item;
        }
        internal ToolStripSeparator Divide() {
            var line=new ToolStripSeparator {AutoSize=false,Margin=Padding.Empty};Items.Add(line);return line;
        }
        internal void MeasureMenu() {
            int width=Px(202),height=2*pad;
            foreach(ToolStripItem item in Items) {
                var action=item as Command;
                if(action!=null && action.Available)width=Math.Max(width,action.RequiredWidth);
            }
            SuspendLayout();
            try {
                foreach(ToolStripItem item in Items) {
                    var action=item as Command;
                    item.Size=new Size(width+2*pad,action==null?Px(11):action.RowHeight);
                    if(item.Available)height+=item.Height;
                }
                Size=new Size(width+pad*2,height);
            } finally {ResumeLayout(true);}
            Ui.RoundControl(this,Px(16));
        }
        protected override void OnOpening(CancelEventArgs e) {
            base.OnOpening(e);if(!e.Cancel)MeasureMenu();
        }
        protected override Padding DefaultPadding {get{return new Padding(0,Px(7),0,Px(7));}}
        internal static Point Origin(Rectangle button,Rectangle area,Size menu,int gap) {
            int below=area.Bottom-button.Bottom,above=button.Top-area.Top;
            int y=below>=menu.Height+gap || below>=above ? button.Bottom+gap : button.Top-gap-menu.Height;
            return new Point(Math.Max(area.Left,Math.Min(button.Left,area.Right-menu.Width)),Math.Max(area.Top,Math.Min(y,area.Bottom-menu.Height)));
        }
        internal void OpenAt(Control source) {
            MeasureMenu();var button=source.RectangleToScreen(source.ClientRectangle);
            var location=Origin(button,Screen.FromRectangle(button).WorkingArea,Size,Px(6));
            Show(source,source.PointToClient(location),ToolStripDropDownDirection.BelowRight);
        }
        private sealed class Background : ToolStripRenderer {
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) {
                var b=e.ToolStrip.ClientRectangle;if(b.Width<2 || b.Height<2)return;
                if(SystemInformation.HighContrast){e.Graphics.Clear(SystemColors.Menu);return;}
                var top=Ui.GlassStrength>0?Color.FromArgb(247,251,255):Ui.Surface;
                var end=Ui.GlassStrength>0?Color.FromArgb(255-Ui.GlassStrength/6,255-Ui.GlassStrength/10,255):Ui.Surface;
                using(var brush=new LinearGradientBrush(b,top,end,72f)) {
                    brush.InterpolationColors=new ColorBlend {Positions=new[]{0f,.47f,1f},Colors=new[]{top,Ui.Surface,end}};
                    e.Graphics.FillRectangle(brush,b);
                }
            }
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) {
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                var b=e.ToolStrip.ClientRectangle;b.Width--;b.Height--;
                using(var path=Ui.Round(b,Px(16)))using(var rim=new Pen(SystemInformation.HighContrast?SystemColors.MenuText:Color.FromArgb(198,214,235),1.4f))g.DrawPath(rim,path);
            }
            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) {
                using(var line=new Pen(SystemInformation.HighContrast?SystemColors.MenuText:Ui.Line))e.Graphics.DrawLine(line,Px(11),e.Item.Height/2,e.Item.Width-Px(11),e.Item.Height/2);
            }
        }
        private sealed class Command : ToolStripMenuItem {
            private readonly string glyph,hint;
            private readonly bool danger;
            private const TextFormatFlags Flags=TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis;
            internal Command(string glyph,string text,string hint,bool danger) {
                this.glyph=glyph;this.hint=hint;this.danger=danger;
                Text=text;AccessibleDescription=hint;AutoSize=false;Margin=Padding.Empty;Padding=Padding.Empty;
            }
            internal int RowHeight {get{return hint==null?Px(40):Px(56);}}
            internal int RequiredWidth {get{return Px(86)+Math.Max(TextRenderer.MeasureText(Text,Caption).Width,hint==null?0:TextRenderer.MeasureText(hint,Ui.Small).Width);}}
            protected override void OnPaint(PaintEventArgs e) {
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                bool high=SystemInformation.HighContrast,active=Enabled && (Selected || Pressed);
                Color ink=!Enabled?Quiet:danger?Red:active?Ui.Accent:Ui.Ink;
                Color accent=!Enabled?Quiet:danger?Red:Ui.Blue;
                Color detail=Enabled?Ui.Muted:Quiet;
                if(high)ink=accent=detail=Enabled?(active?SystemColors.HighlightText:SystemColors.MenuText):SystemColors.GrayText;
                if(active || Checked) {
                    Color tint=high?(active?SystemColors.Highlight:SystemColors.Menu):danger?Color.FromArgb(255,236,238):active?Color.FromArgb(218,234,255):Color.FromArgb(234,243,255);
                    using(var fill=new SolidBrush(tint))using(var path=Ui.Round(new Rectangle(Px(6),1,Width-Px(12),Height-2),Px(10)))g.FillPath(fill,path);
                }
                int size=Px(32),x=Px(57),right=Px(40);
                var icon=new Rectangle(Px(16),(Height-size)/2,size,size);
                if(!high && hint!=null && Enabled)DrawArt(g,icon,glyph,accent);
                else TextRenderer.DrawText(g,glyph,Glyphs,icon,accent,Flags|TextFormatFlags.HorizontalCenter);
                int h=Caption.Height+(hint==null?0:Ui.Small.Height+Px(2));int y=(Height-h)/2;
                TextRenderer.DrawText(g,Text,Caption,new Rectangle(x,y,Math.Max(1,Width-x-right),Caption.Height),ink,Flags);
                if(hint!=null)TextRenderer.DrawText(g,hint,Ui.Small,new Rectangle(x,y+Caption.Height+Px(2),Width-x-right,Ui.Small.Height),detail,Flags);
                if(Checked)TextRenderer.DrawText(g,"\uE73E",Glyphs,new Rectangle(Width-right,0,right-Px(10),Height),accent,Flags|TextFormatFlags.HorizontalCenter);
            }
            private static void DrawArt(Graphics g,Rectangle icon,string key,Color accent) {
                var state=g.Save();g.TranslateTransform(icon.Left,icon.Top);g.ScaleTransform(icon.Width/32f,icon.Height/32f);
                using(var bg=Ui.Round(new Rectangle(0,0,32,32),10))
                using(var tint=new SolidBrush(Color.FromArgb(24,accent)))g.FillPath(tint,bg);
                using(var line=new Pen(accent,1.7f){StartCap=LineCap.Round,EndCap=LineCap.Round}) {
                    if(key=="\uE8A5") {
                        using(var back=Ui.Round(new Rectangle(7,6,14,18),3))g.FillPath(Brushes.CornflowerBlue,back);
                        using(var page=Ui.Round(new Rectangle(11,9,14,18),3)) {
                            g.FillPath(Brushes.White,page);g.DrawPath(line,page);
                        }
                        g.DrawLine(line,15,15,21,15);g.DrawLine(line,15,19,19,19);
                    } else if(key=="\uE8B7") {
                        using(var tab=Ui.Round(new Rectangle(5,7,11,9),3))g.FillPath(Brushes.RoyalBlue,tab);
                        using(var back=Ui.Round(new Rectangle(5,10,22,14),3))g.FillPath(Brushes.RoyalBlue,back);
                        using(var lid=Ui.Round(new Rectangle(5,13,22,12),3))
                        using(var fill=new LinearGradientBrush(new Point(5,13),new Point(6,25),Color.SkyBlue,Color.DodgerBlue))g.FillPath(fill,lid);
                    } else {g.DrawEllipse(line,7,7,18,18);g.DrawLine(line,12,16,20,16);}
                }
                g.Restore(state);
            }
        }
    }

    internal sealed class DetailSheet : Form {
        private readonly FlowLayoutPanel fields;
        internal readonly Button SaveButton=Ui.Button("保存",true);
        private readonly int fieldWidth;
        internal DetailSheet(string title,string hint,int height) {
            Ui.Form(this,title,422,height);StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.FixedDialog;ShowInTaskbar=MinimizeBox=MaximizeBox=false;
            var pad=Ui.Scale(this,new Size(20,14));Padding=new Padding(pad.Width,pad.Height,pad.Width,pad.Height);
            fieldWidth=ClientSize.Width-Padding.Horizontal;
            var header=new Panel {Dock=DockStyle.Top,Height=Ui.Scale(this,new Size(0,71)).Height};
            header.Paint+=delegate(object sender,PaintEventArgs e){Studio.DrawMark(e.Graphics,pad.Width,pad.Width*1.3f,pad.Width*1.9f);};
            var heading=Ui.Label(title,Ui.Title,Ui.Ink);heading.Location=new Point(pad.Width*5/2,0);
            var subtitle=Ui.Label(hint,Ui.Body,Ui.Muted);subtitle.Location=new Point(heading.Left,Ui.Title.Height+pad.Height/2);
            subtitle.AutoSize=false;subtitle.AutoEllipsis=true;subtitle.Size=new Size(fieldWidth-heading.Left,Ui.Body.Height+4);subtitle.UseMnemonic=false;
            header.Controls.Add(heading);header.Controls.Add(subtitle);
            fields=new FlowLayoutPanel { Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true };
            var footer=Ui.Row();footer.Dock=DockStyle.Bottom;footer.FlowDirection=FlowDirection.RightToLeft;
            var cancel=Ui.Button("取消",false);cancel.DialogResult=DialogResult.Cancel;
            SaveButton.DialogResult=DialogResult.OK;SaveButton.Margin=Padding.Empty;
            cancel.MinimumSize=SaveButton.MinimumSize=Ui.Scale(this,new Size(89,36));
            footer.Controls.Add(SaveButton);footer.Controls.Add(cancel);AcceptButton=SaveButton;CancelButton=cancel;
            Controls.Add(fields);Controls.Add(footer);Controls.Add(header);
        }
        internal void AddInput(string label,Control input) {
            input.AccessibleName=label;input.Dock=DockStyle.None;
            var caption=Ui.Label(label,Ui.Body,Ui.Muted);caption.Margin=new Padding(4,0,0,6);fields.Controls.Add(caption);
            var frame=new Input(input){Width=fieldWidth-1,Height=Ui.Scale(this,new Size(0,44)).Height,Margin=new Padding(0,0,0,13)};
            fields.Controls.Add(frame);
            if(fields.Controls.Count==2)Shown+=delegate {input.Focus();var edit=input as TextBox;if(edit!=null)edit.SelectAll();};
        }
        internal ListBox AddGroups() {
            var groups=Ui.Navigation(this,"目标分类",null,true);
            // Only the list scrolls. The footer's preferred height depends on the system font.
            fields.AutoScroll=false;groups.Dock=DockStyle.None;groups.Margin=Padding.Empty;
            int gap=Ui.Scale(this,new Size(0,11)).Height;
            Action fit=delegate {groups.Size=new Size(fields.ClientSize.Width,Math.Max(1,fields.ClientSize.Height-gap));};
            fields.SizeChanged+=delegate{fit();};
            groups.SizeChanged+=delegate{Ui.RoundControl(groups,14);};
            fields.Controls.Add(groups);fit();Shown+=delegate{groups.Focus();};return groups;
        }
        private sealed class Input : Panel {
            private readonly Control input;
            internal Input(Control input) {
                this.input=input;DoubleBuffered=ResizeRedraw=true;BackColor=Ui.Raised;
                var edit=input as TextBox;if(edit!=null)edit.BorderStyle=BorderStyle.None;
                input.Font=Ui.Bold;Controls.Add(input);input.GotFocus+=delegate{Invalidate();};input.LostFocus+=delegate{Invalidate();};
                Click+=delegate{input.Focus();};
            }
            protected override void OnLayout(LayoutEventArgs e) {
                base.OnLayout(e);if(input==null)return;
                int gap=Ui.Body.Height*3/4;input.SetBounds(gap,(Height-input.Height)/2,Math.Max(1,Width-2*gap),input.Height);
            }
            protected override void OnPaint(PaintEventArgs e) {
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Parent.BackColor);
                using(var shape=Ui.Round(new Rectangle(1,1,Width-3,Height-3),12))
                using(var bg=new SolidBrush(Ui.Raised))using(var rim=new Pen(input.Focused?Ui.Blue:Ui.Line,1.4f)) {
                    g.FillPath(bg,shape);g.DrawPath(rim,shape);
                }
            }
        }
    }
}
