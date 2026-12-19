using System;
using System.IO.MemoryMappedFiles;
using System.Management;
using System.Text;
using System.Threading;

// Read independently of display refresh. Never use a VID, offset or TDP limit as a reading.
static class CpuSources {
    static readonly DateTime epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
    static DateTime nextWmi,nextHw;
    static string cached="-|-";
    public static volatile string Status="Waiting for sensor provider";
    static bool Accept(string label,string unit,double value,ref string power,ref string voltage){
        if(unit=="W" && (label=="cpu package power" || label=="cpu package") && value>0 && value<500){
            power=value.ToString("F1");return true;
        }
        if(unit=="V" && (label=="vcore" || label=="cpu core voltage" || label=="cpu core" ||
            label=="cpu vcore" || label=="vr vout" || label=="cpu core voltage (vcore)") && value>0 && value<2){
            voltage=value.ToString("F3");return true;
        }
        return false;
    }
    static string Text(MemoryMappedViewAccessor v,long offset,int length){
        byte[] data=new byte[length];v.ReadArray(offset,data,0,length);
        return Encoding.ASCII.GetString(data).Split('\0')[0].Trim();
    }
    // HWiNFO SDK shared memory v2, packed header and original sensor labels.
    internal static string Parse(MemoryMappedViewAccessor v){
        string power="-",voltage="-";
        uint sig=v.ReadUInt32(0);
        if((sig!=0x48576953 && sig!=0x53695748) || v.ReadUInt32(4)!=1)return "-|-";
        long time=v.ReadInt64(12);
        double age=(DateTime.UtcNow-epoch).TotalSeconds-time;
        if(age<0 || age>4)return "-|-";
        long sensors=v.ReadUInt32(20),step=v.ReadUInt32(24),groups=v.ReadUInt32(28);
        long offset=v.ReadUInt32(32),stride=v.ReadUInt32(36),count=v.ReadUInt32(40);
        if(groups>4096 || count>65536 || step<264 || stride<316 ||
           sensors+step*groups>v.Capacity || offset+stride*count>v.Capacity)return "-|-";
        for(int i=0;i<count;i++){
            long p=offset+i*stride;
            uint type=v.ReadUInt32(p);
            if(type!=2 && type!=5)continue;
            uint index=v.ReadUInt32(p+4);
            if(index>=groups)continue;
            string name=Text(v,p+12,128).ToLowerInvariant();
            string group=Text(v,sensors+index*step+8,128).ToLowerInvariant();
            if(group.Contains("gpu") || group.Contains("graphics"))continue;
            if(!group.Contains("cpu") && !group.Contains("processor") && name!="vcore" && name!="cpu vcore")continue;
            string unit=Text(v,p+268,16);
            if((type==2 && unit=="V") || (type==5 && unit=="W"))
                Accept(name,unit,v.ReadDouble(p+284),ref power,ref voltage);
        }
        return v.ReadInt64(12)==time?power+"|"+voltage:"-|-";
    }
    static string Hw(){
        if(DateTime.UtcNow<nextHw)return "-|-";
        try{
            using(var map=MemoryMappedFile.OpenExisting(@"Global\HWiNFO_SENS_SM2",MemoryMappedFileRights.Read))
            using(var view=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read))return Parse(view);
        }catch{nextHw=DateTime.UtcNow.AddSeconds(2);return "-|-";}
    }
    static string Libre(){
        if(DateTime.UtcNow<nextWmi)return cached;
        string power="-",voltage="-";
        try{
            using(var query=new ManagementObjectSearcher(@"root\LibreHardwareMonitor",
                "SELECT Identifier, Name, SensorType, Value FROM Sensor WHERE SensorType='Power' OR SensorType='Voltage'"))
            using(var results=query.Get()){
                foreach(ManagementObject row in results)using(row){
                    string id=Convert.ToString(row["Identifier"]).ToLowerInvariant();
                    string label=Convert.ToString(row["Name"]).ToLowerInvariant();
                    if(!id.StartsWith("/intelcpu/") && !(label=="vcore" && id.StartsWith("/lpc/")))continue;
                    Accept(label,Convert.ToString(row["SensorType"])=="Power"?"W":"V",
                        Convert.ToDouble(row["Value"]),ref power,ref voltage);
                }
            }
            nextWmi=DateTime.UtcNow.AddMilliseconds(200);
        }catch{nextWmi=DateTime.UtcNow.AddSeconds(5);}
        return cached=power+"|"+voltage;
    }
    internal static string Merge(string first,string second){
        var a=first.Split('|');var b=second.Split('|');
        return (a[0]=="-"?b[0]:a[0])+"|"+(a[1]=="-"?b[1]:a[1]);
    }
    static volatile string current="-|-";
    static volatile string direct="-|-";
    static long directTime;
    static volatile string package="-";
    public static string PackageTemp(){
        return DateTime.UtcNow.Ticks-Interlocked.Read(ref directTime)<TimeSpan.TicksPerSecond?package:"-";
    }
    internal static string Direct(){
        return DateTime.UtcNow.Ticks-Interlocked.Read(ref directTime)<TimeSpan.TicksPerSecond?direct:"-|-";
    }
    internal static void Probe(ManualResetEvent stop){
        string dir=System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Sensors");
        string dotnet=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"dotnet","dotnet.exe");
                if(!System.IO.File.Exists(dotnet) || !System.IO.File.Exists(System.IO.Path.Combine(dir,"CpuProbe.dll")))return;
        string runtimes=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(dotnet),"shared","Microsoft.NETCore.App");
        if(!System.IO.Directory.Exists(runtimes) || System.IO.Directory.GetDirectories(runtimes,"10.*").Length==0)return;
        using(var self=System.Diagnostics.Process.GetCurrentProcess()){
            while(!stop.WaitOne(0)){
                try{
                    var info=new System.Diagnostics.ProcessStartInfo(dotnet,"CpuProbe.dll . "+self.Id){
                        WorkingDirectory=dir,CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true
                    };
                    using(var p=new System.Diagnostics.Process{StartInfo=info}){
                        p.OutputDataReceived+=delegate(object sender,System.Diagnostics.DataReceivedEventArgs e){
                            if(e.Data==null || !System.Text.RegularExpressions.Regex.IsMatch(e.Data,@"^(-|\d{1,3}\.\d)\|(-|\d\.\d{3})\|(-|\d{1,3})$"))return;
                            var fields=e.Data.Split('|');
                            package=fields[2]=="-"?"-":fields[2]+" \u00b0C";
                            direct=fields[0]+"|"+fields[1];
                            Interlocked.Exchange(ref directTime,DateTime.UtcNow.Ticks);
                        };
                        p.Start();
                        p.BeginOutputReadLine();
                        while(!p.HasExited && !stop.WaitOne(100)){}
                        if(!p.HasExited){p.Kill();p.WaitForExit(1000);}
                    }
                }catch{}
                if(stop.WaitOne(15000))break;
            }
        }
    }
    static long stamp;
    public static string Snapshot(){
        string extra=DateTime.UtcNow.Ticks-Interlocked.Read(ref stamp)<TimeSpan.TicksPerSecond*2?current:"-|-";
        return Merge(Direct(),Merge(extra,IntelPower.Snapshot()));
    }
    public static void Run(ManualResetEvent stop){
        while(!stop.WaitOne(0)){
            if(!Direct().Contains("-")){current="-|-";Status="Libre direct";stop.WaitOne(500);continue;}
            string hw=Hw();
            string libre=hw.Contains("-")?Libre():"-|-";
            current=Merge(hw,libre);
            Status="HWiNFO "+hw.Replace('|','/')+", Libre "+libre.Replace('|','/');
            Interlocked.Exchange(ref stamp,DateTime.UtcNow.Ticks);
            stop.WaitOne(125);
        }
    }
    public static void Check(){
        using(var map=MemoryMappedFile.CreateNew(null,2048))
        using(var v=map.CreateViewAccessor()){
            v.Write(0,0x48576953);v.Write(4,1);v.Write(12,(long)(DateTime.UtcNow-epoch).TotalSeconds);
            v.Write(20,44);v.Write(24,264);v.Write(28,1);v.Write(32,308);v.Write(36,316);v.Write(40,2);
            Action<int,string> put=(pos,s)=>{var b=Encoding.ASCII.GetBytes(s);v.WriteArray(pos,b,0,b.Length);};
            put(52,"CPU [#0]");
            v.Write(308,5);put(320,"CPU Package Power");put(576,"W");v.Write(592,23.5);
            v.Write(624,2);put(636,"CPU Core Voltage");put(892,"V");v.Write(908,1.12);
            if(Parse(v)!=23.5.ToString("F1")+"|"+1.12.ToString("F3"))throw new Exception("Sensor decoding");
            put(636,"Core VIDs\0");
            if(!Parse(v).EndsWith("|-"))throw new Exception("VID rejection");
            v.Write(12,0L);
            if(Parse(v)!="-|-" || Merge("20|-","-|1.2")!="20|1.2")throw new Exception("Freshness or merge");
        }
    }
}
