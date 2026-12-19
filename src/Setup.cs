using System;
using System.Diagnostics;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

class Setup : Form {
    const string Product="{7E5E8617-CA32-4181-81CC-B31469E0C3C2}";
    static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"SystemWatch");
    static readonly Color Ink=Color.FromArgb(239,245,251),Muted=Color.FromArgb(175,188,205),
        Mint=Color.FromArgb(98,235,197),Plate=Color.FromArgb(31,41,56);
    readonly Label title,copy,note;
    readonly Button action,back;
    readonly ProgressBar progress;
    bool busy,done;
    [DllImport("msi.dll",CharSet=CharSet.Unicode)] static extern int MsiQueryProductState(string product);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    [STAThread] static int Main(string[] args){
        SetProcessDPIAware();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if(args.Length==1 && args[0]=="--preview"){
            using(var f=new Setup(true))
            {
                f.Opacity=0;f.Show();f.Update();
                using(var b=new Bitmap(f.Width,f.Height)){
                f.DrawToBitmap(b,new Rectangle(0,0,f.Width,f.Height));
                b.Save("setup-preview.png",System.Drawing.Imaging.ImageFormat.Png);}
            }
            return 0;
        }
        Application.Run(new Setup(false));
        return 0;
    }
    Label TextAt(string text,int x,int y,int w,int h,float size,Color color,bool bold=false){
        var l=new Label{Text=text,AutoSize=false,ForeColor=color,BackColor=Color.Transparent,
            Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel),
            Bounds=new Rectangle(x,y,w,h),UseMnemonic=false};
        Controls.Add(l);return l;
    }
    Button MakeButton(string text,int x,Color bg,Color fg){
        var b=new Button{Text=text,Bounds=new Rectangle(x,407,118,40),FlatStyle=FlatStyle.Flat,
            BackColor=bg,ForeColor=fg,Cursor=Cursors.Hand,Font=new Font("Segoe UI",14,FontStyle.Bold,GraphicsUnit.Pixel)};
        b.FlatAppearance.BorderSize=0;
        Controls.Add(b);return b;
    }
    void Link(string text,string url,int x,int w){
        var link=new LinkLabel{Text=text,LinkColor=Mint,ActiveLinkColor=Ink,VisitedLinkColor=Mint,
            Bounds=new Rectangle(x,346,w,26),Font=new Font("Segoe UI",13,GraphicsUnit.Pixel)};
        link.LinkClicked+=delegate{try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch{MessageBox.Show(url);}};
        Controls.Add(link);
    }
    public Setup(bool preview){
        Text="SystemWatch Setup";
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        FormBorderStyle=FormBorderStyle.FixedSingle;MinimizeBox=false;MaximizeBox=false;
        StartPosition=FormStartPosition.CenterScreen;
        AutoScaleMode=AutoScaleMode.None;
        ClientSize=new Size(576,476);DoubleBuffered=true;
        BackColor=Color.FromArgb(16,23,34);
        TextAt("SystemWatch",82,30,260,29,20,Ink,true);
        TextAt("1.0.0   /   WINDOWS x64",387,38,175,22,12,Muted,true);
        title=TextAt("Install SystemWatch",31,90,520,44,30,Ink,true);
        copy=TextAt("Monitor your SSD and PC performance. The service starts with Windows, and the overlays stay hidden until you turn them on.",33,141,511,59,15,Muted);
        var card=new Panel{Bounds=new Rectangle(34,209,508,76),BackColor=Plate};
        Controls.Add(card);
        var keys=TextAt("Ctrl  +  Shift  +  Alt  +  ;",15,10,470,29,18,Mint,true);
        var desc=TextAt("Press to cycle through SSD only, both panels, then hidden.",16,42,478,27,14,Ink);
        keys.Parent=card;desc.Parent=card;
        note=TextAt("Windows will ask for administrator approval. You can uninstall SystemWatch from Settings > Apps.",33,300,511,47,14,Muted);
        progress=new ProgressBar{Bounds=new Rectangle(34,382,508,4),Visible=false,Style=ProgressBarStyle.Marquee};
        Controls.Add(progress);
        back=MakeButton("Cancel",293,Plate,Ink);
        action=MakeButton("Install",424,Mint,BackColor);
        back.Click+=delegate{Close();};action.Click+=delegate{if(done)Close();else RunSetup();};
        AcceptButton=action;CancelButton=back;
        FormClosing+=delegate(object sender,FormClosingEventArgs e){if(busy && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
        bool runtime=Directory.Exists(Path.Combine(Path.GetDirectoryName(Folder),"dotnet","shared","Microsoft.NETCore.App")) &&
            Directory.GetDirectories(Path.Combine(Path.GetDirectoryName(Folder),"dotnet","shared","Microsoft.NETCore.App"),"10.*").Length>0;
        bool driver=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO")!=null;
        if(preview && Environment.GetEnvironmentVariable("SYSTEMWATCH_PREVIEW_BASIC")=="1"){runtime=false;driver=false;}
        if(!runtime || !driver){
            note.Text="For more CPU readings, add the components below before setup. Basic monitoring works without them.";
            int x=34;
            if(!runtime){Link("Get .NET 10 Runtime (x64)","https://dotnet.microsoft.com/download/dotnet/10.0",x,188);x+=190;}
            if(!driver)Link("Get PawnIO driver","https://pawnio.eu/",x,180);
        }else TextAt("CPU sensor prerequisites detected",33,346,490,26,13,Mint);
        if(!preview){
            int build;
            int.TryParse(Convert.ToString(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion","CurrentBuildNumber","0")),out build);
            if(build<10240)Complete("Unsupported Windows version","SystemWatch needs Windows 10 or Windows 11 on an x64 PC.");
            else if(MsiQueryProductState(Product)==5)Complete("Already installed","SystemWatch is installed. Use Windows Settings > Apps to remove it.");
            else if(Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\SystemWatch")!=null)
                Complete("Existing service found","This PC already has a SystemWatch service. Keep your current copy or remove it with its original uninstaller before installing this edition.");
        }
        using(Graphics g=CreateGraphics()){
            float scale=g.DpiX/96f;
            Scale(new SizeF(scale,scale));
            ClientSize=new Size((int)(576*scale),(int)(476*scale));
            ScaleText(this,scale);
        }
    }
    static void ScaleText(Control parent,float factor){
        foreach(Control c in parent.Controls){
            if(c is Label || c is Button)c.Font=new Font(c.Font.FontFamily,c.Font.Size*factor,c.Font.Style,GraphicsUnit.Pixel);
            ScaleText(c,factor);
        }
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        var g=e.Graphics;g.ScaleTransform(g.DpiX/96f,g.DpiY/96f);g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var pen=new Pen(Mint,3)){pen.LineJoin=LineJoin.Round;
            g.DrawLines(pen,new[]{new Point(34,45),new Point(42,45),new Point(48,29),new Point(55,57),new Point(61,40),new Point(66,45),new Point(72,45)});}
        using(var pen=new Pen(Plate,1)){g.DrawLine(pen,34,76,542,76);g.DrawLine(pen,34,386,542,386);}
    }
    void Complete(string heading,string message){
        busy=false;done=true;progress.Visible=false;title.Text=heading;copy.Text=message;
        action.Text="Close";action.Enabled=true;back.Visible=false;CancelButton=action;
        note.Text="SystemWatch runs locally. Unsupported readings appear as a dash.";
    }
    static int Install(string log){
        string tmp=Path.Combine(Path.GetTempPath(),"SystemWatch-"+Guid.NewGuid().ToString("N")+".msi");
        try{
            using(var source=typeof(Setup).Assembly.GetManifestResourceStream("SystemWatch.msi"))
            using(var dest=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))source.CopyTo(dest);
            using(var guard=File.Open(tmp,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var p=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"msiexec.exe"),
                "/i \""+tmp+"\" /passive /norestart /L*v \""+log+"\""){UseShellExecute=true})){
                p.WaitForExit();return p.ExitCode;
            }
        }finally{try{File.Delete(tmp);}catch{}}
    }
    async void RunSetup(){
        busy=true;back.Enabled=false;action.Enabled=false;progress.Visible=true;
        title.Text="Installing SystemWatch";copy.Text="Approve the Windows prompt to install the service and overlay.";
        string log=Path.Combine(Path.GetTempPath(),"SystemWatch-"+Guid.NewGuid().ToString("N")+".log");
        try{
            int code=await Task.Run(()=>Install(log));
            if(code==3010){Complete("Restart required","Restart Windows to finish installing SystemWatch.");return;}
            if(code==1602){Complete("Installation canceled","Run setup again whenever you are ready.");return;}
            if(code!=0){Complete("Installation failed","Windows Installer returned "+code+". The installation log is in your temporary folder.");MessageBox.Show("Log file saved at "+log);return;}
            try{Process.Start(new ProcessStartInfo(Path.Combine(Folder,"SystemWatch.exe")){WorkingDirectory=Folder,WindowStyle=ProcessWindowStyle.Hidden});}
            catch{Complete("Installed","Sign out and back in to start the overlay.");return;}
            Complete("SystemWatch is ready","The overlays start hidden. Press the shortcut below to see your first panel.");
            note.Text="Find Guide.txt in the SystemWatch folder under Program Files.";
        }catch(Exception e){Complete("Setup stopped",e.Message);}
    }
}
