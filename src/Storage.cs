using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace DeskHarbor {
    [DataContract]
    internal sealed class Entry {
        [DataMember] public string Id, Name, Group, Target, Home, Held, PendingHome;
        [DataMember] public bool Folder, ShellApp;
        [DataMember(EmitDefaultValue = false)] public bool HideInPlace;
        [DataMember(EmitDefaultValue = false)] public bool KeepVisible;
        [DataMember(EmitDefaultValue = false)] public bool FromCatalog;
        [DataMember] public int MoveState; // 0 desktop, 1 move to vault started, 2 vault
    }

    [DataContract]
    internal sealed class HideApp {
        [DataMember] public string Name, Executable, AppId;
        public override string ToString() { return Name ?? Executable ?? AppId ?? ""; }
    }

    [DataContract]
    internal sealed class Settings {
        [DataMember] public int Version = 1;
        [DataMember] public bool Enabled = true, Dock = true, Collect = true, Catalog = true, HideForSelected = true;
        [DataMember] public bool HideForMaximized = true;
        [DataMember] public int DockX, DockY;
        [DataMember] private bool? alignTaskbar;
        // Only an explicit opt-in may place the Dock over the Windows taskbar.
        public bool AlignTaskbar { get { return alignTaskbar ?? false; } set { alignTaskbar=value; } }
        [DataMember] public bool VerticalDock;
        [DataMember] public int VerticalX, VerticalY;
        public int OffsetX { get { return VerticalDock ? VerticalX : DockX; } set { if(VerticalDock)VerticalX=value;else DockX=value; } }
        public int OffsetY { get { return VerticalDock ? VerticalY : DockY; } set { if(VerticalDock)VerticalY=value;else DockY=value; } }
        public const int MinScale = 70, MaxScale = 160;
        [DataMember] public int DockScale = 100;
        [DataMember] public bool AnimateDock = true;
        [DataMember] public bool DragPins = true, ShowRunning = true, QuickControls = true;
        [DataMember] public bool HideTaskbar=false;
        [DataMember] public bool HideClock;
        [DataMember] private int statusLayoutVersion=1;
        [DataMember] public Dictionary<string,int> Actions=new Dictionary<string,int>();
        internal int Placement(SystemAction action){int place;return Actions.TryGetValue(action.Id,out place) && place>=0 && place<=2?(action.Id=="input" && place==2?1:place):action.StatusEntry?2:1;}
        internal SystemAction[] DockActions {get{return SystemAction.All.Where(a=>!a.StatusEntry && Placement(a)==2).ToArray();}}
        internal SystemAction[] StatusActions {get{return SystemAction.All.Where(a=>a.StatusEntry && Placement(a)==2).OrderBy(a=>a.StatusOrder).ToArray();}}
        internal bool HasDockActions {get{return DockActions.Length!=0 || StatusActions.Length!=0;}}
        public const int DefaultZoom = 35, MaxZoom = 50;
        [DataMember] public int HoverZoom = DefaultZoom;
        // Only a saved opt-in may enable automatic hiding, including after an upgrade.
        [DataMember] public bool AutoHideDesktop = false;
        // Defaults for a new profile only. Existing profiles deserialize these as false.
        [DataMember] public bool OnlySelected = true, ShowGuide = true;
        [DataMember] public bool Glass = true;
        [DataMember] public int GlassStrength = 60;
        [DataMember] public List<Entry> Entries = new List<Entry>();
        [DataMember] public List<Entry> CatalogShortcuts = new List<Entry>();
        [DataMember] public List<string> CatalogDesktopExceptions = new List<string>();
        [DataMember] public Dictionary<string,int> SystemIconDefaults = new Dictionary<string,int>();
        [DataMember] public List<HideApp> HiddenApps = new List<HideApp>();
        [DataMember] public CatalogSettings Library = new CatalogSettings();

        [OnDeserializing] private void ReadDefaults(StreamingContext context) { DragPins = ShowRunning = QuickControls = true; HideForMaximized = HideForSelected = AnimateDock = Glass = true; DockScale = 100; GlassStrength = 60; HoverZoom = DefaultZoom; }
        [OnDeserialized] private void EnsureLists(StreamingContext context) {
            DockScale = Math.Max(MinScale,Math.Min(MaxScale,DockScale));
            HoverZoom = Math.Max(0,Math.Min(MaxZoom,HoverZoom));
            GlassStrength = Math.Max(0,Math.Min(100,GlassStrength));
            if (HiddenApps == null) HiddenApps = new List<HideApp>();
            if (Actions == null) Actions=new Dictionary<string,int>();
            if(statusLayoutVersion==0){
                foreach(var action in SystemAction.All.Where(a=>a.StatusEntry))if(Placement(action)==1)Actions.Remove(action.Id);
                statusLayoutVersion=1;
            }
            if (Library == null) Library = new CatalogSettings();
            if (CatalogShortcuts == null) CatalogShortcuts = new List<Entry>();
            if (CatalogDesktopExceptions == null) CatalogDesktopExceptions = new List<string>();
            if (SystemIconDefaults==null) SystemIconDefaults=new Dictionary<string,int>();
        }
    }

    internal sealed class Store {
        public const string Product = "Nice Desktop";
        // Keep existing data, vault and single-instance identifiers stable across the rename.
        public static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskHarbor.Data");
        public static readonly string Desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        public static readonly string DesktopLink = Path.Combine(Desktop, Product + ".lnk");
        public const string ExeName = Product + ".exe";
        public const string SetupName = Product + "-Setup.exe";
        public const string RegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DeskHarbor.Personal";
        public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string RunName = "DeskHarbor.Personal";
        public const string InstallerMutex = @"Local\DeskHarbor.Personal.Setup";
        public const string InstanceMutex = @"Local\DeskHarbor.Personal.App";
        public const string ShowEvent = @"Local\DeskHarbor.Personal.Show";
        public const string StopEvent = @"Local\DeskHarbor.Personal.Stop";
        public static readonly DataContractSerializer Serializer = new DataContractSerializer(typeof(Settings));
        public readonly string Root, Desk, Vault;
        private readonly string file;
        public Settings Config;

        public Store(string root, string desktop) {
            Root = Path.GetFullPath(root);
            Desk = Path.GetFullPath(desktop);
            Vault = VaultFor(Desk);
            file = Path.Combine(Root, "settings.xml");
            Config = Read();
        }

        public Store() : this(Data, Desktop) { }

        private string Marker { get { return Path.Combine(Root, "initialized"); } }

        private Settings Read() {
            if (!File.Exists(file)) {
                if (File.Exists(Marker) || File.Exists(file + ".bak") || Directory.Exists(Vault))
                    throw new IOException("收纳记录缺失。为保护文件，程序已停止。请先检查本地数据目录和收纳目录。");
                return new Settings();
            }
            try {
                using (var f = File.OpenRead(file)) {
                    var settings = (Settings) Serializer.ReadObject(f);
                    if (settings.Version != 1 || settings.Entries == null || settings.Entries.Concat(settings.CatalogShortcuts).Any(e => e == null || String.IsNullOrEmpty(e.Id)))
                        throw new InvalidDataException("无效的设置格式。");
                    return settings;
                }
            } catch (Exception e) { throw new IOException("本地收纳记录无法读取，已停止以保护文件。数据目录：" + Root, e); }
        }

        public void Save() {
            Directory.CreateDirectory(Root);
            string tmp = file + ".tmp";
            try {
                using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough)) {
                    Serializer.WriteObject(f, Config);
                    f.Flush(true);
                }
                if (File.Exists(file)) File.Replace(tmp, file, file + ".bak", true);
                else File.Move(tmp, file);
            } finally {
                if (File.Exists(tmp)) try { File.Delete(tmp); } catch { }
            }
            // The backup also detects a missing primary after the first update.
            if (!File.Exists(Marker)) File.WriteAllText(Marker, "DeskHarbor v1");
        }

        public static string VaultFor(string desktop) {
            string normalized = Path.GetFullPath(desktop).TrimEnd(Path.DirectorySeparatorChar);
            string id;
            using (var sha = SHA256.Create()) {
                id = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(normalized.ToUpperInvariant())), 0, 6).Replace("-", "");
            }
            return Path.Combine(normalized, ".DeskHarbor-" + id);
        }

        public bool IsCollected { get { return Config.Enabled && Config.Collect; } }
        public bool IsCatalogCollected { get { return IsCollected && Config.Catalog; } }
        private IEnumerable<Entry> AllEntries { get { return Config.Entries.Concat(Config.CatalogShortcuts); } }

        public string[] CatalogAutoExclusions() {
            return AllEntries.Where(e => !e.ShellApp).Select(e => e.Home ?? e.Target).Concat(Config.CatalogDesktopExceptions).ToArray();
        }

        public Entry AddPath(string path, string group,string displayName=null) {
            path = Path.GetFullPath(path);
            if (!Same(path, Path.GetPathRoot(path))) path = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var collected=Config.CatalogShortcuts.FirstOrDefault(x=>Same(x.Home,path) && Same(LaunchPath(x),path));
            if(collected!=null)return PinCollected(collected);
            if (!Exists(path)) throw new IOException("找不到这个项目：" + path);
            if (Within(Vault, path)) throw new IOException("不能手动添加收纳目录里的项目。");
            bool folder = Directory.Exists(path);
            if (!folder && !Windows.LaunchExtension(path))
                throw new IOException("请选择文件夹、应用程序或应用快捷方式。");
            if (AllEntries.Any(x => !x.ShellApp && Same(x.Home ?? x.Target,path)))
                throw new IOException("这项已添加到 Dock 或应用列表。");
            var e = new Entry {
                Id = Guid.NewGuid().ToString("N"), Target = path, Folder = folder,
                Name = displayName ?? (folder ? (Path.GetFileName(path).Length == 0 ? path : Path.GetFileName(path)) : Path.GetFileNameWithoutExtension(path)), Group = group ?? (folder ? "文件夹" : "应用")
            };
            if (Same(Path.GetDirectoryName(path), Desk)) {
                CheckType(path, folder);
                e.Home = path;
                e.HideInPlace = !folder && Same(Path.GetExtension(path),".exe");
                e.KeepVisible = e.HideInPlace || !Config.AutoHideDesktop || Config.CatalogDesktopExceptions.Contains(path,StringComparer.OrdinalIgnoreCase);
                if (!e.HideInPlace) e.Held = Path.Combine(Vault, e.Id, Path.GetFileName(path));
            }
            CommitAdd(e);
            return e;
        }

        public Entry AddShell(string id, string name, string group) {
            if (Config.Entries.Any(x => x.ShellApp && String.Equals(x.Target, id, StringComparison.OrdinalIgnoreCase)))
                throw new IOException("这项已经在 Dock 中。");
            var e = new Entry { Id = Guid.NewGuid().ToString("N"), Name = name, Target = id, Group = group ?? "应用", ShellApp = true };
            CommitAdd(e);
            return e;
        }

        // Move the recovery record, never the file. Only one owner may restore a shortcut.
        internal Entry PinCollected(Entry entry) {
            int index=Config.CatalogShortcuts.IndexOf(entry);
            if(index<0)throw new IOException("收纳记录已更新，请刷新后重试。");
            string path=LaunchPath(entry);
            if(!Exists(path) || !entry.Folder && !Windows.LaunchExtension(path))throw new IOException("找不到可启动的应用或快捷方式："+entry.Name);
            if(Config.Entries.Any(e=>e.Id==entry.Id || Same(e.Home,entry.Home)))throw new IOException("这项已经在 Dock 中。");
            Config.CatalogShortcuts.RemoveAt(index);
            entry.FromCatalog=true;
            try {CommitAdd(entry);}catch{entry.FromCatalog=false;Config.CatalogShortcuts.Insert(index,entry);throw;}
            return entry;
        }

        private void CommitAdd(Entry e) {
            Config.Entries.Add(e);
            try { Save(); } catch { Config.Entries.Remove(e); throw; }
        }

        public Entry AddCatalogShortcut(string path) {
            path = Path.GetFullPath(path);
            if (!Same(Path.GetDirectoryName(path),Desk) || !File.Exists(path) ||
                !new[] { ".lnk", ".url" }.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase))
                throw new IOException("只能收纳当前桌面的应用或游戏快捷方式。");
            if (AllEntries.Any(x => !x.ShellApp && Same(x.Home ?? x.Target,path)))
                throw new IOException("这项已添加到 Dock 或应用列表。");
            CheckType(path,false);
            string id = Guid.NewGuid().ToString("N");
            var entry = new Entry { Id = id, Name = Path.GetFileNameWithoutExtension(path), Target = path, Home = path,
                Held = Path.Combine(Vault,id,Path.GetFileName(path)) };
            return CommitCatalogEntry(entry);
        }

        public Entry AddCatalogHiddenItem(string path) {
            path = Path.GetFullPath(path);
            if (!Same(Path.GetDirectoryName(path),Desk) || Within(Vault,path) || Same(path,DesktopLink) ||
                AllEntries.Any(e => !e.ShellApp && Same(e.Home ?? e.Target,path)))
                throw new IOException("只能隐藏尚未收纳的桌面项目。");
            var attributes = File.GetAttributes(path);
            bool folder = (attributes & FileAttributes.Directory) != 0;
            if ((attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) != 0)
                throw new IOException("该项目不能隐藏。");
            string id = Guid.NewGuid().ToString("N");
            return CommitCatalogEntry(new Entry { Id = id, Name = !folder && Same(Path.GetExtension(path),".lnk") ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(path),
                Target = path, Home = path, Folder = folder, HideInPlace = true });
        }

        private Entry CommitCatalogEntry(Entry entry) {
            var previousExceptions = Config.CatalogDesktopExceptions.ToList();
            Config.CatalogDesktopExceptions.RemoveAll(p => Same(p,entry.Home));
            Config.CatalogShortcuts.Add(entry);
            try { Save(); } catch { Config.CatalogShortcuts.Remove(entry); Config.CatalogDesktopExceptions = previousExceptions; throw; }
            if (IsCatalogCollected) Stash(entry);
            return entry;
        }

        public void RemoveCatalogShortcut(Entry entry) {
            var list = Config.CatalogShortcuts;
            int index = list.IndexOf(entry);
            if (index < 0) return;
            Restore(entry);
            list.RemoveAt(index);
            var previousExceptions = Config.CatalogDesktopExceptions.ToList();
            if (!previousExceptions.Contains(entry.Home,StringComparer.OrdinalIgnoreCase)) Config.CatalogDesktopExceptions.Add(entry.Home);
            try { Save(); } catch { list.Insert(index,entry); Config.CatalogDesktopExceptions = previousExceptions; throw; }
        }

        public void Apply(Entry e) { if (e.Home != null) { if (IsCollected && !e.KeepVisible && (!e.FromCatalog || Config.Catalog)) Stash(e); else Restore(e); } }

        public void SetPinHidden(Entry pin,bool hide) {
            if (!Config.Entries.Contains(pin) || pin.Home == null) throw new IOException("这个 Dock 项目没有桌面入口。");
            bool previous = pin.KeepVisible;
            pin.KeepVisible = !hide;
            try { Save(); } catch { pin.KeepVisible = previous; throw; }
            Apply(pin);
        }

        public List<string> ApplyAll(bool restore) {
            var errors = new List<string>();
            foreach (var e in Config.Entries.Where(x => x.Home != null && !x.FromCatalog)) {
                try { if (restore) Restore(e); else Apply(e); }
                catch (Exception ex) { errors.Add(e.Name + "：" + ex.Message); }
            }
            ApplyCatalogShortcuts(restore,errors);
            return errors;
        }

        public void ApplyCatalogShortcuts(bool restore,List<string> errors) {
            SystemIconsCatalog.Apply(Config,restore || !IsCatalogCollected,errors);
            foreach (var e in Config.CatalogShortcuts.Concat(Config.Entries.Where(p=>p.FromCatalog))) {
                try { if (restore || !IsCatalogCollected || e.KeepVisible) Restore(e); else Stash(e); }
                catch (Exception ex) { errors.Add(e.Name + "：" + ex.Message); }
            }
        }

        public void Remove(Entry e) {
            if(e.FromCatalog && !e.KeepVisible) {
                int pos=Config.Entries.IndexOf(e);
                Config.Entries.RemoveAt(pos);e.FromCatalog=false;Config.CatalogShortcuts.Add(e);
                try{Save();}catch{Config.CatalogShortcuts.Remove(e);e.FromCatalog=true;Config.Entries.Insert(pos,e);throw;}
                return;
            }
            if (e.Home != null) Restore(e);
            int index = Config.Entries.IndexOf(e);
            Config.Entries.RemoveAt(index);
            try { Save(); } catch { Config.Entries.Insert(index, e); throw; }
        }

        internal Entry PinItem(LibraryItem item) {
            item.MatchPin(Config.Entries);
            if(item.Pin!=null)throw new IOException("这项已经在 Dock 中。");
            if(!item.CanPin)throw new IOException(item.OpenProblem??"请选择应用、快捷方式或文件夹。");
            var collected=item.DesktopShortcuts.FirstOrDefault();
            if(collected!=null)return PinCollected(collected);
            if(item.Shell)return AddShell(item.Target,item.Name,null);
            var entry=AddPath(item.Target,null,item.App==null?null:item.Name);
            Apply(entry);
            return entry;
        }

        public static string LaunchPath(Entry e) {
            if (e.HideInPlace) return e.Home;
            if (e.Held != null && Exists(e.Held)) return e.Held;
            if (e.PendingHome != null && Exists(e.PendingHome)) return e.PendingHome;
            if (e.MoveState == 2) return e.Held;
            return e.Home ?? e.Target;
        }

        public void Stash(Entry e) {
            if (e.HideInPlace) { SetDesktopItemHidden(e,true); return; }
            Validate(e);
            if (e.PendingHome != null) Restore(e);
            if (Exists(e.Held)) { CheckSlot(Path.GetDirectoryName(e.Held)); CheckType(e.Held, e.Folder); SetMoveState(e, 2); return; }
            if (e.MoveState == 2) throw new IOException("收纳目录找不到原项目，恢复记录已保留。");
            if (!Exists(e.Home)) throw new IOException("桌面和收纳目录都找不到该项目。");
            CheckType(e.Home, e.Folder);
            string slot = Path.GetDirectoryName(e.Held);
            string vault = Path.GetDirectoryName(slot);
            if (!Directory.Exists(vault)) Directory.CreateDirectory(vault);
            if (!SafeVault(vault)) throw new IOException("收纳目录不是普通目录。");
            if ((File.GetAttributes(vault) & FileAttributes.Hidden) == 0) File.SetAttributes(vault, File.GetAttributes(vault) | FileAttributes.Hidden);
            Directory.CreateDirectory(slot);
            CheckSlot(slot);
            SetMoveState(e, 1);
            Move(e.Home, e.Held, e.Folder);
            SetMoveState(e, 2);
        }

        public void Restore(Entry e) {
            if (e.HideInPlace) { SetDesktopItemHidden(e,false); return; }
            Validate(e);
            string slot = Path.GetDirectoryName(e.Held);
            if (Directory.Exists(slot)) CheckSlot(slot);
            if (Exists(e.Held)) {
                CheckType(e.Held, e.Folder);
                if (!Directory.Exists(Path.GetDirectoryName(e.Home))) throw new IOException("原桌面位置无法访问：" + Path.GetDirectoryName(e.Home));
                if (e.PendingHome == null || Exists(e.PendingHome)) {
                    string old = e.PendingHome;
                    e.PendingHome = Available(e.Home, e.Folder);
                    try { Save(); } catch { e.PendingHome = old; throw; }
                }
                Move(e.Held, e.PendingHome, e.Folder);
            }
            else if (e.MoveState == 2 && e.PendingHome == null) throw new IOException("收纳目录找不到原项目，恢复记录已保留。");
            string restored = e.PendingHome ?? e.Home;
            if (!Exists(restored)) throw new IOException("无法找到收纳项目，恢复记录已保留。原位置：" + e.Home);
            CheckType(restored, e.Folder);
            if (e.PendingHome != null) {
                string oldHome = e.Home, oldTarget = e.Target; int oldState = e.MoveState;
                e.Home = restored;
                e.Target = restored;
                e.PendingHome = null;
                e.MoveState = 0;
                try { Save(); } catch { e.Home = oldHome; e.Target = oldTarget; e.PendingHome = restored; e.MoveState = oldState; throw; }
            } else SetMoveState(e, 0);
            TryRemoveEmpty(slot);
            TryRemoveEmpty(Path.GetDirectoryName(slot));
        }

        private void SetMoveState(Entry e, int value) {
            if (e.MoveState == value) return;
            int old = e.MoveState;
            e.MoveState = value;
            try { Save(); } catch { e.MoveState = old; throw; }
        }

        private void SetDesktopItemHidden(Entry e,bool hide) {
            if (String.IsNullOrEmpty(e.Home) || Within(Vault,e.Home) || !Same(Path.GetDirectoryName(e.Home),Desk) ||
                !Same(e.Home,e.Target) || Same(e.Home,DesktopLink))
                throw new IOException("桌面项目的恢复位置无效。");
            // A missing in-place item has no copy in the vault to restore.
            if (!Exists(e.Home)) { if (!hide) SetMoveState(e,0); return; }
            CheckType(e.Home,e.Folder);
            if (!hide && e.MoveState == 0) return;
            var attributes = File.GetAttributes(e.Home);
            if (hide) {
                if ((attributes & FileAttributes.Hidden) == 0) {
                    SetMoveState(e,1);
                    File.SetAttributes(e.Home,attributes | FileAttributes.Hidden);
                }
                else if (e.MoveState == 0) return;
                SetMoveState(e,2);
            } else {
                if ((attributes & FileAttributes.Hidden) != 0) File.SetAttributes(e.Home,attributes & ~FileAttributes.Hidden);
                SetMoveState(e,0);
            }
        }

        public void VerifyVaultsEmpty() {
            var vaults = AllEntries.Where(x => x.Home != null && !x.HideInPlace).Select(x => Path.GetDirectoryName(Path.GetDirectoryName(x.Held)))
                .Concat(new[] { Vault }).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (string vault in vaults) {
                if (!Directory.Exists(vault)) continue;
                if (!SafeVault(vault)) throw new IOException("无法核对收纳目录：" + vault);
                foreach (var slot in Directory.GetFileSystemEntries(vault)) {
                    Guid slotId;
                    if (!Guid.TryParseExact(Path.GetFileName(slot), "N", out slotId) || !SafeVault(slot))
                        throw new IOException("收纳目录有无法识别的内容，已保留：" + slot);
                    if (Directory.EnumerateFileSystemEntries(slot).Any()) throw new IOException("收纳目录仍有未恢复的文件，已停止卸载：" + slot);
                    Directory.Delete(slot, false);
                }
                Directory.Delete(vault, false);
            }
        }

        private static void Validate(Entry e) {
            Guid id;
            if (!Guid.TryParseExact(e.Id, "N", out id) || String.IsNullOrEmpty(e.Home) || String.IsNullOrEmpty(e.Held))
                throw new IOException("项目的恢复记录无效。");
            string desk = Path.GetDirectoryName(e.Home);
            string vault = VaultFor(desk);
            if (!Same(Path.GetDirectoryName(e.Held), Path.Combine(vault, e.Id)) || Same(e.Home, vault) ||
                (e.PendingHome != null && (!Same(Path.GetDirectoryName(e.PendingHome), desk) || Same(e.PendingHome, vault))))
                throw new IOException("项目的恢复路径无效。");
            if (Directory.Exists(vault) && !SafeVault(vault)) throw new IOException("收纳目录不是普通目录。");
        }

        internal static string Available(string home, bool folder) {
            if (!Exists(home)) return home;
            string name = folder ? Path.GetFileName(home) : Path.GetFileNameWithoutExtension(home);
            string ext = folder ? "" : Path.GetExtension(home);
            for (int i = 1; i <= 10000; i++) {
                string candidate = Path.Combine(Path.GetDirectoryName(home), name + "（恢复" + (i == 1 ? "" : " " + i) + "）" + ext);
                if (!Exists(candidate)) return candidate;
            }
            throw new IOException("找不到可用的桌面文件名。");
        }

        private static void CheckType(string path, bool folder) {
            var a = File.GetAttributes(path);
            if (((a & FileAttributes.Directory) != 0) != folder || (a & FileAttributes.ReparsePoint) != 0)
                throw new IOException("项目类型已变更，或它是系统链接。文件保持原样：" + path);
        }
        private static void Move(string from, string to, bool folder) { if (folder) Directory.Move(from, to); else File.Move(from, to); }
        private static bool SafeVault(string path) {
            return Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;
        }
        private static void CheckSlot(string slot) { if (!SafeVault(slot)) throw new IOException("项目的收纳目录不是普通目录。"); }
        private static void TryRemoveEmpty(string path) { try { if (SafeVault(path)) Directory.Delete(path, false); } catch { } }
        public static bool Exists(string path) { return File.Exists(path) || Directory.Exists(path); }
        public static bool Same(string a, string b) { return String.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        public static bool Within(string root, string path) { return Same(root, path) || path.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); }
        public static bool Acquire(Mutex mutex, int timeout) { try { return mutex.WaitOne(timeout); } catch (AbandonedMutexException) { return true; } }
    }
}
