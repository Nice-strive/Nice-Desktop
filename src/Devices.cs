using System;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Devices.Radios;
using Windows.Devices.Enumeration;
using Windows.Devices.WiFi;
using Windows.Networking.Connectivity;
using Windows.Security.Credentials;
using Windows.Devices.Bluetooth;
using System.Linq;
using System.Collections.Generic;

namespace DeskHarbor {
    // These interfaces are opened on demand. No resident device watcher, network
    // access or service is needed while the flyout is closed.
    internal static class Devices {
        internal sealed class Choice {
            internal string Name,Status;
            internal bool Connected,Paired;
            internal Func<Task<bool>> Join;
        }
        private static Task Finish(IAsyncAction operation){
            var pending=new TaskCompletionSource<bool>();
            operation.Completed=(op,status)=>{try{op.GetResults();pending.TrySetResult(true);}catch(Exception ex){pending.TrySetException(ex);}};
            return pending.Task;
        }
        internal sealed class WifiNetwork {
            internal string Name, Band;
            internal int Bars;
            internal bool Connected, Secure, Personal, Saved;
            internal Func<string,Task<WiFiConnectionStatus>> Join;
            internal string Details {get{return (Secure?"加密":"开放")+(String.IsNullOrEmpty(Band)?"":"  ·  "+Band);}}
        }
        internal static WifiNetwork[] SortNetworks(IEnumerable<WifiNetwork> networks){
            return networks.Where(n=>!String.IsNullOrEmpty(n.Name)).OrderByDescending(n=>n.Connected)
                .ThenByDescending(n=>n.Bars).ThenBy(n=>n.Name,StringComparer.Ordinal)
                .GroupBy(n=>n.Name,StringComparer.Ordinal).Select(group=>group.First()).ToArray();
        }
        internal static async Task<WifiNetwork[]> Networks(bool scan){
            var choices=new List<WifiNetwork>();
            var adapters=await Complete(WiFiAdapter.FindAllAdaptersAsync());
            if(adapters.Count==0)throw new InvalidOperationException("未检测到 Wi-Fi 适配器");
            var saved=new HashSet<string>(StringComparer.Ordinal);
            try{
                foreach(var p in NetworkInformation.GetConnectionProfiles())if(p.IsWlanConnectionProfile)saved.Add(p.ProfileName);
            }catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
            foreach(var adapter in adapters){
                if(scan)await Finish(adapter.ScanAsync());
                var profile=await Complete(adapter.NetworkAdapter.GetConnectedProfileAsync());
                var current=profile!=null && profile.IsWlanConnectionProfile?profile.WlanConnectionProfileDetails.GetConnectedSsid():null;
                foreach(var network in adapter.NetworkReport.AvailableNetworks){
                    var name=network.Ssid;
                    if(String.IsNullOrEmpty(name))continue;
                    var auth=network.SecuritySettings.NetworkAuthenticationType;
                    int freq=network.ChannelCenterFrequencyInKilohertz;
                    var item=new WifiNetwork{Name=name,Connected=name==current,Bars=network.SignalBars,Saved=saved.Contains(name),
                        Band=freq>=5925000?"6 GHz":freq>=4900000?"5 GHz":freq>=2400000?"2.4 GHz":null,
                        Secure=auth!=NetworkAuthenticationType.Open80211,
                        Personal=auth==NetworkAuthenticationType.WpaPsk || auth==NetworkAuthenticationType.RsnaPsk || auth==NetworkAuthenticationType.Wpa3Sae};
                    item.Join=async delegate(string password){
                        var op=String.IsNullOrEmpty(password)?adapter.ConnectAsync(network,WiFiReconnectionKind.Manual):
                            adapter.ConnectAsync(network,WiFiReconnectionKind.Manual,new PasswordCredential{Password=password});
                        var pending=Complete(op);
                        if(await Task.WhenAny(pending,Task.Delay(15000))!=pending){
                            Observe(pending);op.Cancel();return WiFiConnectionStatus.Timeout;
                        }
                        return (await pending).ConnectionStatus;
                    };
                    choices.Add(item);
                }
                if(!String.IsNullOrEmpty(current) && !choices.Any(n=>n.Name==current && n.Connected))
                    choices.Add(new WifiNetwork{Name=current,Connected=true,Bars=profile.GetSignalBars()??0,Secure=profile.NetworkSecuritySettings.NetworkAuthenticationType!=NetworkAuthenticationType.Open80211});
            }
            return SortNetworks(choices);
        }
        internal static async Task<Choice[]> BluetoothDevices(){
            var choices=new List<Choice>();
            const string connected="System.Devices.Aep.IsConnected";
            var classic=BluetoothDevice.GetDeviceSelectorFromPairingState(true);
            var lowEnergy=BluetoothLEDevice.GetDeviceSelectorFromPairingState(true);
            var nearby=BluetoothDevice.GetDeviceSelectorFromPairingState(false);
            var nearbyLe=BluetoothLEDevice.GetDeviceSelectorFromPairingState(false);
            var queries=new[]{classic,lowEnergy,nearby,nearbyLe}.Select(selector=>Complete(DeviceInformation.FindAllAsync(selector,new[]{connected},DeviceInformationKind.AssociationEndpoint))).ToArray();
            var all=Task.WhenAll(queries);
            await Task.WhenAny(all,Task.Delay(5500));
            Observe(all);
            if(!queries.Any(q=>q.Status==TaskStatus.RanToCompletion))throw new InvalidOperationException("无法读取蓝牙设备");
            foreach(var query in queries){
                if(query.Status!=TaskStatus.RanToCompletion)continue;
                var items=query.Result;
                foreach(var info in items){
                    if(String.IsNullOrWhiteSpace(info.Name) || !info.Pairing.IsPaired && !info.Pairing.CanPair)continue;
                    object value;bool active=info.Properties.TryGetValue(connected,out value) && true.Equals(value);
                    var device=new Choice{Name=info.Name,Connected=active,Paired=info.Pairing.IsPaired,Status=active?"已连接":info.Pairing.IsPaired?"已配对":"配对"};
                    if(!device.Paired)device.Join=async delegate{
                        var result=await Complete(info.Pairing.PairAsync());
                        return result.Status==DevicePairingResultStatus.Paired || result.Status==DevicePairingResultStatus.AlreadyPaired;
                    };
                    choices.Add(device);
                }
            }
            return choices.OrderByDescending(c=>c.Connected).ThenByDescending(c=>c.Paired).GroupBy(c=>c.Name).Select(g=>g.First()).ToArray();
        }
        internal static async void Observe(Task pending){try{await pending.ConfigureAwait(false);}catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}}
        [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class Enumerator {}
        [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface Endpoints {
            void EnumAudioEndpoints(int flow,uint state,out DeviceList list);
            void GetDefaultAudioEndpoint(int flow,int role,out Device device);
        }
        [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface Device {
            void Activate(ref Guid iid,uint context,IntPtr parameters,[MarshalAs(UnmanagedType.IUnknown)] out object result);
            void OpenPropertyStore(int mode,out Properties properties);
            void GetId([MarshalAs(UnmanagedType.LPWStr)]out string id);
        }
        [ComImport,Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface DeviceList {void GetCount(out uint n);void Item(uint i,out Device device);}
        [StructLayout(LayoutKind.Sequential)] private struct Key {internal Guid Set;internal uint Id;}
        [StructLayout(LayoutKind.Explicit,Size=24)] private struct Value {[FieldOffset(0)]internal ushort Type;[FieldOffset(8)]internal IntPtr Text;}
        [DllImport("ole32.dll")] private static extern int PropVariantClear(ref Value value);
        [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface Properties {void Count();void At();void GetValue(ref Key key,out Value value);}
        [ComImport,Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] private class PolicyClient {}
        [ComImport,Guid("F8679F50-850A-41CF-9C72-430F290290C8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface Policy {
            void Mix();void Format();void Reset();void SetFormat();void Period();void SetPeriod();
            void Share();void SetShare();void Property();void SetProperty();
            void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)]string id,int role);
        }
        internal sealed class Output {internal string Id,Name;internal bool Selected;}
        internal static Output[] Outputs(){
            var result=new System.Collections.Generic.List<Output>();
            Endpoints endpoints=null;DeviceList devices=null;Device current=null;
            try {
                endpoints=(Endpoints)new Enumerator();endpoints.EnumAudioEndpoints(0,1,out devices);
                uint count;devices.GetCount(out count);string selected=null;
                try{endpoints.GetDefaultAudioEndpoint(0,1,out current);current.GetId(out selected);}catch(COMException){}
                for(uint i=0;i<count;i++) {
                    Device d=null;Properties p=null;
                    try {
                        devices.Item(i,out d);string id;d.GetId(out id);d.OpenPropertyStore(0,out p);
                        var key=new Key{Set=new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),Id=14};Value value;p.GetValue(ref key,out value);
                        try{result.Add(new Output{Id=id,Selected=Store.Same(id,selected),Name=value.Type==31?Marshal.PtrToStringUni(value.Text):"输出设备 "+(i+1)});}
                        finally{PropVariantClear(ref value);}
                    }catch(COMException){}finally{Windows.Release(p);Windows.Release(d);}
                }
                return result.ToArray();
            }finally{Windows.Release(current);Windows.Release(devices);Windows.Release(endpoints);}
        }
        internal static void SelectOutput(string id){
            var outputs=Outputs();var previous=Array.Find(outputs,d=>d.Selected);
            if(!Array.Exists(outputs,d=>Store.Same(d.Id,id)))throw new InvalidOperationException("设备已断开");
            if(previous!=null && Store.Same(previous.Id,id))return;
            var policy=(Policy)new PolicyClient();
            try {
                policy.SetDefaultEndpoint(id,1);
                try{policy.SetDefaultEndpoint(id,0);}catch{if(previous!=null)policy.SetDefaultEndpoint(previous.Id,1);throw;}
            }finally{Windows.Release(policy);}
        }
        [ComImport,Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface Volume {
            void Register();void Unregister();void ChannelCount();void SetLevel();
            void SetMasterVolumeLevelScalar(float scalar,IntPtr context);
            void GetLevel();void GetMasterVolumeLevelScalar(out float value);
            void SetChannel();void SetChannelScalar();void GetChannel();void GetChannelScalar();
            void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute,IntPtr context);
            void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }
        internal struct Sound {internal int Level;internal bool Muted;}
        internal static Sound Audio(int? level=null,bool? mute=null) {
            Endpoints endpoints=null;Device device=null;object raw=null;
            try {
                endpoints=(Endpoints)new Enumerator();endpoints.GetDefaultAudioEndpoint(0,1,out device);
                var iid=typeof(Volume).GUID;device.Activate(ref iid,23,IntPtr.Zero,out raw);
                var volume=(Volume)raw;
                if(level.HasValue)volume.SetMasterVolumeLevelScalar(Math.Min(100,Math.Max(0,level.Value))/100f,IntPtr.Zero);
                if(mute.HasValue)volume.SetMute(mute.Value,IntPtr.Zero);
                float value;bool muted;volume.GetMasterVolumeLevelScalar(out value);volume.GetMute(out muted);
                return new Sound{Level=(int)Math.Round(100*value),Muted=muted};
            } finally {Windows.Release(raw);Windows.Release(device);Windows.Release(endpoints);}
        }
        internal static int Brightness(int? level=null) {
            string type=level.HasValue?"WmiMonitorBrightnessMethods":"WmiMonitorBrightness";
            using(var query=new ManagementObjectSearcher(@"root\wmi","SELECT * FROM "+type+" WHERE Active=TRUE"))
            using(var results=query.Get()) {
                foreach(ManagementObject item in results)using(item) {
                    if(!level.HasValue)return Convert.ToInt32(item["CurrentBrightness"]);
                    byte value=(byte)Math.Min(100,Math.Max(0,level.Value));
                    if(Convert.ToUInt32(item.InvokeMethod("WmiSetBrightness",new object[]{0u,value}))==0)return value;
                }
            }
            return -1;
        }
        // Use Windows' own WinRT metadata; a separate Windows SDK isn't required.
        private static Task<T> Complete<T>(IAsyncOperation<T> operation) {
            var pending=new TaskCompletionSource<T>();
            operation.Completed=(op,status)=>{
                try {pending.TrySetResult(op.GetResults());}
                catch(Exception ex){pending.TrySetException(ex);}
            };
            return pending.Task;
        }
        internal static async Task<Radio[]> Radios() {
            var both=new Radio[2];
            foreach(var radio in await Complete(Radio.GetRadiosAsync())) {
                if(radio.Kind==RadioKind.WiFi)both[0]=radio;
                if(radio.Kind==RadioKind.Bluetooth)both[1]=radio;
            }
            return both;
        }
        internal static async Task<bool> Toggle(Radio radio) {
            if(radio==null || (radio.State!=RadioState.On && radio.State!=RadioState.Off))return false;
            var next=radio.State==RadioState.On?RadioState.Off:RadioState.On;
            if(await Complete(Radio.RequestAccessAsync())!=RadioAccessStatus.Allowed)return false;
            return await Complete(radio.SetStateAsync(next))==RadioAccessStatus.Allowed;
        }
    }
}
