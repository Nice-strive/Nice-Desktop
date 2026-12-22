using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading.Tasks;

namespace DeskHarbor {
    [DataContract]
    internal sealed class LibraryCategory {
        [DataMember] public string Id, Name;
        public override string ToString() { return Name; }
    }

    [DataContract]
    internal sealed class CatalogSettings {
        public const string Fun = "fun", Tools = "tools", Files = "files", Unclassified = "unclassified";
        [DataMember] public List<LibraryCategory> Categories = Defaults();
        [DataMember] public Dictionary<string,string> Assignments = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        [DataMember] public Dictionary<string,string> DisplayNames = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal string DisplayName(LibraryItem item){
            string alias;if(DisplayNames.TryGetValue(item.Key,out alias))return alias;
            foreach(var key in item.PreviousKeys)if(DisplayNames.TryGetValue(key,out alias))return alias;
            return item.Name;
        }
        [DataMember] public List<string> AddedPaths = new List<string>();
        [DataMember] public HashSet<string> Chosen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        [DataMember] public HashSet<string> Outside = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static List<LibraryCategory> Defaults() {
            return new List<LibraryCategory> {
                new LibraryCategory { Id = Fun, Name = "娱乐" }, new LibraryCategory { Id = Tools, Name = "工具" },
                new LibraryCategory { Id = Files, Name = "文件" }
            };
        }
        public static bool IsDefault(string id) { return id == Fun || id == Tools || id == Files; }
        [OnDeserialized] private void RestoreCollections(StreamingContext context) {
            Categories = Categories ?? Defaults();
            DisplayNames=DisplayNames==null?new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase):new Dictionary<string,string>(DisplayNames,StringComparer.OrdinalIgnoreCase);
            Assignments = Assignments == null ? new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) :
                new Dictionary<string,string>(Assignments,StringComparer.OrdinalIgnoreCase);
            AddedPaths = AddedPaths ?? new List<string>();
            // A pre-selection profile already has explicit choices in its category assignments.
            Chosen = new HashSet<string>(Chosen==null ? (IEnumerable<string>)Assignments.Keys : Chosen,StringComparer.OrdinalIgnoreCase);
            Outside=new HashSet<string>(Outside??new HashSet<string>(),StringComparer.OrdinalIgnoreCase);
        }
        public CatalogSettings Copy() {
            return new CatalogSettings { Categories = Categories.Select(c => new LibraryCategory { Id = c.Id, Name = c.Name }).ToList(),
                Assignments = new Dictionary<string,string>(Assignments,StringComparer.OrdinalIgnoreCase), AddedPaths = new List<string>(AddedPaths),
                DisplayNames=new Dictionary<string,string>(DisplayNames,StringComparer.OrdinalIgnoreCase),
                Outside=new HashSet<string>(Outside,StringComparer.OrdinalIgnoreCase),Chosen = new HashSet<string>(Chosen,StringComparer.OrdinalIgnoreCase) };
        }
        public bool Includes(LibraryItem item) {
            return item.Manual || item.CanRestore || item.DesktopShortcuts.Length!=0 || item.Pin!=null || Chosen.Contains(item.Key) || item.PreviousKeys.Any(Chosen.Contains);
        }
        public bool Listed(LibraryItem item,bool onlySelected) {
            if(item.CanRestore)return true;
            if(Outside.Contains(item.Key)||item.PreviousKeys.Any(Outside.Contains))return false;
            return !onlySelected || Includes(item);
        }
        public void Leave(LibraryItem item){
            Choose(item,false);Outside.Add(item.Key);
            foreach(var key in item.PreviousKeys.Where(k=>k.StartsWith("desktop-app:",StringComparison.OrdinalIgnoreCase)))Outside.Add(key);
        }
        public void Choose(LibraryItem item,bool include) {
            var keys = item.PreviousKeys.Concat(new[]{item.Key});
            foreach (var key in keys) {
                if(include)Outside.Remove(key);
                if (!include) Chosen.Remove(key);
                else if (key==item.Key || key.StartsWith("path:",StringComparison.OrdinalIgnoreCase) || key.StartsWith("desktop-app:",StringComparison.OrdinalIgnoreCase)) Chosen.Add(key);
            }
        }
        public void MoveCategory(string id,int offset) {
            int index=Categories.FindIndex(c=>c.Id==id);
            int next=index+offset;
            if (index<0 || next<0 || next>=Categories.Count) return;
            var category=Categories[index]; Categories.RemoveAt(index); Categories.Insert(next,category);
        }
        public string CategoryFor(LibraryItem item) {
            string selected;
            if (Assignments.TryGetValue(item.Key,out selected) && Categories.Any(c => c.Id == selected)) return selected;
            return item.PreviousKeys.Select(key => Assignments.TryGetValue(key,out selected) ? selected : null)
                .FirstOrDefault(id => id != null && Categories.Any(c => c.Id == id)) ?? Unclassified;
        }
        public void SetCategory(IEnumerable<LibraryItem> items,string id) {
            if (id != null && !Categories.Any(c => c.Id == id)) throw new IOException("所选分类已不存在。");
            foreach (var item in items) {
                foreach (var key in item.PreviousKeys) Assignments.Remove(key);
                if (id == null) Assignments.Remove(item.Key);
                else { Assignments[item.Key] = id; Choose(item,true); }
            }
        }
        public void NameCategory(string id,string name) {
            name = name.Trim(); if (name.Length == 0) throw new IOException("请输入分类名称。");
            if (name == "全部" || name == "未分类" || Categories.Any(c => c.Id != id && String.Equals(c.Name,name,StringComparison.CurrentCultureIgnoreCase)))
                throw new IOException("这个分类名称已经在使用。");
            if (id == null) Categories.Add(new LibraryCategory { Id = Guid.NewGuid().ToString("N"), Name = name });
            else Categories.First(c => c.Id == id).Name = name;
        }
        public void RemoveCategory(string id) {
            if (IsDefault(id)) throw new IOException("默认分类可以改名。");
            Categories.RemoveAll(c => c.Id == id);
            foreach (string key in Assignments.Where(pair => pair.Value == id).Select(pair => pair.Key).ToList()) Assignments.Remove(key);
        }
    }

    internal sealed class LibraryItem {
        public string Key, Name, Target, Hint, OpenProblem;
        public bool Shell, Folder, Manual;
        public bool SystemVisible,SystemManaged;
        public bool SystemIcon {get{return Shell && SystemIconsCatalog.Known(Target);}}
        public AppItem App;
        public Entry Pin;
        public string[] PreviousKeys = new string[0];
        public Entry[] DesktopShortcuts = new Entry[0];
        public string[] VisibleLinks = new string[0];
        public string DesktopFile;
        public bool CanHide { get { return SystemVisible || VisibleLinks.Length > 0 || DesktopFile != null || DesktopShortcuts.Any(e => e.MoveState == 0); } }
        public bool CanRestore { get { return SystemManaged && !SystemVisible || DesktopShortcuts.Any(e => e.MoveState != 0); } }
        public bool CanPin { get { return Pin==null && OpenProblem==null && (App!=null || Folder || Windows.LaunchExtension(Target)); } }
        internal void MatchPin(List<Entry> pins) {
            Pin=pins.FirstOrDefault(e=>DesktopShortcuts.Contains(e) || e.ShellApp==Shell && Store.Same(e.Target,Target) ||
                App!=null && e.ShellApp==App.ShellApp && Store.Same(e.Target,App.Target) || VisibleLinks.Contains(e.Target,StringComparer.OrdinalIgnoreCase));
        }
    }

    internal static class Library {
        private static string AppKey(AppItem a) { return a.AppId != null ? "appid:"+a.AppId : (a.ShellApp ? "shell:" : "app:")+a.Target; }

        public static List<LibraryItem> ForApps(IEnumerable<AppItem> apps) {
            var candidates = apps.ToArray();
            var desktop = candidates.Where(a => !a.ShellApp && a.AppId == null).ToArray();
            var byExe = desktop.Where(a => a.Executable != null).ToLookup(a => a.Executable,StringComparer.OrdinalIgnoreCase);
            var preferred = desktop.Where(a => a.Executable == null || !byExe[a.Executable].Any(b => b != a && Store.Same(Path.GetExtension(b.Target),".lnk") &&
                (a.Source == "已注册程序" || Store.Same(a.Name,b.Name) && !Store.Same(Path.GetExtension(a.Target),".lnk"))));
            var output = preferred.GroupBy(a => a.ShortcutIdentity ?? Windows.ShortcutIdentity(a.Executable,"") ?? AppKey(a),StringComparer.Ordinal)
                .Select(g => g.LastOrDefault(a => a.ShortcutIdentity != null) ?? g.First()).Select(AppEntry).ToList();
            foreach (var a in candidates.Where(a => a.ShellApp || a.AppId != null).GroupBy(AppKey,StringComparer.OrdinalIgnoreCase).Select(g => g.First())) {
                var match = a.AppId == null ? MatchDesktopShortcut(output,a) : null;
                if (match == null) output.Add(AppEntry(a));
                else AddAliases(match,new[] { AppKey(a) });
            }
            foreach (var item in output.Where(i => !i.Shell && i.App.Executable != null))
                AddAliases(item,byExe[item.App.Executable].Where(b => b.Source == "已注册程序" || Store.Same(b.Name,item.Name) &&
                    (!Store.Same(Path.GetExtension(b.Target),".lnk") || b.ShortcutIdentity == item.App.ShortcutIdentity)).Select(AppKey));
            return output;
        }

        private static LibraryItem AppEntry(AppItem app) {
            return new LibraryItem { Key = AppKey(app), Name = app.Name, Target = app.Target, Shell = app.ShellApp,
                App = app, Hint = app.Source + " · " + app.Name };
        }

        private static void AddAliases(LibraryItem item,IEnumerable<string> keys) {
            item.PreviousKeys = item.PreviousKeys.Concat(keys).Where(key => !Store.Same(key,item.Key)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        // During a slow or partial shell scan match saved menu links by their actual launch target.
        // Never infer categories from filenames or alter the user's assignments.
        internal static void MatchSavedLinks(List<LibraryItem> items,IEnumerable<string> savedKeys) {
            var collected = items.Where(i=>i.DesktopShortcuts.Length>0 && i.App!=null && i.App.ShortcutIdentity!=null)
                .ToLookup(i=>i.App.ShortcutIdentity,StringComparer.Ordinal);
            if (collected.Count == 0) return;
            var known = new HashSet<string>(items.SelectMany(i=>i.PreviousKeys.Concat(new[]{i.Key})),StringComparer.OrdinalIgnoreCase);
            object shell=null;
            try {
                foreach (var key in savedKeys) {
                    if (!key.StartsWith("app:",StringComparison.OrdinalIgnoreCase) || known.Contains(key)) continue;
                    string path=key.Substring(4);
                    if (!Store.Same(Path.GetExtension(path),".lnk") && !Store.Same(Path.GetExtension(path),".url")) continue;
                    if (!File.Exists(path)) continue;
                    if (shell==null) shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                    var link=ReadDesktopShortcut(shell,path,Path.GetFileNameWithoutExtension(path));
                    if (link==null || link.ShortcutIdentity==null) continue;
                    var matches=collected[link.ShortcutIdentity];
                    if (matches.Count()==1) AddAliases(matches.First(),new[]{key});
                }
            } finally { Windows.Release(shell); }
        }

        public static Task<List<AppItem>> ReadDesktopShortcutsAsync(string desktop,string[] excluded) {
            return OnShell(() => ReadDesktopShortcuts(desktop,excluded));
        }

        internal static async Task<LibraryItem[]> DockChoices(Store store) {
            var scan=Windows.GetAppsAsync(false,true);
            var config=store.Config;
            var entries=config.CatalogShortcuts.Concat(config.Entries.Where(e=>e.Home!=null)).ToArray();
            var files=ReadFilesAsync(store.Desk,store.Vault,config.Library.AddedPaths.Where(path=>!entries.Any(e=>Store.Same(e.Home,path))).ToArray(),
                config.CatalogShortcuts.Where(e=>e.HideInPlace).Select(HiddenDesktopItem).ToArray());
            var apps=await ReadCatalogAsync(await scan,entries,store.Desk);
            var items=apps.Concat(await files).Concat(SystemIconsCatalog.Items(config)).ToList();
            foreach(var item in items)item.MatchPin(config.Entries);
            return items.Where(i=>i.CanPin).OrderByDescending(i=>i.CanRestore || i.CanHide || i.Manual)
                .ThenBy(i=>i.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
        }

        public static Task<List<LibraryItem>> ReadCatalogAsync(List<AppItem> scanned,Entry[] shortcuts,string desktop,string[] savedKeys=null) {
            return OnShell(delegate {
                var items=BuildCatalog(scanned,shortcuts,ReadDesktopShortcuts(desktop,shortcuts.Select(e=>e.Home)));
                if (savedKeys!=null) MatchSavedLinks(items,savedKeys);
                return items;
            });
        }

        internal static List<LibraryItem> BuildCatalog(IEnumerable<AppItem> scanned,IEnumerable<Entry> shortcuts,IEnumerable<AppItem> desktop) {
            var items = MergeDesktopShortcuts(ForApps(scanned),shortcuts);
            foreach (var app in desktop) {
                var match = MatchDesktopShortcut(items,app);
                if (match == null) { match = DesktopItem(app,app.Name,app.Target); items.Add(match); }
                AddAliases(match,new[] { "desktop-app:" + app.ShortcutIdentity, PathKey(app.Target) });
                match.VisibleLinks = match.VisibleLinks.Concat(new[] {app.Target}).ToArray();
            }
            return items;
        }

        internal static int Import(CatalogSettings copy,Store store,IEnumerable<LibraryItem> catalog,IEnumerable<string> paths,string group) {
            var entries = catalog.ToArray();
            var imported = new HashSet<LibraryItem>();
            foreach (var path in paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase)) {
                if (Store.Within(store.Vault,path)) throw new IOException("不能添加收纳目录里的项目。");
                var key = PathKey(path);
                var item = entries.FirstOrDefault(i => Store.Same(i.Key,key) || Store.Same(i.Target,path) ||
                    i.DesktopShortcuts.Any(e => Store.Same(e.Home,path)) || i.PreviousKeys.Contains(key,StringComparer.OrdinalIgnoreCase));
                if (item == null) {
                    item = ReadPath(path,true);
                    if (item == null) throw new IOException("无法读取：" + path);
                    if (!copy.AddedPaths.Contains(path,StringComparer.OrdinalIgnoreCase)) copy.AddedPaths.Add(path);
                }
                imported.Add(item);
                copy.Choose(item,true);
            }
            if (!String.IsNullOrEmpty(group)) copy.SetCategory(imported,group == CatalogSettings.Unclassified ? null : group);
            return imported.Count;
        }

        private static LibraryItem MatchDesktopShortcut(List<LibraryItem> items,AppItem shortcut) {
            if (shortcut.AppId != null) return items.FirstOrDefault(i => i.App != null && (Store.Same(i.App.AppId,shortcut.AppId) || i.Shell && Store.Same(i.Target,shortcut.AppId)));
            var identity = shortcut.ShortcutIdentity ?? (Windows.IsGameLink(shortcut.Target) ? shortcut.Target : null);
            var match = identity == null ? null : items.FirstOrDefault(i => i.App != null && !i.Shell &&
                String.Equals(i.App.ShortcutIdentity ?? Windows.ShortcutIdentity(i.App.Executable,""),identity,StringComparison.Ordinal));
            if (match != null || shortcut.Executable == null) return match;
            // Desktop and Start menu shortcuts often supply different startup flags for the same main app.
            var same = items.Where(i => i.App != null && i.App.AppId == null && Store.Same(i.App.Executable,shortcut.Executable) && Store.Same(i.Name,shortcut.Name)).Take(2).ToArray();
            return same.Length == 1 ? same[0] : null;
        }

        private static LibraryItem DesktopItem(AppItem app,string name,string path) {
            return new LibraryItem { Key = app == null ? PathKey(path) : "desktop-app:" + app.ShortcutIdentity, Name = name, Target = path, App = app,
                Hint = "桌面快捷方式 · " + name };
        }

        private static Task<T> OnShell<T>(Func<T> work) {
            var result = new TaskCompletionSource<T>();
            Windows.StartShellWorker(delegate {
                try { result.SetResult(work()); }
                catch (Exception e) { result.SetException(e); }
            });
            return result.Task;
        }

        internal static List<AppItem> ReadDesktopShortcuts(string desktop,IEnumerable<string> excluded) {
            var skip = new HashSet<string>(excluded,StringComparer.OrdinalIgnoreCase);
            object shell = null;
            var results = new List<AppItem>();
            try {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                foreach (var path in Directory.EnumerateFiles(desktop)) {
                    if (skip.Contains(path)) continue;
                    try {
                        if ((File.GetAttributes(path) & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) != 0) continue;
                        var a = ReadDesktopShortcut(shell,path,Path.GetFileNameWithoutExtension(path));
                        if (a != null) results.Add(a);
                    } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            } finally { Windows.Release(shell); }
            return results.OrderBy(a => a.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private static AppItem ReadDesktopShortcut(object shell,string path,string name) {
            string args, exe = Windows.ExecutablePath(Windows.ReadLink(shell,path,out args));
            string game = String.Equals(Path.GetExtension(path),".url",StringComparison.OrdinalIgnoreCase) ? Windows.ReadGameShortcut(path) : null;
            if (game == null && (exe == null || !File.Exists(exe))) {
                string id = exe == null ? Windows.PackagedLinkId(path) : null;
                return id == null ? null : new AppItem { Name = name, Target = path, AppId = id, ShortcutIdentity = "package:"+id, Source = "桌面快捷方式" };
            }
            return new AppItem { Name = name, Target = path, Executable = exe, ShortcutIdentity = game ?? Windows.ShortcutIdentity(exe,args), Source = "桌面快捷方式" };
        }

        internal static List<LibraryItem> MergeDesktopShortcuts(IEnumerable<LibraryItem> scanned,IEnumerable<Entry> entries) {
            var items = scanned.ToList();
            var shortcuts = entries.Where(e => !e.HideInPlace && !e.Folder).ToArray();
            if (shortcuts.Length == 0) return items;
            object shell = null;
            try {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                foreach (var entry in shortcuts) {
                    string path = Store.LaunchPath(entry);
                    var a = ReadDesktopShortcut(shell,path,entry.Name);
                    var match = a == null ? null : MatchDesktopShortcut(items,a);
                    if (match == null) {
                        match = DesktopItem(a,entry.Name,path);
                        if (a == null) { match.Key = "desktop-shortcut:" + entry.Id; DescribeShortcut(shell,match,Store.VaultFor(Path.GetDirectoryName(entry.Home))); }
                        items.Add(match);
                    }
                    else if (!match.Shell && match.DesktopShortcuts.Length == 0) match.Target = path;
                    if (a != null) match.PreviousKeys = match.PreviousKeys.Concat(new[] { "desktop-app:" + a.ShortcutIdentity, "desktop-shortcut:" + entry.Id })
                        .Where(key => !Store.Same(key,match.Key)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    AddAliases(match,new[] { PathKey(entry.Home) });
                    match.DesktopShortcuts = match.DesktopShortcuts.Concat(new[] { entry }).ToArray();
                    if (entry.MoveState == 2) match.Hint += " · 桌面已收纳";
                }
            } finally { Windows.Release(shell); }
            return items;
        }

        public static Task<List<LibraryItem>> ReadFilesAsync(string desktop,string vault,string[] added,LibraryItem[] pins) {
            return OnShell(() => ReadFiles(desktop,vault,added,pins,true));
        }

        public static Task<string[]> ReadDesktopItemsToHideAsync(string desktop,string vault) {
            return OnShell(() => ReadFiles(desktop,vault,new string[0],new LibraryItem[0])
                .Where(item => IsVisibleDesktopItem(item.Target)).Select(item => item.Target).ToArray());
        }

        private static bool IsVisibleDesktopItem(string path) {
            try { return (File.GetAttributes(path) & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) == 0; }
            catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }

        internal static List<LibraryItem> ReadFiles(string desktop,string vault,string[] added,LibraryItem[] pins,bool includeManual = false) {
            var items = new Dictionary<string,LibraryItem>(StringComparer.OrdinalIgnoreCase);
            object links = null;
            try { links = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); } catch { }
            try {
                foreach (var pin in pins) {
                    if (!Store.Exists(pin.Target)) continue;
                    if (pin.DesktopShortcuts.Length != 0) DescribeShortcut(links,pin,vault);
                    else if (!pin.Folder) {
                        if (!IsFolderLink(links,pin.Target,vault)) continue;
                        pin.Folder = true;
                    }
                    items[pin.Key] = pin;
                }
                foreach (string path in Directory.EnumerateFileSystemEntries(desktop)) {
                    bool manualOnly = includeManual && new[]{".exe",".msi",".scr",".url",".appref-ms"}.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase);
                    if (Store.Within(vault,path) || Store.Same(path,Store.DesktopLink) || (!DesktopCandidate(path) && !manualOnly)) continue;
                    var item = ReadPath(path,false);
                    if (item == null && (manualOnly || Store.Same(Path.GetExtension(path),".lnk")) && IsVisibleDesktopItem(path) &&
                        ReadDesktopShortcut(links,path,Path.GetFileNameWithoutExtension(path)) == null) {
                        item = ReadPath(path,true);
                        if (item != null) { item.Manual = false; DescribeShortcut(links,item,vault); }
                    }
                    if (item != null && !items.ContainsKey(item.Key)) {
                        if (IsVisibleDesktopItem(path)) item.DesktopFile = path;
                        items.Add(item.Key,item);
                    }
                }
            } catch (IOException) { } catch (UnauthorizedAccessException) { } finally { Windows.Release(links); }
            foreach (string path in added) {
                if (Store.Within(vault,path)) continue;
                LibraryItem existing;
                if (items.TryGetValue(PathKey(path),out existing)) { existing.Manual = true; continue; }
                var item = ReadPath(path,true);
                if (item != null) items[item.Key] = item;
            }
            return items.Values.ToList();
        }

        internal static int ChangeVisibility(Store store,IEnumerable<LibraryItem> selected,bool hide,List<string> errors) {
            if (hide && !store.IsCatalogCollected) return 0;
            int changed = 0;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in selected) {
                if(item.SystemIcon) {
                    if(hide?item.CanHide:item.CanRestore)try {SystemIconsCatalog.Change(store,item.Target,hide);changed++;}
                    catch(Exception ex){errors.Add(item.Name+"："+ex.Message);}
                    continue;
                }
                foreach (var entry in item.DesktopShortcuts) {
                    if (entry.Home == null || (entry.MoveState == 0) != hide || !seen.Add(entry.Home)) continue;
                    try {
                        if (!Store.Same(Path.GetDirectoryName(entry.Home),store.Desk)) continue;
                        if (hide && !IsVisibleDesktopItem(entry.Home)) continue;
                        if (store.Config.Entries.Contains(entry)) store.SetPinHidden(entry,hide);
                        else if (!store.Config.CatalogShortcuts.Contains(entry)) continue;
                        else if (hide) store.Stash(entry);
                        else store.RemoveCatalogShortcut(entry);
                        if (entry.MoveState == (hide ? 2 : 0)) changed++;
                    } catch (Exception e) { errors.Add(entry.Name+"："+e.Message); }
                }
                if (!hide) continue;
                foreach (var path in item.VisibleLinks.Concat(new[] {item.DesktopFile})) {
                    if (path == null || !seen.Add(path)) continue;
                    try {
                        if (!Store.Same(Path.GetDirectoryName(Path.GetFullPath(path)),store.Desk) || Store.Within(store.Vault,path) ||
                            Store.Same(Path.GetFileName(path),"desktop.ini") || !IsVisibleDesktopItem(path)) continue;
                        var added = Store.Same(path,item.DesktopFile) ? store.AddCatalogHiddenItem(path) : store.AddCatalogShortcut(path);
                        if (added.MoveState == 2) changed++;
                    } catch (Exception e) { errors.Add(item.Name+"："+e.Message); }
                }
            }
            return changed;
        }

        private static bool IsFolderLink(object links,string path,string vault) {
            string target = Windows.ReadLink(links,path);
            return !String.IsNullOrEmpty(target) && Path.IsPathRooted(target) && !Store.Within(vault,target) && Directory.Exists(target);
        }

        private static void DescribeShortcut(object links,LibraryItem item,string vault) {
            if (!Store.Same(Path.GetExtension(item.Target),".lnk")) return;
            var target = Windows.ReadLink(links,item.Target);
            item.Name = Path.GetFileNameWithoutExtension(item.Target);
            if (String.IsNullOrEmpty(target) || !Path.IsPathRooted(target)) return;
            item.Folder = !Store.Within(vault,target) && Directory.Exists(target);
            if (!Store.Exists(target)) {
                item.Hint += " · 快捷方式目标不存在";
                item.OpenProblem = "快捷方式指向的文件已不存在：\n" + target;
            }
        }

        internal static string PathKey(string path) { return "path:"+path; }
        internal static bool DesktopCandidate(string path) {
            string name = Path.GetFileName(path);
            if (name.StartsWith(".DeskHarbor-",StringComparison.OrdinalIgnoreCase) || name.StartsWith("~") || Store.Same(name,"desktop.ini")) return false;
            return !new[] { ".tmp", ".crdownload", ".part", ".download", ".partial", ".exe", ".msi", ".scr" }.Contains(Path.GetExtension(name),StringComparer.OrdinalIgnoreCase) || Directory.Exists(path);
        }
        public static LibraryItem FolderPin(Entry pin) {
            return new LibraryItem { Key = PathKey(pin.Home ?? pin.Target), Name = pin.Name, Target = Store.LaunchPath(pin),
                Hint = pin.Home ?? pin.Target, Pin = pin, Folder = pin.Folder,
                DesktopShortcuts = pin.Home == null ? new Entry[0] : new[] { pin } };
        }

        public static LibraryItem HiddenDesktopItem(Entry item) {
            return new LibraryItem { Key = PathKey(item.Home), Name = item.Name, Target = item.Home, Folder = item.Folder,
                Hint = item.Home + (item.MoveState == 2 ? " · 桌面已隐藏" : ""), DesktopShortcuts = new[] { item } };
        }

        internal static LibraryItem ReadPath(string path,bool manual) {
            try {
                var attr = File.GetAttributes(path);
                bool folder = (attr & FileAttributes.Directory) != 0;
                if (!manual && ((attr & (FileAttributes.Hidden | FileAttributes.System)) != 0 || (!folder &&
                    new[]{".exe",".lnk",".url",".appref-ms",".msi",".scr"}.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase)))) return null;
                string name = Path.GetFileName(path.TrimEnd('\\'));
                return new LibraryItem { Key = PathKey(path), Name = name.Length == 0 ? path : name, Target = path, Hint = path,
                    Folder = folder, Manual = manual };
            } catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
        }
    }
}
