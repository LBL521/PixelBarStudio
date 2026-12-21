using System;
using System.Text;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

sealed partial class Bar : IDisposable {
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern int CM_Get_Device_Interface_List_SizeW(out int length,ref Guid g,string id,int flags);
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern int CM_Get_Device_Interface_ListW(ref Guid g,string id,[Out] char[] list,int length,int flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern SafeFileHandle CreateFileW(string path,uint access,int share,IntPtr attr,int create,int flags,IntPtr template);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h,out IntPtr data);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data,[Out] ushort[] caps);
    [DllImport("hid.dll",CharSet=CharSet.Unicode)] static extern bool HidD_GetProductString(SafeFileHandle h,StringBuilder name,int count);
    [DllImport("kernel32.dll")] static extern bool CancelIoEx(SafeFileHandle h,IntPtr request);
    readonly FileStream stream;
    static string[] DevicePaths(){
        Guid g; int n;
        HidD_GetHidGuid(out g);
        if(CM_Get_Device_Interface_List_SizeW(out n,ref g,null,0)!=0) throw new IOException("无法枚举 USB 接口。");
        char[] list=new char[n];
        if(CM_Get_Device_Interface_ListW(ref g,null,list,n,0)!=0) throw new IOException("设备列表有变化，请重试。");
        return new string(list).Split('\0').Where(p=>p.IndexOf("#vid_2d99&pid_a160&mi_04&col02#",StringComparison.OrdinalIgnoreCase)>=0).ToArray();
    }
    public static bool Connected(){
        try{return DevicePaths().Length==1;}catch(IOException){return false;}
    }
    public Bar() {
        var paths=DevicePaths();
        if(paths.Length!=1) throw new IOException("请通过 USB 连接一台花再 Halo PixelBar（A160）。");
        var h=CreateFileW(paths[0],0xC0000000,3,IntPtr.Zero,3,0x40000000,IntPtr.Zero);
        try {
            if(h.IsInvalid) throw new IOException("无法打开音箱，请退出其他控制程序后重试。");
            IntPtr data; var name=new StringBuilder(256);
            if(!HidD_GetProductString(h,name,512) || !name.ToString().ToLowerInvariant().Contains("pixelbar") || !HidD_GetPreparsedData(h,out data))
                throw new IOException("无法核实音箱型号。");
            try {
                var caps=new ushort[64];
                if(HidP_GetCaps(data,caps)!=0x110000 || caps[0]!=1 || caps[1]!=0xFF14 || caps[2]!=64 || caps[3]!=64)
                    throw new IOException("控制接口不匹配。");
            } finally { HidD_FreePreparsedData(data); }
            stream=new FileStream(h,FileAccess.ReadWrite,1,true);
        } catch { h.Dispose(); throw; }
    }
    public void Dispose(){if(stream!=null)stream.Dispose();}
    static byte Sum(byte[] a,int end){int v=0;for(int i=1;i<end;i++)v+=a[i];return (byte)(v&255);}
    internal static byte[] Frame(byte op,params byte[] data){
        if(data.Length>57) throw new ArgumentException("数据超长。");
        var b=new byte[64]; b[0]=46;b[1]=170;b[2]=236;b[3]=op;b[5]=(byte)data.Length;
        data.CopyTo(b,6);b[6+b[5]]=Sum(b,6+b[5]);return b;
    }
    internal static byte[] Decode(byte op, byte[] b){
        if(b.Length!=64 || b[0]!=47 || (b[1]!=187 && b[1]!=204) || b[2]!=236 || b[3]!=op || b[4]!=0 || b[5]>57 || b[6+b[5]]!=Sum(b,6+b[5])) return null;
        return b.Skip(6).Take(b[5]).ToArray();
    }
    void Transfer(byte[] b,bool write,int ms){
        var handle=stream.SafeFileHandle;
        var a=write?stream.BeginWrite(b,0,64,null,null):stream.BeginRead(b,0,64,null,null);
        using(var wait=a.AsyncWaitHandle){
            bool timeout=!wait.WaitOne(ms);
            if(timeout) CancelIoEx(handle,IntPtr.Zero);
            try {
                if(write) stream.EndWrite(a);
                else if(stream.EndRead(a)!=64) throw new IOException("音箱响应不完整。");
            } catch(IOException){if(!timeout) throw;}
            catch(OperationCanceledException){if(!timeout)throw;}
            if(timeout) throw new TimeoutException("音箱未及时响应，请检查 USB 连接或退出其他控制软件。");
        }
    }
    void Send(byte op,params byte[] data){
        var b=Frame(op,data);
#if SIMULATION
        if(sim!=null){sim.OnMessage(op,data);return;}
#endif
        Transfer(b,true,1200);
    }
    byte[] Receive(byte op,Func<byte[],bool> accept,int ms){
        #if SIMULATION
        if(sim!=null)return sim.Read(op,accept);
#endif
        var sw=Stopwatch.StartNew();
        while(sw.ElapsedMilliseconds<ms){
            var b=new byte[64]; Transfer(b,false,Math.Max(1,ms-(int)sw.ElapsedMilliseconds));
            var result=Decode(op,b);
            if(result!=null && (accept==null || accept(result)))return result;
        }
        throw new TimeoutException("未收到有效回执。");
    }
    byte[] Ask(byte op,params byte[] data){Send(op,data);return Receive(op,null,1200);}
    public byte[] Screen(){
        var b=Ask(0xEE);
        if(b.Length<9) throw new IOException("屏幕状态不完整。");
        return b;
    }
    public byte[] Text(){
        var b=Ask(0xE7,0);
        if(b.Length<4 || b[3]>b.Length-4 || b[0]!=0) throw new IOException("文字回读格式不匹配。");
        return b.Take(4+b[3]).ToArray();
    }
    public byte[] Query(byte op){
        if(op!=0x66 && op!=0x6A && op!=0xD5)throw new ArgumentException();
        return Ask(op);
    }
}
