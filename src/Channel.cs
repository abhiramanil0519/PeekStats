using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

sealed class Frames : IDisposable {
    sealed class StreamStats {
        public int pid;
        public Queue<Tuple<long,double>> samples=new Queue<Tuple<long,double>>();
        public long last;
        public void Trim(long now){
            while(samples.Count>0 && samples.Peek().Item1<now-10000)samples.Dequeue();
        }
    }
    readonly Dictionary<string,StreamStats> streams=new Dictionary<string,StreamStats>();
    readonly Stopwatch time=Stopwatch.StartNew();
    int pidCol=-1,msCol=-1,chainCol=-1;
    Process pm;
    long retry;
    const string Session="SystemWatchFrames";
    static readonly string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        @"NVIDIA Corporation\FrameViewSDK\bin\PresentMon_x64.exe");
    public void Feed(string line){
        if(String.IsNullOrEmpty(line))return;
        string[] row=line.Split(',');
        if(line.Contains("MsBetweenPresents")){
            pidCol=Array.IndexOf(row,"ProcessID");
            msCol=Array.IndexOf(row,"MsBetweenPresents");
            chainCol=Array.IndexOf(row,"SwapChainAddress");
            return;
        }
        int pid;double ms;
        if(pidCol<0 || msCol<0 || row.Length<=Math.Max(chainCol,Math.Max(pidCol,msCol)) ||
            !int.TryParse(row[pidCol],out pid) ||
            !double.TryParse(row[msCol],NumberStyles.Float,CultureInfo.InvariantCulture,out ms) ||
            !(ms>0 && ms<10000))return;
        string key=pid+"/"+(chainCol<0?"":row[chainCol]);
        lock(streams){
            StreamStats s;
            if(!streams.TryGetValue(key,out s))streams[key]=s=new StreamStats{pid=pid};
            s.last=time.ElapsedMilliseconds;
            s.Trim(s.last);
            s.samples.Enqueue(Tuple.Create(s.last,ms));
        }
    }
    public string Snapshot(){
        long now=time.ElapsedMilliseconds;
        var best=new Dictionary<int,StreamStats>();
        var expired=new List<string>();
        var result=new List<string>();
        lock(streams){
            foreach(var pair in streams){
                var s=pair.Value;
                if(now-s.last>1500){expired.Add(pair.Key);continue;}
                s.Trim(now);
                if(!best.ContainsKey(s.pid) || best[s.pid].samples.Count<s.samples.Count)best[s.pid]=s;
            }
            foreach(string key in expired)streams.Remove(key);
            foreach(var s in best.Values){
                var sorted=new List<double>();
                int n=0;double total=0;
                foreach(var item in s.samples){
                    sorted.Add(item.Item2);
                    if(now-item.Item1<=250){n++;total+=item.Item2;}
                }
                if(n<2)continue;
                string low="-";
                if(sorted.Count>=100){
                    sorted.Sort();
                    int slow=(sorted.Count+99)/100;
                    double sum=0;
                    for(int i=0;i<slow;i++)sum+=sorted[sorted.Count-1-i];
                    low=(1000*slow/sum).ToString("F0");
                }
                result.Add(s.pid+":"+(1000*n/total).ToString("F0")+":"+low);
            }
        }
        return string.Join(";",result);
    }
    public void Enable(bool on){
        try{
            if(pm!=null && pm.HasExited){pm.Dispose();pm=null;}
            if(!on){Dispose();return;}
            if(pm!=null || time.ElapsedMilliseconds<retry)return;
            retry=time.ElapsedMilliseconds+15000;
            if(!File.Exists(path))return;
            var info=new ProcessStartInfo(path,"--session_name "+Session+" --output_stdout --v1_metrics --no_console_stats --no_track_gpu --no_track_input --no_track_display"){
                CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,WorkingDirectory=Path.GetDirectoryName(path)
            };
            pm=Process.Start(info);
            pm.OutputDataReceived+=delegate(object sender,DataReceivedEventArgs e){Feed(e.Data);};
            pm.BeginOutputReadLine();
        }catch{}
    }
    public void Dispose(){
        if(pm==null)return;
        try{
            if(!pm.HasExited){
                using(var end=Process.Start(new ProcessStartInfo(path,"--session_name "+Session+" --terminate_existing_session"){
                    CreateNoWindow=true,UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(path)}))end.WaitForExit(1200);
                if(!pm.WaitForExit(800))pm.Kill();
            }
        }catch{}
        pm.Dispose();pm=null;retry=0;
        lock(streams)streams.Clear();
    }
}

// Service publishes a small read-only snapshot without writing to disk every half second.
sealed class Channel : IDisposable {
    const string Name=@"Global\SystemWatchMetrics1";
    MemoryMappedFile map;
    MemoryMappedViewAccessor view;
    EventWaitHandle request;
    long sequence;
    public Channel(bool server,bool test=false){ string Name=test?@"Local\SystemWatchTest":Channel.Name;
        if(server){
            var users=new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid,null);
            var acl=new MemoryMappedFileSecurity();
            acl.AddAccessRule(new AccessRule<MemoryMappedFileRights>(users,MemoryMappedFileRights.Read,AccessControlType.Allow));
            map=MemoryMappedFile.CreateNew(Name,65536,MemoryMappedFileAccess.ReadWrite,MemoryMappedFileOptions.None,acl,HandleInheritability.None);
            view=map.CreateViewAccessor();
            var access=new EventWaitHandleSecurity();
            access.AddAccessRule(new EventWaitHandleAccessRule(users,EventWaitHandleRights.Modify|EventWaitHandleRights.Synchronize,AccessControlType.Allow));
            access.AddAccessRule(new EventWaitHandleAccessRule(WindowsIdentity.GetCurrent().User,EventWaitHandleRights.FullControl,AccessControlType.Allow));
            bool created;
            request=new EventWaitHandle(false,EventResetMode.AutoReset,Name+"Request",out created,access);
        }else{
            map=MemoryMappedFile.OpenExisting(Name,MemoryMappedFileRights.Read);
            view=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read);
            try{request=EventWaitHandle.OpenExisting(Name+"Request",EventWaitHandleRights.Modify);}
            catch(UnauthorizedAccessException){}
            catch(WaitHandleCannotBeOpenedException){}
        }
    }
    public bool Requested(){return request.WaitOne(0);}
    public void Publish(string value){
        byte[] bytes=System.Text.Encoding.UTF8.GetBytes(value);
        if(bytes.Length>65500)return;
        view.Write(0,++sequence);
        Thread.MemoryBarrier();
        view.Write(8,DateTime.UtcNow.Ticks);
        view.Write(16,bytes.Length);
        view.WriteArray(20,bytes,0,bytes.Length);
        Thread.MemoryBarrier();
        view.Write(0,++sequence);
    }
    public string Receive(bool active){
        if(active && request!=null)request.Set();
        long seq=view.ReadInt64(0);
        Thread.MemoryBarrier();
        if(seq==0 || seq%2!=0 || DateTime.UtcNow.Ticks-view.ReadInt64(8)>TimeSpan.TicksPerSecond)return null;
        int size=view.ReadInt32(16);
        if(size<1 || size>65500)return null;
        byte[] bytes=new byte[size];
        view.ReadArray(20,bytes,0,size);
        Thread.MemoryBarrier();
        return seq==view.ReadInt64(0)?System.Text.Encoding.UTF8.GetString(bytes):null;
    }
    public void Dispose(){if(request!=null)request.Dispose();view.Dispose();map.Dispose();}
}
