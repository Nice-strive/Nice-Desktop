using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace DeskHarbor {
    internal static class DesktopActions {
        [ComImport,Guid("000214F9-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLink {
            void GetPath();void GetIDList();void SetIDList(IntPtr target);
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,PreserveSig=false)]
        private static extern void SHParseDisplayName(string name,IntPtr context,out IntPtr id,uint mask,out uint attributes);

        private static bool IsLink(string path) {
            return new[]{".lnk",".url",".appref-ms"}.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase);
        }
        internal static string RenamePath(Store store,LibraryItem item){
            if(item.App!=null || item.Shell || IsLink(item.Target) || !item.Folder && Windows.LaunchExtension(item.Target))return null;
            var path=DeletePath(store,item);
            if(path==null && item.Pin!=null && item.Folder && !item.Pin.ShellApp)path=item.Pin.Home??item.Pin.Target;
            if(path==null || Store.Within(path,store.Desk) || Store.Within(path,store.Root) || Store.Within(store.Root,path) ||
                Store.Within(store.Vault,path) || Store.Within(path,System.Windows.Forms.Application.ExecutablePath) || Path.GetDirectoryName(path)==null)return null;
            return path;
        }
        internal static void Rename(Store store,LibraryItem item,string path,string name){
            name=name.Trim();if(name.Length==0 || name.Length>255)throw new IOException("请输入有效名称。");
            if(!Store.Same(path,RenamePath(store,item)))throw new IOException("项目已变化，请刷新后重试。");
            var c=store.Config;var old=c.Library;var copy=old.Copy();
            if(path==null){
                foreach(var key in item.PreviousKeys.Concat(new[]{item.Key}))copy.DisplayNames.Remove(key);
                if(name!=item.Name)copy.DisplayNames[item.Key]=name;
                c.Library=copy;try{store.Save();}catch{c.Library=old;throw;}return;
            }
            if(name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || name.EndsWith(".") || name.StartsWith("~") || name.StartsWith(".DeskHarbor-",StringComparison.OrdinalIgnoreCase) ||
               System.Text.RegularExpressions.Regex.IsMatch(name,@"^(con|prn|aux|nul|com[0-9]|lpt[0-9]) *(\.|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase))throw new IOException("请使用有效的 Windows 文件名。");
            string ext=item.Folder?"":Path.GetExtension(path);
            if(!name.EndsWith(ext,StringComparison.OrdinalIgnoreCase))name+=ext;
            var dest=Path.Combine(Path.GetDirectoryName(path),name);
            if(dest==path)return;
            if(Store.Exists(dest) || c.Entries.Concat(c.CatalogShortcuts).Any(e=>Store.Same(e.Home,dest)))throw new IOException("已有同名项目，请换一个名称。");
            if(Store.Same(name,"desktop.ini") || Store.Same(dest,store.Vault))throw new IOException("不能使用此系统名称。");
            var source=item.DesktopShortcuts.FirstOrDefault(e=>Store.Same(e.Home,path));
            if(source!=null && source.PendingHome!=null)throw new IOException("恢复尚未完成，请先恢复桌面。");
            bool held=source!=null && !source.HideInPlace && Store.Exists(source.Held);
            if(held && Store.Exists(path))throw new IOException("桌面有同名项目，请先核对文件。");
            string physical=held?source.Held:path;
            if(!Store.Same(item.Target,physical) || Directory.Exists(physical)!=item.Folder || (File.GetAttributes(physical)&(FileAttributes.ReparsePoint|FileAttributes.System))!=0)
                throw new IOException("请在资源管理器中核对此项目。");
            // A stored folder keeps its private slot; only its restore name changes.
            Func<string,string> remap=p=>p!=null && Store.Within(path,p)?dest+p.Substring(path.Length):p;
            Func<string,string> keyMap=k=>k.StartsWith("path:",StringComparison.OrdinalIgnoreCase)?Library.PathKey(remap(k.Substring(5))):k;
            copy.AddedPaths=copy.AddedPaths.Select(remap).ToList();
            copy.Chosen=new HashSet<string>(copy.Chosen.Select(keyMap),StringComparer.OrdinalIgnoreCase);
            copy.Outside=new HashSet<string>(copy.Outside.Select(keyMap),StringComparer.OrdinalIgnoreCase);
            foreach(var map in new[]{copy.Assignments,copy.DisplayNames})foreach(var pair in map.ToArray()){
                var target=keyMap(pair.Key);if(pair.Key==target)continue;
                map.Remove(pair.Key);map[target]=pair.Value;
            }
            var exceptions=c.CatalogDesktopExceptions;
            var affected=c.Entries.Concat(c.CatalogShortcuts).Where(e=>!e.ShellApp && Store.Within(path,e.Home??e.Target))
                .Select(e=>new{Entry=e,e.Target,e.Home,e.Name}).ToArray();
            Action<string,string> move=(from,to)=>{if(item.Folder)Directory.Move(from,to);else File.Move(from,to);};
            if(!held)move(path,dest);
            try{
                foreach(var p in affected){
                    p.Entry.Target=remap(p.Target);p.Entry.Home=remap(p.Home);
                    if(Store.Same(p.Home??p.Target,path))p.Entry.Name=name;
                }
                c.CatalogDesktopExceptions=exceptions.Select(remap).ToList();c.Library=copy;store.Save();
            }catch{
                c.Library=old;c.CatalogDesktopExceptions=exceptions;
                foreach(var p in affected){p.Entry.Target=p.Target;p.Entry.Home=p.Home;p.Entry.Name=p.Name;}
                if(!held)move(dest,path);throw;
            }
        }
        private static string MakeLink(Store store,LibraryItem item) {
            string source=item.Target;
            if(!item.Shell && (!Store.Exists(source) || Store.Within(store.Vault,source)))throw new IOException("找不到原项目，已保留收纳盒入口。");
            bool copy=!item.Shell && File.Exists(source) && IsLink(source);
            var invalid=Path.GetInvalidFileNameChars();
            string name=String.Concat(item.Name.Select(c=>invalid.Contains(c)?'_':c)).Trim().TrimEnd('.');
            if(name.Length==0)name="快捷方式";
            string ext=copy?Path.GetExtension(source):".lnk";
            if(name.EndsWith(ext,StringComparison.OrdinalIgnoreCase))name=name.Substring(0,name.Length-ext.Length);
            var path=Store.Available(Path.Combine(store.Desk,name+ext),false);
            // Publish only a finished shortcut. Never overwrite an existing desktop item.
            var temp=Path.Combine(store.Desk,"~Nice-"+Guid.NewGuid().ToString("N")+ext);
            try {
                if(copy)File.Copy(source,temp,false);
                else {
                    IntPtr id=IntPtr.Zero;object link=null;
                    try {
                        uint attr;
                        SHParseDisplayName(item.Shell?SystemIconsCatalog.ParsingName(source):source,IntPtr.Zero,out id,0,out attr);
                        if(id==IntPtr.Zero)throw new IOException("无法创建此应用的快捷方式。");
                        link=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));
                        ((IShellLink)link).SetIDList(id);
                        ((IPersistFile)link).Save(temp,true);
                    } finally {Windows.Release(link);if(id!=IntPtr.Zero)Marshal.FreeCoTaskMem(id);}
                }
                File.SetAttributes(temp,FileAttributes.Normal);
                File.Move(temp,path);
                return path;
            } finally {if(File.Exists(temp))try{File.Delete(temp);}catch(IOException){}}
        }
        private static void RestoreEntry(Store store,Entry entry) {
            if(!Store.Same(Path.GetDirectoryName(entry.Home),store.Desk) || !Store.Exists(Store.LaunchPath(entry)))
                throw new IOException("找不到原桌面项目，已保留恢复记录。");
            if(store.Config.Entries.Contains(entry))store.SetPinHidden(entry,false);
            else if(store.Config.CatalogShortcuts.Contains(entry))store.RemoveCatalogShortcut(entry);
            else throw new IOException("收纳记录已经变化，请刷新后重试。");
        }
        private static void Leave(Store store,LibraryItem item,IEnumerable<string> paths) {
            var config=store.Config;
            var old=config.Library;var exceptions=config.CatalogDesktopExceptions;
            var copy=old.Copy();copy.Leave(item);
            foreach(string path in paths)copy.Outside.Add(Library.PathKey(path));
            config.Library=copy;
            config.CatalogDesktopExceptions=exceptions.Union(paths,StringComparer.OrdinalIgnoreCase).ToList();
            try{store.Save();}catch{config.Library=old;config.CatalogDesktopExceptions=exceptions;throw;}
        }
        internal static void ToDesktop(Store store,LibraryItem item) {
            var paths=new List<string>();
            if(item.SystemIcon)SystemIconsCatalog.Change(store,item.Target,false,true);
            else {
                foreach(var entry in item.DesktopShortcuts){RestoreEntry(store,entry);paths.Add(entry.Home);}
                paths.AddRange(item.VisibleLinks);
                if(item.DesktopFile!=null)paths.Add(item.DesktopFile);
                if(paths.Count==0 && !item.Shell && Store.Same(Path.GetDirectoryName(item.Target),store.Desk))paths.Add(item.Target);
                if(paths.Count==0)paths.Add(MakeLink(store,item));
                foreach(string path in paths) {
                    if(!Store.Exists(path) || (File.GetAttributes(path)&(FileAttributes.Hidden|FileAttributes.System))!=0)
                        throw new IOException("桌面项目尚不可见，已保留收纳盒入口。请刷新后重试。");
                }
            }
            Leave(store,item,paths);
        }
        // Never treat a registered executable or a shared Start menu entry as a desktop file.
        internal static string DeletePath(Store store,LibraryItem item) {
            if(item==null || item.SystemIcon)return null;
            string path=item.DesktopShortcuts.Select(e=>e.Home).Concat(item.VisibleLinks).FirstOrDefault() ?? item.DesktopFile;
            if(path==null && item.App==null && !item.Shell && (item.Manual || Store.Same(Path.GetDirectoryName(item.Target),store.Desk)))path=item.Target;
            if(path==null || !Path.IsPathRooted(path) || Store.Within(store.Vault,path) || Store.Within(path,store.Desk) ||
                Store.Within(path,store.Root) || Store.Within(store.Root,path) || Store.Within(path,System.Windows.Forms.Application.ExecutablePath))return null;
            return path;
        }
        internal static string DeletePrompt(LibraryItem item,string path) {
            string what=Directory.Exists(path)||item.DesktopShortcuts.Any(e=>e.Folder)?"文件夹和里面的所有内容":IsLink(path)?"快捷方式（不会卸载应用）":"文件本身";
            return "确定将以下"+what+"移入回收站吗？\n\n"+path+"\n\n可从 Windows 回收站还原到原位置。";
        }
        internal static void Delete(Store store,LibraryItem item,string path,IntPtr owner,Action<string,IntPtr> send) {
            if(path==null || !Store.Same(path,DeletePath(store,item)))throw new IOException("项目已变化，请刷新后重试。");
            var entry=item.DesktopShortcuts.FirstOrDefault(e=>Store.Same(e.Home,path));
            if(entry!=null) {
                if(!entry.HideInPlace && Store.Exists(entry.Held) && Store.Exists(path))throw new IOException("桌面有同名项目，请先放回桌面并核对文件。");
                RestoreEntry(store,entry);
                if(!Store.Same(path,entry.Home))throw new IOException("还原位置已变化，请刷新并核对路径。");
            }
            if((File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.System))!=0)throw new IOException("请通过资源管理器处理此特殊项目。");
            send(path,owner);
            if(Store.Exists(path))throw new IOException("未移入回收站。");
            var cfg=store.Config;
            var pins=cfg.Entries;var library=cfg.Library;
            cfg.Entries=pins.Where(e=>e.ShellApp || !Store.Same(e.Home??e.Target,path)).ToList();
            var copy=library.Copy();copy.AddedPaths.RemoveAll(p=>Store.Same(p,path));
            if(item.App!=null && item.DesktopShortcuts.Length+item.VisibleLinks.Length<=1)copy.Leave(item);
            cfg.Library=copy;
            try{store.Save();}catch{cfg.Entries=pins;cfg.Library=library;throw;}
        }
    }
}
