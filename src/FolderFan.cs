using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskHarbor {
    // A temporary, read-only preview of a single directory. No index or watcher.
    internal sealed class FolderFan : Form {
        private readonly string folder;
        private readonly Tween progress;
        private readonly int row,curve;
        private readonly bool up,bendLeft;
        private readonly Bitmap layer;
        private readonly List<string> paths=new List<string>();
        private readonly List<Bitmap> images=new List<Bitmap>();
        private Rectangle[] hits=new Rectangle[1];
        private string caption="正在读取…";
        private int hot=-1;
        protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x80000|0x80;return p;}}
        internal FolderFan(string folder,Rectangle anchor,bool vertical) {
            this.folder=folder;paths.Add(folder);images.Add(null);
            FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
            AutoScaleMode=AutoScaleMode.None;AccessibleName="文件夹预览";
            var work=Windows.LiveArea(Screen.FromRectangle(anchor));var metric=Ui.Scale(this,new Size(256,56));
            row=Math.Min(metric.Height,Math.Max(28,(vertical?work.Height:Math.Max(anchor.Top-work.Top,work.Bottom-anchor.Bottom)-18)/6));
            curve=row;int w=Math.Min(work.Width,metric.Width+curve),h=row*6;
            int cx=anchor.Left+anchor.Width/2,cy=anchor.Top+anchor.Height/2;
            up=cy>=work.Top+work.Height/2;bendLeft=cx>=work.Left+work.Width/2;
            int x=vertical?(bendLeft?anchor.Left-w-10:anchor.Right+10):cx+(bendLeft?-w+row/2:-row/2);
            int y=vertical?(up?cy-h+row/2:cy-row/2):(up?anchor.Top-10-h:anchor.Bottom+10);
            Bounds=new Rectangle(Math.Max(work.Left,Math.Min(work.Right-w,x)),Math.Max(work.Top,Math.Min(work.Bottom-h,y)),w,h);
            layer=new Bitmap(w,h,PixelFormat.Format32bppPArgb);progress=new Tween(this,Draw);
        }
        internal static string[] Peek(string path) {
            return Directory.EnumerateFileSystemEntries(path).Take(48)
                .Where(s=>(File.GetAttributes(s)&(FileAttributes.Hidden|FileAttributes.System))==0).Take(5).ToArray();
        }
        protected override async void OnShown(EventArgs e) {
            base.OnShown(e);Draw();Activate();
            string[] found;
            try {found=await Task.Run(()=>Peek(folder));}
            catch(IOException){found=new string[0];}
            catch(UnauthorizedAccessException){found=new string[0];}
            catch(ArgumentException){found=new string[0];}
            if(IsDisposed || Disposing)return;
            caption=found.Length==0?"在资源管理器中查看":"打开文件夹";
            paths.AddRange(found);hits=new Rectangle[paths.Count];
            for(int i=0;i<found.Length;i++)images.Add(null);
            progress.To(1,255);Draw();
            for(int i=0;i<found.Length;i++) {
                string path=found[i];var image=await Task.Run(()=>Windows.GetIcon(false,path,true));
                if(IsDisposed || Disposing){if(image!=null)image.Dispose();return;}
                images[i+1]=image;if(progress.Value==1)Draw();
            }
        }
        protected override void OnDeactivate(EventArgs e){base.OnDeactivate(e);if(!Disposing && !IsDisposed)Close();}
        protected override void OnKeyDown(KeyEventArgs e) {
            if(e.KeyCode==Keys.Escape){Close();return;}
            if(e.KeyCode==Keys.Enter){Launch(Math.Max(0,hot));return;}
            if(e.KeyCode==Keys.Up || e.KeyCode==Keys.Down) {
                hot=hot<0?0:(hot+paths.Count+((e.KeyCode==Keys.Up)==up?1:-1))%paths.Count;Draw();
            }
            base.OnKeyDown(e);
        }
        private int Hit(Point point){return Array.FindIndex(hits,r=>r.Contains(point));}
        protected override void OnMouseMove(MouseEventArgs e){int next=Hit(e.Location);if(next==hot)return;hot=next;Cursor=hot<0?Cursors.Default:Cursors.Hand;Draw();}
        protected override void OnMouseLeave(EventArgs e){hot=-1;Draw();}
        private int pressed=-1;
        protected override void OnMouseDown(MouseEventArgs e){pressed=Hit(e.Location);base.OnMouseDown(e);}
        protected override void OnMouseClick(MouseEventArgs e){int i=Hit(e.Location);if(i>=0 && i==pressed && e.Button==MouseButtons.Left)Launch(i);}
        private void Launch(int i){string path=paths[i];Close();Ui.Try(null,()=>Windows.Open(false,path));}
        private void Draw() {
            if(IsDisposed || !IsHandleCreated)return;
            using(var g=Graphics.FromImage(layer)) {
                g.Clear(Color.Transparent);g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                for(int i=paths.Count-1;i>=0;i--){
                    double t=i==0?1:Math.Max(0,1-(1-progress.Value)/(1-i*.105));
                    int offset=(int)Math.Round(curve*t*i*i/25),distance=(int)Math.Round(row*t*i);
                    var rect=new Rectangle((bendLeft?curve-offset:offset)+2,(up?Height-row-distance:distance)+3,Width-curve-4,row-6);
                    hits[i]=t<.85?Rectangle.Empty:rect;if(t==0)continue;
                    using(var shape=Ui.Round(rect,rect.Height/2))
                    using(var tint=new SolidBrush(i==hot?Ui.Blue:Color.FromArgb(255-Ui.GlassStrength/4,247,250,255)))
                    using(var rim=new Pen(Color.FromArgb(72,Ui.Ink))) {g.FillPath(tint,shape);g.DrawPath(rim,shape);}
                    var ink=hot==i?Color.White:Ui.Ink;
                    var icon=new Rectangle(rect.Left+row/6,rect.Top+row/8,rect.Height-row/4,rect.Height-row/4);
                    if(i==0)Studio.DrawMark(g,icon.Left+icon.Width/2,icon.Top+icon.Height/2,icon.Width*.8f);
                    else if(images[i]!=null)g.DrawImage(images[i],icon);else g.DrawIcon(SystemIcons.Application,icon);
                    Material.Text(g,i==0?caption:Path.GetFileName(paths[i]),i==0?Ui.Bold:Ui.Body,ink,new Rectangle(rect.Left+row,rect.Top,rect.Width-row-row/4,rect.Height));
                }
            }
            DeskHarbor.Dock.PresentLayer(this,layer);
        }
        protected override void Dispose(bool disposing){if(disposing && layer!=null){layer.Dispose();foreach(var image in images)if(image!=null)image.Dispose();}base.Dispose(disposing);}
    }
}
