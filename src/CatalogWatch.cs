using System;
using System.Collections.Generic;
using System.IO;

namespace DeskHarbor {
    internal sealed class CatalogWatch : IDisposable {
        private readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();

        public void Watch(string directory,bool startMenu,Action changed) {
            if (String.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return;
            FileSystemWatcher watcher = null;
            try {
                watcher = new FileSystemWatcher(directory) {
                    IncludeSubdirectories = startMenu, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.DirectoryName
                };
                watcher.Created += (s,e) => { if (startMenu ? Relevant(e.FullPath,true) : Library.DesktopCandidate(e.FullPath)) changed(); };
                watcher.Changed += (s,e) => { if (Relevant(e.FullPath,false)) changed(); };
                if (startMenu) watcher.Deleted += (s,e) => { if (Relevant(e.FullPath,true)) changed(); };
                watcher.Renamed += (s,e) => { if (startMenu ? Relevant(e.FullPath,true) || Relevant(e.OldFullPath,true) : Library.DesktopCandidate(e.FullPath)) changed(); };
                watcher.Error += (s,e) => changed();
                watcher.EnableRaisingEvents = true;
                watchers.Add(watcher);
            } catch (IOException) { if (watcher != null) watcher.Dispose(); }
            catch (UnauthorizedAccessException) { if (watcher != null) watcher.Dispose(); }
            catch (ArgumentException) { if (watcher != null) watcher.Dispose(); }
        }

        private static bool Relevant(string path,bool includeFolder) {
            var ext = Path.GetExtension(path);
            return Store.Same(ext,".lnk") || Store.Same(ext,".url") || Store.Same(ext,".appref-ms") ||
                (includeFolder && (ext.Length == 0 || Directory.Exists(path)));
        }

        public void Dispose() {
            foreach (var watcher in watchers) watcher.Dispose();
            watchers.Clear();
        }
    }
}
