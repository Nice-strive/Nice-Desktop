using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace DeskHarbor {
    internal static class Tests {
        private static void Verify(bool result, string text) { if (!result) throw new Exception("FAIL: " + text); }
        [STAThread] public static int Main() {
            try { Run();return 0; }
            catch(Exception ex){Console.Error.WriteLine(ex.GetType().Name+": "+ex.Message);return 1;}
        }
        private static void Run() {
            string root = Path.Combine(Path.GetTempPath(),"DeskHarbor-test-" + Guid.NewGuid().ToString("N"));
            string desk = Path.Combine(root,"Desktop"), data = Path.Combine(root,"Data");
            Directory.CreateDirectory(desk);
            try {
                var s = new Store(data,desk);
                s.Config.AutoHideDesktop=true; s.Config.OnlySelected=false;
                string folder = Path.Combine(desk,"资料"); Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder,"keep.txt"),"original content");
                string lnk = Path.Combine(desk,"Test.lnk"); File.WriteAllText(lnk,"shortcut bytes");
                string program = Path.Combine(desk,"Portable.exe"); File.WriteAllText(program,"program bytes");
                var f = s.AddPath(folder,null); var link = s.AddPath(lnk,null); var exe = s.AddPath(program,null);
                Verify(s.ApplyAll(false).Count == 0,"collect");
                Verify(!Directory.Exists(folder) && !File.Exists(lnk) && File.Exists(program),"only folder and shortcut moved");
                Verify(File.ReadAllText(Path.Combine(f.Held,"keep.txt")) == "original content" && File.ReadAllText(link.Held) == "shortcut bytes","bytes preserved");
                string hidden=Path.Combine(f.Held,"hidden.txt");File.WriteAllText(hidden,"not visible");File.SetAttributes(hidden,FileAttributes.Hidden);
                Verify(FolderFan.Peek(Store.LaunchPath(f)).SequenceEqual(new[]{Path.Combine(f.Held,"keep.txt")}),"fan uses collected directory and excludes hidden entries");
                for(int i=0;i<8;i++)File.WriteAllText(Path.Combine(f.Held,i+".txt"),"visible");
                Verify(FolderFan.Peek(Store.LaunchPath(f)).Length==5 && Directory.GetFiles(f.Held).Length==10,"folder fan bounded and read-only");
                Console.WriteLine("PASS  folder fan in a collected directory, hidden entries, five-item limit");
                s = new Store(data,desk);
                Verify(s.ApplyAll(false).Count == 0 && !File.Exists(lnk),"reopening preserves collection");
                s.Config.Dock = false; s.Save();
                Verify(s.ApplyAll(false).Count == 0 && !Directory.Exists(folder),"individual Dock toggle does not restore");
                Directory.CreateDirectory(folder); File.WriteAllText(Path.Combine(folder,"other.txt"),"new item");
                s.Config.Collect = false; s.Save();
                Verify(s.ApplyAll(false).Count == 0,"collection toggle restores");
                f = s.Config.Entries[0]; link = s.Config.Entries[1];
                Verify(f.Home != folder && File.ReadAllText(Path.Combine(f.Home,"keep.txt")) == "original content" && File.Exists(Path.Combine(folder,"other.txt")),"folder collision preserves both");
                Verify(File.ReadAllText(lnk) == "shortcut bytes","shortcut restored");
                s.Config.Collect = true; s.Save(); Verify(s.ApplyAll(false).Count == 0 && File.Exists(link.Held),"re-enable collects");
                s.Config.Enabled = false; s.Save(); Verify(s.ApplyAll(false).Count == 0 && File.Exists(lnk),"master disables and restores");

                s.Config.Enabled = true; s.Save(); s.ApplyAll(false);
                // Simulate stopping immediately after a recovery move but before the recovery write commits.
                link.PendingHome = link.Home; s.Save(); File.Move(link.Held,link.Home);
                s.Config.Enabled = false; s.Save();
                s = new Store(data,desk); Verify(s.ApplyAll(false).Count == 0 && s.Config.Entries[1].PendingHome == null,"interrupted restore reconciles");
                s.Config.Enabled = true; s.Save(); Verify(s.ApplyAll(false).Count == 0,"prepare missing-data case");
                link = s.Config.Entries[1]; string recovered = Path.Combine(root,"Keep.lnk"); File.Move(link.Held,recovered); File.WriteAllText(link.Home,"new shortcut");
                Verify(s.ApplyAll(true).Count == 1 && File.ReadAllText(link.Home) == "new shortcut","missing original blocks uninstall even when same name exists");
                File.Move(recovered,link.Held);
                Verify(s.ApplyAll(true).Count == 0 && File.ReadAllText(link.Home) == "shortcut bytes","uninstall recovery retains original shortcut");
                s.VerifyVaultsEmpty(); Verify(!Directory.Exists(s.Vault),"empty vault removed");
                s.Remove(exe = s.Config.Entries[2]); Verify(File.Exists(program) && s.Config.Entries.Count == 2,"removal preserves a non-collected target");
                string state = Path.Combine(data,"settings.xml"); File.Move(state,state+".test-hold");
                bool rejected = false; try { new Store(data,desk); } catch (IOException) { rejected = true; }
                Verify(rejected,"missing state detected instead of silently resetting");
                Console.WriteLine("PASS  storage, local persistence, toggle boundaries, collision handling, interrupted restore, uninstall protection");

                // Verify upgrading old settings preserves pins and position but starts with an empty hide list.
                string oldState = File.ReadAllText(state+".test-hold");
                oldState = System.Text.RegularExpressions.Regex.Replace(oldState,@"<HideForSelected>.*?</HideForSelected>","<DesktopOnly>true</DesktopOnly>");
                oldState = System.Text.RegularExpressions.Regex.Replace(oldState,@"<HiddenApps\s*/>","");
                oldState = oldState.Replace("<DockScale>100</DockScale>","").Replace("<AnimateDock>true</AnimateDock>","");
                oldState = oldState.Replace("<Glass>true</Glass>","").Replace("<GlassStrength>60</GlassStrength>","").Replace("<AutoHideDesktop>true</AutoHideDesktop>","");
                oldState = oldState.Replace("<HoverZoom>35</HoverZoom>","");
                foreach(var key in new[]{"DragPins","ShowRunning","QuickControls"})oldState=oldState.Replace("<"+key+">true</"+key+">","");
                oldState = oldState.Replace("<OnlySelected>false</OnlySelected>","").Replace("<ShowGuide>true</ShowGuide>","");
                File.WriteAllText(state,oldState);
                s = new Store(data,desk);
                Verify(s.Config.DockScale == 100 && s.Config.AnimateDock,"legacy settings preserve original size");
                Verify(s.Config.DragPins && s.Config.ShowRunning && s.Config.QuickControls,"upgraded profile supports new controls");
                s.Config.DragPins=false;s.Config.ShowRunning=false;s.Config.QuickControls=false;s.Save();
                var disabled=new Store(data,desk).Config;
                Verify(!disabled.DragPins && !disabled.ShowRunning && !disabled.QuickControls,"disabled controls stay disabled on restart");
                Verify(s.Config.Glass && s.Config.GlassStrength == 60 && !s.Config.AutoHideDesktop,"missing auto-hide preference never opts in");
                Verify(!s.Config.OnlySelected && !s.Config.ShowGuide,"upgrades keep the full list and skip first-run prompts");
                Verify(s.Config.HoverZoom == 35 && Dock.HoverSize(50,1,s.Config.HoverZoom) > Dock.HoverSize(50,0,0),"old settings acquire visible hover magnification");
                s.Config.HoverZoom = 0;
                s.Config.Glass = false; s.Config.GlassStrength = 83; s.Config.AutoHideDesktop = false;
                s.Config.DockScale = 145; s.Config.AnimateDock = false;
                Verify(s.Config.HideForSelected && s.Config.HiddenApps.Count == 0 && s.Config.Entries.Count == 2,"old desktop-only setting migrates to empty rules and keeps pins");
                var exeRule = new HideApp { Name = "Game", Executable = @"D:\Games\MyGame\Game.exe" };
                var packageRule = new HideApp { Name = "App", AppId = "Example.Family_000!App" };
                s.Config.DockX = 125; s.Config.DockY = -160; s.Config.HideForSelected = false;
                s.Config.HiddenApps.AddRange(new[] { exeRule, packageRule }); s.Save();
                s = new Store(data,desk);
                Verify(s.Config.DockX == 125 && s.Config.DockY == -160 && !s.Config.HideForSelected && s.Config.HiddenApps.Count == 2,"save and reopen position and hide list");
                Verify(s.Config.DockScale == 145 && !s.Config.AnimateDock,"persist custom scale and motion preference");
                Verify(!s.Config.Glass && !s.Config.AutoHideDesktop && s.Config.GlassStrength == 83,"retain strength and independent switches");
                Verify(s.Config.HoverZoom == 0 && Dock.HoverSize(50,1,s.Config.HoverZoom)==Dock.HoverSize(50,0,0),"zero hover survives restart");
                foreach (int scale in new[]{70,100,109,160}) {
                    var layout = new Dock.LayoutInfo(s.Config,scale,1280,new Size(71,63),0);
                    int zoomed = Dock.HoverSize(layout.Side,1,Settings.MaxZoom);
                    Verify(zoomed < layout.Size.Height && zoomed <= layout.Step,"maximum hover stays within the rendered Dock");
                }
                var area = new Rectangle(-900,0,900,690);
                foreach (var anchor in new[] {new Rectangle(-900,0,60,60),new Rectangle(-60,630,60,60),new Rectangle(-455,310,60,60)}) {
                    var popup = Catalog.LauncherBounds(area,anchor,new Size(940,655));
                    Verify(area.Contains(popup) && !popup.IntersectsWith(anchor),"launcher fits work area without covering its button");
                }
                var many = new Settings(); many.Entries.AddRange(Enumerable.Range(0,65).Select(i => new Entry()));
                var small = new Dock.LayoutInfo(many,70,800,new Size(57,50),0);
                var large = new Dock.LayoutInfo(many,160,800,new Size(57,50),0);
                Verify(large.Size.Height > small.Size.Height && large.Pages > small.Pages && large.Size.Width <= 800 && small.Size.Width <= 800,"scaled page capacity and working area");
                Verify(Windows.Matches(s.Config.HiddenApps,@"d:\games\mygame\GAME.exe",null),"matches the selected executable path");
                Verify(!Windows.Matches(s.Config.HiddenApps,@"D:\OtherGame\Game.exe",null),"same filename at another location does not hide dock");
                Verify(Windows.Matches(s.Config.HiddenApps,null,"example.family_000!app") && !Windows.Matches(s.Config.HiddenApps,null,"Example.Family_000!Other"),"match only the selected Store app ID");
                var monitor = new Rectangle(-1920,40,1920,1040); var bar = new Size(132,66);
                Verify(Dock.Position(monitor,bar,0,0) == new Point(-1026,1005),"unchanged default position");
                Verify(Dock.Position(monitor,bar,125,-160) == new Point(-901,845),"horizontal and vertical offsets are independent");
                Verify(Dock.Position(monitor,bar,Int32.MaxValue,Int32.MinValue) == new Point(-132,40),"position clamps to working area");
                var fresh=new Settings{QuickControls=false};
                foreach(var a in fresh.StatusActions)fresh.Actions[a.Id]=0;
                var screen=new Rectangle(0,0,1920,1080);var work=new Rectangle(0,0,1920,1032);
                var bottom=new Rectangle(0,1032,1920,48);
                Verify(Windows.ReservedHeight(screen,work,bottom)==48 && Windows.ReservedHeight(screen,screen,bottom)==0,"borrow only the reserved taskbar band");
                Verify(Windows.ReservedHeight(screen,new Rectangle(0,0,1920,990),bottom)==0 && Windows.ReservedHeight(screen,work,new Rectangle(0,0,48,1080))==0,"leave other appbars alone");
                Verify(Windows.ReservedHeight(new Rectangle(-1920,-1080,1920,1080),new Rectangle(-1920,-1050,1920,1002),new Rectangle(-1920,-48,1920,48))==48,"negative monitor and independent top reservation");
                int defaultBand=Dock.TaskbarHeight(screen,work,fresh.VerticalDock,fresh.AlignTaskbar);
                var initial=Dock.Position(work,bar,fresh.OffsetX,fresh.OffsetY,fresh.VerticalDock,defaultBand);
                Verify(initial.X*2+bar.Width==screen.Width && initial.Y+bar.Height==work.Bottom-9,"default floats centered above taskbar");
                fresh.AlignTaskbar=true;
                fresh.Entries.AddRange(Enumerable.Range(0,5).Select(i=>new Entry()));
                foreach(int scale in new[]{70,100,160}) {
                    int band=Dock.TaskbarHeight(screen,work,fresh.VerticalDock,fresh.AlignTaskbar);
                    var layout=new Dock.LayoutInfo(fresh,scale,work.Width,new Size(57,50),0);
                    var loc=Dock.Position(work,layout.Size,0,0,false,band);
                    Verify(loc.Y+layout.Size.Height==screen.Bottom && Math.Abs(loc.X*2+layout.Size.Width-screen.Width)<=1,"manual alignment reaches the bottom edge");
                    if(scale==100)Verify(layout.Size==new Size(360,66) && Dock.HoverSize(layout.Side,0,35)==36,"alignment preserves the original Dock and icon size");
                }
                Verify(Dock.TaskbarHeight(screen,work,true,true)==0 && Dock.TaskbarHeight(screen,screen,false,true)==0,"vertical and auto-hidden taskbar use desktop layer");
                s.Config.AlignTaskbar=true;s.Save();
                Verify(new Store(data,desk).Config.AlignTaskbar,"manual taskbar alignment persists");
                s.Config.AlignTaskbar=false;s.Config.DockY=0;s.Save();
                Verify(!new Store(data,desk).Config.AlignTaskbar,"explicit floating layout persists at zero offset");
                s.Config.DockScale=320;s.Save();
                Verify(new Store(data,desk).Config.DockScale==160 && new Settings().DockScale==100,"old 320% settings clamp to 160% without altering the default");
                foreach(bool vertical in new[]{false,true})foreach(int length in new[]{600,740,1080,1920}) {
                    var full=new Dock.LayoutInfo(many,Settings.MaxScale,length,new Size(114,100),0,vertical);
                    Verify((vertical?full.Size.Height:full.Size.Width)<=length && full.PageSize>=1 && full.Pages*full.PageSize>=many.Entries.Count &&
                        Dock.HoverSize(full.Side,1.06f,Settings.MaxZoom)<=full.Step,"all pins reachable at maximum scale without spring overlap");
                }
                Console.WriteLine("PASS  settings migration, position persistence, screen bounds and selected-app matching");
                CheckDroplets();

                var apps = Windows.GetApps();
                Verify(apps.Count > 0 && apps.All(a => !String.IsNullOrWhiteSpace(a.Name) && !String.IsNullOrWhiteSpace(a.Target)),"Windows application catalog");
                Verify(Windows.IsWindowsApp("Microsoft.Windows.ControlPanel",null) && Windows.IsWindowsApp("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App",null) &&
                    Windows.IsWindowsApp("Microsoft.AutoGenerated.{00000000-0000-0000-0000-000000000000}",Path.Combine(Environment.SystemDirectory,"taskmgr.exe")),"filter Windows tools across catalog sources");
                Verify(!Windows.IsWindowsApp("Microsoft.Office.EXCEL.EXE.15",null) && !Windows.IsWindowsApp("AnthropicPBC.Claude_fnn82j28hfe8t!Claude",null),"keep separately installed Microsoft and Store apps");
                Verify(!apps.Any(a => a.Target.Equals("MSEdge",StringComparison.OrdinalIgnoreCase) || a.Target.IndexOf("WindowsCalculator",StringComparison.OrdinalIgnoreCase) >= 0 ||
                    a.Name == "控制面板" || a.Name == "计算器" || a.Name == "任务管理器" || String.Equals(Path.GetFileName(a.Executable),"wmplayer.exe",StringComparison.OrdinalIgnoreCase)),"built-ins omitted from real catalog");
                Console.WriteLine("PASS  Windows application catalog: " + apps.Count + " entries, " + apps.Count(a => a.ShellApp) + " shell entries");
                using (var fileIcon = Windows.GetIcon(false,Path.Combine(Environment.SystemDirectory,"notepad.exe"),true))
                using (var folderIcon = Windows.GetIcon(false,desk,true))
                using (var appIcon = apps.Where(a => a.ShellApp).Select(a => Windows.GetIcon(true,a.Target,true)).FirstOrDefault(icon => icon != null)) {
                    Verify(fileIcon != null && fileIcon.Width >= 48 && folderIcon != null && folderIcon.Width >= 48 && appIcon != null && appIcon.Width >= 48,"large Windows icons for executable, folder and installed app");
                }
                Console.WriteLine("PASS  native large icons for applications and folders");
                CheckLibrary(s,desk);
                CheckCatalogVisibility();
                CheckCatalogFolderRecovery(root);
                CheckCatalogShortcutRecovery(root);
                CheckOwnLauncher(root);
                CheckManualVisibility(root);
                CheckFirstLaunch(root);
                CheckImports(root);
                CheckCatalogWatch(root);
                CheckSearchDuringSlowIcon();
                CheckHiddenIcons();
                CheckGridSelection();
                CheckDesktopActions(root);
                CheckRenameAndActions(root);
                CheckDragInput();
                CheckInteraction();
                CheckPopupGeometry();
                CheckFrost();
            } finally { Directory.Delete(root,true); }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h,int msg,int key,int point);
        private static void CheckInteraction() {
            using(var level=new Level(160,"测试") { Minimum=70, Size=new Size(240,34), Dock=DockStyle.None }) {
                int last=-1;
                level.MouseCaptureChanged+=delegate {if(!level.Capture)last=level.Value;};
                SendMessage(level.Handle,0x201,1,120);
                Verify(level.Capture && Math.Abs(level.Value-115)<=1,"nonzero range, center click");
                SendMessage(level.Handle,0x200,1,280);
                Verify(level.Value==160,"clamp past right edge");
                SendMessage(level.Handle,0x202,0,65534);
                Verify(!level.Capture && last==70,"release outside saves the clamped value");
                using(var animation=new Tween(level)) {
                    Motion.Enabled=false;
                    try { animation.To(1,200);Verify(animation.Value==1,"no motion completes synchronously"); }
                    finally {Motion.Enabled=true;}
                }
            }
            double position=0;
            for(int i=0;i<20;i++) {
                bool closing=i%2==1;
                Verify(Motion.Reveal(position,closing,0)==position,"reversal starts at current position");
                position=Motion.Reveal(position,closing,.23);
                Verify(position>0 && position<1,"interruption keeps launcher on screen");
            }
            Verify(Motion.Reveal(position,false,1)==1 && Motion.Reveal(position,true,1)==0,"reversal settles");
            Console.WriteLine("PASS  slider drag/release, reduced motion and 20 interrupted launcher transitions");
        }
        private static void CheckDroplets() {
            var settings=new Settings();settings.Entries.AddRange(Enumerable.Range(0,7).Select(i=>new Entry()));
            foreach(bool vertical in new[]{false,true})foreach(int dpi in new[]{100,125,150,200})foreach(int scale in new[]{70,108,160}) {
                var layout=new Dock.LayoutInfo(settings,scale,800,new Size(57*dpi/100,50*dpi/100),0,vertical,18);
                Verify(layout.Pages*layout.PageSize>=25 && (vertical?layout.Size.Height:layout.Size.Width)<=800,"temporary tasks and both fixed endpoints fit");
                int w=layout.Step,h=vertical?layout.Size.Width:layout.Size.Height;
                var area=vertical?new Rectangle(0,0,h,w):new Rectangle(0,0,w,h);
                foreach(int dir in new[]{-1,1}) {
                    var spring=new HoverSpring();
                    foreach(int aim in new[]{1,0}) {
                        spring.Aim(aim);
                        for(int ms=0;ms<=240;ms+=4){
                            spring.Sample(ms);
                            var icon=spring.IconBounds(area.Width/2,area.Height/2,layout.Side,50,vertical,dir,h);
                            Verify(area.Contains(icon),"droplet stays inside its own cell at "+dpi+" DPI scale "+scale+" ms "+ms+" "+area+" "+icon);
                        }
                    }
                    Verify(!spring.Active && spring.Drop==0,"no idle deformation or ticks");
                }
            }
            Console.WriteLine("PASS  liquid icon boundaries, idle return and overflow with temporary apps at four DPI scales");
        }
        private static void CheckFrost() {
            using(var nav=new Sidebar(1){Size=new Size(218,610),SelectedIndex=0})
            using(var snapshot=new Bitmap(nav.Width,nav.Height)) {
                bool enabled=Motion.Enabled;Motion.Enabled=false;
                try {
                    for(int n=0;n<15;n++) {
                        int row=n%5;
                        nav.SelectedIndex=row;
                        SendMessage(nav.Handle,0x200,0,42+((120+49*row)<<16));
                        nav.DrawToBitmap(snapshot,nav.ClientRectangle);
                        for(int r=0;r<5;r++) {
                            int ink=0;
                            for(int x=25;x<55;x++)for(int y=109+49*r;y<134+49*r;y++){
                                var brightness=snapshot.GetPixel(x,y).GetBrightness();
                                if(r==row?brightness>.8:brightness<.45)ink++;
                            }
                            Verify(ink>5,"all sidebar glyphs stay visible during repeated hover crossings");
                        }
                    }
                } finally {Motion.Enabled=enabled;}
            }
            var spring=new HoverSpring();spring.Aim(1);spring.Sample(102);
            Verify(spring.Value>1 && spring.Value<1.06,"hover settles with bounded overshoot");
            float size=spring.Value;spring.Aim(0);spring.Sample(0);
            Verify(spring.Value==size && !spring.Sample(201) && spring.Value==0,"leaving mid-bounce returns to rest without a jump");
            Console.WriteLine("PASS  five stable sidebar glyphs across 15 hover changes and interruptible hover spring");
            foreach(bool dock in new[]{false,true}) foreach(var color in new[]{Color.White,Color.Black}) {
                using(var glyph=new Bitmap(48,48,System.Drawing.Imaging.PixelFormat.Format32bppPArgb)) {
                    using(var g=Graphics.FromImage(glyph))using(var fill=new SolidBrush(color))g.FillEllipse(fill,9,9,30,30);
                    Ui.ImproveContrast(glyph,dock);
                    Verify(glyph.GetPixel(24,24).ToArgb()==color.ToArgb() && glyph.GetPixel(6,6).A==0,"no recoloring or square tile");
                    if(dock || color==Color.White) {
                        var edge=glyph.GetPixel(8,24);
                        Verify(edge.A>95 && Math.Abs(edge.GetBrightness()-color.GetBrightness())>.75,"contrasting silhouette");
                    }
                }
            }
            using(var strip=new CategoryStrip(i=>false)) {
                var groups=Enumerable.Range(0,17).Select(i=>new LibraryCategory{Name="自定义分类 "+i}).ToArray();
                strip.Size=new Size(420,42);strip.Bind(groups,groups.Last());
                foreach(int i in new[]{0,8,16,2,1}) {
                    strip.SelectedIndex=i;strip.Width=i%2==0?390:880;
                    var selected=strip.Controls.OfType<RadioButton>().Single(t=>t.Checked);
                    Verify(selected.Visible && strip.ClientRectangle.Contains(selected.Bounds) && selected.Text==groups[i].Name &&
                        strip.IndexFromPoint(new Point(selected.Left+10,selected.Top+10))==i,"selected category remains a visible drop target");
                }
            }
            Console.WriteLine("PASS  light/dark glyph contrast, category overflow, resizing and drag targets");
        }
        private static void CheckPopupGeometry() {
            using(var source=new Bitmap(212,148))using(var dest=new Bitmap(212,148)) {
                using(var g=Graphics.FromImage(source)){g.Clear(Color.SeaGreen);g.FillRectangle(Brushes.Gold,21,40,140,45);}
                foreach(bool vertical in new[]{true,false})foreach(bool reverse in new[]{true,false}) {
                    Bloom.PaintWarp(dest,source,new Size(160,110),.3,vertical,reverse,.5);
                    int near=reverse?1:(vertical?158:108),far=reverse?(vertical?158:108):1;
                    Verify(dest.GetPixel(vertical?near:5,vertical?5:near).A==0 && dest.GetPixel(vertical?far:5,vertical?5:far).A==255 &&
                           dest.GetPixel(vertical?near:80,vertical?55:near).A==255,"only the edge nearest the icon pinches");
                    Bloom.PaintWarp(dest,source,source.Size,1,vertical,reverse,.5);
                    for(int i=0;i<source.Width;i+=7)for(int j=0;j<source.Height;j+=3)
                        Verify(dest.GetPixel(i,j).ToArgb()==source.GetPixel(i,j).ToArgb(),"final warp reproduces the content");
                }
            }
            Console.WriteLine("PASS  genie edge orientation, curved silhouette and final content");
            foreach(bool vertical in new[]{false,true}){
                var origin=new Rectangle(-1340,932,58,58);
                foreach(var window in new[]{new Rectangle(-1912,20,376,294),new Rectangle(-841,-57,820,935)}){
                    Verify(Bloom.FlightBounds(window,origin,vertical,0)==origin && Bloom.FlightBounds(window,origin,vertical,1)==window,"window animation endpoints follow actual icon and window");
                    var last=origin;
                    for(int i=1;i<=32;i++){
                        var next=Bloom.FlightBounds(window,origin,vertical,Motion.Reveal(0,false,i/32.0));
                        Verify(next.Width>=last.Width && next.Height>=last.Height && Rectangle.Union(window,origin).Contains(next),"application flight stays inside the render surface and grows monotonically");
                        last=next;
                    }
                }
            }
            Console.WriteLine("PASS  offset application windows expand from the selected horizontal or vertical Dock icon");
            var area=new Rectangle(-1920,-120,1920,1040);
            var menu=new Size(268,194);
            foreach(var button in new[]{new Rectangle(-120,-110,96,34),new Rectangle(-1910,868,135,42)}) {
                var box=new Rectangle(Popup.Origin(button,area,menu,6),menu);
                Verify(area.Contains(box) && (button.Top<0?box.Top==button.Bottom+6:box.Bottom==button.Top-6),"menu clears its button and the taskbar");
            }
            foreach(bool vertical in new[]{false,true})
            foreach(var icon in new[]{new Rectangle(-1918,-118,52,54),new Rectangle(-56,868,52,54)}) {
                var box=Catalog.LauncherBounds(area,icon,new Size(940,655),vertical);
                var previous=Size.Empty;
                for(int i=0;i<=32;i++) {
                    var frame=Bloom.BoundsAt(box,icon,vertical,Motion.Reveal(0,false,i/32.0));
                    Verify(box.Contains(frame) && !frame.IntersectsWith(icon) && frame.Width>=previous.Width && frame.Height>=previous.Height,"launcher stays on screen and expands away from the Dock");
                    previous=frame.Size;
                }
                Verify(previous==box.Size,"last animated frame matches the actual launcher");
            }
            using(var popup=new Popup()) {
                popup.Add("+","添加文件",delegate{});
                var line=popup.Divide();var remove=popup.Add("-","移除",delegate{},"保留原件",true);
                popup.MeasureMenu();int full=popup.Height;
                line.Available=remove.Available=remove.Enabled=false;popup.MeasureMenu();
                Verify(popup.Height==full-line.Height-remove.Height,"hidden menu actions do not leave empty rows");
                remove.Enabled=true;line.Available=remove.Available=remove.Enabled;popup.MeasureMenu();
                Verify(popup.Height==full && remove.Available,"remove returns for an eligible selection");
            }
            Console.WriteLine("PASS  menu placement and dynamic actions, Dock launch from all four edges");
        }
        private static void CheckDragInput() {
            using(var grid=new IconGrid(true,x=>null)) {
                var item=new LibraryItem {Name="Sample",Target="test",Key="item"};
                grid.SetItems(new[]{new IconItem(item.Name,item.Target,false,false,item,null)});
                int count=0;grid.DesktopDrop=i=>{if(i==item)count++;};
                grid.IsDesktop=p=>grid.PointToClient(p).X>=500;
                Action<int,int> send=(msg,x)=>SendMessage(grid.Handle,msg,msg==0x202?0:1,(20<<16)|x);
                send(0x201,20);send(0x200,501);grid.CancelDrag();send(0x202,501);
                send(0x201,20);send(0x200,430);send(0x202,430);
                send(0x201,20);send(0x200,501);grid.Capture=false;send(0x202,501);
                Verify(count==0,"cancel, lost capture and non-desktop drops");
                send(0x201,20);send(0x200,501);send(0x202,501);
                Verify(count==1,"drag through native mouse capture invokes one desktop transfer");
            }
            Console.WriteLine("PASS  mouse capture, drop outside, cancellation and successful drag gesture");
        }

        private static void CheckRenameAndActions(string root){
            string desk=Directory.CreateDirectory(Path.Combine(root,"rename-desk")).FullName,data=Path.Combine(root,"rename-data");
            var s=new Store(data,desk);var c=s.Config;
            Verify(!c.HideTaskbar && !c.HideClock && c.DockActions.Length==0,"opt-in taskbar changes");
            Verify(DockStatus.Kinds(c).SequenceEqual(new[]{"tray","controls","calendar"}),"tray, controls and clock stay in order");
            var input=SystemAction.All.Single(a=>a.Id=="input");c.Actions[input.Id]=2;
            Verify(c.Placement(input)==1 && !c.DockActions.Contains(input),"legacy input placement no longer creates a Dock chip");
            var work=new Rectangle(-1920,0,1920,1080);var anchor=new Rectangle(-300,1014,36,66);var traySize=new Size(250,150);
            var flyout=Windows.TrayBounds(work,anchor,traySize,false);
            Verify(work.Contains(flyout) && flyout.Bottom==anchor.Top-9 && flyout.Left+flyout.Width/2==anchor.Left+anchor.Width/2,"tray opens above the arrow on its own screen");
            anchor=new Rectangle(-1910,952,58,30);flyout=Windows.TrayBounds(work,anchor,traySize,true);
            Verify(work.Contains(flyout) && flyout.Left==anchor.Right+9,"vertical tray opens beside the Dock and clamps at screen edge");
            foreach(bool vertical in new[]{false,true}){
                var layout=new Dock.LayoutInfo(c,160,480,new Size(114,100),0,vertical,30);
                int end=DockStatus.Width("controls",layout.Step,vertical)+c.StatusActions.Sum(a=>DockStatus.Width(a.Id,layout.Step,vertical));
                Verify((vertical?layout.Size.Height:layout.Size.Width)<=480 && end+(layout.PageSize+3)*layout.Step+2*layout.Pad<=480 && layout.Pages>1,"pagination reserves room for all live entries");
            }
            c.Actions["search"]=2;c.Actions["notify"]=0;c.HideClock=true;
            c.Actions["tray"]=0;c.Actions["input"]=1;
            var app=Library.ForApps(new[]{new AppItem{Name="Example",Target="App!Example",ShellApp=true}}).Single();
            c.Library.SetCategory(new[]{app},CatalogSettings.Fun);
            DesktopActions.Rename(s,app,null,"My game");
            var file=Path.Combine(desk,"draft.txt");File.WriteAllText(file,"unchanged");
            var doc=Library.HiddenDesktopItem(s.AddCatalogHiddenItem(file));c.Library.SetCategory(new[]{doc},CatalogSettings.Files);
            var occupied=Path.Combine(desk,"taken.txt");File.WriteAllText(occupied,"other");
            bool rejected=false;try{DesktopActions.Rename(s,doc,file,"taken");}catch(IOException){rejected=true;}
            Verify(rejected && File.ReadAllText(occupied)=="other" && File.Exists(file),"no overwrite");
            DesktopActions.Rename(s,doc,file,"final");
            string folder=Directory.CreateDirectory(Path.Combine(desk,"Projects")).FullName;
            File.WriteAllText(Path.Combine(folder,"inside.txt"),"nested");
            c.AutoHideDesktop=true;var pin=s.AddPath(folder,null);s.Apply(pin);
            var tile=Library.FolderPin(pin);c.Library.SetCategory(new[]{tile},CatalogSettings.Tools);
            DesktopActions.Rename(s,tile,folder,"Work");
            s=new Store(data,desk);c=s.Config;
            Verify(c.HideClock && c.DockActions.Single().Id=="search" && c.Actions["notify"]==0 && c.StatusActions.Single().Id=="calendar" && c.Actions["input"]==1,"taskbar choices survive restart");
            Verify(c.Library.DisplayName(app)=="My game" && c.Library.CategoryFor(app)==CatalogSettings.Fun && app.Target=="App!Example","alias preserves app identity");
            Verify(c.Library.CategoryFor(Library.FolderPin(c.Entries.Single()))==CatalogSettings.Tools,"renamed pin retains group");
            Verify(c.Library.CategoryFor(Library.HiddenDesktopItem(c.CatalogShortcuts.Single()))==CatalogSettings.Files,"renamed hidden file retains group");
            Verify(s.ApplyAll(true).Count==0 && File.ReadAllText(Path.Combine(desk,"final.txt"))=="unchanged" && File.ReadAllText(Path.Combine(desk,"Work","inside.txt"))=="nested","restore to new names");
            Console.WriteLine("PASS  taskbar choices, rename aliases, collision protection, hidden file and pinned folder recovery");
        }
        private static void CheckDesktopActions(string root) {
            string desk=Directory.CreateDirectory(Path.Combine(root,"return-desktop")).FullName;
            string data=Path.Combine(root,"return-data");var store=new Store(data,desk);
            var config=store.Config;config.AutoHideDesktop=true;config.OnlySelected=false;
            config.VerticalDock=true;config.OffsetX=50;config.OffsetY=-6;config.DockX=30;store.Save();
            config=new Store(data,desk).Config;
            Verify(config.VerticalDock && config.OffsetX==50 && config.OffsetY==-6 && config.DockX==30,"independent layout settings");
            var area=new Rectangle(-1120,0,1120,680);
            config.Entries.AddRange(Enumerable.Range(0,40).Select(i=>new Entry()));
            var size=new Dock.LayoutInfo(config,160,area.Height,new Size(57,50),0,true).Size;
            var bounds=new Rectangle(Dock.Position(area,size,0,0,true),size);
            var anchor=Dock.LauncherAnchor(bounds,new Rectangle(bounds.Left+13,bounds.Top+14,80,91),true);
            var popup=Catalog.LauncherBounds(area,anchor,new Size(940,655),true);
            Verify(size.Height>size.Width && area.Contains(bounds) && area.Contains(popup) && !popup.IntersectsWith(bounds),"vertical layout fits and opens to the side");
            var computer=SystemIconsCatalog.Items(config).Single(i=>i.Target==SystemIconsCatalog.Computer);
            using(var image=Windows.GetIcon(true,computer.Target,true))Verify(image!=null && DesktopActions.DeletePath(store,computer)==null,"system icon and deletion guard");
            string file=Path.Combine(desk,"Demo.txt");File.WriteAllText(file,"content");
            var doc=Library.HiddenDesktopItem(store.AddCatalogHiddenItem(file));
            DesktopActions.ToDesktop(store,doc);
            Verify(!File.GetAttributes(file).HasFlag(FileAttributes.Hidden) && File.ReadAllText(file)=="content" && !store.Config.Library.Listed(Library.ReadPath(file,false),false),"drag out a hidden file");
            string game=Path.Combine(desk,"Game.url");const string original="[InternetShortcut]\r\nURL=steam://rungameid/7654321\r\n";
            File.WriteAllText(game,original);var entry=store.AddCatalogShortcut(game);
            var tile=Library.MergeDesktopShortcuts(new LibraryItem[0],new[]{entry}).Single();
            store.Config.Library.SetCategory(new[]{tile},CatalogSettings.Fun);
            File.WriteAllText(game,"other");DesktopActions.ToDesktop(store,tile);
            store=new Store(data,desk);
            var games=Library.BuildCatalog(new AppItem[0],new Entry[0],Library.ReadDesktopShortcuts(desk,new string[0]));
            var result=games.Single();
            Verify(File.ReadAllText(game)=="other" && File.ReadAllText(entry.Home)==original && store.CatalogAutoExclusions().Contains(entry.Home),"collision-safe return and automatic collection exclusion");
            Verify(!store.Config.Library.Listed(result,false) && !store.Config.Library.Listed(result,true),"stays out across restart in both modes");
            Library.Import(store.Config.Library,store,games,new[]{entry.Home},"");
            Verify(store.Config.Library.Listed(result,true) && store.Config.Library.CategoryFor(result)==CatalogSettings.Fun,"drag back with original category");
            string exe=Path.Combine(Environment.SystemDirectory,"notepad.exe");
            var app=Library.ForApps(new[]{new AppItem{Name="TestLaunch",Target=exe,Executable=exe}}).Single();
            Verify(DesktopActions.DeletePath(store,app)==null,"registered program is not a deletion target");
            DesktopActions.ToDesktop(store,app);
            string link=Path.Combine(desk,"TestLaunch.lnk");
            Verify(Setup.LinkMatches(link,exe) && File.Exists(exe),"create a working shortcut without moving the program");
            var held=store.AddCatalogShortcut(link);
            var collected=Library.MergeDesktopShortcuts(new[]{app},new[]{held}).Single();
            string sent=null;
            DesktopActions.Delete(store,collected,DesktopActions.DeletePath(store,collected),IntPtr.Zero,delegate(string path,IntPtr owner){
                Verify(path==link,"only desktop shortcut can be recycled");sent=path;File.Move(path,Path.Combine(root,"test-recycle.lnk"));
            });
            Verify(sent==link && File.Exists(exe) && !File.Exists(held.Held) && new Store(data,desk).ApplyAll(true).Count==0,"recycling leaves no stale vault records");
            Verify(new Recycle.Guard().PreDeleteItem(0,IntPtr.Zero)<0,"permanent deletion blocked");
            Console.WriteLine("PASS  vertical Dock, system icon, drag out, collision, restart, re-import and shortcut-only recycling");
        }

        private static void CheckLibrary(Store store,string desktop) {
            var lib = store.Config.Library;
            Verify(lib.Categories.Select(c => c.Name).SequenceEqual(new[] { "娱乐", "工具", "文件" }),"default library categories");
            string document = Path.Combine(desktop,"Sample.txt"); File.WriteAllText(document,"original");
            var files = Library.ReadFiles(desktop,store.Vault,new string[0],new LibraryItem[0]);
            var item = files.Single(x => x.Target == document);
            Verify(lib.CategoryFor(item) == CatalogSettings.Unclassified && !item.CanPin && !files.Any(x => x.Target.EndsWith(".exe")),"show desktop documents and folders without listing executables as files");
            lib.NameCategory(null,"项目资料"); string id = lib.Categories.Last().Id;
            lib.Assignments[item.Key] = id; lib.AddedPaths.Add(document); lib.NameCategory(id,"工作资料"); store.Save();
            lib = new Store(store.Root,desktop).Config.Library;
            Verify(lib.CategoryFor(item) == id && lib.Categories.Last().Name == "工作资料" && lib.AddedPaths.Contains(document),"renamed category, assignment and added file survive reopening");
            lib.RemoveCategory(id);
            Verify(lib.CategoryFor(item) == CatalogSettings.Unclassified && File.ReadAllText(document) == "original","removing a category returns the item to unclassified and keeps file unchanged");
            var game = new LibraryItem { Key = "app:test-game" };
            var unselected = new LibraryItem { Key = "app:test-tool" };
            lib.NameCategory(null,"批量分类"); id = lib.Categories.Last().Id;
            lib.Assignments[unselected.Key] = CatalogSettings.Files;
            var batch = new[] { item,game };
            lib.SetCategory(batch,id);
            store.Config.Library = lib; store.Save();
            var reopened = new Store(store.Root,desktop);
            lib = reopened.Config.Library;
            Verify(batch.All(x => lib.CategoryFor(x) == id) && lib.CategoryFor(unselected) == CatalogSettings.Files && lib.AddedPaths.Contains(document),
                "batch move survives reopening and preserves other assignments and file links");
            lib.SetCategory(batch,null); reopened.Save();
            lib = new Store(store.Root,desktop).Config.Library;
            Verify(lib.CategoryFor(item) == CatalogSettings.Unclassified && lib.CategoryFor(game) == CatalogSettings.Unclassified &&
                lib.CategoryFor(unselected) == CatalogSettings.Files && File.ReadAllText(document) == "original",
                "batch clearing returns only selected items to unclassified without moving the file");
            Console.WriteLine("PASS  manual categories, batch changes, persistence and non-destructive file links");
        }

        private static void CheckCatalogVisibility() {
            var desktopWord = new AppItem { Name = "Word", Target = @"C:\Menu\Word.lnk", Executable = @"C:\Office\WINWORD.EXE", Source = "开始菜单" };
            var shellWord = new AppItem { Name = "Word", Target = "Microsoft.Office.WINWORD.EXE.15", Executable = desktopWord.Executable, ShellApp = true };
            var systemApp = new AppItem { Name = "Calculator", Target = "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", ShellApp = true, AppId = "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App" };
            var helper = new AppItem { Name = "NI License Manager", Target = @"C:\NI\nilmUtil.exe" };
            var office = new AppItem { Name = "Microsoft PowerPoint", Target = @"C:\Office\POWERPNT.EXE" };
            var results = Library.ForApps(new[] { desktopWord,shellWord,systemApp,helper,office });
            Verify(results.Count == 4 && results.Any(i => i.App == systemApp && i.Shell) && results.Any(i => i.App == helper) && results.Any(i => i.App == office),
                "include previously filtered Windows, Office and helper apps while merging one duplicate launcher");
            var word = results.Single(i => i.App == desktopWord);
            var settings = new CatalogSettings();
            settings.Assignments["shell:" + shellWord.Target] = CatalogSettings.Files;
            Verify(settings.CategoryFor(word) == CatalogSettings.Files && settings.CategoryFor(results.Single(i => i.App == office)) == CatalogSettings.Unclassified,
                "preserve manual assignment across app identities and leave newly discovered apps unclassified");
            settings.SetCategory(new[] { word },null);
            Verify(settings.CategoryFor(word) == CatalogSettings.Unclassified,"clearing a category also clears its former alias");
            Console.WriteLine("PASS  unrestricted application catalog, duplicate suppression and saved category compatibility");
        }

        private static void CheckCatalogFolderRecovery(string root) {
            string desktop = Path.Combine(root,"FolderDesktop"), data = Path.Combine(root,"FolderData");
            string folder = Path.Combine(desktop,"Fixture Folder"), document = Path.Combine(folder,"keep.txt");
            string shortcut = Path.Combine(desktop,"Folder Link.lnk");
            Directory.CreateDirectory(folder); File.WriteAllText(document,"original");
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")), link = null;
            try {
                link = ((dynamic)shell).CreateShortcut(shortcut);
                ((dynamic)link).TargetPath = folder;
                ((dynamic)link).Save();
            } finally { Windows.Release(link); Windows.Release(shell); }
            var original = File.ReadAllBytes(shortcut);
            var store = new Store(data,desktop);
            Verify(Library.ReadDesktopItemsToHideAsync(desktop,store.Vault).Result.Length == 2,"discover real folders and folder shortcuts");
            store.Config.Library.Assignments[Library.PathKey(folder)] = CatalogSettings.Files;
            store.AddCatalogHiddenItem(folder); store.AddCatalogHiddenItem(shortcut);
            Verify(File.ReadAllText(document) == "original" && File.ReadAllBytes(shortcut).SequenceEqual(original) &&
                store.Config.CatalogShortcuts.All(e => (File.GetAttributes(e.Home) & FileAttributes.Hidden) != 0),"hide folder and shortcut in place");
            store = new Store(data,desktop);
            var items = Library.ReadFiles(desktop,store.Vault,new string[0],store.Config.CatalogShortcuts.Select(Library.HiddenDesktopItem).ToArray());
            Verify(items.Count == 2 && items.All(i => i.Folder && i.DesktopShortcuts.Length == 1) &&
                store.Config.Library.CategoryFor(items.Single(i => i.Target == folder)) == CatalogSettings.Files,"hidden folders remain in the catalog with the saved category after reopening");
            store.Config.Catalog = false; store.Save();
            Verify(store.ApplyAll(false).Count == 0 && store.Config.CatalogShortcuts.All(e => (File.GetAttributes(e.Home) & FileAttributes.Hidden) == 0),"disabling the catalog restores original visibility");
            store.Config.Catalog = true; store.Save(); Verify(store.ApplyAll(false).Count == 0,"hide again after re-enabling");
            Verify(store.ApplyAll(true).Count == 0 && File.ReadAllText(document) == "original" &&
                store.Config.CatalogShortcuts.All(e => (File.GetAttributes(e.Home) & FileAttributes.Hidden) == 0),"uninstall restores original folder visibility and contents");
            store.VerifyVaultsEmpty();
            Console.WriteLine("PASS  in-place folder hiding, category persistence, toggle and uninstall recovery");
        }

        private static void CheckCatalogShortcutRecovery(string root) {
            string desktop = Path.Combine(root,"CatalogDesktop"), data = Path.Combine(root,"CatalogData");
            Directory.CreateDirectory(desktop);
            string game = Path.Combine(desktop,"Fixture Game.url"), document = Path.Combine(desktop,"Document.txt");
            string tool = Path.Combine(root,"FixtureTool.exe"), link = Path.Combine(desktop,"Fixture Tool.lnk");
            const string original = "[InternetShortcut]\r\nURL=steam://rungameid/123456\r\n";
            File.WriteAllText(game,original); File.WriteAllText(document,"document");
            File.Copy(Application.ExecutablePath,tool);
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")), shortcut = null;
            try {
                shortcut = ((dynamic)shell).CreateShortcut(link);
                ((dynamic)shortcut).TargetPath = tool;
                ((dynamic)shortcut).Arguments = "--sample-profile";
                ((dynamic)shortcut).Save();
            } finally { Windows.Release(shortcut); Windows.Release(shell); }
            byte[] originalLink = File.ReadAllBytes(link);
            var store = new Store(data,desktop);
            var choices = Library.ReadDesktopShortcuts(desktop,new string[0]);
            Verify(choices.Count == 2 && choices.Any(a => a.Target == game) &&
                choices.Any(a => a.Target == link && a.ShortcutIdentity == Windows.ShortcutIdentity(tool,"--sample-profile")),
                "picker shows game and Win32 shortcuts with launch arguments, not documents");
            var desktopApps = Library.BuildCatalog(new AppItem[0],new Entry[0],choices);
            Verify(desktopApps.Any(i => i.Target == game) && desktopApps.Any(i => i.Target == link),"catalog includes apps and games with only a desktop entry");
            var entry = store.AddCatalogShortcut(game);
            Verify(!File.Exists(game) && File.ReadAllText(Store.LaunchPath(entry)) == original && store.Config.Entries.Count == 0,
                "catalog shortcut is stashed and remains launchable without adding a Dock item");
            store = new Store(data,desktop);
            entry = store.Config.CatalogShortcuts.Single();
            var shown = Library.MergeDesktopShortcuts(new LibraryItem[0],store.Config.CatalogShortcuts).Single();
            Verify(shown.Target == entry.Held && store.Config.Library.CategoryFor(shown) == CatalogSettings.Unclassified && shown.DesktopShortcuts.Single() == entry &&
                shown.Key == desktopApps.Single(i => i.Target == game).Key,
                "catalog item stays present across restarts and points at the stashed shortcut");
            var menuLink=Path.Combine(root,"Fixture Game.url"); File.WriteAllText(menuLink,original);
            var scanned = new AppItem { Name = "Fixture Game", Target = menuLink, ShortcutIdentity = "steam://rungameid/123456", Source = "开始菜单" };
            var merged = Library.MergeDesktopShortcuts(Library.ForApps(new[] { scanned }),store.Config.CatalogShortcuts).Single();
            Verify(merged.App == scanned && merged.DesktopShortcuts.Single() == entry,"collected shortcut and existing library app display as one entry");
            var library = store.Config.Library;
            library.SetCategory(new[]{merged},CatalogSettings.Fun);
            store.Save();
            var reopened = new Store(data,desktop).Config.Library;
            Library.MatchSavedLinks(new System.Collections.Generic.List<LibraryItem>{shown},reopened.Assignments.Keys);
            Verify(reopened.CategoryFor(shown)==CatalogSettings.Fun && reopened.CategoryFor(merged)==CatalogSettings.Fun,
                "a saved game's category survives a missing or delayed Start menu result");
            store.Config.Catalog = false; store.Save();
            Verify(store.ApplyAll(false).Count == 0 && File.ReadAllText(game) == original,"disabling the app list restores its shortcut");
            store.Config.Catalog = true; store.Save();
            Verify(store.ApplyAll(false).Count == 0 && !File.Exists(game),"re-enabling the app list collects its shortcut again");
            File.WriteAllText(game,"new shortcut");
            Verify(store.ApplyAll(true).Count == 0 && File.ReadAllText(game) == "new shortcut" && File.ReadAllText(entry.Home) == original,
                "uninstall recovery preserves both shortcut files when the original name is occupied");
            store.VerifyVaultsEmpty();
            store.RemoveCatalogShortcut(entry);
            Verify(store.Config.CatalogShortcuts.Count == 0 && File.ReadAllText(document) == "document" && new Store(data,desktop).CatalogAutoExclusions().Contains(entry.Home),
                "manual restore leaves the shortcut on the desktop after a refresh or restart");
            var lnk = store.AddCatalogShortcut(link);
            Verify(!File.Exists(link) && File.ReadAllBytes(Store.LaunchPath(lnk)).SequenceEqual(originalLink) && File.Exists(tool),"collect original .lnk bytes and leave the program in place");
            var tile=Library.MergeDesktopShortcuts(new LibraryItem[0],store.Config.CatalogShortcuts).Single();
            store.Config.Library.SetCategory(new[]{tile},CatalogSettings.Tools);
            Verify(tile.CanPin && store.PinItem(tile)==lnk,"a hidden desktop app can be pinned directly");
            store=new Store(data,desktop);
            var pinned=store.Config.Entries.Single();
            tile=Library.MergeDesktopShortcuts(new LibraryItem[0],store.Config.Entries).Single();
            tile.MatchPin(store.Config.Entries);
            Verify(!tile.CanPin && store.Config.Library.CategoryFor(tile)==CatalogSettings.Tools && store.Config.CatalogShortcuts.Count==0 &&
                File.ReadAllBytes(Store.LaunchPath(pinned)).SequenceEqual(originalLink),"pin survives restart without duplicate records or loss of shortcut arguments");
            store.Remove(pinned);
            Verify(store.Config.CatalogShortcuts.Single()==pinned && !File.Exists(link) && File.Exists(lnk.Held),"unpin returns ownership without exposing the desktop shortcut");
            store.Config.Collect = false; store.Save();
            Verify(store.ApplyAll(false).Count == 0 && File.ReadAllBytes(link).SequenceEqual(originalLink),"turning collection off restores the original .lnk");
            Console.WriteLine("PASS  desktop shortcut collection, launch path, persistence and collision-safe restore");
        }

        private static void CheckOwnLauncher(string root) {
            var desktop = Directory.CreateDirectory(Path.Combine(root,"OwnDesktop")).FullName;
            var store = new Store(Path.Combine(root,"OwnData"),desktop);
            string exe = Path.Combine(root,Store.ExeName), link = Path.Combine(desktop,Store.Product+".lnk");
            File.Copy(Application.ExecutablePath,exe);
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")), shortcut = null;
            try {
                shortcut = ((dynamic)shell).CreateShortcut(link);
                ((dynamic)shortcut).TargetPath = exe; ((dynamic)shortcut).Save();
            } finally { Windows.Release(shortcut); Windows.Release(shell); }
            var found = Library.ReadDesktopShortcuts(desktop,store.CatalogAutoExclusions()).Single();
            store.AddCatalogShortcut(found.Target);
            store = new Store(store.Root,desktop);
            Verify(!File.Exists(link) && Setup.HasCollectedLauncher(store,exe) && !Setup.HasCollectedLauncher(store,Application.ExecutablePath),"upgrades recognize only our own collected launcher");
            var menu = new AppItem { Name = Store.Product, Target = Path.Combine(root,"Menu",Store.Product+".lnk"), Executable = exe, Source = "开始菜单" };
            var shown = Library.ReadCatalogAsync(new System.Collections.Generic.List<AppItem>{menu},store.Config.CatalogShortcuts.ToArray(),desktop).Result.Single();
            Verify(Setup.LinkMatches(shown.Target,exe) && shown.DesktopShortcuts.Length == 1,"one working Nice Desktop entry with restore action");
            store.RemoveCatalogShortcut(shown.DesktopShortcuts.Single());
            Verify(Setup.LinkMatches(link,exe) && !Setup.HasCollectedLauncher(store,exe) && Library.ReadDesktopShortcuts(desktop,store.CatalogAutoExclusions()).Count == 0,"manual restore persists for the program launcher");
            Console.WriteLine("PASS  Nice Desktop launcher collection, upgrade, menu merge and restore");
        }

        private static void CheckFirstLaunch(string root) {
            string shortcut=Path.Combine(root,"fresh-menu",Store.Product+".lnk");
            string target=System.Windows.Forms.Application.ExecutablePath;
            Setup.Link(shortcut,target);
            Verify(Setup.LinkMatches(shortcut,target),"first launch creates missing menu directory");
            string occupied=Path.Combine(root,"fresh-desktop",Store.Product+".lnk");
            Directory.CreateDirectory(occupied);
            Setup.Link(occupied,target);
            Verify(Directory.Exists(occupied) && Setup.LinkMatches(Path.Combine(root,"fresh-desktop",Store.Product+" (1).lnk"),target),"shortcut respects an existing folder");
            string desktop=Directory.CreateDirectory(Path.Combine(root,"NewDesktop")).FullName;
            string data=Path.Combine(root,"NewProfile");
            string file=Path.Combine(desktop,"Document.txt"), game=Path.Combine(desktop,"Game.url"), other=Path.Combine(desktop,"Other.txt");
            File.WriteAllText(file,"keep"); File.WriteAllText(other,"other"); File.WriteAllText(game,"[InternetShortcut]\r\nURL=steam://rungameid/123456\r\n");
            var s=new Store(data,desktop); s.Save(); s=new Store(data,desktop);
            var library=s.Config.Library;
            var items=Library.ReadFiles(desktop,s.Vault,new string[0],new LibraryItem[0]);
            items.AddRange(Library.BuildCatalog(new AppItem[0],new Entry[0],Library.ReadDesktopShortcuts(desktop,new string[0])));
            Verify(s.Config.OnlySelected && !s.Config.AutoHideDesktop && s.Config.ShowGuide && !items.Any(library.Includes) && items.Count==3,"first launch starts empty");
            var keep=items.Single(i=>i.Target==file); var hide=items.Single(i=>i.Target==game);
            library.Choose(keep,true); library.Choose(hide,true); library.SetCategory(new[]{hide},CatalogSettings.Fun);
            library.MoveCategory(CatalogSettings.Fun,1); library.MoveCategory(CatalogSettings.Tools,-1);
            s.Config.ShowGuide=false; s.Save();
            var errors=new System.Collections.Generic.List<string>();
            Verify(Library.ChangeVisibility(s,new[]{hide},true,errors)==1 && !File.Exists(game),"hide only the chosen link");
            s=new Store(data,desktop); library=s.Config.Library;
            var hidden=Library.MergeDesktopShortcuts(new LibraryItem[0],s.Config.CatalogShortcuts).Single();
            Verify(!s.Config.ShowGuide && library.Categories[1].Id==CatalogSettings.Fun && library.CategoryFor(hidden)==CatalogSettings.Fun && library.Includes(hidden),"sort order and hidden item membership survive restart");
            Verify(library.Includes(keep) && !library.Includes(items.Single(i=>i.Target==other)) && new[]{file,other}.All(p=>(File.GetAttributes(p)&FileAttributes.Hidden)==0),"unselected and add-only files remain visible");
            Verify(Library.ChangeVisibility(s,new[]{hidden},false,errors)==1 && File.Exists(game) && library.Includes(hide),"restoring preserves the chosen entry");
            library.Choose(keep,false); s.Save();
            Verify(!new Store(data,desktop).Config.Library.Includes(keep) && File.ReadAllText(file)=="keep","removing a chosen item never deletes the source");
            Console.WriteLine("PASS  first-run guide, opt-in selection, individual hiding, restore and category order across restarts");
        }

        private static void CheckManualVisibility(string root) {
            string desktop = Directory.CreateDirectory(Path.Combine(root,"ManualDesktop")).FullName;
            var store = new Store(Path.Combine(root,"ManualData"),desktop);
            store.Config.AutoHideDesktop = false;
            string exe = Path.Combine(desktop,"Portable.exe"), file = Path.Combine(desktop,"keep.txt"), shortcut = Path.Combine(desktop,"Game.url");
            string folder = Directory.CreateDirectory(Path.Combine(desktop,"Folder")).FullName;
            File.WriteAllText(exe,"fixture"); File.WriteAllText(file,"data"); File.WriteAllText(shortcut,"[InternetShortcut]\r\nURL=steam://rungameid/123456\r\n");
            var pin = store.AddPath(exe,null); store.Apply(pin);
            Verify(pin.KeepVisible && !Library.ReadDesktopItemsToHideAsync(desktop,store.Vault).Result.Contains(exe),"program bodies stay out of automatic discovery");
            var items = Library.ReadFilesAsync(desktop,store.Vault,new string[0],new[]{Library.FolderPin(pin)}).Result;
            items.AddRange(Library.BuildCatalog(new AppItem[0],new Entry[0],Library.ReadDesktopShortcuts(desktop,new string[0])));
            var errors = new System.Collections.Generic.List<string>();
            Verify(items.Count == 4 && items.All(i=>i.CanHide),"manual filter includes files, folders, pins and shortcuts");
            store.Config.Collect = false;
            Verify(Library.ChangeVisibility(store,items,true,errors) == 0,"collection switch prevents manual hiding");
            store.Config.Collect = true;
            Verify(Library.ChangeVisibility(store,items.Concat(items),true,errors)==4 && errors.Count == 0 && !File.Exists(shortcut) && File.ReadAllText(exe)=="fixture","hide mixed items once and leave portable program in place");
            store = new Store(store.Root,desktop);
            var hidden = store.Config.CatalogShortcuts.Where(e=>e.HideInPlace).Select(Library.HiddenDesktopItem).Concat(store.Config.Entries.Select(Library.FolderPin)).Concat(Library.MergeDesktopShortcuts(new LibraryItem[0],store.Config.CatalogShortcuts)).ToArray();
            Verify(hidden.All(i=>i.CanRestore) && Library.ChangeVisibility(store,hidden,false,errors)==4 && errors.Count==0,"restore mixed batch after restart");
            store = new Store(store.Root,desktop); store.Config.AutoHideDesktop = true;
            Verify(store.ApplyAll(false).Count==0 && store.Config.Entries.Single().KeepVisible && new[]{file,folder,exe,shortcut}.All(p=>store.CatalogAutoExclusions().Contains(p) && (File.GetAttributes(p)&FileAttributes.Hidden)==0),"manual visibility survives auto hide and keeps pin");
            Console.WriteLine("PASS  per-item desktop visibility, mixed selection, pinned program and restart");
        }

        private static void CheckImports(string root) {
            string desktop = Path.Combine(root,"DropDesktop"), data = Path.Combine(root,"DropData");
            Directory.CreateDirectory(desktop);
            string script = Path.Combine(desktop,"example.bat"), text = Path.Combine(desktop,"notes.md"), temp = Path.Combine(desktop,"test.crdownload");
            string link = Path.Combine(desktop,"Old.lnk"), game = Path.Combine(desktop,"Play.url"), external = Path.Combine(root,"External.txt");
            foreach (var p in new[] {script,text,temp,external}) File.WriteAllText(p,"untouched");
            File.WriteAllText(game,"[InternetShortcut]\r\nURL=steam://rungameid/123456\r\n");
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")), shortcut = null;
            try {
                shortcut = ((dynamic)shell).CreateShortcut(link);
                ((dynamic)shortcut).TargetPath = Path.Combine(root,"Missing.exe"); ((dynamic)shortcut).Save();
            } finally { Windows.Release(shortcut); Windows.Release(shell); }
            var store = new Store(data,desktop);
            foreach (var p in Library.ReadDesktopItemsToHideAsync(desktop,store.Vault).Result) store.AddCatalogHiddenItem(p);
            var hidden = store.Config.CatalogShortcuts.Select(Library.HiddenDesktopItem).ToArray();
            var files = Library.ReadFiles(desktop,store.Vault,new string[0],hidden);
            Verify(files.Count == 3 && files.Single(i => i.Target == link).OpenProblem != null && files.Single(i => i.Target == script).Name == "example.bat" &&
                hidden.All(i => (File.GetAttributes(i.Target) & FileAttributes.Hidden) != 0),"scripts, documents and missing-target links, skipping incomplete downloads");
            store.AddCatalogShortcut(game);
            var catalog = Library.BuildCatalog(new AppItem[0],store.Config.CatalogShortcuts,new AppItem[0]).Concat(files).ToArray();
            var copy = store.Config.Library.Copy(); copy.Assignments[Library.PathKey(text)] = CatalogSettings.Files;
            Library.Import(copy,store,catalog,new[] {script,game,external,game},CatalogSettings.Tools);
            Library.Import(copy,store,catalog,new[] {text},"");
            store.Config.Library = copy; store.Save(); store = new Store(data,desktop);
            var saved = store.Config.Library;
            Verify(saved.AddedPaths.Single() == external && saved.CategoryFor(catalog.Single(i => i.App != null)) == CatalogSettings.Tools &&
                saved.Assignments[Library.PathKey(script)] == CatalogSettings.Tools && saved.Assignments[Library.PathKey(text)] == CatalogSettings.Files,"multi-drop resolves stashed shortcuts without duplicates or unrelated category edits");
            Verify(store.ApplyAll(true).Count == 0 && File.ReadAllText(script) == "untouched" && File.ReadAllText(external) == "untouched" &&
                hidden.All(i => (File.GetAttributes(i.Target) & FileAttributes.Hidden) == 0),"restore originals without changing user data");
            Console.WriteLine("PASS  file recovery, broken targets, batch drops and preserved assignments");
        }

        private static void CheckCatalogWatch(string root) {
            var desktop = Path.Combine(root,"WatchDesktop");
            Directory.CreateDirectory(desktop);
            using (var changed = new AutoResetEvent(false))
            using (var watch = new CatalogWatch()) {
                watch.Watch(desktop,false,() => changed.Set());
                File.WriteAllText(Path.Combine(desktop,"Installer.exe"),"fixture");
                Verify(!changed.WaitOne(250),"installer file alone does not refresh the catalog");
                File.WriteAllText(Path.Combine(desktop,"New Game.url"),"[InternetShortcut]\r\nURL=steam://rungameid/123456\r\n");
                Verify(changed.WaitOne(4000) && Library.ReadDesktopShortcuts(desktop,new string[0]).Single().Name == "New Game",
                    "new launch shortcut triggers a refresh and is discoverable");
            }
            Console.WriteLine("PASS  shortcut notifications detect new launch entries without polling or adding installers");
        }

        private static void CheckGridSelection() {
            using (var grid = new IconGrid(true, item => null)) {
                var handle = grid.Handle;
                Func<int,IconItem> make = i=>new IconItem("App"+i,"same-icon",false,false,new LibraryItem {Key="id"+i},null);
                grid.SetItems(Enumerable.Range(0,325).Select(make));
                grid.Size=new Size(603,355);
                grid.EnsureVisible(297);
                var hit=grid.GetItemRect(297);
                Verify(grid.IndexAt(new Point(hit.Left+hit.Width/2,hit.Top+hit.Height/2))==297,"scrolled hit testing targets the displayed tile");
                grid.SelectIndex(297,false,false);grid.SelectIndex(315,false,true);
                Verify(grid.SelectionCount==19 && grid.IsSelected(302),"shift selection across rows");
                grid.SelectIndex(302,true,false);
                Verify(grid.SelectionCount==18 && !grid.IsSelected(302),"ctrl removes just the clicked tile");
                grid.SelectAllItems();Verify(grid.SelectionCount==325,"select all includes off-screen tiles");
                grid.ClearSelection();
                grid.SelectIndex(3,false,false); grid.SelectIndex(99,true,false);
                grid.EnsureVisible(300);
                grid.SetItems(new[]{make(99),make(8),make(3)});
                Verify(grid.Selection.Select(x=>x.Name).SequenceEqual(new[]{"App99","App3"}),"multi-selection survives reorder without selecting another entry sharing an icon");
                grid.SetItems(new[]{make(8)});
                Verify(grid.SelectionCount == 0 && grid.ItemAt(0).Name == "App8","filtered-out apps cannot be classified accidentally");
                grid.SetItems(new IconItem[0]);
                Verify(grid.Count==0 && !grid.Selection.Any(),"empty search resets selection");
            }
            Console.WriteLine("PASS  large-icon scrolling, multi-selection, filtering and empty results");
        }

        private static void CheckHiddenIcons() {
            int count=0;
            using(var started=new ManualResetEvent(false))using(var resume=new ManualResetEvent(false))
            using(var grid=new IconGrid(true,item=>{
                if(Interlocked.Increment(ref count)==1){started.Set();resume.WaitOne(2000);}
                return SystemIcons.Application.ToBitmap();
            })) {
                var handle=grid.Handle;
                grid.SetItems(Enumerable.Range(0,4).Select(i=>new IconItem("Icon","icon"+i,false,false,i,null)));
                Verify(started.WaitOne(2000),"shell reader started");grid.Hide();resume.Set();
                var time=Stopwatch.StartNew();
                while(time.ElapsedMilliseconds<120){Application.DoEvents();Thread.Sleep(1);}
                Verify(count==1 && grid.CachedCount==0,"hide drops pending and in-flight icon results");
                grid.Show();
                while(grid.CachedCount<4 && time.ElapsedMilliseconds<2500){Application.DoEvents();Thread.Sleep(1);}
                Verify(grid.CachedCount==4 && grid.HasIcon(0),"show restores the full visible range");
            }
            Console.WriteLine("PASS  hidden grid stops background lookups and restores visible icons on reopen");
        }
        private static void CheckSearchDuringSlowIcon() {
            using (var grid = new IconGrid(false, item => {
                if (item.Path == "slow") Thread.Sleep(450);
                return SystemIcons.Application.ToBitmap();
            }))
            using (var search = new TextBox()) {
                var handle = grid.Handle;
                var slow = new IconItem("Slow","slow",false,false,"Slow",null);
                var fast = new IconItem("Fast","fast",false,false,"Fast",null);
                grid.SetItems(new[] { slow });
                int refreshes = 0;
                var delay = new SearchDelay(search, delegate {
                    refreshes++;
                    grid.SetItems(search.Text == "Fast" ? new[] { fast } : new IconItem[0]);
                });
                var test = Stopwatch.StartNew();
                // Give the first icon request time to start, then type while its lookup is still blocked.
                while (test.ElapsedMilliseconds < 45) { Application.DoEvents(); Thread.Sleep(1); }
                search.Text = "F"; search.Text = "Fa"; search.Text = "Fast";
                while (refreshes == 0 && test.ElapsedMilliseconds < 400) { Application.DoEvents(); Thread.Sleep(1); }
                Verify(refreshes == 1 && !delay.Pending && grid.Count == 1 && grid.ItemAt(0).Name == "Fast" && test.ElapsedMilliseconds < 400,
                    "latest search result displays while the old icon is still loading");
                long searchMs = test.ElapsedMilliseconds;
                while (!grid.HasIcon(0) && test.ElapsedMilliseconds < 2500) { Application.DoEvents(); Thread.Sleep(1); }
                Verify(grid.HasIcon(0), "background icon attached to latest result");
                Console.WriteLine("PASS  latest search applied at " + searchMs + " ms during a 450 ms icon lookup; real icon appeared afterward");
            }
        }
    }
}
