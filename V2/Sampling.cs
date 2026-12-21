using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

static class Tint {
    public static int Mix(int a,int b,double f){
        f=Math.Max(0,Math.Min(1,f));
        int c=0;
        for(int i=0;i<24;i+=8)c|=(int)(((a>>i)&255)*(1-f)+((b>>i)&255)*f+.5)<<i;
        return c;
    }
    public static int Difference(int a,int b){
        return Math.Max(Math.Abs((a>>16)-(b>>16)),Math.Max(Math.Abs((a>>8&255)-(b>>8&255)),Math.Abs((a&255)-(b&255))));
    }
    public static Color ColorOf(int rgb){return Color.FromArgb(255,rgb>>16,(rgb>>8)&255,rgb&255);}
    // Weighted buckets avoid cancelling complementary colors into grey.
    public static int Dominant(byte[] bgra,int exclude=-1,int[] bins=null){
        if(bins==null)bins=new int[512*4];else Array.Clear(bins,0,bins.Length);
        for(int i=0;i+3<bgra.Length;i+=4){
            int b=bgra[i],g=bgra[i+1],r=bgra[i+2];
            int hi=Math.Max(r,Math.Max(g,b)),sat=hi-Math.Min(r,Math.Min(g,b));
            if(hi<38||exclude>=0&&Difference(exclude,r<<16|g<<8|b)<86)continue;
            int w=1+sat*sat/128,k=((r>>5)*64+(g>>5)*8+(b>>5))*4;
            bins[k]+=w;bins[k+1]+=w*r;bins[k+2]+=w*g;bins[k+3]+=w*b;
        }
        int j=0;for(int i=4;i<bins.Length;i+=4)if(bins[i]>bins[j])j=i;
        int n=bins[j];if(n==0)return -1;
        return (bins[j+1]/n<<16)|(bins[j+2]/n<<8)|(bins[j+3]/n);
    }
}

sealed class ScreenSampler : IDisposable {
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr src);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr bmp);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc,[In] int[] info,int usage,out IntPtr bits,IntPtr section,int offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc,int mode);
    [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dst,int x,int y,int w,int h,IntPtr src,int l,int t,int sw,int sh,int rop);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    const int W=48,H=24;
    IntPtr dc,map,old,bits;
    readonly byte[] pixels=new byte[W*H*4];
    readonly int[] bins=new int[512*4];
    public ScreenSampler(){
        try{
            dc=CreateCompatibleDC(IntPtr.Zero);
            if(dc==IntPtr.Zero)throw new InvalidOperationException();
            map=CreateDIBSection(dc,new int[]{40,W,-H,1|(32<<16),0,0,0,0,0,0},0,out bits,IntPtr.Zero,0);
            if(map==IntPtr.Zero)throw new InvalidOperationException();
            old=SelectObject(dc,map);if(old==IntPtr.Zero)throw new InvalidOperationException();
            SetStretchBltMode(dc,3);
        }catch{Dispose();throw;}
    }
    public int Read(string monitor,int area){
        Screen s=Screen.PrimaryScreen;
        foreach(var item in Screen.AllScreens)if(item.DeviceName==monitor)s=item;
        Rectangle b=s.Bounds;
        IntPtr src=GetDC(IntPtr.Zero);if(src==IntPtr.Zero)throw new InvalidOperationException();
        try{
            bool ok;
            if(area==2){
                int sw=Math.Max(1,b.Width/6);
                ok=StretchBlt(dc,0,0,W/2,H,src,b.Left,b.Top,sw,b.Height,0xCC0020)&&
                   StretchBlt(dc,W/2,0,W/2,H,src,b.Right-sw,b.Top,sw,b.Height,0xCC0020);
            }else{
                int h=area==1?Math.Max(1,b.Height/4):b.Height;
                ok=StretchBlt(dc,0,0,W,H,src,b.Left,b.Bottom-h,b.Width,h,0xCC0020);
            }
            if(!ok)throw new InvalidOperationException();
            GdiFlush();Marshal.Copy(bits,pixels,0,pixels.Length);
        }finally{ReleaseDC(IntPtr.Zero,src);}
        return Tint.Dominant(pixels,-1,bins);
    }
    public void Dispose(){
        if(old!=IntPtr.Zero)SelectObject(dc,old);
        if(map!=IntPtr.Zero)DeleteObject(map);
        if(dc!=IntPtr.Zero)DeleteDC(dc);
        old=dc=map=bits=IntPtr.Zero;
    }
}

static partial class NowPlaying {
    public static async Task<int[]> Palette(IRandomAccessStreamReference thumb){
        using(var stream=await Read(thumb.OpenReadAsync()).ConfigureAwait(false)){
            if(stream.Size==0||stream.Size>8388608)return null;
            var decoder=await Read(BitmapDecoder.CreateAsync(stream)).ConfigureAwait(false);
            if((long)decoder.PixelWidth*decoder.PixelHeight>16000000)return null;
            var transform=new BitmapTransform{ScaledWidth=40,ScaledHeight=40};
            var provider=await Read(decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Ignore,
                transform,ExifOrientationMode.IgnoreExifOrientation,ColorManagementMode.DoNotColorManage)).ConfigureAwait(false);
            var pixels=provider.DetachPixelData();if(pixels.Length!=6400)return null;
            int primary=Tint.Dominant(pixels);if(primary<0)return null;
            int other=Tint.Dominant(pixels,primary);
            return new[]{primary,other<0?Tint.Mix(primary,0xffffff,.38):other};
        }
    }
}

// Only one worker can own the capture interfaces. New requests replace the last one.
sealed class Sampler : IDisposable {
    readonly object gate=new object();
    // Reuse only scratch space. The worker releases capture interfaces on each stop.
    byte[] audioBuffer;
    Spectrum analyzer;
    bool running;
    volatile int kind;
    volatile string monitor="";
    volatile int region;
    public volatile int RGB=-1;
    public volatile float Beat;
    public volatile string Info="";
    bool disposed;
    public bool Running{get{lock(gate)return running;}}
    public void Request(int mode,string screen="",int area=0){
        lock(gate){
            if(disposed)return;
            monitor=screen;region=area;
            if(kind!=mode){RGB=-1;Beat=0;Info="";kind=mode;}
            if(mode!=0&&!running){
                running=ThreadPool.QueueUserWorkItem(_=>Run());
            }
        }
    }
    void Run(){
        while(true){
            int current;
            lock(gate){
                current=kind;
                if(current==0){running=false;Monitor.PulseAll(gate);return;}
            }
            try{
                if(current==1){
                    if(audioBuffer==null)audioBuffer=new byte[65536];
                    if(analyzer==null)analyzer=new Spectrum(0);
                    using(var audio=new OutputAudio(audioBuffer,analyzer)){
                        for(int n=0;kind==1;n++){
                            if(n%65==64&&!audio.Current())break;
                            Beat=audio.Read();Info=Beat<.01f?"等待声音":"正在分析音频";
                            Thread.Sleep(40);
                        }
                    }
                }else{
                    using(var grab=new ScreenSampler()){
                        while(kind==2){
                            int rgb=grab.Read(monitor,region);
                            if(rgb>=0)RGB=RGB<0?rgb:Tint.Mix(RGB,rgb,.55);
                            Info=rgb<0?"暗场保留原色":"屏幕取色中";
                            for(int i=0;i<6&&kind==2;i++)Thread.Sleep(60);
                        }
                    }
                }
            }catch(Exception){
                Beat=0;RGB=-1;Info="采样暂不可用，稍后重试";
                for(int i=0;i<50&&kind==current;i++)Thread.Sleep(100);
            }
        }
    }
    public void Dispose(){
        lock(gate){disposed=true;kind=0;if(running)Monitor.Wait(gate,600);}
    }
}
