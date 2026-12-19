using System;
using System.Runtime.InteropServices;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Diagnostics;

static class Nvidia {
    [DllImport("nvapi64.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern IntPtr nvapi_QueryInterface(uint id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Init();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int EnumGpu([Out] IntPtr[] list,out int count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Rails(IntPtr handle,[In,Out] uint[] status);
    static Delegate Query(uint id,Type t){return Marshal.GetDelegateForFunctionPointer(nvapi_QueryInterface(id),t);}
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Thermal(IntPtr handle,uint index,[In,Out] uint[] settings);
    static Thermal thermal;
    static Rails utilization;
    static Rails read;
    public static void FastRead(out string temp,out string usage,out string volts){
        volts=Voltage();temp="-";usage="-";
        try{
            var t=new uint[17];t[0]=0x20044;
            if(thermal!=null && thermal(gpu,15,t)==0 && t[1]>0 && t[5]>0 && t[5]<150)
                temp=t[5]+" \u00b0C";
            var u=new uint[18];u[0]=0x10048;
            if(utilization!=null && utilization(gpu,u)==0 && (u[2]&1)!=0 && u[3]<=100)usage=u[3]+"%";
        }catch{}
    }
    static IntPtr gpu;
    static bool tried;
    public static string Voltage(){
        try{
            if(!tried){
                tried=true;
                if(((Init)Query(0x0150e828,typeof(Init)))()!=0)return "-";
                var list=new IntPtr[64];int count;
                if(((EnumGpu)Query(0xe5ac921f,typeof(EnumGpu)))(list,out count)!=0 || count!=1)return "-";
                gpu=list[0];
                try{thermal=(Thermal)Query(0xe3640a56,typeof(Thermal));}catch{}
                try{utilization=(Rails)Query(0x60ded2ed,typeof(Rails));}catch{}
                read=(Rails)Query(0x465f9bcf,typeof(Rails));
            }
            if(read==null)return "-";
            // NVIDIA ClientVoltRailsGetStatus v1, live graphics rail in microvolts.
            uint[] status=new uint[64];
            status[0]=0x10000|76;
            if(read(gpu,status)==0 && status[10]>0 && status[10]<2000000)
                return (status[10]/1000000.0).ToString("F3");
        }catch{}
        return "-";
    }
}

static class Msi {
    static DateTime nextProbe;
    static readonly DateTime epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
    public static void Read(ref string temp,ref string clock,ref string watts,ref string volts){
        try{
            if(DateTime.UtcNow<nextProbe)return;
            using(var map=MemoryMappedFile.OpenExisting("MAHMSharedMemory",MemoryMappedFileRights.Read))
            using(var v=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read)){
                if(v.ReadUInt32(0)!=0x4d41484d || v.ReadUInt32(4)>>16!=2)return;
                double age=(DateTime.UtcNow-epoch).TotalSeconds-v.ReadUInt32(20);
                if(age<0 || age>2.5)return;
                int pos=v.ReadInt32(8),count=v.ReadInt32(12),stride=v.ReadInt32(16);
                if(pos<32 || stride<1324 || count>2048 || pos+(long)count*stride>v.Capacity)return;
                for(int i=0;i<count;i++,pos+=stride){
                    if(v.ReadInt32(pos+1316)!=-1)continue;
                    float value=v.ReadSingle(pos+1300);
                    if(!(value>0 && value<10000))continue;
                    byte[] data=new byte[520];
                    v.ReadArray(pos,data,0,520);
                    string name=Encoding.ASCII.GetString(data,0,260).Split('\0')[0].ToLowerInvariant();
                    string unit=Encoding.ASCII.GetString(data,260,260).Split('\0')[0];
                    if((name=="cpu temperature" || name=="cpu package temperature") && value<130)temp=value.ToString("F0")+" \u00b0C";
                    if(name=="cpu clock" && unit=="MHz")clock=(value/1000).ToString("F3")+" GHz";
                    if((name=="cpu power" || name=="cpu package power") && unit=="W")watts=value.ToString("F1");
                    if(name=="cpu voltage" || name=="cpu core voltage"){
                        if(unit=="mV")value/=1000;
                        if((unit=="V" || unit=="mV") && value<2)volts=value.ToString("F3");
                    }
                }
            }
        }catch{nextProbe=DateTime.UtcNow.AddSeconds(1);}    }
}

// Intel XTU exposes read-only monitor values via its installed monitoring library.
// Keep SDK initialization and reads separate from SSD and UI work.
static class IntelPower {
    static volatile string latest="-|-";
    static long timestamp;
    public static volatile string Status="Waiting for Intel sensors";
    public static string Snapshot(){
        return DateTime.UtcNow.Ticks-System.Threading.Interlocked.Read(ref timestamp)<TimeSpan.TicksPerSecond*2?latest:"-|-";
    }
    static void Set(string data){
        latest=data;
        System.Threading.Interlocked.Exchange(ref timestamp,DateTime.UtcNow.Ticks);
    }
    public static string Format(System.Collections.Generic.IDictionary<uint,decimal> values){
        decimal w,v;
        string power=values.TryGetValue(1000,out w) && w>0 && w<500?w.ToString("F1"):"-";
        // Prefer the processor rail. Never substitute a per-core requested VID.
        string voltage="-";
        foreach(uint key in new uint[]{2717909001,2768240644}){
            if(values.TryGetValue(key,out v) && v>0 && v<2){voltage=v.ToString("F3");break;}
        }
        return power+"|"+voltage;
    }
    public static void Run(System.Threading.ManualResetEvent stop){
        object lib=null;
        Type api=null;
        bool started=false;
        try{
            string file=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                @"Intel\Intel(R) Extreme Tuning Utility\Drivers\IntelOverclockingSDK.dll");
            if(!System.IO.File.Exists(file)){Status="Intel SDK unavailable";return;}
            var assembly=System.Reflection.Assembly.LoadFrom(file);
            Type root=assembly.GetType("Intel.Overclocking.SDK.IntelOverclockingLibrary",true);
            object sdk=Activator.CreateInstance(root);
            root.GetMethod("Initialize").Invoke(sdk,null);
            api=assembly.GetType("Intel.Overclocking.SDK.Monitoring.IMonitoringLibrary",true);
            lib=root.GetProperty("MonitoringLib").GetValue(sdk,null);
            if(!(bool)api.GetMethod("IsRunning").Invoke(lib,null)){
                api.GetMethod("Start").Invoke(lib,null);started=true;
            }
            var read=api.GetMethod("GetValues");
            while(!stop.WaitOne(0)){
                var values=(System.Collections.Generic.IEnumerable<System.Collections.Generic.KeyValuePair<uint,decimal>>)read.Invoke(lib,null);
                var data=new System.Collections.Generic.Dictionary<uint,decimal>();
                foreach(var item in values)data[item.Key]=item.Value;
                Set(Format(data));
                Status="Intel monitor count "+data.Count+" (W / V) "+latest.Replace('|','/');
                if(stop.WaitOne(125))break;
            }
            GC.KeepAlive(sdk);
        }catch(Exception error){Status="Intel SDK "+error.GetBaseException().GetType().Name;}
        finally{if(started)try{api.GetMethod("Stop").Invoke(lib,null);}catch{}}
    }
}
