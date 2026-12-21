using System;
using System.Runtime.InteropServices;

// Shared-mode render loopback. No microphone, saved samples or third-party service.
sealed class OutputAudio : IDisposable {
    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Devices {
        void Enumerate();
        void Default(int flow,int role,out Device endpoint);
    }
    [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Device {
        void Activate(ref Guid id,int context,IntPtr options,[MarshalAs(UnmanagedType.IUnknown)] out object instance);
        void Properties();
        void Id([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [ComImport,Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Client {
        void Initialize(int mode,int flags,long duration,long periodicity,IntPtr format,IntPtr group);
        void BufferSize();void Latency();void Padding();void Supported();
        void Format(out IntPtr format);
        void Period();
        void Start();void Stop();void Reset();void Event();
        void Service(ref Guid id,[MarshalAs(UnmanagedType.IUnknown)] out object service);
    }
    [ComImport,Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Capture {
        void Acquire(out IntPtr data,out uint count,out uint flags,IntPtr position,IntPtr time);
        void Release(uint count);
        void Pending(out uint count);
    }
    Devices devices;Client client;Capture capture;
    string id;
    bool started,floating;
    int stride,bits,channels;
    readonly byte[] samples;
    readonly Spectrum spectrum;
    public OutputAudio(byte[] buffer,Spectrum analyzer){
        samples=buffer;spectrum=analyzer;
        try{
            devices=(Devices)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
            Device endpoint;devices.Default(0,1,out endpoint);
            try{
                endpoint.Id(out id);
                object instance;Guid iid=typeof(Client).GUID;
                endpoint.Activate(ref iid,23,IntPtr.Zero,out instance);client=(Client)instance;
            }finally{Marshal.ReleaseComObject(endpoint);}
            IntPtr fmt;client.Format(out fmt);
            try{
                int tag=(ushort)Marshal.ReadInt16(fmt),rate=Marshal.ReadInt32(fmt,4);
                channels=Marshal.ReadInt16(fmt,2);stride=Marshal.ReadInt16(fmt,12);bits=Marshal.ReadInt16(fmt,14);
                if(tag==65534 && Marshal.ReadInt16(fmt,16)>=22)tag=Marshal.ReadInt32(fmt,24);
                floating=tag==3;
                if(rate<8000||rate>384000||channels<1||channels>32||stride!=channels*bits/8||
                    !(floating&&bits==32||tag==1&&(bits==16||bits==24||bits==32)))throw new NotSupportedException();
                spectrum.Reset(rate);
                client.Initialize(0,0x20000,1800000,0,fmt,IntPtr.Zero);
            }finally{Marshal.FreeCoTaskMem(fmt);}
            object instance2;Guid cap=typeof(Capture).GUID;client.Service(ref cap,out instance2);
            capture=(Capture)instance2;client.Start();started=true;
        }catch{Dispose();throw;}
    }
    public bool Current(){
        Device e;devices.Default(0,1,out e);
        try{string name;e.Id(out name);return name==id;}finally{Marshal.ReleaseComObject(e);}
    }
    float Sample(int i){
        if(floating)return BitConverter.ToSingle(samples,i);
        if(bits==16)return BitConverter.ToInt16(samples,i)/32768f;
        if(bits==24)return ((samples[i]<<8)|(samples[i+1]<<16)|(samples[i+2]<<24))/2147483648f;
        return BitConverter.ToInt32(samples,i)/2147483648f;
    }
    public float Read(){
        spectrum.Decay();
        for(int n=0;n<24;n++){
            uint frames,flags;capture.Pending(out frames);if(frames==0)break;
            IntPtr ptr;capture.Acquire(out ptr,out frames,out flags,IntPtr.Zero,IntPtr.Zero);
            if(frames==0)break;
            try{
                if((flags&2)!=0||ptr==IntPtr.Zero)continue;
                int count=(int)Math.Min(frames,samples.Length/stride);
                Marshal.Copy(ptr,samples,0,count*stride);
                for(int i=0;i<count*stride;i+=stride){
                    float s=Sample(i);
                    if(channels>1)s=(s+Sample(i+bits/8))*.5f;
                    spectrum.Add(s);
                }
            }finally{capture.Release(frames);}
        }
        return spectrum.Beat;
    }
    public void Dispose(){
        Array.Clear(samples,0,samples.Length);
        spectrum.Reset(0);
        if(started){try{client.Stop();}catch(COMException){}started=false;}
        if(capture!=null){Marshal.ReleaseComObject(capture);capture=null;}
        if(client!=null){Marshal.ReleaseComObject(client);client=null;}
        if(devices!=null){Marshal.ReleaseComObject(devices);devices=null;}
    }
}

sealed class Spectrum {
    const int N=1024;
    readonly double[] real=new double[N],imag=new double[N],window=new double[N],cos=new double[N/2],sin=new double[N/2];
    readonly int[] reversed=new int[N];
    int rate;
    int used;
    double peak=.001;
    public float Beat;
    public double Low,Mid,High;
    public Spectrum(int hz){
        rate=hz;
        for(int i=0;i<N;i++){
            for(int j=i,k=N;k>1;j>>=1,k>>=1)reversed[i]=(reversed[i]<<1)|(j&1);
            double a=2*Math.PI*i/N;
            window[i]=.5-.5*Math.Cos(a);
            if(i<N/2){cos[i]=Math.Cos(a);sin[i]=-Math.Sin(a);}
        }
    }
    public void Reset(int hz){
        rate=hz;used=0;peak=.001;Beat=0;Low=Mid=High=0;
        Array.Clear(real,0,N);Array.Clear(imag,0,N);
    }
    public void Decay(){Beat*=.88f;}
    public void Add(float sample){
        real[reversed[used]]=(sample>=-4&&sample<=4?sample:0)*window[used];
        if(++used!=N)return;
        used=0;Array.Clear(imag,0,N);
        for(int m=1;m<N;m*=2){
            for(int i=0;i<N;i+=2*m)for(int k=0;k<m;k++){
                int a=i+k,b=a+m,p=k*N/(2*m);
                double r=real[b]*cos[p]-imag[b]*sin[p],v=real[b]*sin[p]+imag[b]*cos[p];
                real[b]=real[a]-r;imag[b]=imag[a]-v;real[a]+=r;imag[a]+=v;
            }
        }
        Low=Mid=High=0;
        for(int i=1;i<N/2;i++){
            double e=(real[i]*real[i]+imag[i]*imag[i])/(N*N);
            int hz=i*rate/N;
            if(hz<=190)Low+=e;else if(hz<=2000)Mid+=e;else if(hz<=12000)High+=e;
        }
        double energy=Math.Sqrt(Low+.12*Mid+.04*High);
        peak=Math.Max(.00035,Math.Max(peak*.987,energy));
        if(energy>.0001)Beat=Math.Max(Beat,(float)Math.Pow(energy/peak,2));
    }
}
