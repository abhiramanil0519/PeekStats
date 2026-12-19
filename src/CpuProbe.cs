using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;

class CpuProbe {
    static object Get(object source,string name){
        return source.GetType().GetProperty(name).GetValue(source,null);
    }
    static int Main(string[] args){
        object computer=null;
        try{
            string dir=Path.GetFullPath(args[0]);
            Assembly.LoadFrom(Path.Combine(dir,@"runtimes\win\lib\net10.0\System.Management.dll"));
            var assembly=Assembly.LoadFrom(Path.Combine(dir,"LibreHardwareMonitorLib.dll"));
            var type=assembly.GetType("LibreHardwareMonitor.Hardware.Computer",true);
            computer=Activator.CreateInstance(type);
            type.GetProperty("IsCpuEnabled").SetValue(computer,true,null);
            type.GetMethod("Open",Type.EmptyTypes).Invoke(computer,null);
            Process parent=args.Length>1?Process.GetProcessById(int.Parse(args[1])):null;
            for(int i=0;parent==null?i<4:!parent.HasExited;i++){
                string watts="-",volts="-",temp="-";
                foreach(object cpu in (IEnumerable)Get(computer,"Hardware")){
                    if(parent==null && i==0)Console.Error.WriteLine(Get(cpu,"HardwareType"));
                    if(Get(cpu,"HardwareType").ToString()!="Cpu")continue;
                    cpu.GetType().GetMethod("Update",Type.EmptyTypes).Invoke(cpu,null);
                    foreach(object sensor in (IEnumerable)Get(cpu,"Sensors")){
                        string id=Get(sensor,"Identifier").ToString();
                        if(parent==null && i==0 && (id.EndsWith("/0") || id.EndsWith("/voltage/1")))Console.Error.WriteLine(id+" "+Get(sensor,"Name")+" "+Get(sensor,"Value"));
                        string name=Get(sensor,"Name").ToString();
                        string kind=Get(sensor,"SensorType").ToString();
                        if(kind=="Temperature" && (name=="CPU Package" || name=="Core (Tctl/Tdie)")){
                            double t=Convert.ToDouble(Get(sensor,"Value"));
                            if(t>0 && t<130)temp=t.ToString("F0",CultureInfo.InvariantCulture);
                        }
                        if(kind=="Power" && (name=="CPU Package" || name=="Package")){
                            double w=Convert.ToDouble(Get(sensor,"Value"));
                            if(w>0 && w<500)watts=w.ToString("F1",CultureInfo.InvariantCulture);
                        }
                        if(id!="/intelcpu/0/voltage/0")continue;
                        double value=Convert.ToDouble(Get(sensor,"Value"));
                        if(id.EndsWith("/power/0") && value>0 && value<500)watts=value.ToString("F1",CultureInfo.InvariantCulture);
                        if(id.EndsWith("/voltage/0") && value>0 && value<2)volts=value.ToString("F3",CultureInfo.InvariantCulture);
                    }
                }
                Console.WriteLine(watts+"|"+volts+"|"+temp);
                Thread.Sleep(125);
            }
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e.GetBaseException().Message);return 1;}
        finally{if(computer!=null)try{computer.GetType().GetMethod("Close").Invoke(computer,null);}catch{}}
    }
}
