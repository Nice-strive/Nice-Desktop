using System;
using System.IO;
using System.Runtime.InteropServices;

namespace DeskHarbor {
    // IFileOperation can fall back to a permanent delete on some drives. Reject that
    // transfer in PreDeleteItem, before the shell touches the source.
    internal static class Recycle {
        [ComImport,Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOperation {
            void Advise(); void Unadvise(); void SetOperationFlags(uint flags); void SetProgressMessage(); void SetProgressDialog();
            void SetProperties();void SetOwnerWindow(IntPtr owner);void ApplyPropertiesToItem();void ApplyPropertiesToItems();
            void RenameItem();void RenameItems();void MoveItem();void MoveItems();void CopyItem();void CopyItems();
            void DeleteItem(IntPtr item,[MarshalAs(UnmanagedType.Interface)] ISink sink);
            void DeleteItems();void NewItem();void PerformOperations();void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)]out bool aborted);
        }
        [ComVisible(true),Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface ISink {
            void StartOperations();void FinishOperations(int result);
            void PreRenameItem(uint flags,IntPtr item,IntPtr name);void PostRenameItem(uint flags,IntPtr item,IntPtr name,int result,IntPtr created);
            void PreMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name);void PostMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int result,IntPtr created);
            void PreCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name);void PostCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int result,IntPtr created);
            [PreserveSig]int PreDeleteItem(uint flags,IntPtr item);void PostDeleteItem(uint flags,IntPtr item,int result,IntPtr created);
            void PreNewItem(uint flags,IntPtr folder,IntPtr name);void PostNewItem(uint flags,IntPtr folder,IntPtr name,IntPtr template,uint attributes,int result,IntPtr created);
            void UpdateProgress(uint total,uint done);void ResetTimer();void PauseTimer();void ResumeTimer();
        }
        [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
        public sealed class Guard : ISink {
            public bool Recycled;
            public int PreDeleteItem(uint flags,IntPtr item){return (flags & 0x80)!=0?0:unchecked((int)0x800704C7);}
            public void PostDeleteItem(uint flags,IntPtr item,int result,IntPtr created){Recycled=result>=0 && created!=IntPtr.Zero;}
            public void StartOperations(){}public void FinishOperations(int result){}
            public void PreRenameItem(uint flags,IntPtr item,IntPtr name){}public void PostRenameItem(uint flags,IntPtr item,IntPtr name,int result,IntPtr created){}
            public void PreMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name){}public void PostMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int result,IntPtr created){}
            public void PreCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name){}public void PostCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int result,IntPtr created){}
            public void PreNewItem(uint flags,IntPtr folder,IntPtr name){}public void PostNewItem(uint flags,IntPtr folder,IntPtr name,IntPtr template,uint attributes,int result,IntPtr created){}
            public void UpdateProgress(uint total,uint done){} public void ResetTimer(){}public void PauseTimer(){}public void ResumeTimer(){}
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,PreserveSig=false)]
        private static extern void SHCreateItemFromParsingName(string name,IntPtr context,ref Guid iid,out IntPtr item);
        internal static void Send(string path,IntPtr owner){
            if(!Path.IsPathRooted(path) || path.StartsWith(@"\\") || new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed)
                throw new IOException("此位置不支持安全回收。请在文件资源管理器中处理。");
            var op=(IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3AD05575-8857-4850-9277-11B85BDB8E09")));
            IntPtr item=IntPtr.Zero;
            try {
                var iid=new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
                SHCreateItemFromParsingName(path,IntPtr.Zero,ref iid,out item);
                // RECYCLEONDELETE | ADDUNDORECORD | EARLYFAILURE | NOERRORUI | NOCONFIRMATION | SILENT
                op.SetOperationFlags(0x20180414);op.SetOwnerWindow(owner);
                var guard=new Guard();op.DeleteItem(item,guard);op.PerformOperations();
                bool aborted;op.GetAnyOperationsAborted(out aborted);
                if(aborted || !guard.Recycled || Store.Exists(path))throw new IOException("未能确认移入回收站。请检查该项目和回收站。");
            }finally{if(item!=IntPtr.Zero)Marshal.Release(item);Marshal.FinalReleaseComObject(op);}
        }
    }
}
