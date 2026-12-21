using System;
using System.Threading;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
static class StudioTests {
    static void Assert(bool ok,string label){if(!ok)throw new Exception(label);}
    public static void Sensors(bool extended){
        AppDomain.MonitoringIsEnabled=true;
        var p=Process.GetCurrentProcess();
        using(var s=new Sampler()){
            for(int i=0;i<(extended?100:15);i++){
                foreach(int k in new[]{1,2}){
                    s.Request(k,"",i%3);Thread.Sleep(extended?150:300);
                    if(i%5==0)Console.WriteLine("source={0} status={1} active={2} level={3:0.00}",k,s.Info,s.Running,s.Beat);
                    s.Request(0);for(int w=0;w<50&&s.Running;w++)Thread.Sleep(20);p.Refresh();
                    if(k==2&&(i%(extended?10:2)==0||i==99))Console.WriteLine("pass={0} stopped={1} handles={2} private={3:0.0} MiB allocated={4:0.0} MiB g0={5}",i+1,!s.Running,p.HandleCount,p.PrivateMemorySize64/1048576d,AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize/1048576d,GC.CollectionCount(0));
                    Assert(!s.Running,"Sampler did not stop");
                }
            }
        }
    }
    static void CheckFramesAndSessions(){
        int off=Color.FromArgb(11,16,20).ToArgb(),on=Color.FromArgb(255,210,149).ToArgb();
        for(int id=1;id<=7;id++){
            string path=SceneRules.ArtPath(".",id);
            var expected=Art.Load(path);var packed=WallFrames.Read(path);
            try{
                Assert(packed.Length==8&&expected.Count==packed.Length,"Frame count");
                for(int n=0;n<packed.Length;n++)for(int i=0;i<8192;i++)
                    Assert(packed[n].GetPixel(i%256,i/256).ToArgb()==(expected[n][i]==0?off:on),"Pixel mismatch");
            }finally{foreach(var frame in packed)frame.Dispose();}
        }
        string file=Path.GetTempFileName();
        try{
            string marker="{\"timestamp\":\"2026-12-21T01:00:00Z\",\"type\":\"event_msg\",\"payload\":{\"type\":\"task_started\"}}\n";
            var buffer=new byte[32768+384];
            string prefix=marker+new string('a',275000)+"\n";
            foreach(int distance in new[]{32768,32769,32768+40,65536+48,300000}){
                File.WriteAllText(file,prefix+marker+new string('b',distance-marker.Length));
                using(var stream=File.OpenRead(file))
                    Assert(AgentDisplay.TailStart(stream,buffer)==prefix.Length,"Marker on block boundary");
            }
        }finally{File.Delete(file);}
        Console.WriteLine("56 packed frames match pixel for pixel. Long session boundary lookup passed.");
    }
    static async System.Threading.Tasks.Task CheckCancellation(){
        var view=new SongView();
        using(var started=new ManualResetEventSlim()){
            int cancelled=0;
            view.Fetch=(id,token)=>{
                if(id==2)return new Lyrics("[00:00]Current");
                started.Set();
                if(token.WaitHandle.WaitOne(2500))Interlocked.Increment(ref cancelled);
                return new Lyrics("[00:00]Stale");
            };
            for(int i=0;i<2;i++){
                started.Reset();
                view.Update(new Track{Name="Old",Id=1,Playing=true},1000);
                var previous=view.Lookup();
                Assert(started.Wait(3000),"Fetch not started");
                if(i==0){
                    view.Update(new Track{Name="New",Id=2,Playing=true},1100);
                    await view.Lookup();
                }else view.SetLocal(new Lyrics("[00:00]Current"));
                await previous;
                Assert(cancelled==i+1&&view.ReadLine(1200,1)=="Current","Stale lyric");
            }
        }
        Console.WriteLine("Song switch and local LRC cancel stale requests.");
    }
    public static void Verify(){
        CheckFramesAndSessions();
        System.Threading.Tasks.Task.Run(()=>CheckCancellation()).GetAwaiter().GetResult();
        System.Threading.Tasks.Task.Run(()=>NowPlaying.CheckCover()).GetAwaiter().GetResult();
        foreach(int f in new[]{94,1000,5000}){
            var fft=new Spectrum(44100);
            for(int j=0;j<1500;j++)fft.Add(.25f);
            fft.Reset(48000);
            Assert(fft.Beat==0&&fft.Low==0&&fft.Mid==0&&fft.High==0,"Spectrum reset");
            for(int i=0;i<4096;i++)fft.Add((float)Math.Sin(2*Math.PI*f*i/48000));
            Assert(f==94?fft.Low>fft.Mid*5:f==1000?fft.Mid>fft.Low+fft.High:fft.High>fft.Mid,"FFT");
        }
        Assert(Tint.Dominant(new byte[400])==-1,"black");
        Assert(Tint.Dominant(new byte[]{0,0,255,255,240,240,240,255})==0xff0000,"color");
        var config=new AmbienceOptions();
        string temp=Path.GetTempFileName();
        try{
            for(int i=0;i<15;i++){
                config.Mode=i;
                config.Save(temp);
                Assert(AmbienceOptions.Load(temp).Mode==i,"mode load");
                for(int j=0;j<900;j++){
                    var x=AmbientEngine.Effect(i,config,0xabcdee,new[]{0x111122,0x887799},0x0dabcd,j/5d,.5f);
                    Assert(x>=0&&x<=0xffffff,"palette range");
                }
            }
            Assert(config.Gradient(0)==config.From&&config.Gradient(9)==config.To&&config.Gradient(18)==config.From,"gradient");
            File.WriteAllText(temp,"{bad");
            Assert(AmbienceOptions.Load(temp).Mode==0,"corrupt config");
        }finally{File.Delete(temp);}
        Console.WriteLine("FFT, colors, 15 light modes, cyclic gradients, invalid preferences passed.");
    }
}
sealed partial class Pocket {
    void TestAmbient(){
        var old=options;options=new AmbienceOptions{Mode=11};
        var t=DateTime.UtcNow;
        var x=ComputeCue(0,t,t);
        if(x.Fx!=3||x.Level!=lights.Bright(t.Hour))throw new Exception("Independent theme");
        locked=true;
        if(!ComputeCue(0,t,t).Same(LightCue.Dark)||ambience.Sampling)throw new Exception("Lock capture");
        locked=false;activity.Pose=2;
        if(!ComputeCue(4,t,t).Same(lights.Cue(2,t.Hour)))throw new Exception("Completion overlay");
        if(ComputeCue(4,t,t.AddSeconds(6)).Same(lights.Cue(2,t.Hour)))throw new Exception("Completion sticky");
        scenes.Lights=false;
        if(ComputeCue(0,t,t).Fx!=0||ambience.Sampling)throw new Exception("Off");
        scenes.Lights=true;activity.Pose=0;options=old;
        Console.WriteLine("Independent lighting, lock, off and temporary completion notification passed.");
    }
}
static partial class NowPlaying {
    internal static async System.Threading.Tasks.Task CheckCover(){
        string path=Path.Combine(Path.GetTempPath(),"StudioCover-"+Guid.NewGuid().ToString("N")+".png");
        try{
            using(var img=new Bitmap(80,80)){
                using(var g=Graphics.FromImage(img)){
                    g.Clear(Color.Red);g.FillRectangle(Brushes.Blue,0,0,20,80);
                }
                img.Save(path,System.Drawing.Imaging.ImageFormat.Png);
            }
            var file=await Read(Windows.Storage.StorageFile.GetFileFromPathAsync(path)).ConfigureAwait(false);
            var values=await Palette(Windows.Storage.Streams.RandomAccessStreamReference.CreateFromFile(file)).ConfigureAwait(false);
            if(values==null||Tint.Difference(values[0],0xff0000)>10||Tint.Difference(values[1],255)>10)
                throw new Exception("Album extraction failed");
            Console.WriteLine("WinRT thumbnail decode and two-color extraction passed.");
        }finally{if(File.Exists(path))File.Delete(path);}
    }
}
sealed partial class Pocket {
    void TestInteractions(){
        if(ChooseWallpaper(true,2)!=-1||scenes.Idle!=2)throw new Exception("Gallery cancel");
        if(actions[0].Bottom>motionButton.Top||motionButton.Bottom>=fastStyles[0].Top)throw new Exception("Control overlap");
        busy=true;SelectMode(1);SelectMode(5);
        if(pendingMode!=5||modes.Mode!=9||!choices[1].Enabled)throw new Exception("Busy navigation");
        pendingMode=-1;busy=false;
        motionOn=true;mouseNav=true;MoveMarker(300);SetRibbon(0x98abcf);StepMotion(elapsed.ElapsedMilliseconds+500);
        if(markerAt!=300||strip.Value!=0x98abcf||transitions.Enabled)throw new Exception("Motion did not settle");
        mouseNav=false;StopMotion();
        var original=options;audition=options.Copy();audition.Mode=11;
        var now=DateTime.UtcNow;
        var originalLight=ComputeCue(0,now,now);
        if(originalLight.Fx!=3||original!=options)throw new Exception("Preview");
        Trial(null);
        if(audition!=null||CurrentStyle!=original||ambience.Sampling)throw new Exception("Preview reset");
        Console.WriteLine("Busy selection, transition stop, preview rollback and wallpaper cancel passed.");
    }
}
sealed partial class Pocket {
    static bool measuring;
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern int GetGuiResources(IntPtr p,int flag);
    static void Profile(string label,int n,Action<int> call){
        call(0);
        var domain=AppDomain.CurrentDomain;
        long before=domain.MonitoringTotalAllocatedMemorySize;
        int g0=GC.CollectionCount(0);
        var clock=Stopwatch.StartNew();
        for(int i=0;i<n;i++)call(i);
        var delta=domain.MonitoringTotalAllocatedMemorySize-before;
        using(var p=Process.GetCurrentProcess()){
            Console.WriteLine("{0} x{1} allocKB={2:F1} g0={3} ms={4} privateMiB={5:F1} handles={6} gdi={7} user={8}",label,n,delta/1024d,GC.CollectionCount(0)-g0,clock.ElapsedMilliseconds,p.PrivateMemorySize64/1048576d,p.HandleCount,GetGuiResources(p.Handle,0),GetGuiResources(p.Handle,1));
        }
    }
    static void MemoryChecks(){
        measuring=true;
        AppDomain.MonitoringIsEnabled=true;
        using(var p=new Pocket()){
            var handle=p.Handle;p.Opacity=0;p.ShowInTaskbar=false;
            p.polling=p.mediaPending=true;p.scenes.Lights=true;p.scenes.Idle=2;p.scenes.Priority=0;
            p.scenes.VerseStyle=SceneRules.Animated;p.activity=new AgentStatus{Pose=1,Ready=true};
            p.options=new AmbienceOptions();
            var now=DateTime.UtcNow;
            Profile("hidden task",10000,i=>{p.DrawScene(now);p.ComputeCue(p.sceneTone,now,now);});
            var song=new Track{Source="cloudmusic",Playing=true,Name="Test track",Artist="Artist",Position=0,Id=1};
            p.music.Update(song,SongView.Now);p.music.SetLocal(new Lyrics("[00:00]Hello there\n[00:00]你好世界\n[03:30]Finale"));
            Profile("hidden music",10000,i=>{p.DrawScene(now);p.ComputeCue(p.sceneTone,now,now);});
            p.music.Update(null,SongView.Now);p.activity.Pose=0;
            Profile("wallpaper",10000,i=>{p.DrawScene(now);p.ComputeCue(p.sceneTone,now,now);});
            for(int pass=0;pass<3;pass++){
                Profile("reopen",10,i=>{p.Show();System.Windows.Forms.Application.DoEvents();p.Hide();});
                Profile("gallery",6,i=>p.ChooseWallpaper(true,2));
                Profile("effects",6,i=>p.ShowEffects());
            }
            p.tray.Dispose();p.ambience.Dispose();p.transitions.Dispose();
        }
    }
}
