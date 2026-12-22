using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace DeskHarbor {
    internal sealed class HiddenAppsDialog : Form {
        public List<HideApp> Rules { get; private set; }
        private readonly IconGrid available = new IconGrid(true);
        private readonly ListBox chosen = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true, BorderStyle=BorderStyle.None,IntegralHeight=false };
        private readonly Ui.SearchInput search = new Ui.SearchInput { AccessibleName = "搜索软件" };
        private readonly Label status = Ui.Label("正在读取应用列表…",Ui.Small,Ui.Muted);
        private readonly SearchDelay searchDelay;
        private List<AppItem> apps;

        public HiddenAppsDialog(IEnumerable<HideApp> saved) {
            Rules = new List<HideApp>(saved.Where(rule => rule != null));
            Ui.Form(this,"选择要隐藏 Dock 的软件",785,510); MinimumSize = Ui.Scale(this,new Size(655,410));
            StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            var body = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 2, RowCount = 6 };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,65)); body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,35));
            for (int i = 0; i < 6; i++) body.RowStyles.Add(new RowStyle(i == 3 ? SizeType.Percent : SizeType.AutoSize,i == 3 ? 100 : 0));
            var title = Ui.Label("选择要隐藏 Dock 的软件",Ui.Title,Ui.Ink); body.Controls.Add(title,0,0); body.SetColumnSpan(title,2);
            var note = Ui.Label("名单里的软件在前台时，即使是小窗口也会隐藏 Dock。游戏有启动器时，请添加游戏本体的 .exe。",Ui.Small,Ui.Muted);
            body.Controls.Add(note,0,1); body.SetColumnSpan(note,2);
            body.Controls.Add(new Ui.SearchField(search),0,2); body.Controls.Add(Ui.Label("已选软件",Ui.Bold,Ui.Ink),1,2);
            available.Margin=new Padding(0,3,10,10);
            chosen.SizeChanged+=delegate {Ui.RoundControl(chosen,12);};
            available.SizeChanged+=delegate {Ui.RoundControl(available,14);};
            KeyPreview=true;KeyDown+=delegate(object sender,KeyEventArgs e) {
                if(e.Control && e.KeyCode==Keys.F){search.Focus();search.SelectAll();e.SuppressKeyPress=true;}
            };
            body.Controls.Add(available,0,3); body.Controls.Add(chosen,1,3);
            var buttons = Ui.Row(); var add = Ui.Button("加入名单",true); var browse = Ui.Button("浏览 .exe…",false);
            var remove = Ui.Button("移除所选",false); buttons.Controls.AddRange(new Control[] { add,browse,remove });
            body.Controls.Add(buttons,0,4); body.SetColumnSpan(buttons,2);
            var bottom = Ui.Row(); var save = Ui.Button("保存名单",true); var cancel = Ui.Button("取消",false);
            bottom.Controls.AddRange(new Control[] {save,cancel,status}); body.Controls.Add(bottom,0,5); body.SetColumnSpan(bottom,2); Controls.Add(body);
            save.DialogResult = DialogResult.OK; cancel.DialogResult = DialogResult.Cancel; CancelButton = cancel;
            add.Enabled = remove.Enabled = false;
            available.SelectedIndexChanged += delegate { add.Enabled = available.SelectionCount > 0; };
            chosen.SelectedIndexChanged += delegate { remove.Enabled = chosen.SelectedItem != null; };
            Action chooseApps = delegate {
                if (searchDelay != null && searchDelay.Pending) { searchDelay.Apply(); return; }
                foreach (var item in available.Selection) {
                    var app = (AppItem)item.Value; Add(app.Name,app.Executable,app.AppId);
                }
                UpdateChosen();
            };
            add.Click += delegate { chooseApps(); }; available.DoubleClick += delegate { chooseApps(); };
            remove.Click += delegate { var rule = chosen.SelectedItem as HideApp; if (rule != null) { Rules.Remove(rule); UpdateChosen(); } };
            browse.Click += delegate {
                using(var dialog = new OpenFileDialog { Title = "选择软件或游戏本体的 .exe", Filter = "应用程序|*.exe", Multiselect = true })
                    if (dialog.ShowDialog(this) == DialogResult.OK) {
                        foreach (string path in dialog.FileNames) Add(Path.GetFileNameWithoutExtension(path),path,null);
                        UpdateChosen();
                    }
            };
            searchDelay = new SearchDelay(search,Filter);
            Shown += async delegate {
                search.Focus();
                try { apps = (await Windows.GetAppsAsync()).Where(app => app.Executable != null || app.AppId != null).ToList(); if (!IsDisposed) searchDelay.Apply(); }
                catch (Exception e) { if (!IsDisposed) status.Text = "读取失败，可手动浏览 .exe：" + e.Message; }
            };
            UpdateChosen();
        }

        private void Add(string name,string executable,string id) {
            if (Windows.Matches(Rules,executable,id)) return;
            if (executable != null || id != null) Rules.Add(new HideApp { Name = name, Executable = executable, AppId = id });
        }

        private void UpdateChosen() {
            chosen.Items.Clear(); chosen.Items.AddRange(Rules.Cast<object>().ToArray());
        }

        private void Filter() {
            if (apps == null) return;
            string text = search.Text.Trim();
            var results = apps.Where(app => app.Name.IndexOf(text,StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                (app.Executable != null && app.Executable.IndexOf(text,StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            available.SetItems(results.Select(app => new IconItem(app.Name,app.Target,app.ShellApp,false,app,app.Executable ?? app.AppId)));
            status.Text = results.Count + " 个可选软件";
        }
    }

    internal sealed class SearchDelay {
        private readonly Timer timer = new Timer { Interval = 60 };
        private readonly Action update;
        public SearchDelay(TextBox text, Action update) {
            this.update = update;
            text.TextChanged += delegate { timer.Stop(); timer.Start(); };
            text.Disposed += delegate { timer.Dispose(); };
            timer.Tick += delegate { Apply(); };
        }
        public bool Pending { get { return timer.Enabled; } }
        public void Apply() { timer.Stop(); update(); }
    }

    internal sealed class IconItem {
        public readonly string Name, Path, Hint;
        public readonly bool Shell, Folder;
        public readonly object Value;
        public IconItem(string name, string path, bool shell, bool folder, object value, string hint) {
            Name = name; Path = path; Shell = shell; Folder = folder; Value = value; Hint = hint;
        }
        public string Key { get { return (Shell ? "shell:" : "file:") + Path; } }
    }

    internal sealed class ItemPicker : Form {
        private readonly IconGrid grid = new IconGrid(true);
        private readonly Ui.SearchInput search = new Ui.SearchInput { AccessibleName="搜索应用、快捷方式或文件夹" };
        private readonly Label note=Ui.Label("正在读取应用和收纳盒…",Ui.Small,Ui.Muted);
        private readonly SearchDelay delay;
        private LibraryItem[] candidates=new LibraryItem[0];
        public LibraryItem[] Chosen { get; private set; }
        public ItemPicker(Store store) {
            Ui.Form(this,"添加到 Dock",690,530); MinimumSize = Ui.Scale(this,new Size(510,370));
            StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(15), ColumnCount = 1, RowCount = 4 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(new Ui.SearchField(search),0,0);layout.Controls.Add(note,0,1);layout.Controls.Add(grid,0,2);
            grid.SizeChanged+=delegate {Ui.RoundControl(grid,14);};
            KeyPreview=true;KeyDown+=delegate(object sender,KeyEventArgs e) {
                if(e.Control && e.KeyCode==Keys.F){search.Focus();search.SelectAll();e.SuppressKeyPress=true;}
            };
            var row = Ui.Row(); var add = Ui.Button("添加选中项目",true); var files = Ui.Button("浏览应用…",false);
            var folders = Ui.Button("浏览文件夹…",false); var cancel = Ui.Button("取消",false);
            row.Controls.AddRange(new Control[] { add,files,folders,cancel });
            layout.Controls.Add(row,0,3); Controls.Add(layout);
            delay=new SearchDelay(search,Filter);
            Action addSelection = delegate {
                if(delay.Pending){delay.Apply();return;}
                Complete(grid.Selection.Select(item => (LibraryItem)item.Value));
            };
            add.Enabled = false; grid.SelectedIndexChanged += delegate { add.Enabled = grid.SelectionCount > 0; };
            add.Click += delegate { addSelection(); }; grid.DoubleClick += delegate { addSelection(); };
            files.Click += delegate {
                using (var dialog = new OpenFileDialog { Title = "选择应用或快捷方式", Filter = "应用与快捷方式|*.exe;*.lnk;*.url;*.appref-ms", Multiselect = true, ValidateNames = true, DereferenceLinks = false, InitialDirectory = store.Desk })
                    if (dialog.ShowDialog(this) == DialogResult.OK) Complete(dialog.FileNames.Select(path=>Library.ReadPath(path,true)));
            };
            folders.Click += delegate {
                using (var dialog = new FolderBrowserDialog { Description = "选择一个文件夹", ShowNewFolderButton = false, SelectedPath = store.Desk })
                    if (dialog.ShowDialog(this) == DialogResult.OK) Complete(new[] { Library.ReadPath(dialog.SelectedPath,true) });
            };
            cancel.DialogResult = DialogResult.Cancel; AcceptButton = add; CancelButton = cancel;
            Shown+=async delegate {
                search.Focus();
                try {
                    candidates=await Library.DockChoices(store);
                    if(!IsDisposed)delay.Apply();
                } catch(Exception ex){if(!IsDisposed)note.Text="读取失败："+ex.Message;}
            };
        }
        private void Filter() {
            string query=search.Text.Trim();
            grid.SetItems(candidates.Where(i=>i.Name.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0 ||
                i.DesktopShortcuts.Any(e=>e.Name.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0))
                .Select(i=>new IconItem(i.Name,i.Target,i.Shell,i.Folder,i,i.Hint)));
            note.Text=grid.Count+" 个可选项目 · 桌面、收纳盒和已安装应用 · 按住 Ctrl 可多选";
        }
        private void Complete(IEnumerable<LibraryItem> items) {
            Chosen=items.Where(i=>i!=null).ToArray();if(Chosen.Length>0)DialogResult=DialogResult.OK;
        }
    }
    internal sealed class PositionDialog : Form {
        private readonly ComboBox orientation=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Dock 方向",Width=100};
        private readonly CheckBox align=new CheckBox {Text="与任务栏重合",AutoSize=true,Margin=new Padding(12,3,0,0)};
        public bool AlignTaskbar {get{return align.Checked;}}
        public bool Vertical {get{return orientation.SelectedIndex==1;}}
        private readonly NumericUpDown x, y;
        private readonly TrackBar sizeSlider;
        public int Percent { get { return sizeSlider.Value; } }
        public int X { get { return (int)x.Value; } }
        public int Y { get { return (int)y.Value; } }
        public PositionDialog(Settings settings) {
            Ui.Form(this,"Dock 大小与位置",540,495); StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            Rectangle monitor = Screen.PrimaryScreen.Bounds, work = Windows.LiveArea(Screen.PrimaryScreen);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, Padding = new Padding(20) };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            for (int i = 0; i < 4; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(Ui.Label("Dock 大小与位置",Ui.Title,Ui.Ink),0,0);
            var direction=Ui.Row();orientation.Items.AddRange(new object[]{"横版","竖版"});orientation.SelectedIndex=settings.VerticalDock?1:0;
            align.Checked=settings.AlignTaskbar;align.Enabled=!Vertical;
            direction.Controls.AddRange(new Control[]{orientation,align});
            layout.Controls.Add(direction,0,1);
            var shifts=new[]{new Point(settings.DockX,settings.DockY),new Point(settings.VerticalX,settings.VerticalY)};
            int rangeX = Math.Max(monitor.Width,(int)Math.Min(30000,shifts.Max(p=>Math.Abs((long)p.X))));
            int rangeY = Math.Max(monitor.Height,(int)Math.Min(30000,shifts.Max(p=>Math.Abs((long)p.Y))));
            x = Number(rangeX,settings.OffsetX); y = Number(rangeY,shifts[orientation.SelectedIndex].Y);
            sizeSlider = new Level(Settings.MaxScale,"Dock 大小百分比") { Minimum=Settings.MinScale,Value=settings.DockScale,LargeChange=10,
                Dock=DockStyle.None,BackColor=BackColor,Size=Ui.Scale(this,new Size(260,32)),Margin=new Padding(8,0,8,0) };
            var basis = Ui.Scale(this,new Size(57,50));
            Func<int> taskbar=()=>DeskHarbor.Dock.TaskbarHeight(monitor,work,Vertical,AlignTaskbar);
            var preview = new PositionPreview(monitor,work,() => new DeskHarbor.Dock.LayoutInfo(settings,Percent,Vertical?work.Height:work.Width,basis,0,Vertical).Size,() => new Point(X,Y),()=>Vertical,taskbar) { Dock = DockStyle.Fill, Margin = new Padding(0,6,0,12) };
            orientation.SelectedIndexChanged+=delegate {
                shifts[Vertical?0:1]=new Point(X,Y);var pos=shifts[orientation.SelectedIndex];
                x.Value=Math.Max(x.Minimum,Math.Min(x.Maximum,pos.X));y.Value=Math.Max(y.Minimum,Math.Min(y.Maximum,pos.Y));preview.Invalidate();
            };
            layout.Controls.Add(preview,0,2);
            var scaleRow = Ui.Row();
            var value=new NumericUpDown{Minimum=Settings.MinScale,Maximum=Settings.MaxScale,Value=Percent,AccessibleName="Dock 大小百分比",Font=Ui.Bold,TextAlign=HorizontalAlignment.Center,Width=Ui.Scale(this,new Size(68,0)).Width};
            var scaleLabel=Ui.Label("栏大小",Ui.Bold,Ui.Ink);scaleLabel.MinimumSize=new Size(65,24);scaleLabel.TextAlign=ContentAlignment.MiddleLeft;
            var unit=Ui.Label("%",Ui.Bold,Ui.Accent);unit.Margin=new Padding(1,5,0,0);
            scaleRow.Controls.AddRange(new Control[] {scaleLabel,sizeSlider,value,unit});
            layout.Controls.Add(scaleRow,0,3);
            sizeSlider.ValueChanged += delegate {value.Value=Percent;preview.Invalidate();};
            value.ValueChanged+=delegate {sizeSlider.Value=(int)value.Value;};
            BackColorChanged+=delegate {sizeSlider.BackColor=BackColor;};
            layout.Controls.Add(Axis("横向 X",x,"负值向左，正值向右"),0,4);
            var yRow=Axis("纵向 Y",y,"负值向上，正值向下");layout.Controls.Add(yRow,0,5);
            EventHandler sync=delegate {
                align.Enabled=!Vertical;y.Enabled=Vertical || !AlignTaskbar;
                preview.Flush=AlignTaskbar && settings.HideTaskbar && work.Bottom==monitor.Bottom;
                yRow.Controls[2].Text=y.Enabled?"像素  ·  负值向上，正值向下":taskbar()>0 || settings.HideTaskbar?"已贴底，取消重合可调高度":"底部任务栏不可用，显示在工作区";
                preview.Invalidate();
            };
            orientation.SelectedIndexChanged+=sync;align.CheckedChanged+=sync;sync(this,EventArgs.Empty);
            x.ValueChanged += delegate { preview.Invalidate(); }; y.ValueChanged += delegate { preview.Invalidate(); };
            var row = Ui.Row(); row.Margin = new Padding(0,14,0,0); var save = Ui.Button("保存",true); var reset = Ui.Button("恢复默认",false); var cancel = Ui.Button("取消",false);
            save.DialogResult = DialogResult.OK; cancel.DialogResult = DialogResult.Cancel; reset.Click += delegate { x.Value = 0; y.Value = 0; sizeSlider.Value = 100; if(!Vertical)align.Checked=false; };
            row.Controls.AddRange(new Control[] {save,reset,cancel}); layout.Controls.Add(row,0,6); Controls.Add(layout); AcceptButton = save; CancelButton = cancel;
        }

        private static NumericUpDown Number(int range,int value) {
            return new NumericUpDown { Width = 105, Minimum = -range, Maximum = range, Increment = 1, Value = Math.Max(-range,Math.Min(range,value)), ThousandsSeparator = true };
        }
        private static FlowLayoutPanel Axis(string label, NumericUpDown number, string hint) {
            var row = Ui.Row(); var text = Ui.Label(label,Ui.Bold,Ui.Ink);
            text.MinimumSize = new Size(65,24); text.TextAlign = ContentAlignment.MiddleLeft;
            var detail = Ui.Label("像素  ·  " + hint,Ui.Small,Ui.Muted); detail.Margin = new Padding(6,3,0,0);
            number.AccessibleName = label;
            row.Controls.AddRange(new Control[] { text,number,detail }); return row;
        }

        private sealed class PositionPreview : Control {
            internal bool Flush;
            private Bitmap coast;
            protected override void Dispose(bool disposing) {if(disposing && coast!=null)coast.Dispose();base.Dispose(disposing);}
            private readonly Rectangle monitor, work;
            private readonly Func<Size> measure;
            private readonly Func<Point> offsets;
            private readonly Func<bool> isVertical;
            private readonly Func<int> taskbar;
            public PositionPreview(Rectangle monitor,Rectangle work,Func<Size> measure,Func<Point> offsets,Func<bool> vertical,Func<int> taskbar) {
                this.taskbar=taskbar;
                isVertical=vertical;
                this.monitor = monitor; this.work = work; this.measure = measure; this.offsets = offsets;
                DoubleBuffered = true; ResizeRedraw = true; AccessibleName = "Dock 位置预览";
            }
            protected override void OnPaint(PaintEventArgs e) {
                if (Width < 25 || Height < 25) return;
                float scale = Math.Min((Width-16)/(float)monitor.Width,(Height-16)/(float)monitor.Height);
                float width = monitor.Width*scale, height = monitor.Height*scale;
                var bounds = new RectangleF((Width-width)/2,(Height-height)/2,width,height);
                var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                var size=Rectangle.Round(bounds).Size;
                if(size.Width<2 || size.Height<2)return;
                if(coast==null || coast.Size!=size) { if(coast!=null)coast.Dispose();coast=Studio.Coast(size); }
                using (var screen = Ui.Round(Rectangle.Round(bounds),9)) {
                    using(var texture=new TextureBrush(coast,WrapMode.Clamp)) {
                        texture.TranslateTransform(bounds.Left,bounds.Top);g.FillPath(texture,screen);
                    }
                    float band=(monitor.Bottom-work.Bottom)*scale;
                    if(band>0){
                        var state=g.Save();g.SetClip(screen);
                        using(var brush=new SolidBrush(Color.FromArgb(95,Ui.Muted)))g.FillRectangle(brush,bounds.Left,bounds.Bottom-band,width,band);
                        g.Restore(state);
                    }
                }
                Size dock = measure();
                bool vertical=isVertical();
                Point shift = offsets(), pos = DeskHarbor.Dock.Position(work,dock,shift.X,shift.Y,vertical,taskbar(),Flush);
                float bw = Math.Max(vertical?6:13,dock.Width*scale), bh = Math.Max(vertical?13:6,dock.Height*scale);
                float bx = Math.Min(bounds.Right-bw,bounds.Left+(pos.X-monitor.Left)*scale);
                float by = Math.Min(bounds.Bottom-bh,bounds.Top+(pos.Y-monitor.Top)*scale);
                using (var fill = new SolidBrush(Ui.Raised))
                using (var bar = Ui.Round(Rectangle.Round(new RectangleF(bx,by,bw,bh)),(int)Math.Min(bw,bh)/3)) {g.FillPath(fill,bar);g.DrawPath(Pens.White,bar);}
                float dot=Math.Min(bw,bh)*.38f;
                int count = Math.Max(1,(int)Math.Round(vertical?bh/bw:bw/bh));
                for (int i=0; i<count; ++i) g.FillEllipse(Brushes.RoyalBlue,bx+bw*(vertical?.5f:(i+.5f)/count)-dot/2,by+bh*(vertical?(i+.5f)/count:.5f)-dot/2,dot,dot);
            }
        }
    }
}
