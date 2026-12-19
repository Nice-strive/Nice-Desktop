using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskHarbor {
    internal static class Program {
        [STAThread] public static int Main(string[] args) {
            Windows.InitDpi();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var instance = new Mutex(false,Store.InstanceMutex)) {
                if (!Store.Acquire(instance,0)) {
                    if (!args.Contains("--quiet")) try { using(var evt = EventWaitHandle.OpenExisting(Store.ShowEvent)) evt.Set(); } catch (WaitHandleCannotBeOpenedException) { }
                    return 0;
                }
                try {
                    using(var setup = new Mutex(false,Store.InstallerMutex)) {
                        if (!Store.Acquire(setup,0)) return 1;
                        setup.ReleaseMutex();
                    }
                    var store = new Store();
                    var errors = store.ApplyAll(false);
                    using (var context = new Harbor(store, !args.Contains("--quiet"), errors)) Application.Run(context);
                    return 0;
                } catch(Exception e) {
                    MessageBox.Show(e.Message,Store.Product,MessageBoxButtons.OK,MessageBoxIcon.Error); return 1;
                } finally { instance.ReleaseMutex(); }
            }
        }
    }

    internal sealed class Harbor : ApplicationContext {
        public readonly Store Store;
        private ControlPanel panel;
        private Dock dock;
        private Catalog catalog;
        private readonly NotifyIcon tray;
        private readonly Popup trayMenu = Ui.Menu();
        private readonly ToolStripMenuItem trayToggle;
        private readonly Icon icon;
        private readonly Control dispatch;
        private readonly System.Windows.Forms.Timer settle = new System.Windows.Forms.Timer { Interval = 110 };
        private readonly System.Windows.Forms.Timer catalogDebounce = new System.Windows.Forms.Timer { Interval = 1800 };
        private CatalogWatch catalogWatch;
        private Windows.ForegroundWatch watch;
        private readonly EventWaitHandle show, stop;
        private readonly RegisteredWaitHandle showRegistration, stopRegistration;
        private bool closing;
        private bool menuChanged;
        private Task<int> catalogSync;

        public Harbor(Store store, bool settings, List<string> errors) {
            Store = store;
            dispatch = new Control(); var handle = dispatch.Handle;
            show = new EventWaitHandle(false,EventResetMode.AutoReset,Store.ShowEvent);
            stop = new EventWaitHandle(false,EventResetMode.AutoReset,Store.StopEvent);
            showRegistration = ThreadPool.RegisterWaitForSingleObject(show,delegate { Post(ShowSettings); },null,Timeout.Infinite,false);
            stopRegistration = ThreadPool.RegisterWaitForSingleObject(stop,delegate { Post(ExitThread); },null,Timeout.Infinite,false);

            icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? (Icon)SystemIcons.Application.Clone();
            trayMenu.Add("\uE713","打开控制面板",delegate { ShowSettings(); });
            trayToggle = trayMenu.Add("\uE769","一键停用美化",delegate { Ui.Try(panel,()=>Set("Enabled",!Store.Config.Enabled)); });
            trayMenu.Divide();
            trayMenu.Add("\uE7E8","退出程序（保留收纳）",delegate { ExitThread(); });
            tray = new NotifyIcon { Icon = icon, Text = Store.Product, ContextMenuStrip = trayMenu, Visible = true };
            tray.DoubleClick += delegate { ShowSettings(); };
            tray.BalloonTipClicked += delegate { ShowSettings(); };
            settle.Tick += delegate { settle.Stop(); UpdateVisibility(); };
            catalogDebounce.Tick += CatalogChanged;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplayChanged;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += PreferencesChanged;
            Refresh(true);
            if (settings || errors.Count > 0) Post(delegate { if (settings) ShowSettings(); if (errors.Count > 0) Warn(errors); });
            Post(SyncCatalogAndRefresh);
        }

        private void DisplayChanged(object sender, EventArgs e) { Post(() => Refresh(true)); }
        private void PreferencesChanged(object sender,Microsoft.Win32.UserPreferenceChangedEventArgs e) {
            if(e.Category==Microsoft.Win32.UserPreferenceCategory.Desktop)DisplayChanged(sender,e);
        }
        private void Post(Action action) { try { if (!closing && !dispatch.IsDisposed) dispatch.BeginInvoke(action); } catch (InvalidOperationException) { } }

        public void ShowSettings() {
            if (closing) return;
            if (catalog != null && !catalog.IsDisposed && catalog.IsLauncher) catalog.Dismiss();
            if (panel == null || panel.IsDisposed) {
                panel = new ControlPanel(this);
                panel.Disposed += delegate(object sender,EventArgs e) { if (panel==sender) panel=null; };
            }
            Windows.Present(panel);
            if (Store.Config.ShowGuide) panel.ShowGuide();
        }

        public void OpenCatalog() { PresentCatalog(Rectangle.Empty); }
        public void ToggleLauncher(Rectangle icon) { PresentCatalog(icon); }
        private void CreateCatalog(Rectangle icon) {
            catalog = new Catalog(this,icon);
            catalog.Disposed += delegate(object sender,EventArgs e) { if (catalog==sender) catalog=null; };
        }
        internal void PrepareLauncher(Rectangle icon) {
            if(closing || catalog!=null || !Store.Config.Enabled || !Store.Config.Catalog)return;
            try {
                CreateCatalog(icon);
                catalog.Prepare();
            } catch(Exception error) {
                if(catalog!=null)catalog.Dispose();
                System.Diagnostics.Debug.WriteLine(error);
            }
        }
        private void PresentCatalog(Rectangle icon) {
            if (closing || !Store.Config.Enabled || !Store.Config.Catalog) return;
            if (catalog != null && !catalog.IsDisposed) {
                if (catalog.HasDialog) return;
                if (catalog.IsLauncher && !icon.IsEmpty) {
                    catalog.Toggle(icon);
                    return;
                }
                if (!catalog.IsLauncher && icon.IsEmpty) { Windows.Present(catalog); return; }
                catalog.Close();
            }
            CreateCatalog(icon);
            Windows.Present(catalog);
        }

        public void Set(string key, bool value) {
            Settings c = Store.Config;
            if (key == "Startup") { try { Windows.AutoStart(value,Application.ExecutablePath); } finally { Refresh(false); } return; }
            var field = typeof(Settings).GetField(key);
            if (field == null || field.FieldType != typeof(bool)) throw new ArgumentException("无效的开关。");
            bool old = (bool)field.GetValue(c);
            if (old == value) return;
            bool wasAutomatic=c.AutoHideDesktop;
            if (key=="OnlySelected" && value) c.AutoHideDesktop=false;
            if (key=="AutoHideDesktop" && value && c.OnlySelected) throw new InvalidOperationException("请先关闭「只显示我挑选的项目」。");
            field.SetValue(c,value);
            try { Store.Save(); } catch { field.SetValue(c,old); c.AutoHideDesktop=wasAutomatic; Refresh(false); throw; }
            if (key=="ShowGuide") return;
            var errors = new List<string>();
            if (key == "Enabled" || key == "Collect") errors = Store.ApplyAll(!Store.IsCollected);
            else if (key == "Catalog") Store.ApplyCatalogShortcuts(!Store.IsCatalogCollected,errors);
            Refresh(key == "Enabled" || key == "Catalog" || key == "Collect" || key == "AnimateDock");
            if ((key == "Collect" || key == "OnlySelected") && catalog != null && !catalog.IsDisposed) catalog.RefreshContents();
            Warn(errors);
            if (key == "Enabled" || key == "Collect" || key == "Catalog" || key == "AutoHideDesktop") SyncCatalogAndRefresh();
        }

        private async void SyncCatalogAndRefresh() {
            int count = await SyncCatalogShortcuts(false);
            if (count > 0 && !closing && catalog != null && !catalog.IsDisposed) catalog.RefreshContents();
        }

        private async void CatalogChanged(object sender,EventArgs e) {
            catalogDebounce.Stop();
            bool scan = menuChanged; menuChanged = false;
            try {
                if (catalogSync != null) await catalogSync;
                if (closing || !Store.Config.Enabled || !Store.Config.Catalog) return;
                if (Store.IsCatalogCollected && Store.Config.AutoHideDesktop) await SyncCatalogShortcuts(scan);
                else if (scan) await Windows.GetAppsAsync(true,true);
                if (!closing && catalog != null && !catalog.IsDisposed) catalog.RefreshContents(scan);
            } catch (Exception error) { System.Diagnostics.Debug.WriteLine(error); }
        }

        private void ScheduleCatalogRefresh(bool scan) {
            Post(delegate {
                if (catalogWatch == null) return;
                menuChanged |= scan;
                catalogDebounce.Stop(); catalogDebounce.Start();
            });
        }

        private void RefreshCatalogWatch(bool enabled) {
            if (!enabled) {
                catalogDebounce.Stop();
                if (catalogWatch != null) catalogWatch.Dispose();
                catalogWatch = null;
            } else if (catalogWatch == null) {
                catalogWatch = new CatalogWatch();
                catalogWatch.Watch(Environment.GetFolderPath(Environment.SpecialFolder.Programs),true,()=>ScheduleCatalogRefresh(true));
                catalogWatch.Watch(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),true,()=>ScheduleCatalogRefresh(true));
                catalogWatch.Watch(Store.Desk,false,()=>ScheduleCatalogRefresh(false));
            }
        }

        internal Task<int> SyncCatalogShortcuts(bool refresh) {
            if (closing || !Store.IsCatalogCollected || !Store.Config.AutoHideDesktop) return Task.FromResult(0);
            if (catalogSync == null || catalogSync.IsCompleted) catalogSync = CollectCatalogShortcuts(refresh);
            return catalogSync;
        }

        private async Task<int> CollectCatalogShortcuts(bool refresh) {
            try {
                if (refresh) await Windows.GetAppsAsync(true,true);
                if (closing || !Store.IsCatalogCollected || !Store.Config.AutoHideDesktop) return 0;
                var shortcuts = Store.Config.AutoHideDesktop ? await Library.ReadDesktopShortcutsAsync(Store.Desk,Store.CatalogAutoExclusions()) : new List<AppItem>();
                var desktopItems = await Library.ReadDesktopItemsToHideAsync(Store.Desk,Store.Vault);
                if (closing || !Store.IsCatalogCollected || !Store.Config.AutoHideDesktop) return 0;
                var excluded = new HashSet<string>(Store.CatalogAutoExclusions(),StringComparer.OrdinalIgnoreCase);
                var errors = new List<string>();
                int count = 0;
                foreach (var shortcut in shortcuts) {
                    var path = shortcut.Target;
                    if (!Store.Config.AutoHideDesktop || !File.Exists(path) || !excluded.Add(path)) continue;
                    try { Store.AddCatalogShortcut(path); count++; }
                    catch (Exception e) { errors.Add(Path.GetFileName(path) + "：" + e.Message); }
                }
                foreach (var path in desktopItems) {
                    var existing = Store.Config.CatalogShortcuts.FirstOrDefault(i => i.HideInPlace && Store.Same(i.Home,path));
                    if (existing != null) {
                        try { Store.Stash(existing); count++; }
                        catch (Exception e) { errors.Add(existing.Name + "：" + e.Message); }
                        continue;
                    }
                    if (!Store.Config.AutoHideDesktop || !Store.Exists(path) || !excluded.Add(path)) continue;
                    try { Store.AddCatalogHiddenItem(path); count++; }
                    catch (Exception e) { errors.Add(Path.GetFileName(path) + "：" + e.Message); }
                }
                Warn(errors);
                return count;
            } catch (Exception e) {
                if (!closing) Warn(new List<string> { "无法自动收纳应用快捷方式：" + e.Message });
                return 0;
            }
        }

        public void RetryRestore() {
            if (Store.IsCatalogCollected) return;
            var errors = new List<string>();
            if (!Store.IsCollected) errors = Store.ApplyAll(true);
            else Store.ApplyCatalogShortcuts(true,errors);
            Refresh(true);
            if (catalog != null && !catalog.IsDisposed) catalog.RefreshContents();
            Warn(errors);
        }

        internal void DesktopUpdated() { if (panel != null && !panel.IsDisposed) panel.UpdateView(); }
        internal void DesktopItemDeleted() { Refresh(true); }

        internal void SetGlass(bool enabled,int strength,bool save) {
            var c = Store.Config;
            bool previous = c.Glass; int old = c.GlassStrength;
            if (save) {
                c.Glass = enabled; c.GlassStrength = strength;
                try { Store.Save(); } catch { c.Glass = previous; c.GlassStrength = old; ApplyGlass(previous,old); DesktopUpdated(); throw; }
            }
            ApplyGlass(enabled,strength);
        }
        private void ApplyGlass(bool enabled,int strength) {
            int value = enabled && Store.Config.Enabled && !SystemInformation.HighContrast ? strength : 0;
            if (dock != null) dock.ApplyGlass(value);
            if (Ui.GlassStrength == value) return;
            Ui.GlassStrength = value;
            if (panel != null && !panel.IsDisposed) panel.ApplyGlass(value);
            if (catalog != null && !catalog.IsDisposed) catalog.ApplyGlass(value);
        }

        internal void SetHoverZoom(int zoom) {
            var c = Store.Config; int previous = c.HoverZoom;
            if (zoom == previous) return;
            c.HoverZoom = Math.Max(0,Math.Min(Settings.MaxZoom,zoom));
            try { Store.Save(); } catch { c.HoverZoom = previous; DesktopUpdated(); throw; }
            if (dock != null) dock.RenderLayer();
        }

        public void SetDockLayout(int x, int y, int scale,bool vertical,bool align) {
            var c = Store.Config; bool previous=c.VerticalDock, oldAlign=c.AlignTaskbar; c.VerticalDock=vertical;
            int oldX=c.OffsetX,oldY=c.OffsetY,oldScale=c.DockScale;
            if (previous==vertical && oldX == x && oldY == y && oldScale == scale && align==oldAlign) return;
            c.OffsetX=x;c.OffsetY=y;c.DockScale=scale;c.AlignTaskbar=align;
            try { Store.Save(); } catch { c.OffsetX=oldX;c.OffsetY=oldY;c.DockScale=oldScale;c.VerticalDock=previous;c.AlignTaskbar=oldAlign;throw; }
            bool rebuild=previous!=vertical || oldScale!=scale || align!=oldAlign;
            Refresh(rebuild);
            if (dock != null && !rebuild) dock.Reposition();
        }

        public void SetHiddenApps(List<HideApp> rules) {
            var c = Store.Config; var old = c.HiddenApps;
            c.HiddenApps = rules;
            try { Store.Save(); } catch { c.HiddenApps = old; throw; }
            Refresh(false);
        }

        public void SetLibrary(CatalogSettings settings,IEnumerable<LibraryItem> keepVisible=null) {
            var old = Store.Config.Library;
            var exceptions = Store.Config.CatalogDesktopExceptions;
            if (keepVisible!=null) {
                var paths=keepVisible.SelectMany(i=>i.VisibleLinks.Concat(new[]{i.DesktopFile})).Where(p=>p!=null);
                Store.Config.CatalogDesktopExceptions=exceptions.Union(paths,StringComparer.OrdinalIgnoreCase).ToList();
            }
            Store.Config.Library = settings;
            try { Store.Save(); } catch { Store.Config.Library = old; Store.Config.CatalogDesktopExceptions=exceptions; throw; }
        }

        public bool AddPaths(IEnumerable<string> paths) {
            var errors = new List<string>();
            foreach(var path in paths) {
                try { var e = Store.AddPath(path,null); Store.Apply(e); }
                catch (Exception ex) { errors.Add(Path.GetFileName(path) + "：" + ex.Message); }
            }
            RefreshPins(); Warn(errors); return errors.Count == 0;
        }

        public bool PinItems(IEnumerable<LibraryItem> items) {
            var errors=new List<string>();
            foreach(var item in items) {
                try {Store.PinItem(item);}
                catch(Exception ex){errors.Add(item.Name+"："+ex.Message);}
            }
            RefreshPins();Warn(errors);return errors.Count==0;
        }

        private void RefreshPins() {
            Refresh(true);
            if(catalog!=null && !catalog.IsDisposed)catalog.RefreshContents();
        }

        public void Edit(Entry e,string name,string group) {
            string old = e.Name, oldGroup = e.Group;
            e.Name = name; e.Group = group;
            try { Store.Save(); } catch { e.Name = old; e.Group = oldGroup; throw; }
            Refresh(true);
        }

        public void Reorder(Entry e,int step) {
            var entries = Store.Config.Entries;
            int old = entries.IndexOf(e), next = old+step;
            if (next < 0 || next >= entries.Count) return;
            entries.RemoveAt(old); entries.Insert(next,e);
            try { Store.Save(); } catch { entries.RemoveAt(next); entries.Insert(old,e); throw; }
            Refresh(true);
        }
        public void Remove(Entry e) { try { Store.Remove(e); } finally { RefreshPins(); } }

        private void Refresh(bool rebuild) {
            var c = Store.Config;
            Motion.Enabled = c.AnimateDock;
            trayToggle.Text = c.Enabled ? "一键停用美化" : "重新启用美化";
            RefreshCatalogWatch(c.Enabled && c.Catalog);
            if ((!c.Enabled || !c.Catalog) && catalog != null && !catalog.IsDisposed) catalog.Close();
            bool useDock = c.Enabled && c.Dock && (c.Catalog || c.Entries.Count > 0);
            if (useDock && dock == null) { dock = new Dock(this); rebuild = true; }
            if (useDock && rebuild) dock.Build();
            if (!useDock && dock != null) { dock.Dispose(); dock = null; }
            ApplyGlass(c.Glass,c.GlassStrength);
            if (useDock && (c.HideForMaximized || dock.OnTaskbar || c.HideForSelected && c.HiddenApps.Count > 0)) {
                if (watch == null) watch = new Windows.ForegroundWatch(ForegroundChanged,LayoutChanged);
            } else if (watch != null) { watch.Dispose(); watch = null; settle.Stop(); }
            UpdateVisibility();
            if (panel != null && !panel.IsDisposed) panel.UpdateView();
        }

        private void LayoutChanged(IntPtr window,bool restoring) {
            if(closing || dock==null || !Store.Config.HideForMaximized)return;
            // Hide on the triggering event. Only the all-window recheck waits for the transition.
            if(dock.Visible && Windows.ExpandingOnPrimary(window,restoring))dock.HideForWindow();
            if(!settle.Enabled)settle.Start();
        }
        private void ForegroundChanged() {
            if (dock == null || closing) return;
            settle.Stop();
            bool? hide = ShouldHideDock();
            if (hide == true) { if (dock.Visible) dock.HideForWindow(); }
            else if (dock.OnTaskbar || !dock.Visible || hide == null) settle.Start();
        }

        private bool? ShouldHideDock() {
            var c = Store.Config;
            if(c.HideForMaximized && Windows.HasMaximizedWindow(Screen.PrimaryScreen))return true;
            return c.HideForSelected && c.HiddenApps.Count > 0 ? Windows.ForegroundMatches(c.HiddenApps) : false;
        }
        private void UpdateVisibility() {
            if (dock == null || closing) return;
            bool? hide = ShouldHideDock();
            if (hide == null) return;
            bool showDock = hide == false;
            if (showDock && !dock.Visible) dock.ShowAtDesktopLayer();
            else if (!showDock && dock.Visible) dock.HideForWindow();
            else if(showDock)dock.UpdateLayer();
        }

        private void Warn(List<string> errors) {
            if (errors.Count == 0) return;
            string text = String.Join("\n",errors.Take(8)); if (errors.Count > 8) text += "\n另有 " + (errors.Count-8) + " 项需要检查。";
            if (panel != null && panel.Visible || errors.Count < 4) MessageBox.Show(panel,text,Store.Product,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            else { tray.BalloonTipTitle = "部分收纳项目需要检查"; tray.BalloonTipText = text; tray.ShowBalloonTip(6500); }
        }

        public void Uninstall() {
            string setup = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath),Store.SetupName);
            if (!File.Exists(setup)) throw new IOException("找不到卸载程序：「" + setup + "」。可重新运行原安装包修复。");
            Windows.Run(setup,"--uninstall");
        }

        protected override void ExitThreadCore() {
            if (closing) return;
            closing = true;
            base.ExitThreadCore();
        }

        protected override void Dispose(bool disposing) {
            if (disposing) {
                closing = true;
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplayChanged;
                Microsoft.Win32.SystemEvents.UserPreferenceChanged -= PreferencesChanged;
                settle.Stop(); settle.Dispose(); if (watch != null) watch.Dispose();
                RefreshCatalogWatch(false); catalogDebounce.Dispose();
                showRegistration.Unregister(null); stopRegistration.Unregister(null); show.Dispose(); stop.Dispose();
                tray.Visible = false; tray.Dispose(); trayMenu.Dispose(); icon.Dispose();
                if (dock != null) dock.Dispose(); if (panel != null) panel.Dispose(); if (catalog != null) catalog.Dispose();
                dispatch.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
