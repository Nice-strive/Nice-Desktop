using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskHarbor {
    internal sealed partial class Catalog : Form {
        internal bool Native {get{return grid!=null && grid.Native && !Printing;}}
        internal bool Printing;
        protected override void WndProc(ref Message m) {
            if(m.Msg!=0x317 && m.Msg!=0x318){base.WndProc(ref m);return;}
            bool previous=Printing;Printing=true;
            try{base.WndProc(ref m);}finally{Printing=previous;}
        }
        protected override void OnPaintBackground(PaintEventArgs e) { Material.Chrome(this,e.Graphics); }
        private sealed class BarLayout : TableLayoutPanel {
            public BarLayout(){DoubleBuffered=true;}
            protected override void OnPaintBackground(PaintEventArgs e){Material.Chrome(this,e.Graphics);}
        }
        private sealed class ToolRow : FlowLayoutPanel {
            public ToolRow(){DoubleBuffered=true;}
            protected override void OnPaintBackground(PaintEventArgs e){Material.Chrome(this,e.Graphics);}
        }
        private readonly Harbor app;
        private readonly IconGrid grid = new IconGrid(true) { AccessibleName = "应用与文件列表" };
        private readonly CategoryStrip categories;
        private int dropIndex = -1;
        private readonly Ui.SearchInput search = new Ui.SearchInput { AccessibleName = "搜索应用、文件或文件夹" };
        private readonly Label status = new Ui.GlassLabel("正在读取应用和文件…");
        private readonly SearchDelay delay;
        private readonly Button open, pin, move, refresh, restoreDesktop, hideDesktop;
        private readonly Button visibility = Ui.Button("所有项目  ▾",false);
        private int visibilityFilter;
        private readonly Popup filters = Ui.Menu();
        private readonly Popup extras;
        private readonly ToolStripItem unlink, rename, delete, earlier, later;
        private readonly Button pick;
        private readonly Button more=Ui.Button("添加文件或文件夹  ▾",false);
        private readonly FlowLayoutPanel actions=new ToolRow { Dock=DockStyle.Fill, AutoSize=true,WrapContents=true,Margin=Padding.Empty };
        private readonly LibraryCategory all = new LibraryCategory { Id = "", Name = "全部" };
        private readonly LibraryCategory unclassified = new LibraryCategory { Id = CatalogSettings.Unclassified, Name = "未分类" };
        private List<AppItem> scanned;
        private List<LibraryItem> apps = new List<LibraryItem>(), files = new List<LibraryItem>();
        private int revision;
        private bool filling, selecting;
        private bool loading = true, loadFailed;
        private LibraryItem Current { get { return grid.SelectionCount == 1 ? (LibraryItem)grid.Selection.First().Value : null; } }
        private string SelectedGroup { get { var group = categories.SelectedItem as LibraryCategory; return group == null ? "" : group.Id; } }
        private CatalogSettings Data { get { return app.Store.Config.Library; } }

        public Catalog(Harbor app,Rectangle anchor) {
            this.app = app;
            Ui.Form(this,"应用与文件 · " + Store.Product,935,635);
            categories = new CategoryStrip(index => index == dropIndex);
            var cfg = app.Store.Config;
            ApplyGlass(cfg.Enabled && cfg.Glass && !SystemInformation.HighContrast ? cfg.GlassStrength : 0);
            MinimumSize = Ui.Scale(this,new Size(730,490));
            if (!anchor.IsEmpty) {Padding=Padding.Empty;ConfigureLauncher(anchor);}
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            var body = new BarLayout { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = IsLauncher ? new Padding(21,15,21,14) : new Padding(15,9,15,8) };
            content=body;
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute,Ui.Scale(this,new Size(0,51)).Height));
            body.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute,Ui.Scale(this,new Size(0,26)).Height));
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var header=new ToolRow{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false};
            var tabs=new BarLayout{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty};
            tabs.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            tabs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));tabs.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tabs.Controls.Add(categories,0,0);body.Controls.Add(tabs,0,0);
            var searchRow = new BarLayout { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, Margin = Padding.Empty, Padding = new Padding(0,3,0,0) };
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int i=0;i<3;i++)searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            searchRow.Controls.Add(new Ui.SearchField(search){BackColor=Ui.Paper},0,0);
            visibility.AccessibleName = "桌面显示状态";
            visibility.MinimumSize = Ui.Scale(this,new Size(112,27));
            visibility.Click += delegate { filters.OpenAt(visibility); };
            searchRow.Controls.Add(visibility,1,0);
            refresh = Ui.Button("刷新",false); searchRow.Controls.Add(refresh,2,0);
            pick = Ui.Button("＋ 挑选项目",true); header.Controls.Add(pick);
            pick.Click += delegate { PickItems(); };
            body.Controls.Add(searchRow,0,3);
            categories.Margin = new Padding(0,0,8,8);
            grid.BackColor = Ui.Surface;
            grid.Margin = new Padding(0,0,0,9);
            body.Controls.Add(grid,0,1);body.Controls.Add(status,0,2);

            header.Dock=DockStyle.None;header.Anchor=AnchorStyles.Right;header.Margin=new Padding(0,0,0,4);
            var groupMenu = Ui.Menu();
            groupMenu.Add("\uE8F4","新建分类…",delegate { Ui.Try(this,()=>EditCategory(null)); });
            groupMenu.Divide();
            earlier = groupMenu.Add("\uE72B","左移分类",delegate { Ui.Try(this,()=>MoveCategory(-1)); });
            later = groupMenu.Add("\uE72A","右移分类",delegate { Ui.Try(this,()=>MoveCategory(1)); });
            groupMenu.Add("\uE8CB","按分类名称排序",delegate { Ui.Try(this,()=>MoveCategory(0)); });
            groupMenu.Divide();
            rename = groupMenu.Add("\uE8AC","重命名分类…",delegate { Ui.Try(this,()=>EditCategory(SelectedGroup)); });
            delete = groupMenu.Add("\uE74D","删除分类…",delegate { Ui.Try(this,DeleteCategory); },null,true);
            categories.ContextMenuStrip = groupMenu;
            var manage = Ui.Button("管理分类  ▾",false); header.Controls.Add(manage);header.Controls.SetChildIndex(manage,0);
            manage.Click += delegate { groupMenu.OpenAt(manage); };
            tabs.Controls.Add(header,1,0);
            open = ButtonAt(actions,"打开",false,OpenItem); pin = ButtonAt(actions,"添加到 Dock",false,PinItem);
            move = ButtonAt(actions,"移动到分类…",true,MoveItems);
            hideDesktop = ButtonAt(actions,"从桌面隐藏",false,()=>ChangeVisibility(true));
            restoreDesktop = ButtonAt(actions,"放回桌面",false,()=>ChangeVisibility(false));
            more.AutoSizeMode=AutoSizeMode.GrowAndShrink;searchRow.Controls.Add(more,3,0);
            extras = Ui.Menu();
            extras.Add("\uE8A5","添加文件…",delegate { Ui.Try(this,AddFiles); },"支持一次选择多个文件");
            extras.Add("\uE8B7","添加文件夹…",delegate { Ui.Try(this,AddFolder); },"保留文件夹原来的位置");
            var divider=extras.Divide();
            unlink = extras.Add("\uE738","从收纳盒移除",delegate { RemoveFileLink(); },"只移除入口，保留原件",true);
            more.Click += delegate { divider.Available=unlink.Available=unlink.Enabled; extras.OpenAt(more); };
            Disposed += delegate { extras.Dispose(); groupMenu.Dispose(); };
            foreach (Control zone in new Control[] {categories,grid}) {
                zone.AllowDrop = true; zone.DragEnter += Dragging; zone.DragOver += Dragging;
                zone.DragLeave += delegate { Highlight(-1); }; zone.DragDrop += Dropped;
            }
            body.Controls.Add(actions,0,4); Controls.Add(body);

            delay = new SearchDelay(search,Filter);
            foreach (string filter in new[] {"所有项目","桌面可见","桌面已隐藏"}) {
                int index = filters.Items.Count;
                filters.Add(new[]{"\uE80A","\uE7F4","\uED1A"}[index],filter,delegate { SetVisibilityFilter(index);delay.Apply(); });
            }
            Disposed += delegate { filters.Dispose(); };
            categories.SelectedIndexChanged += delegate { if (!filling) { delay.Apply();grid.RevealGroup(); } };
            categories.ResetFilters=ShowAll;
            grid.SelectedIndexChanged += delegate { if (!selecting) UpdateSelection(); };
            grid.DoubleClick += delegate { Ui.Try(this,OpenItem); };
            grid.MenuRequested = point=>Ui.Try(this,()=>ItemMenu(point));
            grid.DesktopDrop = ToDesktop;
            Deactivate += delegate { grid.CancelDrag(); };
            refresh.Click += async delegate { await Reload(true); };
            if (IsLauncher) Load += delegate { StageLauncher(); };
            Shown += async delegate { if (IsLauncher) Reveal(); else { search.Focus(); await Reload(false,true); } };
            AcceptButton = open;
            KeyPreview = true; KeyDown += delegate(object sender,KeyEventArgs e) {
                if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; if(!grid.CancelDrag())Dismiss(); return; }
                if(IsLauncher && transition.Enabled)FinishOpening();
                if (e.Control && e.KeyCode == Keys.F) { search.Focus(); search.SelectAll(); e.SuppressKeyPress = true; }
                if (e.Control && e.KeyCode == Keys.A && grid.Focused) { SelectAllResults(); e.SuppressKeyPress = true; }
                if (e.KeyCode==Keys.F2 && grid.Focused){e.SuppressKeyPress=true;Ui.Try(this,()=>RenameItem(Current));}
            };
            SetVisibilityFilter(0);LoadGroups(""); UpdateButtons();
        }

        private void ItemMenu(Point point) {
            if (!ResultsReady() || HasDialog) return;
            if (point == new Point(-1,-1)) {
                if (grid.SelectionCount == 0) return;
                var rect = grid.GetItemRect(grid.FirstSelected);
                point = grid.PointToScreen(new Point(rect.Left+rect.Width/2,rect.Top+rect.Height/2));
            } else {
                int hit = grid.IndexAt(grid.PointToClient(point));
                if (hit < 0) return;
                if (!grid.IsSelected(hit)) grid.SelectIndex(hit,false,false);
            }
            var item = Current;
            string path=DesktopActions.DeletePath(app.Store,item);
            int result = 0;
            WithDialog(delegate { result = new ShellMenu().Show(this,item,point,path,unlink.Enabled); return DialogResult.OK; });
            if (IsDisposed) return;
            if (result == ShellMenu.Move) MoveItems();
            else if(result==ShellMenu.Rename)RenameItem(item);
            else if(result==ShellMenu.Return) ToDesktop(item);
            else if(result==ShellMenu.Delete) DeleteItem(item,path);
            else if(result==ShellMenu.Unlink && Current==item) RemoveFileLink();
            else if (result == ShellMenu.Open) Launch(item);
            else if (result == ShellMenu.Invoked && IsLauncher && !ContainsFocus) Dismiss();
        }

        private void RenameItem(LibraryItem item){
            if(item==null || item!=Current || loading || !ResultsReady())return;
            string path=DesktopActions.RenamePath(app.Store,item);
            string ext=path!=null && !item.Folder?Path.GetExtension(path):"";
            string initial=path==null?Data.DisplayName(item):Path.GetFileName(path);
            using(var sheet=new DetailSheet("重命名",path==null?"只更改收纳盒中的显示名称，保留原程序。":"同时更改磁盘上的名称，保留原分类。",240)){
                var name=new TextBox{Text=initial,MaxLength=255};sheet.AddInput(path==null?"显示名称":"新名称",name);
                sheet.Shown+=delegate{name.Select(0,Math.Max(0,initial.Length-ext.Length));};
                name.TextChanged+=delegate{sheet.SaveButton.Enabled=name.Text.Trim().Length>0;};
                if(WithDialog(()=>sheet.ShowDialog(this))!=DialogResult.OK || IsDisposed || initial==name.Text.Trim())return;
                if(item!=Current || loading)throw new IOException("列表已更新，请重新选择项目。");
                DesktopActions.Rename(app.Store,item,path,name.Text);
                search.Clear();if(path!=null)app.DesktopItemDeleted();RefreshContents();
            }
        }
        private async void ToDesktop(LibraryItem item) {
            if(item==null || item!=Current || loading || !ResultsReady()){status.Text="列表正在更新，请稍后再拖动。";return;}
            bool done=false;
            try { DesktopActions.ToDesktop(app.Store,item);done=true; }
            catch(Exception ex){WithDialog(()=>MessageBox.Show(this,ex.Message,Store.Product,MessageBoxButtons.OK,MessageBoxIcon.Warning));}
            if(IsDisposed)return;
            app.DesktopUpdated();
            if(done){grid.ClearSelection();delay.Apply();}
            await Reload(false);
            if(!IsDisposed && done)status.Text="已放到桌面并移出收纳盒："+item.Name;
        }
        private async void DeleteItem(LibraryItem item,string path) {
            if(item==null || item!=Current || path==null || loading || !ResultsReady())return;
            if(WithDialog(()=>MessageBox.Show(this,DesktopActions.DeletePrompt(item,path),Store.Product,
                MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2))!=DialogResult.Yes)return;
            if(IsDisposed || item!=Current || loading)return;
            bool done=false;
            try {DesktopActions.Delete(app.Store,item,path,Handle,Recycle.Send);done=true;}
            catch(Exception ex){WithDialog(()=>MessageBox.Show(this,ex.Message,Store.Product,MessageBoxButtons.OK,MessageBoxIcon.Warning));}
            if(IsDisposed)return;
            app.DesktopItemDeleted();await Reload(false);
            if(!IsDisposed && done)status.Text="已移入回收站："+Path.GetFileName(path);
        }

        private void SetVisibilityFilter(int index) {
            visibilityFilter=index;
            visibility.Text=filters.Items[index].Text+"  ▾";
            for(int i=0;i<filters.Items.Count;i++)((ToolStripMenuItem)filters.Items[i]).Checked=i==index;
        }
        private void ShowAll() {
            bool changed = categories.SelectedIndex != 0 || search.TextLength != 0 || visibilityFilter != 0;
            SetVisibilityFilter(0);
            search.Clear();
            if (categories.SelectedIndex != 0) categories.SelectedIndex = 0;
            else if (changed) delay.Apply();
            if (grid.Count > 0) grid.EnsureVisible(0);
        }

        protected override bool ProcessDialogKey(Keys keyData) {
            if (keyData == Keys.Enter && search.Focused) { Ui.Try(this,OpenSearchResult); return true; }
            return base.ProcessDialogKey(keyData);
        }

        private Button ButtonAt(FlowLayoutPanel row,string title,bool primary,Action action) {
            var button = Ui.Button(title,primary); row.Controls.Add(button);
            button.Click += delegate { Ui.Try(this,action); }; return button;
        }

        private void LoadGroups(string selected) {
            filling = true; Highlight(-1);
            try {
                var category = selected == CatalogSettings.Unclassified ? unclassified : Data.Categories.FirstOrDefault(c => c.Id == selected);
                categories.Bind(new[]{all,unclassified}.Concat(Data.Categories).ToArray(),category ?? all);
            } finally { filling = false; }
        }

        private void UpdateButtons() {
            var item = Current; var group = SelectedGroup;
            actions.SuspendLayout();
            try {
                more.Text=grid.SelectionCount>0?"更多  ▾":"添加文件或文件夹  ▾";
                open.Visible = open.Enabled = item != null;
                move.Visible = move.Enabled = grid.SelectionCount > 0;
                pin.Visible = pin.Enabled = item != null && item.CanPin;
                pin.Text = item!=null && item.Pin!=null?"已在 Dock":"添加到 Dock";
                unlink.Enabled = item != null && !item.SystemManaged && item.DesktopShortcuts.Length==0 && item.Pin==null;
                int position = Data.Categories.FindIndex(c=>c.Id==group);
                earlier.Enabled = position>0; later.Enabled = position>=0 && position<Data.Categories.Count-1;
                rename.Enabled = group.Length != 0 && group != CatalogSettings.Unclassified;
                delete.Enabled = rename.Enabled && !CatalogSettings.IsDefault(group);
                refresh.Enabled = !loading;
                pick.Enabled = !loading;
                var selected = grid.Selection.Select(row => (LibraryItem)row.Value);
                restoreDesktop.Visible = restoreDesktop.Enabled = !loading && selected.Any(i=>i.CanRestore);
                hideDesktop.Visible = hideDesktop.Enabled = !loading && app.Store.IsCatalogCollected && selected.Any(i=>i.CanHide);
            } finally {actions.ResumeLayout();}
        }

        private void UpdateSelection() {
            var count = grid.Count;
            bool filtered=search.TextLength!=0 || visibilityFilter!=0 || SelectedGroup.Length>0;
            grid.EmptyHint=loading?null:filtered?"没有匹配的项目\n点顶部「全部」清除筛选，或拖入文件。":"收纳盒还是空的\n点右上角「＋ 挑选项目」，或把桌面文件拖到这里。";
            status.Text = loading ? (count > 0 ? "已显示 " + count + " 个项目 · 正在更新应用列表…" : "正在读取应用和文件…") :
                count+" 个项目    ·    "+(grid.SelectionCount==0 ? "双击打开，按 Ctrl 或 Shift 多选。可将桌面文件拖到顶部分类。" : "已选 "+grid.SelectionCount+" 个    ·    "+(grid.SelectionCount==1?"拖回桌面可移出收纳盒，Esc 取消。":"可以一次移动到同一个分类。"));
            UpdateButtons();
        }

        private void SelectAllResults() {
            if (delay.Pending) delay.Apply();
            grid.SelectAllItems();
        }

        internal async void RefreshContents(bool reloadApps = false,bool collectMatches = false) {
            if (reloadApps) scanned = null;
            if(IsLauncher && !Visible) {++revision;loadFailed=true;return;}
            await Reload(false,collectMatches);
        }

        internal async Task Reload(bool scanApps,bool collectMatches = false) {
            int request = ++revision;
            loading = true; UpdateButtons(); status.Text = "正在读取应用和文件…";
            string error = null;
            try {
                var readApps = scanned == null || scanApps ? Windows.GetAppsAsync(scanApps,true) : null;
                if (scanApps || collectMatches) {
                    await app.SyncCatalogShortcuts();
                    if (IsDisposed || request != revision) return;
                }
                var store = app.Store;
                var desktopEntries = store.Config.CatalogShortcuts.Concat(store.Config.Entries.Where(e=>e.Home != null)).ToArray();
                var readFiles = Library.ReadFilesAsync(store.Desk,store.Vault,Data.AddedPaths.Where(p => !desktopEntries.Any(e => !e.HideInPlace && Store.Same(p,e.Home))).ToArray(),
                    store.Config.CatalogShortcuts.Where(e => e.HideInPlace).Select(Library.HiddenDesktopItem).Concat(
                        store.Config.Entries.Where(e => e.Folder || e.HideInPlace || (e.Home == null && !e.ShellApp && String.Equals(Path.GetExtension(e.Target),".lnk",StringComparison.OrdinalIgnoreCase)))
                        .Select(Library.FolderPin)).ToArray());
                var newFiles = await readFiles;
                if (IsDisposed || request != revision) return;
                files = newFiles;
                files.AddRange(SystemIconsCatalog.Items(store.Config));
                if (readApps != null) {
                    if (!readApps.IsCompleted && apps.Count == 0) {
                        var collected = await Library.ReadCatalogAsync(new List<AppItem>(),desktopEntries,store.Desk,Data.Assignments.Keys.ToArray());
                        if (IsDisposed || request != revision) return;
                        apps = collected;
                        foreach(var item in apps.Concat(files))item.MatchPin(store.Config.Entries);
                        delay.Apply();
                    }
                    var newApps = await readApps;
                    if (IsDisposed || request != revision) return;
                    scanned = newApps;
                }
                var newCatalog = await Library.ReadCatalogAsync(scanned,desktopEntries,store.Desk,Data.Assignments.Keys.ToArray());
                if (IsDisposed || request != revision) return;
                apps = newCatalog;
                foreach(var item in apps.Concat(files))item.MatchPin(store.Config.Entries);
                if (scanApps) grid.ResetIcons();
            } catch (Exception e) { error = "读取失败：" + e.Message; }
            finally {
                if (!IsDisposed && request == revision) {
                    loadFailed=error!=null;
                    loading = false; delay.Apply(); if (error != null) status.Text = error;
                }
            }
        }

        private void Filter() {
            string group = SelectedGroup, query = search.Text.Trim();
            var results = apps.Concat(files)
                .Where(i => Data.Listed(i,app.Store.Config.OnlySelected) && (group.Length == 0 || Data.CategoryFor(i) == group) &&
                    (visibilityFilter == 0 || (visibilityFilter == 1 ? i.CanHide : i.CanRestore)) &&
                    (Data.DisplayName(i).IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0 || i.Name.IndexOf(query,StringComparison.CurrentCultureIgnoreCase) >= 0 || i.Target.IndexOf(query,StringComparison.OrdinalIgnoreCase) >= 0 ||
                     i.DesktopShortcuts.Any(e=>e.Name.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0)))
                .OrderBy(i => Data.DisplayName(i),StringComparer.CurrentCultureIgnoreCase).ToArray();
            selecting = true;
            try {
                var names = Data.Categories.ToDictionary(c=>c.Id,c=>c.Name);
                names[CatalogSettings.Unclassified] = unclassified.Name;
                grid.SetItems(results.Select(i => new IconItem(Data.DisplayName(i),i.Target,i.Shell,i.Folder,i,
                    names[Data.CategoryFor(i)] + " · " + i.Hint)));
            } finally { selecting = false; }
            UpdateSelection();
        }

        private LibraryItem ActionItem() { return ResultsReady() ? Current : null; }
        private bool ResultsReady() {
            if (!delay.Pending) return true;
            delay.Apply(); return false;
        }
        private void Launch(LibraryItem item) {
            if (item == null) return;
            if (item.OpenProblem != null) throw new IOException(item.OpenProblem);
            if (item.App != null && Store.Same(item.App.Executable,Application.ExecutablePath)) app.ShowSettings();
            else if (item.App != null) Windows.Open(new Entry { ShellApp = item.Shell, Target = item.Target });
            else Windows.Open(item.Shell,item.Target);
            if (IsLauncher) Dismiss();
        }
        private void OpenItem() { Launch(ActionItem()); }
        private void OpenSearchResult() {
            if (delay.Pending) delay.Apply();
            var item = Current;
            if (grid.SelectionCount == 0 && grid.Count > 0) item = (LibraryItem)grid.ItemAt(0).Value;
            Launch(item);
        }
        private void PinItem() {
            var item = ActionItem(); if (item == null || !item.CanPin || item.Pin != null) return;
            if(app.PinItems(new[]{item}) && !IsDisposed) status.Text = "已添加到 Dock：" + item.Name;
        }

        private void Change(Action<CatalogSettings> action) {
            var copy = Data.Copy(); action(copy); app.SetLibrary(copy);
        }
        private void MoveCategory(int offset) {
            string id=SelectedGroup;
            Change(copy=>{
                if (offset==0) copy.Categories=copy.Categories.OrderBy(c=>c.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
                else copy.MoveCategory(id,offset);
            });
            LoadGroups(id); UpdateButtons();
        }

        private void Highlight(int index) {
            if (index == dropIndex) return;
            dropIndex = index; categories.Invalidate(true);
        }
        private void Dragging(object sender,DragEventArgs e) {
            int index = sender == categories ? categories.IndexFromPoint(categories.PointToClient(new Point(e.X,e.Y))) : categories.SelectedIndex;
            e.Effect = DragDropEffects.None;
            if (index >= 0 && e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effect = (e.AllowedEffect & DragDropEffects.Link) != 0 ? DragDropEffects.Link : e.AllowedEffect & DragDropEffects.Copy;
            Highlight(e.Effect == DragDropEffects.None ? -1 : index);
        }
        private async void Dropped(object sender,DragEventArgs e) {
            Dragging(sender,e);
            if (dropIndex < 0) return;
            var destination = (LibraryCategory)categories.Items[dropIndex]; Highlight(-1);
            try {
                var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths == null || paths.Length == 0) return;
                // Resolve original desktop names against the latest collection before assigning keys.
                await Reload(false,true);
                if (IsDisposed) return;
                if (loading) throw new IOException("列表正在更新，请稍后再拖入。");
                var copy = Data.Copy();
                int count = Library.Import(copy,app.Store,apps.Concat(files),paths,destination.Id);
                app.SetLibrary(copy); LoadGroups(destination.Id); search.Clear();
                await Reload(false);
                if (!IsDisposed) status.Text = "已添加 " + count + " 项到「" + destination.Name + "」。";
            } catch (Exception error) { if (!IsDisposed) MessageBox.Show(this,error.Message,Store.Product,MessageBoxButtons.OK,MessageBoxIcon.Warning); }
        }

        private async void PickItems() {
            if (loading) return;
            try {
                var store=app.Store;
                var candidates=apps.Concat(files).OrderByDescending(i=>i.CanHide).ThenBy(i=>i.Name,StringComparer.CurrentCultureIgnoreCase);
                using (var picker=new CollectionPicker(candidates,store.IsCatalogCollected,Data,SelectedGroup)) {
                    if (WithDialog(()=>picker.ShowDialog(this))!=DialogResult.OK) return;
                    var chosen=picker.Items;
                    var group=picker.Group;
                    var copy=Data.Copy();
                    foreach (var item in chosen) copy.Choose(item,true);
                    if (group.Length!=0) copy.SetCategory(chosen,group);
                    app.SetLibrary(copy,picker.HideChosen ? null : chosen);
                    var errors=new List<string>();
                    int hidden=picker.HideChosen ? Library.ChangeVisibility(store,chosen,true,errors) : 0;
                    app.DesktopUpdated();
                    ShowAll(); LoadGroups(group); delay.Apply();
                    if (errors.Count>0) WithDialog(()=>MessageBox.Show(this,String.Join("\n",errors.Take(8)),Store.Product,MessageBoxButtons.OK,MessageBoxIcon.Warning));
                    if (picker.HideChosen) await Reload(false);
                    if (!IsDisposed) status.Text="已选入 "+chosen.Length+" 项，"+(picker.HideChosen ? "从桌面隐藏了 "+hidden+" 项。" : "桌面保持原样。");
                }
            } catch (Exception error) { if (!IsDisposed) WithDialog(()=>MessageBox.Show(this,error.Message,Store.Product,MessageBoxButtons.OK,MessageBoxIcon.Warning)); }
        }
        private async void ChangeVisibility(bool hide) {
            if (loading || !ResultsReady()) return;
            var selected = grid.Selection.Select(row => (LibraryItem)row.Value).ToArray();
            var errors = new List<string>();
            if (!hide && app.Store.Config.OnlySelected) {
                try { Change(copy=>{ foreach (var item in selected) copy.Choose(item,true); }); }
                catch (Exception ex) { MessageBox.Show(this,ex.Message,Store.Product); return; }
            }
            int count = Library.ChangeVisibility(app.Store,selected,hide,errors);
            app.DesktopUpdated();
            if (errors.Count > 0) MessageBox.Show(this,String.Join("\n",errors.Take(8)),Store.Product,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            await Reload(false);
            if (!IsDisposed && errors.Count == 0) status.Text = (hide ? "已从桌面隐藏 " : "已放回桌面 ") + count + " 个项目。";
        }
        private void EditCategory(string id) {
            var existing = Data.Categories.FirstOrDefault(c => c.Id == id);
            using (var window = new DetailSheet(existing==null?"新建分类":"重命名分类","分类只用于收纳盒，不会移动磁盘上的文件。",240)) {
                var name = new TextBox { Text = existing == null ? "" : existing.Name, MaxLength = 28, Dock = DockStyle.Top, AccessibleName = "分类名称" };
                window.AddInput("分类名称",name);
                window.SaveButton.Enabled=name.Text.Trim().Length>0;
                name.TextChanged+=delegate {window.SaveButton.Enabled=name.Text.Trim().Length>0;};
                if (WithDialog(()=>window.ShowDialog(this)) != DialogResult.OK) return;
                Change(copy => copy.NameCategory(id,name.Text));
                LoadGroups(id ?? Data.Categories.Last().Id); delay.Apply();
            }
        }
        private void DeleteCategory() {
            string id = SelectedGroup; if (id.Length == 0 || id == CatalogSettings.Unclassified || CatalogSettings.IsDefault(id)) return;
            var category = Data.Categories.First(c => c.Id == id);
            if (WithDialog(()=>MessageBox.Show(this,"删除分类「" + category.Name + "」？其中的项目会回到「未分类」。",Store.Product,
                    MessageBoxButtons.YesNo,MessageBoxIcon.Question)) != DialogResult.Yes) return;
            Change(copy => copy.RemoveCategory(id)); LoadGroups(""); delay.Apply();
        }
        private void MoveItems() {
            if (!ResultsReady()) return;
            var items = grid.Selection.Select(row => (LibraryItem)row.Value).ToArray();
            if (items.Length == 0) return;
            string hint=items.Length>1?"已选择 "+items.Length+" 个项目，选择目标分类后保存。":items[0].Name;
            int rows=Math.Min(7,Data.Categories.Count+1);
            using (var window = new DetailSheet("移动到分类",hint,152+rows*45)) {
                var group=window.AddGroups();
                var uncategorize = new LibraryCategory { Name = "未分类" }; group.Items.Add(uncategorize);
                group.Items.AddRange(Data.Categories.Cast<object>().ToArray());
                if(items.Length==1)group.SelectedItem = Data.Categories.FirstOrDefault(c => c.Id == Data.CategoryFor(items[0])) ?? uncategorize;
                var save=window.SaveButton;
                save.Enabled = group.SelectedItem is LibraryCategory;
                group.SelectedIndexChanged += delegate { save.Enabled = group.SelectedItem is LibraryCategory; };
                group.MouseDoubleClick+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left && group.IndexFromPoint(e.Location)>=0)save.PerformClick();};
                if (WithDialog(()=>window.ShowDialog(this)) != DialogResult.OK) return;
                var destination = group.SelectedItem as LibraryCategory;
                if (destination == null) return;
                Change(copy => copy.SetCategory(items,destination.Id));
                if (SelectedGroup.Length != 0) {
                    var destinations = items.Select(Data.CategoryFor).Distinct().ToArray();
                    LoadGroups(destinations.Length == 1 ? destinations[0] : "");
                }
                delay.Apply();
            }
        }
        private void AddFiles() {
            using (var dialog = new OpenFileDialog { Title = "添加文件入口", Filter = "所有文件|*.*", Multiselect = true, InitialDirectory = app.Store.Desk })
                if (WithDialog(()=>dialog.ShowDialog(this)) == DialogResult.OK) AddLinks(dialog.FileNames);
        }
        private void AddFolder() {
            using (var dialog = new FolderBrowserDialog { Description = "选择要添加到分类页的文件夹", ShowNewFolderButton = false, SelectedPath = app.Store.Desk })
                if (WithDialog(()=>dialog.ShowDialog(this)) == DialogResult.OK) AddLinks(new[] { dialog.SelectedPath });
        }
        private async void AddLinks(IEnumerable<string> paths) {
            bool saved = false;
            Ui.Try(this,delegate {
                Change(copy => {
                    foreach (string p in paths.Select(Path.GetFullPath)) {
                        if (Store.Within(app.Store.Vault,p) || Store.Same(p,Store.DesktopLink)) throw new IOException("收纳目录和 Nice Desktop 的启动快捷方式不能添加。");
                        var existing=apps.Concat(files).FirstOrDefault(i=>Store.Same(i.Target,p) || i.VisibleLinks.Contains(p,StringComparer.OrdinalIgnoreCase));
                        if (existing!=null) copy.Choose(existing,true);
                        else if (!copy.AddedPaths.Contains(p,StringComparer.OrdinalIgnoreCase)) copy.AddedPaths.Add(p);
                    }
                }); saved = true;
            });
            if (saved) await Reload(false);
        }
        private async void RemoveFileLink() {
            var item = ActionItem(); if (item == null || !unlink.Enabled) return;
            bool saved = false;
            Ui.Try(this,delegate {
                Change(copy => {
                    copy.AddedPaths.RemoveAll(p => Store.Same(Library.PathKey(p),item.Key));
                    copy.Leave(item);
                }); saved = true;
            });
            if (saved) await Reload(false);
        }
    }
}
