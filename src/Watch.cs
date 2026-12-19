using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.IO;
using System.Threading;



class Watch : ServiceBase {

    static long previousErrors = -1;
    static DateTime alertUntil;
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string path,int access,int share,IntPtr security,int mode,int flags,IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h,int code,byte[] input,int size,[Out] byte[] output,int capacity,out int returned,IntPtr overlap);
    static string disk;
    static int warning,critical;
    static string SystemDisk(){
        var root=Path.GetPathRoot(Environment.SystemDirectory).TrimEnd('\\');
        using(var h=CreateFile(@"\\?\"+root,0,3,IntPtr.Zero,3,0,IntPtr.Zero)){
            int size;byte[] number=new byte[12];
            if(h.IsInvalid || !DeviceIoControl(h,0x2d1080,null,0,number,12,out size,IntPtr.Zero) ||
               size<12 || BitConverter.ToUInt32(number,0)!=7)throw new IOException("System disk unavailable");
            return @"\\.\PhysicalDrive"+BitConverter.ToUInt32(number,4);
        }
    }
    static byte[] Query(int property,int type,int page,int length){
        using(var h=CreateFile(disk,0,3,IntPtr.Zero,3,0,IntPtr.Zero)){
            if(h.IsInvalid)throw new System.ComponentModel.Win32Exception();
            byte[] request=new byte[48+length], result=new byte[request.Length];
            int[] fields={property,0,3,type,page,0,40,length};
            Buffer.BlockCopy(fields,0,request,0,32);
            int count;
            if(!DeviceIoControl(h,0x2d1400,request,request.Length,result,result.Length,out count,IntPtr.Zero))
                throw new System.ComponentModel.Win32Exception();
            int start=8+BitConverter.ToInt32(result,24);
            if(start<48 || count-start<length || BitConverter.ToInt32(result,28)<length)
                throw new Exception("Incomplete NVMe response");
            byte[] data=new byte[length];
            Buffer.BlockCopy(result,start,data,0,length);
            return data;
        }
    }
    static string Read(){
        try {
            if(disk==null){
                disk=SystemDisk();
                var identify=Query(49,1,1,4096);
                warning=BitConverter.ToUInt16(identify,266);
                critical=BitConverter.ToUInt16(identify,268);
            }
            byte[] log=Query(50,2,2,512);
            int kelvin=BitConverter.ToUInt16(log,1), used=log[5];
            bool valid=kelvin>=223 && kelvin<=473;
            long errors=BitConverter.ToInt64(log,176);
            if(previousErrors>=0 && errors>previousErrors) alertUntil=DateTime.UtcNow.AddMinutes(1);
            previousErrors=errors;
            int flags=log[0];
            string msg="";
            if(valid && critical>0 && kelvin>=critical) msg="EOverheating";
            else if(flags!=0) msg="ENVMe critical warning 0x"+flags.ToString("X2");
            else if(BitConverter.ToInt64(log,160)>0) msg="EMedia errors: "+BitConverter.ToInt64(log,160);
            else if(valid && warning>0 && kelvin>=warning) msg="WHigh temperature";
            else if(log[4]>0 && log[4]<=100 && log[3]<=log[4]) msg="WLow spare capacity";
            else if(used>=100) msg="WRated endurance consumed";
            else if(DateTime.UtcNow<alertUntil) msg="WNew NVMe error log entry";
            return "SSD  "+(valid?(kelvin-273).ToString():"--")+" \u00b0C|Wear "+used+"%|"+msg;
        }catch(Exception){disk=null;return Fail("System NVMe unavailable");}
    }
    static string Fail(string msg){return "SSD  -- \u00b0C|Wear --%|E"+msg;}
    ManualResetEvent stop=new ManualResetEvent(false);
    Thread worker,intel,providers,probe;
    Channel channel;
    const string ExitName=@"Global\SystemWatchOverlayShutdown";
    EventWaitHandle exitOverlay;
    protected override void OnStart(string[] args){
        stop.Reset();
        channel=new Channel(true);
        var security=new System.Security.AccessControl.EventWaitHandleSecurity();
        security.AddAccessRule(new System.Security.AccessControl.EventWaitHandleAccessRule(
            new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.AuthenticatedUserSid,null),
            System.Security.AccessControl.EventWaitHandleRights.Synchronize,System.Security.AccessControl.AccessControlType.Allow));
        security.AddAccessRule(new System.Security.AccessControl.EventWaitHandleAccessRule(
            System.Security.Principal.WindowsIdentity.GetCurrent().User,
            System.Security.AccessControl.EventWaitHandleRights.FullControl,System.Security.AccessControl.AccessControlType.Allow));
        bool created;
        exitOverlay=new EventWaitHandle(false,EventResetMode.ManualReset,ExitName,out created,security);
        exitOverlay.Reset();
        probe=new Thread(delegate(){CpuSources.Probe(stop);});
        probe.IsBackground=true;probe.Start();
        providers=new Thread(delegate(){CpuSources.Run(stop);});
        providers.IsBackground=true;providers.Start();
        intel=new Thread(delegate(){
            if(!stop.WaitOne(4000) && CpuSources.Direct().Contains("-"))IntelPower.Run(stop);
        });
        intel.IsBackground=true;
        intel.Start();
        worker=new Thread(delegate(){
            using(var frames=new Frames()){
                var timer=Stopwatch.StartNew();
                long until=-1,nextSsd=0,nextTemp=0;
                string ssd="",cpu="-";
                while(!stop.WaitOne(0)){
                    long start=timer.ElapsedMilliseconds;
                    if(channel.Requested())until=start+1800;
                    bool active=start<until;
                    frames.Enable(active);
                    if(start>=nextTemp){cpu=CpuSources.PackageTemp();if(cpu=="-")cpu=Sensors.CpuTemp();nextTemp=start+(active?150:500);}
                    if(start>=nextSsd){ssd=Read();nextSsd=start+(disk==null?10000:500);}
                    channel.Publish(ssd+"|"+cpu+"|"+frames.Snapshot()+"|"+CpuSources.Snapshot()+"|"+CpuSources.Status+", "+("direct "+CpuSources.Direct().Replace('|','/')+(CpuSources.Direct().Contains("-")?", "+IntelPower.Status.Replace('|',' '):"")));
                    stop.WaitOne(Math.Max(0,(active?50:125)-(int)(timer.ElapsedMilliseconds-start)));
                }
            }
        });
        worker.IsBackground=true;
        worker.Start();
    }
    protected override void OnStop(){exitOverlay.Set();exitOverlay.Dispose();stop.Set();probe.Join(1600);providers.Join(1000);intel.Join(1500);if(worker.Join(8000))channel.Dispose();}
    [STAThread] static void Main(string[] args){
        if(args.Length>0 && args[0]=="service"){Run(new Watch{ServiceName="SystemWatch"});return;}
        if(args.Length>0 && args[0]=="temperature"){
            string temp=Sensors.CpuTemp();
            Console.WriteLine("CPU temperature: "+temp+"  "+Sensors.Status);
            try{
                using(var c=new Channel(false)){
                    string snapshot=c.Receive(false);
                    if(snapshot!=null){
                        var data=snapshot.Split('|');
                        Console.WriteLine("Service CPU reading: "+data[3]);
                        if(data.Length>=8)Console.WriteLine("Intel monitoring: "+data[7]);
                        if(data.Length>=7)Console.WriteLine("CPU power and voltage: "+data[5]+" W, "+data[6]+" V");
                    }
                }
            }catch(Exception e){Console.WriteLine(e.Message);}
            return;
        }
        SetProcessDPIAware();
        if(args.Length>0 && args[0]=="check"){
            try{Overlay.Check();}
            catch(Exception error){
                Console.Error.WriteLine("SystemWatch check failed: "+error);
                Environment.ExitCode=1;
            }
            return;
        }
        bool first;
        using(var singleton=new Mutex(true,@"Local\SystemWatchOverlay",out first)){
            if(first){
                using(var overlay=new Overlay()){
                    overlay.StartHidden();
                    Application.Run();
                    GC.KeepAlive(overlay);
                }
            }
        }
    }
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    class PanelWindow : Form {
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {get{
            var cp=base.CreateParams;cp.ExStyle|=0x080800A0;return cp;
        }}
        string[] rows=new string[0];
        bool metrics;
        public PanelWindow(bool performance){
            metrics=performance;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;TopMost=true;DoubleBuffered=true;
            BackColor=Color.Black;Opacity=0.80;
            Font=new Font("Lucida Console",11f,FontStyle.Regular,GraphicsUnit.Pixel);
            StartPosition=FormStartPosition.Manual;
        }
        const TextFormatFlags Flags=TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix;
        public void UpdateRows(string[] data){
            if(System.Linq.Enumerable.SequenceEqual(rows,data))return;
            rows=data;
            int w=0;
            foreach(string s in rows)w=Math.Max(w,TextRenderer.MeasureText(s,Font,new Size(int.MaxValue,int.MaxValue),Flags).Width);
            if(metrics)w=Math.Max(w,TextRenderer.MeasureText("VRAM       4096 / 4096 MiB",Font,new Size(int.MaxValue,int.MaxValue),Flags).Width);
            Size=new Size(Math.Min(Screen.PrimaryScreen.Bounds.Width/2,w+20),20+rows.Length*Font.Height);
            Invalidate();
        }
        public void Place(int x){
            SetWindowPos(Handle,new IntPtr(-1),x,4,0,0,0x11);
        }
        protected override void OnPaint(PaintEventArgs e){
            for(int i=0;i<rows.Length;i++){
                string s=rows[i];
                Color color=Color.White;
                if(metrics){
                    if(i<3)color=Color.Yellow;
                    else if(i<6)color=Color.FromArgb(255,0,255);
                }else if(i==2){color=s[0]=='E'?Color.Red:Color.Yellow;s=s.Substring(1);}
                var box=new Rectangle(10,10+i*Font.Height,Width-20,Font.Height);
                TextRenderer.DrawText(e.Graphics,s,Font,box,color,Flags|TextFormatFlags.VerticalCenter|
                    TextFormatFlags.EndEllipsis|(metrics?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter));
            }
        }
    }
    class Overlay : PanelWindow {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mods,uint key);
        readonly PanelWindow right=new PanelWindow(true);
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=500};
        int mode=0;
        bool hot,busy;
        string fallback;
        DateTime nextFallback;
        public Overlay():base(false){
            UpdateRows(new[]{"SSD  -- \u00b0C","Wear --%"});
            right.UpdateRows(new[]{"Loading..."});
            Left=(Screen.PrimaryScreen.Bounds.Width-Width)/2;Top=4;
        }
        public void StartHidden(){
            // Register on the hidden window before starting the message loop.
            hot=RegisterHotKey(Handle,1,0x4007,0xBA);
            if(Environment.GetCommandLineArgs().Length==1){
                if(!hot)MessageBox.Show("The SystemWatch shortcut is in use. Free Ctrl + Shift + Alt + ; and sign in again.","SystemWatch");
                var shutdown=new Thread(delegate(){
                    try{
                        using(var ev=EventWaitHandle.OpenExisting(ExitName,System.Security.AccessControl.EventWaitHandleRights.Synchronize)){
                            ev.WaitOne();
                            BeginInvoke((Action)delegate{Application.ExitThread();});
                        }
                    }catch{}
                });
                shutdown.IsBackground=true;
                shutdown.Start();
            }
            timer.Tick+=delegate{Tick();};
        }
        protected override void WndProc(ref Message m){
            if(m.Msg==0x10){Application.ExitThread();return;}
            if(m.Msg==0x312){Cycle();return;}
            base.WndProc(ref m);
        }
        void Cycle(){
            mode=(mode+1)%3;
            if(mode==0){timer.Stop();right.Hide();Hide();return;}
            timer.Interval=mode==2?15:100;
            if(!Visible){Show();timer.Start();}
            Arrange();
            if(mode==2)right.Show();
            Tick();
        }
        int lastX=int.MinValue,lastWidth,lastMode;
        readonly Stopwatch placement=Stopwatch.StartNew();
        void Arrange(){
            int width=Width+(mode==2?5+right.Width:0);
            int x=(Screen.PrimaryScreen.Bounds.Width-width)/2;
            if(lastX==x && lastWidth==Width && lastMode==mode && placement.ElapsedMilliseconds<500)return;
            lastX=x;lastWidth=Width;lastMode=mode;placement.Restart();
            Place(x);
            if(mode==2)right.Place(x+Width+5);
        }
        void Tick(){
            if(mode==0 || busy)return;
            busy=true;
            bool both=mode==2;
            ThreadPool.QueueUserWorkItem(delegate{
                string value=null;
                try{using(var c=new Channel(false))value=c.Receive(both);}catch{}
                string[] fields=(value??"").Split('|');
                if(fields.Length<7){
                    if(fields.Length>=5)Array.Resize(ref fields,7);
                    else{
                        if(fallback==null || DateTime.UtcNow>=nextFallback){
                            fallback=Read();nextFallback=DateTime.UtcNow.AddMilliseconds(500);
                        }
                        fields=(fallback+"|-||-|-").Split('|');
                    }
                    fields[5]=fields[6]="-";
                }
                string[] perf=null;
                if(both){
                    int pid;
                    GetWindowThreadProcessId(GetForegroundWindow(),out pid);
                    string fps="-",low="-";
                    foreach(string record in fields[4].Split(';')){
                        var parts=record.Split(':');
                        if(parts.Length==3 && parts[0]==pid.ToString()){fps=parts[1];low=parts[2];break;}
                    }
                    perf=Sensors.Sample(fields[3],fps,low,fields[5],fields[6]);
                }
                BeginInvoke((Action)delegate{
                    busy=false;
                    if(mode==0)return;
                    if(!hot && fields[2]=="")fields[2]="WHotkey unavailable";
                    UpdateRows(fields[2].Length==0?new[]{fields[0],fields[1]}:new[]{fields[0],fields[1],fields[2]});
                    if(perf!=null)right.UpdateRows(perf);
                    Arrange();
                });
            });
        }
        public static void Check(){
            if(Sensors.Discover(cmd=>cmd==2?0x202u:cmd==0x203?0x101u:0x102u)!=1 ||
               Sensors.Discover(cmd=>cmd==2?0x102u:cmd==0x203?0x106u:0u)!=6 ||
               Sensors.Discover(cmd=>uint.MaxValue)!=1)throw new Exception("Thermal discovery failed");
            CpuSources.Check();
            foreach(string watts in new[]{"-","8.3","23.5",105m.ToString("F1")}){
                string row=Sensors.Electrical(watts,"1.12");
                if(row.IndexOf("Volt",StringComparison.Ordinal)!=11 || row[8]!='W' ||
                   !row.StartsWith("PWR ") || row.Substring(4,4).Trim().Length==0 || !row.Contains("Volt 1.12"))throw new Exception("Power alignment");
            }
            var testPower=new System.Collections.Generic.Dictionary<uint,decimal>{{1000,28.5m},{2717909001,1.125m}};
            if(IntelPower.Format(testPower)!=28.5m.ToString("F1")+"|"+1.125m.ToString("F3"))throw new Exception("Intel units");
            string ssd=Read();
            Console.WriteLine(ssd);
            using(var frames=new Frames())
            using(var channel=new Channel(true,true))
            using(var client=new Channel(false,true)){
                frames.Feed("Application,ProcessID,SwapChainAddress,MsBetweenPresents");
                for(int i=0;i<100;i++)frames.Feed("test,7,A,"+(i==0?"50":"10"));
                string data=frames.Snapshot();
                if(data!="7:96:20")throw new Exception(data);
                channel.Publish(data);
                if(client.Receive(true)!=data || !channel.Requested())throw new Exception("channel");
            }
            for(int i=0;i<55;i++){Sensors.Sample("-","-","-");Thread.Sleep(16);}
            Thread.Sleep(20);
            string testW="-",testV="-";
            string temp=Sensors.CpuTemp();
            try{
                using(var c=new Channel(false)){
                    string live=c.Receive(false);
                    if(live!=null){
                        string[] fields=live.Split('|');
                        if(temp=="-")temp=fields[3];
                        if(fields.Length>=7){testW=fields[5];testV=fields[6];}
                    }
                }
            }catch{}
            string[] metrics=Sensors.Sample(temp,"-","-",testW,testV);
            Console.WriteLine(string.Join(Environment.NewLine,metrics));
            using(var left=new Overlay()){
                string[] data=ssd.Split('|');
                left.UpdateRows(new[]{data[0],data[1]});
                left.right.UpdateRows(metrics);
                left.StartHidden();
                if(left.Visible || left.right.Visible || left.timer.Enabled || left.mode!=0)throw new Exception("hidden startup");
                left.busy=true;
                left.Cycle();
                if(!left.Visible || left.right.Visible || !left.timer.Enabled)throw new Exception("first press");
                left.Cycle();
                if(!left.right.Visible)throw new Exception("second press");
                if(left.right.Left-left.Right!=5 || Math.Abs(left.Left+left.right.Right-Screen.PrimaryScreen.Bounds.Width)>1)throw new Exception("layout");
                using(var bmp=new Bitmap(left.Width+5+left.right.Width,left.right.Height)){
                    left.DrawToBitmap(bmp,left.ClientRectangle);
                    left.right.DrawToBitmap(bmp,new Rectangle(left.Width+5,0,left.right.Width,left.right.Height));
                    bmp.Save("panels.png",System.Drawing.Imaging.ImageFormat.Png);
                }
                left.Cycle();
                if(left.Visible || left.right.Visible || left.timer.Enabled)throw new Exception("hide");
                left.Cycle();
                if(!left.Visible || left.right.Visible)throw new Exception("SSD only");
                left.Cycle();
                if(!left.Visible || !left.right.Visible)throw new Exception("both");
                left.Cycle(); left.right.Dispose();
                Console.WriteLine("Hidden startup, panel geometry, hotkey cycle, IPC and frame statistics passed.");
            }
        }
    }
}
