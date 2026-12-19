using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DeskHarbor {
    internal static class SystemIconsCatalog {
        internal const string Computer="{20D04FE0-3AEA-1069-A2D8-08002B30309D}", Bin="{645FF040-5081-101B-9F08-00AA002F954E}";
        private static readonly Dictionary<string,string> names=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {Computer,"此电脑"},{Bin,"回收站"},{"{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}","网络"},
            {"{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}","控制面板"},{"{59031A47-3F72-44A7-89C5-5595FE6B30EE}","用户的文件"}
        };
        private const string PathKey=@"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel";
        internal static bool Known(string id){return id!=null && names.ContainsKey(id);}
        internal static string ParsingName(string target){return Known(target)?"::"+target:@"shell:AppsFolder\"+target;}
        [DllImport("shell32.dll")] private static extern void SHChangeNotify(int change,uint flags,IntPtr a,IntPtr b);
        [DllImport("shell32.dll")] private static extern int SHGetSpecialFolderLocation(IntPtr owner,int folder,out IntPtr pidl);
        private static int Read(string id){
            using(var key=Registry.CurrentUser.OpenSubKey(PathKey))return key==null?-1:(int)key.GetValue(id,-1);
        }
        private static void Write(string id,int value){
            if(!Known(id) || value < -1 || value>1)throw new IOException("无法识别系统图标。");
            if(Read(id)==value)return;
            using(var key=Registry.CurrentUser.CreateSubKey(PathKey)) {
                if(value<0)key.DeleteValue(id,false);else key.SetValue(id,value,RegistryValueKind.DWord);
            }
            IntPtr desktop;
            if(SHGetSpecialFolderLocation(IntPtr.Zero,0,out desktop)==0 && desktop!=IntPtr.Zero) {
                try {SHChangeNotify(0x1000,0,desktop,IntPtr.Zero);}finally{Marshal.FreeCoTaskMem(desktop);}
            }
        }
        internal static IEnumerable<LibraryItem> Items(Settings config){
            foreach(var pair in names){
                bool managed=config.SystemIconDefaults.ContainsKey(pair.Key);
                int state=Read(pair.Key);
                bool visible=state==0 || state==-1 && pair.Key==Bin;
                yield return new LibraryItem {Key="system:"+pair.Key,Name=pair.Value,Shell=true,Target=pair.Key,
                    App=new AppItem {Target=pair.Key,Name=pair.Value,ShellApp=true,Source="系统图标"},
                    SystemVisible=visible,SystemManaged=managed,Hint="Windows 系统图标 · "+pair.Value,
                    Pin=config.Entries.FirstOrDefault(e=>e.ShellApp && Store.Same(e.Target,pair.Key))};
            }
        }
        internal static void Change(Store store,string id,bool hide,bool forceShow=false){
            if(!Known(id))throw new IOException("未知的系统图标。");
            var records=store.Config.SystemIconDefaults;
            int original;
            if(hide){
                if(!store.IsCatalogCollected)throw new IOException("请先开启桌面收纳。");
                if(!records.ContainsKey(id)){
                    records.Add(id,Read(id));
                    try{store.Save();}catch{records.Remove(id);throw;}
                }
                Write(id,1);
            } else if(records.TryGetValue(id,out original)){
                Write(id,forceShow?0:original);records.Remove(id);
                try{store.Save();}catch{records.Add(id,original);throw;}
            } else if(forceShow)Write(id,0);
        }
        internal static void Apply(Settings config,bool restore,List<string> errors){
            foreach(var record in config.SystemIconDefaults){
                try{Write(record.Key,restore?record.Value:1);}catch(Exception ex){errors.Add("系统图标："+ex.Message);}
            }
        }
    }
}
