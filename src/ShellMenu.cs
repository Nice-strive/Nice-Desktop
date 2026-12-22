using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace DeskHarbor {
    internal sealed class ShellMenu : NativeWindow {
        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem {
            void BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, out IContextMenu menu);
        }
        [ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IContextMenu {
            [PreserveSig] int QueryContextMenu(IntPtr menu,uint index,uint first,uint last,uint flags);
            void InvokeCommand(ref Command info);
            [PreserveSig] int GetCommandString(UIntPtr id,uint kind,IntPtr reserved,[MarshalAs(UnmanagedType.LPWStr)] StringBuilder value,uint length);
        }
        [ComImport, Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IContextMenu3 {
            void Query(); void Invoke(); void GetString(); void HandleMessage();
            [PreserveSig] int HandleMenuMsg2(uint msg,IntPtr w,IntPtr l,out IntPtr result);
        }
        [StructLayout(LayoutKind.Sequential)] private struct Command {
            public int size,mask; public IntPtr owner,verb,parameters,directory; public int show,hotkey; public IntPtr icon;
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,PreserveSig=false)]
        private static extern void SHCreateItemFromParsingName(string name,IntPtr context,ref Guid iid,out IShellItem item);
        [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
        [DllImport("user32.dll")] private static extern int GetMenuItemCount(IntPtr menu);
        [DllImport("user32.dll")] private static extern int GetMenuItemID(IntPtr menu,int position);
        [DllImport("user32.dll")] private static extern bool RemoveMenu(IntPtr menu,uint position,uint flags);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern bool AppendMenu(IntPtr menu,uint flags,IntPtr id,string text);
        [DllImport("user32.dll")] private static extern int TrackPopupMenuEx(IntPtr menu,uint flags,int x,int y,IntPtr owner,IntPtr options);
        private IContextMenu3 extension;
        protected override void WndProc(ref Message m) {
            if (extension != null && (m.Msg==0x117 || m.Msg==0x2b || m.Msg==0x2c || m.Msg==0x120)) {
                IntPtr result;
                if (extension.HandleMenuMsg2((uint)m.Msg,m.WParam,m.LParam,out result)==0) { m.Result=result; return; }
            }
            base.WndProc(ref m);
        }
        internal const int Move = 0x7001, Open = 0x7002, Invoked = 0x7003, Delete=0x7004, Return=0x7005, Unlink=0x7006, Rename=0x7007;
        private static void ProtectCollectedItem(IntPtr popup,IContextMenu context,bool managed) {
            // The shell knows only the vault path, not the original desktop location.
            var name=new StringBuilder(128);
            for (int i=GetMenuItemCount(popup)-1;i>=0;--i) {
                int id=GetMenuItemID(popup,i);
                if (id<1 || id>0x6fff) continue;
                name.Clear();
                if (context.GetCommandString(new UIntPtr((uint)(id-1)),4,IntPtr.Zero,name,128)!=0) continue;
                switch (name.ToString().ToLowerInvariant()) {
                    case "cut": if(managed)RemoveMenu(popup,(uint)i,0x400); break;
                    case "rename": case "delete": RemoveMenu(popup,(uint)i,0x400);break;
                }
            }
        }
        internal int Show(Form owner,LibraryItem item,Point point,string deletePath,bool canUnlink) {
            IShellItem target=null; IContextMenu context=null;
            var popup=CreatePopupMenu();
            if (popup==IntPtr.Zero) throw new InvalidOperationException("无法创建右键菜单。");
            try {
                if (item!=null) {
                    try {
                        var iid=typeof(IShellItem).GUID;
                        SHCreateItemFromParsingName(item.Shell ? SystemIconsCatalog.ParsingName(item.Target) : item.Target,IntPtr.Zero,ref iid,out target);
                        var handler=new Guid("3981e225-f559-11d3-8e3a-00c04f6837d5");
                        iid=typeof(IContextMenu).GUID;
                        target.BindToHandler(IntPtr.Zero,ref handler,ref iid,out context);
                        int result=context.QueryContextMenu(popup,0,1,0x6fff,Control.ModifierKeys.HasFlag(Keys.Shift) ? 0x100u : 0u);
                        if (result<=0) throw new COMException();
                        extension=context as IContextMenu3;
                        ProtectCollectedItem(popup,context,item.CanRestore || item.App!=null);
                    } catch (COMException) { AppendMenu(popup,0,new IntPtr(Open),"打开"); }
                    AppendMenu(popup,0x800,IntPtr.Zero,null);
                    AppendMenu(popup,0,new IntPtr(Rename),"重命名…\tF2");
                    AppendMenu(popup,0,new IntPtr(Return),"移到桌面并移出收纳盒");
                    if(deletePath!=null)AppendMenu(popup,0,new IntPtr(Delete),"删除到回收站…");
                    else if(canUnlink)AppendMenu(popup,0,new IntPtr(Unlink),"从收纳盒移除（保留原件）");
                }
                AppendMenu(popup,0,new IntPtr(Move),"移动到分类…");
                AssignHandle(owner.Handle);
                int id=TrackPopupMenuEx(popup,0x102,point.X,point.Y,owner.Handle,IntPtr.Zero);
                if (id<=0 || id>=0x7000 || context==null) return id;
                var info=new Command { size=Marshal.SizeOf(typeof(Command)),owner=owner.Handle,verb=new IntPtr(id-1),show=1 };
                context.InvokeCommand(ref info);
                return Invoked;
            } finally {
                if (Handle!=IntPtr.Zero) ReleaseHandle();
                DestroyMenu(popup); extension=null; Windows.Release(context); Windows.Release(target);
            }
        }
    }
}
