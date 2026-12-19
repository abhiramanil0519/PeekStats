using System;
using System.Diagnostics;

using System.Management;
using System.Runtime.InteropServices;


static class Sensors {
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In,Out] long[] data);
    [DllImport("powrprof.dll")] static extern uint CallNtPowerInformation(int level,IntPtr input,int size,[Out]int[] output,int bytes);
    [DllImport("nvml.dll")] static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index,out IntPtr gpu);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr gpu,int sensor,out uint temp);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetMemoryInfo(IntPtr gpu,[Out]ulong[] mem);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr gpu,[Out]uint[] util);
    [DllImport("nvml.dll")] static extern int nvmlShutdown();
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetPowerUsage(IntPtr gpu,out uint mw);
    static IntPtr gpu;
    static string lastWatts="-",lastVolts="-";
    static long nextGpu;
    static readonly Stopwatch elapsed=Stopwatch.StartNew();
    static long nextCpu;
    static string cachedCpu="-", cachedClock="-";
    internal static string Electrical(string watts,string volts){
        decimal value;
        if(decimal.TryParse(watts,out value) && value>=100)watts=value.ToString("F0");
        return "PWR "+watts.PadLeft(4)+"W  Volt "+volts+" V";
    }
    static bool initialized;
    static long oldTotal,oldIdle;
    static volatile PerformanceCounter performance;
    static bool triedCounter;
    const string Degree=" \u00b0C";
    public static string[] Sample(string temp,string fps,string low,string watts="-",string volts="-"){
        string clock="-",cpu="-",ram="-",usage="-",vram="-",gt="-";
        string gw="-",gv="-";
        bool update=elapsed.ElapsedMilliseconds>=nextCpu;
        if(update){
            nextCpu=elapsed.ElapsedMilliseconds+90;
            long idle,k,u;
            if(GetSystemTimes(out idle,out k,out u)){
                long delta=k+u-oldTotal;
                if(oldTotal>0 && delta>0)cpu=Math.Max(0,100.0*(delta-idle+oldIdle)/delta).ToString("F0")+"%";
                oldTotal=k+u;oldIdle=idle;
            }
            try{
                int[] power=new int[Environment.ProcessorCount*6];
                if(CallNtPowerInformation(11,IntPtr.Zero,0,power,power.Length*4)==0){
                    double mhz=0;
                    for(int i=2;i<power.Length;i+=6)mhz+=power[i];
                    mhz/=Environment.ProcessorCount;
                    if(!triedCounter){
                        triedCounter=true;
                        System.Threading.ThreadPool.QueueUserWorkItem(delegate{
                        try{
                            var counter=new PerformanceCounter("Processor Information","% Processor Performance","_Total");
                            counter.NextValue();
                            performance=counter;
                        }catch{}
                    });
                    }
                    if(performance!=null){
                        float percent=performance.NextValue();
                        if(percent>0)mhz=power[1]*percent/100.0;
                    }
                    if(mhz>0)clock=(mhz/1000).ToString("F2")+" GHz";
                }
            }catch{performance=null;}
            cachedCpu=cpu;cachedClock=clock;
        }else{cpu=cachedCpu;clock=cachedClock;}
        long[] mem={64,0,0,0,0,0,0,0};
        if(GlobalMemoryStatusEx(mem))ram=((mem[1]-mem[2])/1073741824.0).ToString("F1")+" / "+(mem[1]/1073741824.0).ToString("F1")+" GiB";
        lock(sync){
            if(!polling && elapsed.ElapsedMilliseconds>=nextGpu){
                nextGpu=elapsed.ElapsedMilliseconds+45;
                polling=true;
                System.Threading.ThreadPool.QueueUserWorkItem(delegate{PollGpu();});
            }
            if(DateTime.UtcNow-updated<TimeSpan.FromMilliseconds(500)){
                gt=lastTemp;usage=lastUsage;vram=lastMemory;gw=lastWatts;gv=lastVolts;
            }
        }
        Msi.Read(ref temp,ref clock,ref watts,ref volts);
        return new[]{"CPU temp   "+temp,"CPU clock  "+clock,Electrical(watts,volts),"GPU temp   "+gt,"VRAM       "+vram,Electrical(gw,gv),
            "CPU usage  "+cpu,"GPU usage  "+usage,"FPS        "+fps,"1% low     "+low,"RAM        "+ram};
    }
    static readonly object sync=new object();
    static DateTime updated;
    static bool polling;
    static string lastTemp,lastUsage,lastMemory;
    static void PollGpu(){
        string gt="-",usage="-",vram="-",watts="-",volts="-";
        Nvidia.FastRead(out gt,out usage,out volts);
        for(int attempt=0;attempt<2;attempt++)try{
            if(!initialized)initialized=nvmlInit_v2()==0;
            if(initialized && gpu==IntPtr.Zero)nvmlDeviceGetHandleByIndex_v2(0,out gpu);
            if(gpu!=IntPtr.Zero){
                uint t,mw;
                if(nvmlDeviceGetPowerUsage(gpu,out mw)==0 && mw<500000)watts=(mw/1000.0).ToString("F1");
                ulong[] m=new ulong[3];
                uint[] rates=new uint[2];
                if(gt=="-" && nvmlDeviceGetTemperature(gpu,0,out t)==0 && t>0 && t<150)gt=t+Degree;

                if(gpu!=IntPtr.Zero && nvmlDeviceGetMemoryInfo(gpu,m)==0)vram=(m[2]>>20)+" / "+(m[0]>>20)+" MiB";
                if(usage=="-" && gpu!=IntPtr.Zero && nvmlDeviceGetUtilizationRates(gpu,rates)==0)usage=rates[0]+"%";
            }
            if(initialized && (gt=="-" || usage=="-" || watts=="-")){nvmlShutdown();initialized=false;gpu=IntPtr.Zero;}
            if(gt!="-" && usage!="-" && watts!="-")break;
        }catch{gpu=IntPtr.Zero;break;}

        lock(sync){
            polling=false;lastWatts=watts;lastVolts=volts;
            lastTemp=gt;lastUsage=usage;lastMemory=vram;
            updated=DateTime.UtcNow;
        }
    }
    static ManagementObject dell;
    static DateTime retry;
    static int sensor;
    public static string Status="";
    static uint Thermal(uint command){
        const string method="Thermal_Information";
        using(var input=dell.GetMethodParameters(method)){
            input["arg2"]=command;
            using(var output=dell.InvokeMethod(method,input,null)){
                if(output!=null && output["argr"]!=null)return Convert.ToUInt32(output["argr"]);
            }
        }
        throw new InvalidOperationException("Dell returned no thermal data");
    }
    // Thermal_Information 02 gives counts, 03 lists resources, 04 reads a temperature.
    internal static int Discover(Func<uint,uint> read){
        uint counts=read(2);
        int fans=(int)(counts&255), sensors=(int)((counts>>8)&255);
        if(fans>16 || sensors<1 || sensors>32)return 1;
        int first=0;
        for(int i=0;i<sensors;i++){
            uint resource=read((uint)(((fans+i)<<8)|3));
            int id=(int)(resource&255);
            if(id==1)return 1;
            if(i==0 && id>0 && id<=48)first=id;
        }
        // On the G15 the first thermal channel is the CPU.
        return first==0?1:first;
    }
    public static string CpuTemp(){
        if(DateTime.UtcNow<retry)return "-";
        try{
            if(dell==null){
                using(var search=new ManagementObjectSearcher(@"root\WMI","SELECT * FROM AWCCWmiMethodFunction"))
                using(var found=search.Get()){
                    foreach(ManagementObject item in found){dell=item;break;}
                }
                if(dell==null)throw new InvalidOperationException("No Dell AWCC WMI instance");
                try{sensor=Discover(Thermal);}catch{sensor=1;}
            }
            uint t=Thermal((uint)((sensor<<8)|4));
            Status="Dell AWCC sensor "+sensor+", raw value "+t;
            if(t>0 && t<130)return t+Degree;
        }catch(Exception error){Status="AWCCWmiMethodFunction: "+error.Message;}
        if(dell!=null){dell.Dispose();dell=null;}
        retry=DateTime.UtcNow.AddSeconds(5);
        return "-";
    }
}
