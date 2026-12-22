using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DeskHarbor {
    internal static class Setup {
        private const string Marker = ".deskharbor-install";
        private const string Identity = "DeskHarbor.Personal/v1";
        private static string Self { get { return Application.ExecutablePath; } }
        private static string DefaultPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs",Store.Product); } }
        private static string StartLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),Store.Product + ".lnk"); } }

        [STAThread] public static int Main(string[] args) {
            Windows.InitDpi(); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            try {
                if (args.Length == 2 && args[0] == "--worker") {
                    int pid; if (!Int32.TryParse(args[1],out pid)) return 1;
                    try { using(var p = Process.GetProcessById(pid)) if (!p.WaitForExit(15000)) throw new IOException("卸载启动超时，请重试。"); } catch (ArgumentException) { }
                    try { WithSetupLock(Uninstall); } finally { ScheduleSelfRemoval(); }
                    return 0;
                }
                if (args.Contains("--uninstall")) { RequestUninstall(); return 0; }
                if (args.Length == 2 && args[0] == "--install") { Install(args[1], InstalledPath() != null && Windows.AutoStart()); return 0; }
                using(var dialog = new Wizard(InstalledPath() ?? DefaultPath)) Application.Run(dialog);
                return 0;
            } catch(Exception e) {
                if (args.Length == 0 || args[0] != "--install") MessageBox.Show(e.Message,Store.Product,MessageBoxButtons.OK,MessageBoxIcon.Warning);
                else Console.Error.WriteLine(e.Message);
                return 1;
            }
        }

        public static string InstalledPath() {
            using(var k = Registry.CurrentUser.OpenSubKey(Store.RegistryKey)) return k == null ? null : k.GetValue("InstallLocation") as string;
        }

        private static void WithSetupLock(Action action) {
            using(var m = new Mutex(false,Store.InstallerMutex)) {
                if (!Store.Acquire(m,0)) throw new IOException("安装或卸载已在进行中，请稍后重试。");
                try { action(); } finally { m.ReleaseMutex(); }
            }
        }

        private static void WithAppStopped(Action action) {
            using (var m = new Mutex(false,Store.InstanceMutex)) {
                if (!Store.Acquire(m,0)) {
                    try { using(var evt = EventWaitHandle.OpenExisting(Store.StopEvent)) evt.Set(); } catch (WaitHandleCannotBeOpenedException) { }
                    if (!Store.Acquire(m,10000)) throw new IOException("请先从托盘图标退出 " + Store.Product + "，再重试。");
                }
                try { action(); } finally { m.ReleaseMutex(); }
            }
        }

        public static string CheckLocation(string value) {
            string entered = Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'));
            if (!Path.IsPathRooted(entered) || entered.StartsWith(@"\\",StringComparison.Ordinal) || entered.Length < 3 || entered[1] != ':' || (entered[2] != '\\' && entered[2] != '/'))
                throw new IOException("请选择本机磁盘上的完整安装路径。");
            string dest = Path.GetFullPath(entered).TrimEnd('\\');
            if (dest.Length <= 3 || Store.Within(Store.Data,dest) || Store.Within(dest,Store.Data) || Store.Within(Store.Desktop,dest) ||
                Store.Within(dest,Store.Desktop) || Store.Within(Environment.GetFolderPath(Environment.SpecialFolder.Windows),dest))
                throw new IOException("请选择一个专用目录，例如 D:\\应用\\" + Store.Product + "。不能使用系统目录、桌面或数据目录。");
            string previous = InstalledPath();
            if (previous != null && !Store.Same(previous,dest)) throw new IOException(Store.Product + " 已安装在：\n"+previous+"\n如需更改位置，请先卸载当前版本。");
            if (Directory.Exists(dest) && !Owns(dest) && Directory.EnumerateFileSystemEntries(dest).Any())
                throw new IOException("请选择空目录或一个尚未创建的新目录。");
            if (File.Exists(dest)) throw new IOException("安装路径与同名文件冲突。");
            return dest;
        }

        private static bool Owns(string dir) {
            return Directory.Exists(dir) && (File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0 && File.Exists(Path.Combine(dir,Marker)) && File.ReadAllText(Path.Combine(dir,Marker)) == Identity;
        }

        public static void Install(string value,bool startup) {
            WithSetupLock(() => WithAppStopped(delegate {
                string dir = CheckLocation(value);
                var store = new Store();
                string settings = Path.Combine(Store.Data,"settings.xml");
                if (File.Exists(settings)) File.Copy(settings,Path.Combine(Store.Data,"settings.before-upgrade.xml"),true);
                Directory.CreateDirectory(dir);
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) throw new IOException("请选择普通文件夹作为安装位置。");
                string exe = Path.Combine(dir,Store.ExeName), setup = Path.Combine(dir,Store.SetupName);
                File.WriteAllText(Path.Combine(dir,Marker),Identity);
                Put(exe,delegate(Stream f) { using(var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("DeskHarbor.Payload")) { if (payload == null) throw new IOException("安装包不完整。"); payload.CopyTo(f); } });
                if (!Store.Same(Self,setup)) Put(setup,delegate(Stream f) { using(var source = File.OpenRead(Self)) source.CopyTo(f); });
                using(var key = Registry.CurrentUser.CreateSubKey(Store.RegistryKey)) {
                    key.SetValue("DisplayName",Store.Product); key.SetValue("DisplayVersion",Application.ProductVersion); key.SetValue("InstallLocation",dir);
                    key.SetValue("DisplayIcon",exe); key.SetValue("UninstallString",Windows.Quote(setup) + " --uninstall");
                    key.SetValue("NoModify",1,RegistryValueKind.DWord); key.SetValue("NoRepair",1,RegistryValueKind.DWord);
                }
                if (!File.Exists(settings)) store.Save();
                if (!HasCollectedLauncher(store,exe)) Link(Store.DesktopLink,exe);
                Link(StartLink,exe);
                Windows.AutoStart(startup,exe);
                RetireOldVersion(dir);
            }));
        }

        private static void RetireOldVersion(string dir) {
            const string oldName = "桌面港湾";
            string oldExe = Path.Combine(dir,"DeskHarbor.exe");
            if (!File.Exists(oldExe) || FileVersionInfo.GetVersionInfo(oldExe).ProductName != oldName) return;
            foreach (string link in new[] { Store.DesktopLink, StartLink }) {
                string oldLink = Path.Combine(Path.GetDirectoryName(link),oldName + ".lnk");
                if (File.Exists(oldLink) && LinkMatches(oldLink,oldExe)) File.Delete(oldLink);
            }
            File.Delete(oldExe);
            string oldSetup = Path.Combine(dir,"DeskHarbor-Setup.exe");
            if (File.Exists(oldSetup) && FileVersionInfo.GetVersionInfo(oldSetup).ProductName == oldName) File.Delete(oldSetup);
        }

        private static void Put(string target,Action<Stream> payload) {
            string tmp = target + ".installing";
            try {
                using(var f = new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) { payload(f); f.Flush(true); }
                if (File.Exists(target)) File.Replace(tmp,target,null,true); else File.Move(tmp,target);
            } finally { if (File.Exists(tmp)) try { File.Delete(tmp); } catch { } }
        }

        internal static bool HasCollectedLauncher(Store store,string exe) {
            // An upgrade must not recreate a second desktop icon while the original is in the vault.
            return store.Config.CatalogShortcuts.Concat(store.Config.Entries).Any(e => !e.HideInPlace && !e.Folder &&
                Store.Same(Path.GetDirectoryName(e.Home),store.Desk) &&
                Path.GetFileName(e.Home).StartsWith(Store.Product,StringComparison.OrdinalIgnoreCase) &&
                Store.Same(Path.GetExtension(e.Home),".lnk") && !String.IsNullOrEmpty(e.Held) &&
                Store.Within(store.Vault,e.Held) && File.Exists(e.Held) && LinkMatches(e.Held,exe));
        }

        internal static void Link(string desired, string exe) {
            Directory.CreateDirectory(Path.GetDirectoryName(desired));
            string path = desired;
            for (int i = 1; Directory.Exists(path) || (File.Exists(path) && !LinkMatches(path,exe)); ++i)
                path = Path.Combine(Path.GetDirectoryName(desired),Path.GetFileNameWithoutExtension(desired)+" ("+i+").lnk");
            object shell = null, shortcut = null;
            try {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); shortcut = ((dynamic)shell).CreateShortcut(path);
                dynamic link = shortcut; link.TargetPath = exe; link.WorkingDirectory = Path.GetDirectoryName(exe);
                link.Description = "打开 " + Store.Product; link.IconLocation = exe + ",0"; link.Save();
            } finally { Release(shortcut); Release(shell); }
        }

        internal static bool LinkMatches(string file,string exe) {
            object shell = null, shortcut = null;
            try { shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); shortcut = ((dynamic)shell).CreateShortcut(file); return Store.Same((string)((dynamic)shortcut).TargetPath,exe); }
            catch { return false; }
            finally { Release(shortcut); Release(shell); }
        }
        private static void Release(object value) { if (value != null && System.Runtime.InteropServices.Marshal.IsComObject(value)) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(value); }

        private static void RequestUninstall() {
            if (InstalledPath() == null) throw new IOException("没有找到 " + Store.Product + " 的安装记录。");
            if (MessageBox.Show("卸载前会把收起来的项目恢复到桌面，然后移除程序、设置和快捷方式。\n\n确定卸载 " + Store.Product + " 吗？",Store.Product,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            string temp = Path.Combine(Path.GetTempPath(),"DeskHarbor-remove-"+Guid.NewGuid().ToString("N")+".exe");
            File.Copy(Self,temp);
            try { Windows.Run(temp,"--worker " + Process.GetCurrentProcess().Id); }
            catch { File.Delete(temp); throw; }
        }

        private static void Uninstall() {
            WithAppStopped(delegate {
                string dir = InstalledPath();
                if (String.IsNullOrWhiteSpace(dir) || !Owns(dir)) throw new IOException("无法核对安装目录。已停止卸载。");
                var store = new Store();
                // Save disabled state before moving anything back, so relaunch after a failed uninstall won't collect again.
                store.Config.Enabled = false; store.Save();
                var errors = store.ApplyAll(true);
                if (errors.Count > 0) throw new IOException("卸载已暂停，程序和记录仍然保留。请处理下面的项目后重试：\n\n"+String.Join("\n",errors.Take(10)));
                store.VerifyVaultsEmpty();
                string exe = Path.Combine(dir,Store.ExeName);
                Windows.AutoStart(false,exe);
                RemoveLinks(Store.DesktopLink,exe); RemoveLinks(StartLink,exe);
                File.Delete(exe); File.Delete(Path.Combine(dir,Store.SetupName));
            foreach (string name in new[] { "initialized", "settings.xml.bak", "settings.xml.tmp", "settings.before-upgrade.xml", "settings.xml" }) File.Delete(Path.Combine(Store.Data,name));
                File.Delete(Path.Combine(dir,Marker));
                try { Directory.Delete(Store.Data,false); } catch (IOException) { }
                try { Directory.Delete(dir,false); } catch (IOException) { }
                Registry.CurrentUser.DeleteSubKeyTree(Store.RegistryKey,false);
            });
            MessageBox.Show("收纳项目已恢复到桌面，" + Store.Product + " 已卸载。",Store.Product,MessageBoxButtons.OK,MessageBoxIcon.Information);
        }

        private static void RemoveLinks(string desired,string exe) {
            string dir = Path.GetDirectoryName(desired), prefix = Path.GetFileNameWithoutExtension(desired);
            if(!Directory.Exists(dir))return;
            foreach (string lnk in Directory.GetFiles(dir,prefix+"*.lnk")) if (LinkMatches(lnk,exe)) File.Delete(lnk);
        }

        private static void ScheduleSelfRemoval() {
            string file = Self;
            if (!Store.Same(Path.GetDirectoryName(file),Path.GetTempPath().TrimEnd('\\')) || !Path.GetFileName(file).StartsWith("DeskHarbor-remove-",StringComparison.Ordinal)) return;
            const string script = "for ($i=0; $i -lt 100; $i++) { try { [IO.File]::Delete($env:DESKHARBOR_CLEAN_FILE); exit } catch { Start-Sleep -Milliseconds 200 } }";
            var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),@"System32\WindowsPowerShell\v1.0\powershell.exe"),"-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script))) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
            start.EnvironmentVariables["DESKHARBOR_CLEAN_FILE"] = file;
            using(Process.Start(start)) { }
        }

        private sealed class Wizard : Form {
            private readonly Label stage, title, description;
            private readonly TextBox path;
            private readonly Panel pathRow;
            private readonly CheckBox startup, launch;
            private readonly Button back, next, cancel;
            private int step;

            private readonly Steps stepsBar=new Steps {Dock=DockStyle.Bottom,Height=9};
            private readonly CoastBanner coast=new CoastBanner {Dock=DockStyle.Fill,Margin=new Padding(0,5,0,7)};
            public Wizard(string dest) {
                Ui.Form(this, Store.Product + " 安装向导", 640, 435); Icon = Icon.ExtractAssociatedIcon(Self);
                FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false;
                var bar = new Panel { Dock = DockStyle.Top, Height = Ui.Scale(this,new Size(0,84)).Height, Padding = new Padding(19,8,19,6), BackColor = Ui.Surface };
                var brand=Ui.Label(Store.Product + "  /  安装向导",Ui.Title,Ui.Ink);brand.Dock=DockStyle.Top;
                stage = Ui.Label("",Ui.Body,Ui.Muted);stage.Dock=DockStyle.Top;
                bar.Controls.Add(stage);bar.Controls.Add(brand);bar.Controls.Add(stepsBar);
                var footer = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Bottom, Height = Ui.Scale(this,new Size(0,55)).Height, Padding = new Padding(12,7,12,0), BackColor = Ui.Surface };
                cancel = Ui.Button("取消",false); next = Ui.Button("下一步",true); back = Ui.Button("上一步",false);
                footer.Controls.Add(cancel); footer.Controls.Add(next); footer.Controls.Add(back);
                cancel.Click += delegate { Close(); }; back.Click += delegate { --step; Render(); }; next.Click += delegate { Ui.Try(this,Advance); }; AcceptButton = next;
                var content = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(21,16,21,8), RowCount = 6, ColumnCount = 1 };
                for (int i = 0; i < 5; ++i) content.RowStyles.Add(new RowStyle(SizeType.AutoSize)); content.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                title = Ui.Label("",Ui.Title,Ui.Ink); content.Controls.Add(title,0,0);
                description = Ui.Label("",Ui.Body,Ui.Muted); description.MaximumSize = Ui.Scale(this,new Size(575,0)); description.Margin = new Padding(0,5,0,13); content.Controls.Add(description,0,1);
                pathRow = new Panel { Dock = DockStyle.Fill, Height = Ui.Scale(this,new Size(0,40)).Height, Margin = Padding.Empty };
                path = new TextBox { Text = dest, Dock = DockStyle.Fill, Font = Ui.Body };
                var browse = Ui.Button("浏览…",false); browse.Dock = DockStyle.Right; browse.Height = pathRow.Height;
                var input = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0,5,10,0) }; input.Controls.Add(path);
                pathRow.Controls.Add(input); pathRow.Controls.Add(browse); content.Controls.Add(pathRow,0,2);
                browse.Click += delegate { using(var dialog = new FolderBrowserDialog { Description = "选择安装位置，将在选中的目录下创建 " + Store.Product, ShowNewFolderButton = true }) {
                    if (dialog.ShowDialog(this) == DialogResult.OK) path.Text = Path.Combine(dialog.SelectedPath,Store.Product);
                } };
                startup = new CheckBox { Text = "登录 Windows 后启动（可在设置里修改）", AutoSize = true, Checked = InstalledPath() != null && Windows.AutoStart(), Margin = new Padding(0,6,0,4) };
                launch = new CheckBox { Text = "打开 " + Store.Product, AutoSize = true, Checked = true, Margin = new Padding(0,6,0,4) };
                content.Controls.Add(startup,0,3); content.Controls.Add(launch,0,4);content.Controls.Add(coast,0,5);
                Controls.Add(content); Controls.Add(footer); Controls.Add(bar); Render();
            }
            private void Render() {
                stepsBar.ShowStep(step,4);
                coast.Visible=step==0 || step==3;
                stage.Text = (step+1) + " / 4   " + new[] { "欢迎", "安装位置", "确认安装", "完成" }[step];
                title.Text = new[] { "欢迎安装 " + Store.Product, "选择安装位置", "准备安装", Store.Product + " 已安装" }[step];
                description.Text = new[] {
                    "给 Windows 桌面加一个轻量的 Dock，收纳你指定的文件夹和快捷方式。全部设置和记录保存在本机。点「下一步」继续。",
                    "你可以输入完整路径，也可以点「浏览」选择目录。安装只针对当前 Windows 用户。",
                    "将安装到：\n" + path.Text + "\n\n开始菜单中会保留启动入口。\n" + (InstalledPath()!=null ? "升级保留已有分类和桌面设置。" : "首次安装不会收走桌面图标。添加哪些项目、是否隐藏，由你决定。"),
                    "点「完成」打开 Nice Desktop。首次使用会有分步指南。以后也可以从开始菜单搜索 Nice Desktop 打开。"
                }[step];
                pathRow.Visible = startup.Visible = step == 1; launch.Visible = step == 3;
                back.Visible = step == 1 || step == 2; cancel.Visible = step < 3;
                next.Text = step == 2 ? "安装" : step == 3 ? "完成" : "下一步";
            }
            private void Advance() {
                if (step == 1) path.Text = CheckLocation(path.Text);
                if (step == 2) { UseWaitCursor = true; try { Install(path.Text,startup.Checked); } finally { UseWaitCursor = false; } }
                if (step == 3) { if (launch.Checked) Windows.Run(Path.Combine(path.Text,Store.ExeName),""); Close(); return; }
                ++step; Render();
            }
        }
    }
}
