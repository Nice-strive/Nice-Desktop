using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace DeskHarbor {
    internal sealed class Welcome : Form {
        public Welcome() {
            Ui.Form(this,"Nice Desktop · 新手指南",585,375);
            FormBorderStyle=FormBorderStyle.FixedDialog; MaximizeBox=MinimizeBox=false;
            StartPosition=FormStartPosition.CenterParent; ShowInTaskbar=false;
            var body=new TableLayoutPanel { Dock=DockStyle.Fill,Padding=new Padding(22),ColumnCount=1,RowCount=4 };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int i=0;i<4;i++) body.RowStyles.Add(new RowStyle(i==2?SizeType.Percent:SizeType.AutoSize,i==2?100:0));
            var progress=Ui.Label("",Ui.Bold,Ui.Accent); var heading=Ui.Label("",Ui.Title,Ui.Ink);
            var head=new Panel {Dock=DockStyle.Fill,Height=Ui.Scale(this,new Size(0,33)).Height,Margin=Padding.Empty};
            var stepsBar=new Steps { Dock=DockStyle.Right,Width=Ui.Scale(this,new Size(142,0)).Width };
            head.Controls.Add(progress);head.Controls.Add(stepsBar);
            body.Controls.Add(head,0,0); body.Controls.Add(heading,0,1);
            var tips=new Ui.GlassCard { Dock=DockStyle.Fill,Padding=new Padding(18),Margin=new Padding(0,10,0,16) };
            tips.SizeChanged+=delegate { Ui.RoundControl(tips,23); };
            var steps=new Label[3];
            for(int i=2;i>=0;i--) {
                steps[i]=new Label { Dock=DockStyle.Top,Height=Ui.Scale(this,new Size(0,45)).Height,Font=Ui.Body,TextAlign=ContentAlignment.MiddleLeft };
                tips.Controls.Add(steps[i]);
            }
            body.Controls.Add(tips,0,2);
            var actions=Ui.Row(); var next=Ui.Button("下一步",true); var previous=Ui.Button("上一步",false); var skip=Ui.Button("先跳过",false);
            actions.Controls.AddRange(new Control[]{next,previous,skip}); body.Controls.Add(actions,0,3); Controls.Add(body);
            var pages=new[]{
                new[]{"先认识桌面上的小横条","屏幕底部放图标的小横条叫 Dock。","点最左边的蓝色图标，就能打开「应用与文件」收纳盒。","首次安装时盒子是空的。桌面上的东西都还在原处。"},
                new[]{"试着放进一个图标","点收纳盒右上角的「＋ 挑选项目」。","在名称左边的小方框打勾，可以一次选好几个。","点「只加入，保留桌面图标」。盒子里多了入口，桌面不变。"},
                new[]{"想让桌面清爽一点？","在盒子里单击一个项目，再点下方「从桌面隐藏」。","想两边都看得到？选中图标，点「放回桌面」。","只想留在桌面？按住图标，拖到桌面空白处松手。"},
                new[]{"分类、排序和找回","选中图标，点「移动到分类」，选好分类再点「保存」。","右键点顶部的分类名，选「左移分类」或「右移分类」。","找不到项目就点「全部」。从开始菜单打开 Nice Desktop 可重看指南。"}
            };
            int page=0;
            Action render=delegate {
                stepsBar.ShowStep(page,pages.Length);
                progress.Text="新手指南     "+(page+1)+" / "+pages.Length;
                heading.Text=pages[page][0];
                for(int i=0;i<steps.Length;i++) steps[i].Text=(i+1)+"    "+pages[page][i+1];
                previous.Enabled=page!=0; next.Text=page==pages.Length-1?"打开收纳盒":"下一步";
            };
            next.Click+=delegate { if (page==pages.Length-1) DialogResult=DialogResult.OK; else { page++; render(); } };
            previous.Click+=delegate { page--; render(); };
            skip.DialogResult=DialogResult.Cancel; CancelButton=skip; AcceptButton=next; render();
        }
    }

    internal sealed class CollectionPicker : Form {
        private readonly HashSet<LibraryItem> chosen = new HashSet<LibraryItem>();
        public LibraryItem[] Items { get { return chosen.ToArray(); } }
        public bool HideChosen { get; private set; }
        public string Group { get; private set; }
        public CollectionPicker(IEnumerable<LibraryItem> source,bool canHide,CatalogSettings library,string group) {
            Ui.Form(this,"挑选项目",740,552); MinimumSize=Ui.Scale(this,new Size(675,440));
            StartPosition=FormStartPosition.CenterParent; ShowInTaskbar=false;
            var entries=source.ToArray();
            var body=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=1,RowCount=6,Padding=new Padding(16) };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int i=0;i<6;i++) body.RowStyles.Add(new RowStyle(i==3?SizeType.Percent:SizeType.AutoSize,i==3?100:0));
            body.Controls.Add(Ui.Label("勾选想放进收纳盒的项目",Ui.Title,Ui.Ink),0,0);
            body.Controls.Add(Ui.Label("可以分两次添加：想留在桌面的先点「只加入」，想收起来的再点「加入并隐藏」。",Ui.Body,Ui.Muted),0,1);
            var bar=Ui.Row(); var scope=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="项目来源" };
            scope.Items.AddRange(new object[]{"桌面上的项目","所有可选项目","已勾选","系统图标"}); scope.SelectedIndex=entries.Any(i=>i.CanHide)?0:1;
            var query=new TextBox { Width=Ui.Scale(this,new Size(230,0)).Width,AccessibleName="搜索项目" };
            var target=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="加入分类",Width=Ui.Scale(this,new Size(140,0)).Width };
            target.Items.Add(new LibraryCategory {Id="",Name="保留原分类"}); target.Items.AddRange(library.Categories.Cast<object>().ToArray());
            target.SelectedIndex=Math.Max(0,library.Categories.FindIndex(c=>c.Id==group)+1);
            bar.Controls.AddRange(new Control[]{scope,Ui.Label("搜索",Ui.Body,Ui.Ink),query,Ui.Label("分类",Ui.Body,Ui.Muted),target});
            foreach (Control c in bar.Controls) c.Anchor=AnchorStyles.Left;
            body.Controls.Add(bar,0,2);
            var list=new ListView { Dock=DockStyle.Fill,CheckBoxes=true,FullRowSelect=true,View=View.Details,BorderStyle=BorderStyle.None,ShowItemToolTips=true,HeaderStyle=ColumnHeaderStyle.Nonclickable,AccessibleName="可选项目" };
            list.Columns.Add("名称"); list.Columns.Add("位置"); list.Columns.Add("当前分类");
            list.SizeChanged+=delegate { int w=Math.Max(200,list.ClientSize.Width-24); list.Columns[0].Width=w*55/100; list.Columns[1].Width=w/4; list.Columns[2].Width=w/5; };
            body.Controls.Add(list,0,3);
            var note=Ui.Label("",Ui.Body,Ui.Muted); body.Controls.Add(note,0,4);
            var row=Ui.Row(); var add=Ui.Button("只加入，保留桌面图标",true); var hide=Ui.Button("加入并隐藏",false); var cancel=Ui.Button("取消",false);
            row.Controls.AddRange(new Control[]{add,hide,cancel}); body.Controls.Add(row,0,5); Controls.Add(body);
            bool filling=false;
            Action update=delegate {
                int eligible=chosen.Count(i=>i.CanHide);
                add.Enabled=chosen.Count>0; hide.Enabled=canHide && eligible>0;
                note.Text="已勾选 "+chosen.Count+" 项  ·  "+(canHide ? "其中 "+eligible+" 项可以从桌面隐藏。其他项目只会加入收纳盒。" : "桌面收纳已关闭，只能添加入口。");
            };
            list.ItemChecked+=delegate(object sender,ItemCheckedEventArgs e) {
                if (filling) return;
                var item=(LibraryItem)e.Item.Tag;
                if (e.Item.Checked) chosen.Add(item); else chosen.Remove(item);
                update();
            };
            Action filter=delegate {
                filling=true; list.BeginUpdate();
                try {
                    list.Items.Clear();
                    foreach(var i in entries) {
                        if (scope.SelectedIndex==0 && !i.CanHide || scope.SelectedIndex==2 && !chosen.Contains(i) || scope.SelectedIndex==3 && !i.SystemIcon) continue;
                        if (i.Name.IndexOf(query.Text.Trim(),StringComparison.CurrentCultureIgnoreCase)<0) continue;
                        var category=library.Categories.FirstOrDefault(c=>c.Id==library.CategoryFor(i));
                        var item=new ListViewItem(new[]{i.Name,i.CanHide?"桌面":i.CanRestore?"已隐藏":i.App!=null?"已安装应用":"其他位置",category==null?"未分类":category.Name}) { Tag=i,ToolTipText=i.Hint };
                        list.Items.Add(item); item.Checked=chosen.Contains(i);
                    }
                } finally { list.EndUpdate(); filling=false; update(); }
            };
            var delay=new SearchDelay(query,filter); scope.SelectedIndexChanged+=delegate { delay.Apply(); };
            Shown+=delegate { delay.Apply(); query.Focus(); };
            add.Click+=delegate { Group=((LibraryCategory)target.SelectedItem).Id; DialogResult=DialogResult.OK; };
            hide.Click+=delegate { Group=((LibraryCategory)target.SelectedItem).Id; HideChosen=true; DialogResult=DialogResult.OK; };
            CancelButton=cancel; cancel.DialogResult=DialogResult.Cancel;
        }
    }
}
