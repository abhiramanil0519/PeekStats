using System;
using System.Runtime.InteropServices;
using System.Text;
public class MsiTest{
[DllImport("msi.dll",CharSet=CharSet.Unicode)] public static extern int MsiOpenDatabase(string db,IntPtr mode,out uint handle);
[DllImport("msi.dll",CharSet=CharSet.Unicode)] public static extern int MsiDatabaseOpenView(uint db,string sql,out uint view);
[DllImport("msi.dll")] public static extern int MsiViewExecute(uint view,uint record);
[DllImport("msi.dll")] public static extern int MsiViewFetch(uint view,out uint record);
[DllImport("msi.dll")] public static extern int MsiRecordReadStream(uint record,uint field,[Out] byte[] bytes,ref uint size);
public static void ExtractCab(string msi,string dest){
    uint db=0,view=0,record=0;
    try{
        if(MsiOpenDatabase(msi,IntPtr.Zero,out db)!=0 ||
           MsiDatabaseOpenView(db,"SELECT `Data` FROM `_Streams` WHERE `Name`='media.cab'",out view)!=0 ||
           MsiViewExecute(view,0)!=0 || MsiViewFetch(view,out record)!=0)throw new Exception("MSI database error");
        using(var f=System.IO.File.Create(dest)){
            byte[] buffer=new byte[32768];
            while(true){
                uint n=(uint)buffer.Length;
                if(MsiRecordReadStream(record,1,buffer,ref n)!=0)throw new Exception("Cabinet read error");
                if(n==0)break;
                f.Write(buffer,0,(int)n);
            }
        }
    }finally{MsiCloseHandle(record);MsiCloseHandle(view);MsiCloseHandle(db);}
}
[DllImport("msi.dll",CharSet=CharSet.Unicode)] public static extern int MsiOpenPackageEx(string path,int options,out uint handle);
[DllImport("msi.dll",CharSet=CharSet.Unicode)] public static extern int MsiDoAction(uint h,string a);
[DllImport("msi.dll",CharSet=CharSet.Unicode)] public static extern int MsiGetProperty(uint h,string n,StringBuilder s,ref int size);
[DllImport("msi.dll")] public static extern uint MsiSetInternalUI(uint i,IntPtr p);
[DllImport("msi.dll")] public static extern int MsiCloseHandle(uint h);
}
