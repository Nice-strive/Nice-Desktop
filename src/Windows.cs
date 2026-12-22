using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DeskHarbor {
    internal sealed class AppItem {
        public string Name, Target, Source, Executable, AppId;
        public string ShortcutIdentity;
        public bool ShellApp;
    }

    internal static partial class Windows {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ShellFileInfo {
            public IntPtr Icon;
            public int Index;
            public uint Attr;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Display;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Type;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetFileInfoW")]
        private static extern IntPtr ShInfo(string path, uint attr, out ShellFileInfo info, uint size, uint flags);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetFileInfoW")]
        private static extern IntPtr ShIdInfo(IntPtr path, uint attr, out ShellFileInfo info, uint size, uint flags);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHParseDisplayName(string name, IntPtr binding, out IntPtr id, uint mask, out uint attributes);
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window,int command);
        [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window,int command);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindow callback,IntPtr arg);
        [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] internal static extern bool IsWindowEnabled(IntPtr window);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string title);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, System.Text.StringBuilder name, int length);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumWindow callback, IntPtr argument);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] private static extern bool SetProcessInformation(IntPtr process,int infoClass,ref uint value,int size);
        private static bool background;
        internal static void BackgroundMemory(bool idle) {
            if(background==idle || Environment.OSVersion.Version.Major<10)return;
            // Let Windows reclaim cold pages first under pressure. No forced page-outs
            // or periodic collections that would stall the next launcher animation.
            uint priority=idle?2u:5u;
            if(SetProcessInformation(GetCurrentProcess(),0,ref priority,4))background=idle;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder result, ref int size);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int GetApplicationUserModelId(IntPtr process, ref uint size, StringBuilder result);
        [DllImport("msi.dll",CharSet = CharSet.Unicode)] private static extern uint MsiGetShortcutTarget(string shortcut,StringBuilder product,StringBuilder feature,StringBuilder component);
        [DllImport("msi.dll",CharSet = CharSet.Unicode)] private static extern int MsiGetComponentPath(string product,string component,StringBuilder path,ref uint length);
        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, EventProc cb, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
        private delegate void EventProc(IntPtr hook, uint evt, IntPtr wnd, int obj, int child, uint thread, uint time);
        private delegate bool EnumWindow(IntPtr window, IntPtr argument);

        private static readonly HashSet<string> InBoxPackages = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Microsoft.BingNews", "Microsoft.BingWeather", "Microsoft.DesktopAppInstaller", "Microsoft.GetHelp", "Microsoft.Getstarted", "Microsoft.GamingApp",
            "Microsoft.MicrosoftOfficeHub", "Microsoft.MicrosoftSolitaireCollection", "Microsoft.MicrosoftStickyNotes", "Microsoft.MixedReality.Portal",
            "Microsoft.OutlookForWindows", "Microsoft.Paint", "Microsoft.MSPaint", "Microsoft.People", "Microsoft.PowerAutomateDesktop",
            "Microsoft.ScreenSketch", "Microsoft.SecHealthUI", "Microsoft.Todos", "Microsoft.Wallet", "Microsoft.WindowsAlarms", "Microsoft.WindowsCalculator",
            "Microsoft.WindowsCamera", "Microsoft.WindowsCommunicationsApps", "Microsoft.WindowsFeedbackHub", "Microsoft.WindowsMaps", "Microsoft.WindowsNotepad",
            "Microsoft.Windows.Photos", "Microsoft.WindowsSoundRecorder", "Microsoft.WindowsStore", "Microsoft.WindowsTerminal", "Microsoft.XboxApp", "Microsoft.XboxGamingOverlay",
            "Microsoft.XboxGameOverlay", "Microsoft.XboxIdentityProvider", "Microsoft.Xbox.TCUI", "MicrosoftXboxGamingOverlay", "Microsoft.YourPhone", "Microsoft.ZuneMusic", "Microsoft.ZuneVideo",
            "MicrosoftCorporationII.MicrosoftFamily", "MicrosoftCorporationII.QuickAssist", "MicrosoftCorporationII.WindowsBackup", "Clipchamp.Clipchamp"
        };

        [DllImport("shell32.dll")] private static extern int SHGetImageList(int size, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out ShellImageList images);
        [ComImport, Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ShellImageList {
            void Add(); void ReplaceIcon(); void SetOverlayImage(); void Replace(); void AddMasked(); void Draw(); void Remove();
            [PreserveSig] int GetIcon(int index, uint flags, out IntPtr icon);
        }

        public static void InitDpi() {
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-2))) return; } catch { }
            SetProcessDPIAware();
        }

        // The Dock and control panel request the same pins on the UI thread. Return
        // independent copies because both callers can adjust contrast and dispose them.
        private static readonly Dictionary<string,Bitmap> pinIcons = new Dictionary<string,Bitmap>(StringComparer.OrdinalIgnoreCase);
        public static Bitmap GetIcon(Entry e,int pixels=48) {
            string path = e.ShellApp ? e.Target : Store.LaunchPath(e);
            // Large pins are already retained by the Dock. Do not keep a second
            // 256px copy of each one in the settings icon cache.
            if(pixels>64) {
                using(var large=ReadPinIcon(e,path,true)) {
                    if(large!=null) {
                        int side=Math.Min(large.Width,Math.Min(256,pixels));
                        if(side==large.Width)return (Bitmap)large.Clone();
                        var reduced=new Bitmap(side,side,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                        using(var g=Graphics.FromImage(reduced)) {g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;g.DrawImage(large,0,0,side,side);}
                        return reduced;
                    }
                }
            }
            string key = e.Id+":"+path;
            Bitmap image;
            if (pinIcons.TryGetValue(key,out image)) return (Bitmap)image.Clone();
            image = ReadPinIcon(e,path);
            if (image != null) {
                if (pinIcons.Count >= 32) {
                    string oldest = pinIcons.Keys.First();
                    pinIcons[oldest].Dispose(); pinIcons.Remove(oldest);
                }
                pinIcons.Add(key,(Bitmap)image.Clone());
            }
            return image;
        }
        private static Bitmap ReadPinIcon(Entry e,string path,bool jumbo=false) {
            // A packaged shortcut moved from the desktop can have a generic document icon in the shell cache.
            if (!e.ShellApp && !e.Folder && Store.Same(Path.GetExtension(path),".lnk")) {
                string id = PackagedLinkId(path);
                if (id != null) {
                    var icon = GetIcon(true,id,true,jumbo);
                    if (icon != null) return icon;
                }
            }
            return GetIcon(e.ShellApp,path,true,jumbo);
        }

        // Call the shell's existing IDispatch members directly. The dynamic C# binder
        // otherwise compiles and retains a separate rule at every shortcut/icon call site.
        private static object ShellCall(object obj,string member,params object[] args) {
            return obj.GetType().InvokeMember(member,BindingFlags.InvokeMethod,null,obj,args);
        }
        private static object ShellProperty(object obj,string member) {
            return obj.GetType().InvokeMember(member,BindingFlags.GetProperty,null,obj,null);
        }
        private static Bitmap PackageIcon(string id,bool jumbo) {
            object shell = null, apps = null, item = null;
            try {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                apps = ShellCall(shell,"NameSpace","shell:AppsFolder");
                item = ShellCall(apps,"ParseName",id);
                if (item == null) return null;
                string dir = ShellCall(item,"ExtendedProperty","System.AppUserModel.PackageInstallPath") as string;
                string logo = ShellCall(item,"ExtendedProperty","System.Tile.SmallLogoPath") as string;
                if (String.IsNullOrEmpty(dir) || String.IsNullOrEmpty(logo) || !Store.Same(Path.GetExtension(logo),".png")) return null;
                string file = Path.GetFullPath(Path.Combine(dir,logo));
                if (!Store.Within(dir,file)) return null;
                string stem = Path.ChangeExtension(file,null);
                if(jumbo)foreach(var suffix in new[]{".targetsize-256_altform-unplated",".targetsize-128_altform-unplated"}) {
                    string path=stem+suffix+".png";
                    if(File.Exists(path))using(var icon=Image.FromFile(path))return new Bitmap(icon);
                }
                foreach (string suffix in new[]{".targetsize-96_altform-unplated", ".targetsize-64_altform-unplated", ".targetsize-48_altform-unplated", ".scale-200", ""}) {
                    string path = stem+suffix+".png";
                    if (File.Exists(path)) using (var icon = Image.FromFile(path)) return new Bitmap(icon);
                }
            } catch { } finally { Release(item); Release(apps); Release(shell); }
            return null;
        }

        public static Bitmap GetIcon(bool shellApp, string target, bool extraLarge,bool jumbo=false) {
            if (shellApp && extraLarge && target.Contains("!")) {
                var package = PackageIcon(target,jumbo);
                if (package != null) return package;
            }
            IntPtr id = IntPtr.Zero;
            ShellFileInfo info = new ShellFileInfo();
            uint size = (uint) Marshal.SizeOf(typeof(ShellFileInfo));
            ShellImageList images = null;
            try {
                uint a;
                if (shellApp && SHParseDisplayName(SystemIconsCatalog.ParsingName(target), IntPtr.Zero, out id, 0, out a) != 0) return null;
                if (extraLarge) {
                    IntPtr result = shellApp ? ShIdInfo(id, 0, out info, size, 0x4000 | 0x8) : ShInfo(target, 0, out info, size, 0x4000);
                    Guid iid = typeof(ShellImageList).GUID;
                    if (result != IntPtr.Zero && SHGetImageList(jumbo?4:2, ref iid, out images) == 0 && images != null && images.GetIcon(info.Index, 1, out info.Icon) == 0 && info.Icon != IntPtr.Zero)
                        using (var icon = Icon.FromHandle(info.Icon)) {
                            var pixels=icon.ToBitmap();
                            if(!jumbo)return pixels;
                            // Some legacy apps supply a 32px glyph in the corner of an empty jumbo tile.
                            for(int y=0;y<pixels.Height;y+=8)for(int x=0;x<pixels.Width;x+=8)
                                if((x>pixels.Width*2/3 || y>pixels.Height*2/3) && pixels.GetPixel(x,y).A>60)return pixels;
                            pixels.Dispose();return null;
                        }
                    if(jumbo)return null;
                    if (info.Icon != IntPtr.Zero) { DestroyIcon(info.Icon); info.Icon = IntPtr.Zero; }
                }
                if (shellApp) ShIdInfo(id, 0, out info, size, 0x100 | 0x8);
                else ShInfo(target, 0, out info, size, 0x100);
                if (info.Icon != IntPtr.Zero) using (var icon = Icon.FromHandle(info.Icon)) return icon.ToBitmap();
            } catch { }
            finally { if (info.Icon != IntPtr.Zero) DestroyIcon(info.Icon); if (id != IntPtr.Zero) Marshal.FreeCoTaskMem(id); if (images != null) Marshal.ReleaseComObject(images); }
            return null;
        }

        public static void Present(Form form) {
            if (!form.Visible) form.Show();
            // A quiet startup with STARTF_USESHOWWINDOW can suppress the first Show even
            // though WinForms has already set Visible. Check the native window too.
            if (!IsWindowVisible(form.Handle)) ShowWindow(form.Handle,5);
            if (form.WindowState == FormWindowState.Minimized) ShowWindow(form.Handle,9); // SW_RESTORE retains maximized placement.
            if (!(form is QuickControls) && !(form is Catalog && ((Catalog)form).IsLauncher) &&
                !Screen.AllScreens.Any(s => LiveArea(s).IntersectsWith(form.Bounds)) && form.WindowState == FormWindowState.Normal) {
                var work = LiveArea(Screen.FromPoint(Cursor.Position));
                form.Location = new Point(work.X+Math.Max(0,(work.Width-form.Width)/2),work.Y+Math.Max(0,(work.Height-form.Height)/2));
            }
            form.Activate(); form.BringToFront();
        }
        internal static string PackagedLinkId(string path) {
            if (!Store.Same(Path.GetExtension(path),".lnk")) return null;
            object shell = null, folder = null, item = null;
            try {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                folder = ShellCall(shell,"NameSpace",Path.GetDirectoryName(path));
                item = ShellCall(folder,"ParseName",Path.GetFileName(path));
                string id = ShellCall(item,"ExtendedProperty","System.Link.TargetParsingPath") as string;
                return !String.IsNullOrEmpty(id) && id.Contains("!") && !Path.IsPathRooted(id) ? id : null;
            } catch { return null; } finally { Release(item); Release(folder); Release(shell); }
        }
        private static bool ActivateExisting(string exe,string id) {
            if (exe == null && id == null) return false;
            var rules = new[] { new HideApp { Executable = exe, AppId = id } };
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr window,IntPtr unused) {
                if (!IsWindowVisible(window) || GetWindow(window,4) != IntPtr.Zero || (GetWindowLong(window,-20) & 0x80) != 0) return true;
                uint pid; GetWindowThreadProcessId(window,out pid);
                if (!ProcessMatches(pid,rules,id != null)) return true;
                found = window; return false;
            },IntPtr.Zero);
            if (found == IntPtr.Zero) return false;
            if (IsIconic(found)) ShowWindowAsync(found,9);
            SetForegroundWindow(found);
            return true;
        }
        public static void Open(Entry e) {
            string path = e.ShellApp ? e.Target : Store.LaunchPath(e);
            if (e.ShellApp && path.Contains("!") && ActivateExisting(null,path)) return;
            if (!e.ShellApp && !e.Folder && Store.Same(Path.GetExtension(path),".lnk")) {
                object shell = null;
                try {
                    shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                    string args, target = ReadLink(shell,path,out args);
                    if (String.IsNullOrWhiteSpace(args) && ActivateExisting(ExecutablePath(target),target == null ? PackagedLinkId(path) : null)) return;
                } finally { Release(shell); }
            } else if (!e.ShellApp && !e.Folder && ActivateExisting(ExecutablePath(path),null)) return;
            Open(e.ShellApp,path);
        }
        public static void Open(bool shell, string path) {
            if (shell && SystemIconsCatalog.Known(path)) Run(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"shell:::"+path);
            else if (shell) Run(SystemIconsCatalog.ParsingName(path), "");
            else {
                if (!Store.Exists(path)) throw new IOException("找不到项目：" + path);
                using (Process.Start(new ProcessStartInfo(path) { WorkingDirectory = Path.GetDirectoryName(path), UseShellExecute = true })) { }
            }
        }
        public static void Run(string file, string args) {
            using (Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true })) { }
        }
        public static void ShowFolder(string path) { Run("explorer.exe", Quote(path)); }
        public static string Quote(string path) { return "\"" + path.TrimEnd('\\') + "\""; }

        private static readonly object AppListGate = new object();
        private sealed class AppScan { public Task<List<AppItem>> Task; public DateTime ReadAt; }
        private static readonly AppScan allApps = new AppScan(), catalogApps = new AppScan();

        // A menu change should invalidate the index, not start Explorer enumerations
        // when nobody can see the results. An older in-flight scan must not repopulate it.
        internal static void InvalidateAppLists() {
            lock(AppListGate) { allApps.Task=null;catalogApps.Task=null; }
        }
        internal static void ReleaseIdleCaches() {
            lock(AppListGate) {
                if(allApps.Task!=null && allApps.Task.IsCompleted)allApps.Task=null;
                // Keep the small list of identities within the existing 30 s reuse
                // window, not the form or its bitmaps. Repeated opens need no scan.
                if(catalogApps.Task!=null && catalogApps.Task.IsCompleted && DateTime.UtcNow-catalogApps.ReadAt>=TimeSpan.FromSeconds(30))catalogApps.Task=null;
            }
            foreach(var bitmap in pinIcons.Values)bitmap.Dispose();
            pinIcons.Clear();
            BufferedGraphicsManager.Current.Invalidate();
        }

        public static Task<List<AppItem>> GetAppsAsync(bool refresh = false,bool catalog = false) {
            var scan = catalog ? catalogApps : allApps;
            lock (AppListGate) {
                if (scan.Task != null && (!scan.Task.IsCompleted || (!refresh && DateTime.UtcNow - scan.ReadAt < TimeSpan.FromSeconds(30))))
                    return scan.Task;
                var completion = new TaskCompletionSource<List<AppItem>>();
                scan.Task = completion.Task;
                StartShellWorker(delegate {
                    try {
                        var apps = GetApps(catalog);
                        lock (AppListGate) if(scan.Task==completion.Task)scan.ReadAt = DateTime.UtcNow;
                        completion.SetResult(apps);
                    } catch (Exception e) {
                        lock (AppListGate) if(scan.Task==completion.Task)scan.Task = null;
                        completion.SetException(e);
                    }
                });
                return completion.Task;
            }
        }

        public static void StartShellWorker(System.Threading.ThreadStart work) {
            var thread = new System.Threading.Thread(work);
            thread.IsBackground = true;
            thread.Priority = System.Threading.ThreadPriority.BelowNormal;
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.Start();
        }

        public static List<AppItem> GetApps(bool catalog = false) {
            var apps = new List<AppItem>();
            var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            object shell = null, ns = null, list = null, links = null;
            try {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                ns = ShellCall(shell,"NameSpace","shell:AppsFolder");
                if (ns != null) {
                    list = ShellCall(ns,"Items");
                    int count = (int)ShellProperty(list,"Count");
                    for (int i = 0; i < count; ++i) {
                        object x = null;
                        try {
                            x = ShellCall(list,"Item",i);
                            if (x == null) continue;
                            string name = (string)ShellProperty(x,"Name"), id = (string)ShellProperty(x,"Path");
                            if (String.IsNullOrWhiteSpace(name) || String.IsNullOrWhiteSpace(id) || !catalog && IgnoreName(name)) continue;
                            string resolved = ShellCall(x,"ExtendedProperty","System.Link.TargetParsingPath") as string;
                            if (String.IsNullOrWhiteSpace(resolved)) resolved = KnownFolderTarget(id);
                            string package = id.Contains("!") ? id : null;
                            if (!catalog && (IsWindowsApp(id,resolved) || (resolved != null && Path.IsPathRooted(resolved) && !LaunchExtension(resolved)))) continue;
                            string exe = ExecutablePath(resolved ?? id);
                            var item = new AppItem { Name = name, Target = id, Executable = exe, AppId = package };
                            if (File.Exists(id)) {
                                if (!LaunchExtension(id) || String.Equals(Path.GetExtension(id),".url",StringComparison.OrdinalIgnoreCase) && !IsGameShortcut(id)) continue;
                                item.Source = "开始菜单";
                            } else if (!Path.IsPathRooted(id) && (!id.Contains("://") || IsGameLink(id))) {
                                item.ShellApp = true; item.Source = "Windows 应用";
                            } else continue;
                            if (targets.Add(id) && (catalog || names.Add(name))) apps.Add(item);
                        } catch { } finally { Release(x); }
                    }
                }
            } catch { } finally { Release(list); Release(ns); Release(shell); }

            try { links = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); } catch { }
            // Keep both shell identities and filesystem shortcuts so existing category keys can still resolve.
            if (catalog) targets.Clear();
            try { foreach (var root in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms }) {
                string dir = Environment.GetFolderPath(root);
                foreach (string file in MenuFiles(dir)) {
                    string name = Path.GetFileNameWithoutExtension(file);
                    if (!LaunchExtension(file) || !catalog && (IgnoreName(name) || names.Contains(name))) continue;
                    string relative = file.Substring(dir.Length).TrimStart('\\');
                    string group = relative.Split('\\')[0];
                    if (!catalog && new[] { "Windows Tools", "Windows Accessories", "Windows Administrative Tools", "Administrative Tools", "System Tools", "Windows System", "Windows PowerShell", "Accessibility", "Maintenance" }.Contains(group,StringComparer.OrdinalIgnoreCase)) continue;
                    string arguments, resolved = ReadLink(links,file,out arguments);
                    bool url = String.Equals(Path.GetExtension(file),".url",StringComparison.OrdinalIgnoreCase);
                    var game = url ? ReadGameShortcut(file) : null;
                    if (url && game == null) continue;
                    if (!catalog && IsWindowsApp(file,resolved) || (resolved != null && Path.IsPathRooted(resolved) && !LaunchExtension(resolved))) continue;
                    var exe = ExecutablePath(resolved ?? file);
                    if (targets.Add(file) && (catalog || names.Add(name))) apps.Add(new AppItem { Name = name, Target = file, Source = "开始菜单", Executable = exe,
                        ShortcutIdentity = game ?? ShortcutIdentity(exe,arguments) });
                }
            } } finally { Release(links); }
            foreach (var key in new[] { Registry.CurrentUser, Registry.LocalMachine }) foreach (var prefix in new[] { @"SOFTWARE", @"SOFTWARE\WOW6432Node" }) {
                try {
                    using (var paths = key.OpenSubKey(prefix + @"\Microsoft\Windows\CurrentVersion\App Paths")) {
                        if (paths == null) continue;
                        foreach (string app in paths.GetSubKeyNames()) using (var registration = paths.OpenSubKey(app)) {
                            string target = Environment.ExpandEnvironmentVariables((registration == null ? null : registration.GetValue(null) as string) ?? "").Trim().Trim('"');
                            if (!File.Exists(target) || ExecutablePath(target) == null || !catalog && IsWindowsApp(app,target)) continue;
                            string name = FileVersionInfo.GetVersionInfo(target).FileDescription;
                            if (String.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(app);
                            name = name.Trim();
                            if ((catalog || !IgnoreName(name)) && targets.Add(target) && (catalog || names.Add(name))) apps.Add(new AppItem { Name = name, Target = target, Source = "已注册程序", Executable = target });
                        }
                    }
                } catch { }
            }
            return apps.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private static bool IgnoreName(string name) {
            return name.Equals(Store.Product,StringComparison.OrdinalIgnoreCase) || name.IndexOf("uninstall",StringComparison.OrdinalIgnoreCase) >= 0 || name.Contains("卸载");
        }

        internal static string ReadLink(object shell, string path) {
            string arguments;
            return ReadLink(shell,path,out arguments);
        }

        internal static string ReadLink(object shell,string path,out string arguments) {
            arguments = "";
            if (shell == null || !String.Equals(Path.GetExtension(path),".lnk",StringComparison.OrdinalIgnoreCase)) return null;
            object link = null;
            try {
                link = ShellCall(shell,"CreateShortcut",path);
                string target = ShellProperty(link,"TargetPath") as string;
                arguments = ShellProperty(link,"Arguments") as string ?? "";
                if (String.IsNullOrWhiteSpace(target)) return null;
                target = Environment.ExpandEnvironmentVariables(target);
                if (Store.Within(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Installer"),target))
                    return InstalledShortcutTarget(path) ?? target;
                return target;
            } catch { return null; } finally { Release(link); }
        }

        private static string InstalledShortcutTarget(string shortcut) {
            // Inspect installer registration without running or repairing the installed app.
            var product = new StringBuilder(39); var feature = new StringBuilder(256); var component = new StringBuilder(39);
            if (MsiGetShortcutTarget(shortcut,product,feature,component) != 0) return null;
            var path = new StringBuilder(32768); uint length = (uint)path.Capacity;
            return MsiGetComponentPath(product.ToString(),component.ToString(),path,ref length) == 3 ? ExecutablePath(path.ToString()) : null;
        }

        private static string KnownFolderTarget(string id) {
            int end = id.IndexOf('}');
            if (!id.StartsWith("{",StringComparison.Ordinal) || end < 0 || id.Length <= end+2 || id[end+1] != '\\') return null;
            string suffix = id.Substring(end+2), root = null;
            switch (id.Substring(0,end+1).ToUpperInvariant()) {
                case "{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}": root = Environment.SystemDirectory; break;
                case "{D65231B0-B2F1-4857-A4CE-A8E7C6EA7D27}": root = Environment.GetFolderPath(Environment.SpecialFolder.SystemX86); break;
                case "{F38BF404-1D43-42F2-9305-67DE0B28FC23}": root = Environment.GetFolderPath(Environment.SpecialFolder.Windows); break;
                case "{6D809377-6AF0-444B-8957-A3773F02200E}": root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles); break;
                case "{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}": root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86); break;
                case "{F1B32785-6FBA-4FCF-9D55-7B8E7F157091}": root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); break;
            }
            return root == null ? null : Path.Combine(root,suffix);
        }

        internal static bool IsGameLink(string url) {
            return url != null && (url.StartsWith("steam://rungameid/",StringComparison.OrdinalIgnoreCase) || url.StartsWith("com.epicgames.launcher://",StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsGameShortcut(string path) {
            return ReadGameShortcut(path) != null;
        }

        internal static string ReadGameShortcut(string path) {
            try { return File.ReadLines(path).Take(32).Where(line => line.StartsWith("URL=",StringComparison.OrdinalIgnoreCase))
                .Select(line => line.Substring(4).Trim()).FirstOrDefault(IsGameLink); }
            catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
        }

        internal static string ShortcutIdentity(string exe,string arguments) {
            return exe == null ? null : exe.ToUpperInvariant() + "\n" + (arguments ?? "").Trim();
        }

        internal static bool IsPackagedPath(string path) {
            if (String.IsNullOrEmpty(path) || !Path.IsPathRooted(path)) return false;
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            return programFiles.Length != 0 && Store.Within(Path.Combine(programFiles,"WindowsApps"),path);
        }

        internal static bool IsWindowsApp(string id,string resolved) {
            if (String.Equals(id,"MSEdge",StringComparison.OrdinalIgnoreCase) || String.Equals(id,"Microsoft.SkyDrive.Desktop",StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith("Microsoft.Windows.",StringComparison.OrdinalIgnoreCase) && !id.Contains("!") || id.StartsWith("::{",StringComparison.OrdinalIgnoreCase)) return true;
            int bang = id.IndexOf('!');
            if (bang > 0) {
                string family = id.Substring(0,bang);
                int underscore = family.LastIndexOf('_');
                string package = underscore > 0 ? family.Substring(0,underscore) : family;
                if (family.EndsWith("_cw5n1h2txyewy",StringComparison.OrdinalIgnoreCase) || InBoxPackages.Contains(package)) return true;
            }
            string path = resolved ?? KnownFolderTarget(id) ?? id;
            if (!Path.IsPathRooted(path)) return false;
            if (Store.Within(Environment.GetFolderPath(Environment.SpecialFolder.Windows),path) ||
                String.Equals(Path.GetFileName(path),"msedge.exe",StringComparison.OrdinalIgnoreCase) ||
                String.Equals(Path.GetFileName(path),"OneDrive.exe",StringComparison.OrdinalIgnoreCase)) return true;
            foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }) {
                string root = Environment.GetFolderPath(folder);
                if (String.IsNullOrEmpty(root) || !Store.Within(root,path) || path.Length <= root.Length) continue;
                var parts = path.Substring(root.Length).TrimStart('\\').Split('\\');
                if (new[] { "Windows Media Player", "Windows Mail", "Windows Defender", "Internet Explorer" }.Contains(parts[0],StringComparer.OrdinalIgnoreCase)) return true;
                if (parts.Length > 1 && String.Equals(parts[0],"WindowsApps",StringComparison.OrdinalIgnoreCase)) {
                    int underscore = parts[1].IndexOf('_');
                    if (underscore > 0 && InBoxPackages.Contains(parts[1].Substring(0,underscore))) return true;
                }
            }
            return false;
        }

        public static string ExecutablePath(string path) {
            if (String.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path) || !String.Equals(Path.GetExtension(path),".exe",StringComparison.OrdinalIgnoreCase)) return null;
            try { return Path.GetFullPath(path); } catch { return null; }
        }

        internal static bool LaunchExtension(string path) {
            return new[] { ".lnk", ".appref-ms", ".exe", ".url" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
        }
        private static IEnumerable<string> MenuFiles(string dir) {
            if (String.IsNullOrWhiteSpace(dir)) yield break;
            string[] files, children;
            try { files = Directory.GetFiles(dir); children = Directory.GetDirectories(dir); }
            catch { yield break; }
            foreach (string f in files) yield return f;
            foreach (string child in children) {
                if (String.Equals(Path.GetFileName(child), "Startup", StringComparison.OrdinalIgnoreCase)) continue;
                try { if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                foreach (string f in MenuFiles(child)) yield return f;
            }
        }
        internal static void Release(object x) { if (x != null && Marshal.IsComObject(x)) Marshal.FinalReleaseComObject(x); }

        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window,uint flags);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        internal static bool PointerPressed() {
            return Control.MouseButtons!=MouseButtons.None || GetAsyncKeyState(1)<0 || GetAsyncKeyState(2)<0 || GetAsyncKeyState(4)<0;
        }
        internal static bool OnDesktop(Point point) {
            IntPtr hit=WindowFromPoint(point), shell=GetShellWindow();
            if(hit==IntPtr.Zero || shell==IntPtr.Zero)return false;
            uint pid,explorer;GetWindowThreadProcessId(hit,out pid);GetWindowThreadProcessId(shell,out explorer);
            if(pid!=explorer)return false;
            var name=new StringBuilder(64);
            var root=GetAncestor(hit,2);
            GetClassName(root,name,name.Capacity);
            if(root!=shell && name.ToString()!="WorkerW")return false;
            var view=FindWindowEx(root,IntPtr.Zero,"SHELLDLL_DefView",null);
            return view!=IntPtr.Zero && (hit==view || hit==FindWindowEx(view,IntPtr.Zero,"SysListView32",null));
        }

        [StructLayout(LayoutKind.Sequential)] private struct Edges { public int Left,Top,Right,Bottom; }
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window,out Edges rect);
        [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
        [StructLayout(LayoutKind.Sequential)] private struct Placement {
            public int Length,Flags,Show;
            public Point Min,Max;
            public Edges Normal;
        }
        [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr window,ref Placement placement);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window,uint flags);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Point point,uint flags);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window,int attribute,out int value,int size);

        internal static bool MaximizedOnScreen(IntPtr window,IntPtr monitor,Rectangle bounds,Rectangle work,bool restoring=false) {
            if(!IsWindowVisible(window))return false;
            bool iconic=IsIconic(window);
            if(iconic && !restoring)return false;
            // Skip tooltips, menus, the Dock and non-activating wallpaper/overlay windows.
            if((GetWindowLong(window,-20)&0x08000080)!=0)return false;
            Edges rect;
            if(!GetWindowRect(window,out rect))return false;
            bool full=rect.Left<=bounds.Left && rect.Top<=bounds.Top && rect.Right>=bounds.Right && rect.Bottom>=bounds.Bottom;
            if(!full) {
                if(MonitorFromWindow(window,0)!=monitor)return false;
                // During taskbar restore the animation may start before WS_MAXIMIZE is set.
                if(!IsZoomed(window) && !(rect.Left==work.Left && rect.Top==work.Top && rect.Right==work.Right && rect.Bottom==work.Bottom)) {
                    if(!restoring)return false;
                    var state=new Placement { Length=Marshal.SizeOf(typeof(Placement)) };
                    if(!GetWindowPlacement(window,ref state) || (state.Flags&2)==0)return false;
                }
            }
            int cloaked;
            if(DwmGetWindowAttribute(window,14,out cloaked,4)==0 && cloaked!=0)return false;
            var kind=new StringBuilder(80);GetClassName(window,kind,kind.Capacity);
            switch(kind.ToString()) {
                case "Progman":case "WorkerW":case "Shell_TrayWnd":case "Shell_SecondaryTrayWnd":
                case "#32768":case "Xaml_WindowedPopupClass":case "Windows.UI.Composition.DesktopWindowContentBridge":return false;
            }
            return window!=GetShellWindow();
        }
        internal static bool ExpandingOnPrimary(IntPtr window,bool restoring) {
            var screen=Screen.PrimaryScreen;
            return MaximizedOnScreen(window,MonitorFromPoint(screen.Bounds.Location,0),screen.Bounds,LiveArea(screen),restoring);
        }
        internal static bool HasMaximizedWindow(Screen screen,ref IntPtr covering) {
            var bounds=screen.Bounds;var work=LiveArea(screen);
            var monitor=MonitorFromPoint(bounds.Location,0);
            // While gaming, most events are for overlays or unrelated windows.
            // Validate the known covering window before enumerating the desktop.
            if(covering!=IntPtr.Zero && MaximizedOnScreen(covering,monitor,bounds,work))return true;
            IntPtr found=IntPtr.Zero;
            EnumWindows(delegate(IntPtr window,IntPtr arg){
                if(!MaximizedOnScreen(window,monitor,bounds,work))return true;
                found=window;return false;
            },IntPtr.Zero);
            covering=found;return found!=IntPtr.Zero;
        }
        internal static void PlaceOnTaskbar(IntPtr window) {
            // Transparent taskbars still intercept clicks in the optional overlap mode.
            SetWindowPos(window,new IntPtr(-1),0,0,0,0,0x0213);
        }
        public static void PlaceAboveDesktop(IntPtr window) {
            if((GetWindowLong(window,-20)&8)!=0)SetWindowPos(window,new IntPtr(-2),0,0,0,0,0x0213);
            IntPtr shell = GetShellWindow();
            if (shell == IntPtr.Zero) return;
            IntPtr desktop = shell;
            // Explorer can put the desktop icons on a separate WorkerW instead of Progman.
            uint shellPid; GetWindowThreadProcessId(shell,out shellPid);
            for (IntPtr worker = FindWindowEx(IntPtr.Zero,IntPtr.Zero,"WorkerW",null); worker != IntPtr.Zero;
                worker = FindWindowEx(IntPtr.Zero,worker,"WorkerW",null)) {
                uint pid; GetWindowThreadProcessId(worker,out pid);
                if (pid == shellPid && IsWindowVisible(worker) && FindWindowEx(worker,IntPtr.Zero,"SHELLDLL_DefView",null) != IntPtr.Zero) { desktop = worker; break; }
            }
            IntPtr above = GetWindow(desktop,3); // GW_HWNDPREV
            if (above == window) return;
            if (above == IntPtr.Zero || (GetWindowLong(above,-20) & 8) != 0) above = new IntPtr(-2); // HWND_NOTOPMOST
            // Using an actual neighbor keeps the Dock below existing application windows, even when it reappears.
            SetWindowPos(window,above,0,0,0,0,0x0213); // NOMOVE | NOSIZE | NOACTIVATE | NOOWNERZORDER
        }

        public static bool? ForegroundMatches(IList<HideApp> rules) {
            IntPtr window = GetForegroundWindow();
            if (window == IntPtr.Zero) return null;
            uint pid; GetWindowThreadProcessId(window,out pid);
            bool useAppId = rules.Any(rule => rule != null && !String.IsNullOrEmpty(rule.AppId));
            if (ProcessMatches(pid,rules,useAppId)) return true;
            // Some Store apps put their actual app window inside a Windows frame process.
            var titleClass = new StringBuilder(48);
            GetClassName(window,titleClass,titleClass.Capacity);
            if (titleClass.ToString() != "ApplicationFrameWindow") return false;
            bool matched = false;
            EnumChildWindows(window,delegate(IntPtr child,IntPtr arg) {
                uint childPid; GetWindowThreadProcessId(child,out childPid);
                if (childPid != pid && ProcessMatches(childPid,rules,useAppId)) { matched = true; return false; }
                return true;
            },IntPtr.Zero);
            return matched;
        }

        private static bool ProcessMatches(uint pid,IList<HideApp> rules,bool useAppId) {
            if (pid == 0) return false;
            IntPtr process = OpenProcess(0x1000,false,pid);
            if (process == IntPtr.Zero) return false;
            try {
                var path = new StringBuilder(1024); int capacity = path.Capacity;
                string exe = QueryFullProcessImageName(process,0,path,ref capacity) ? path.ToString() : null;
                if (Matches(rules,exe,null)) return true;
                if (!useAppId) return false;
                uint idLength = 256; var id = new StringBuilder((int)idLength);
                int result = GetApplicationUserModelId(process,ref idLength,id);
                if (result == 122 && idLength <= 4096) {
                    id = new StringBuilder((int)idLength);
                    return GetApplicationUserModelId(process,ref idLength,id) == 0 && Matches(rules,null,id.ToString());
                }
                return result == 0 && Matches(rules,null,id.ToString());
            } finally { CloseHandle(process); }
        }

        internal static bool Matches(IEnumerable<HideApp> rules,string executable,string appId) {
            return rules.Any(rule => rule != null && ((!String.IsNullOrEmpty(executable) && Store.Same(rule.Executable,executable)) ||
                (!String.IsNullOrEmpty(appId) && Store.Same(rule.AppId,appId))));
        }

        public sealed class ForegroundWatch : IDisposable {
            private readonly EventProc callback;
            private readonly List<IntPtr> hooks=new List<IntPtr>();
            private readonly Action action;
            private readonly Action<IntPtr,bool> layout;
            public bool TracksLayout {get{return layout!=null;}}
            public ForegroundWatch(Action changed,Action<IntPtr,bool> layoutChanged) {
                action = changed;layout=layoutChanged;
                callback = Changed;
                Listen(3,3);Listen(0x20,0x20);
                if(layout!=null) {
                    Listen(0x16,0x17); // minimize/restore
                    Listen(0x8001,0x8003); // destroy, show, hide
                    Listen(0x800b,0x800b); // resize, maximize and borderless fullscreen
                    Listen(0x8017,0x8018); // virtual desktop cloak/uncloak
                }
            }
            private void Listen(uint first,uint last) {
                var hook=SetWinEventHook(first,last,IntPtr.Zero,callback,0,0,0);
                if(hook!=IntPtr.Zero)hooks.Add(hook);
            }
            private void Changed(IntPtr hook, uint evt, IntPtr wnd, int obj, int child, uint thread, uint time) {
                if(evt==3 || evt==0x20){
                    if(evt==3 && wnd!=IntPtr.Zero && layout!=null && IsIconic(wnd))layout(wnd,true);
                    action();return;
                }
                if(obj!=0 || child!=0 || wnd==IntPtr.Zero)return;
                // The window can already be gone by the time its destroy event arrives.
                if(evt==0x8001 && wnd!=Covering)return;
                if(evt!=0x8001 && (GetAncestor(wnd,2)!=wnd || (GetWindowLong(wnd,-20)&0x08000080)!=0))return;
                layout(wnd,evt==0x17);
            }
            internal IntPtr Covering;
            public void Dispose() {foreach(var hook in hooks)UnhookWinEvent(hook);hooks.Clear();}
        }

        public static bool AutoStart() {
            using (var key = Registry.CurrentUser.OpenSubKey(Store.RunKey)) return key != null && key.GetValue(Store.RunName) != null;
        }
        public static void AutoStart(bool enabled, string exe) {
            using (var key = Registry.CurrentUser.CreateSubKey(Store.RunKey)) {
                if (enabled) key.SetValue(Store.RunName, Quote(exe) + " --quiet");
                else key.DeleteValue(Store.RunName, false);
            }
        }
    }
}
