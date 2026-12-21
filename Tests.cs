using System;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;

sealed partial class Studio {
    static void Check(bool ok,string msg){if(!ok)throw new Exception("Failed "+msg);}
    void Test(){
        Check(Bar.Fit(new string('A',34)).Length==32 && Bar.Fit(new string('测',17)).Length==16,"width");
        var b=Bar.Frame(0xE7,0);Check(b[4]==0 && b[5]==1 && b[7]==0x7E,"checksum");
        b[0]=47;b[1]=187;b[7]+=17;
        Check(Bar.Decode(0xE7,b).Length==1,"decode");
        b[6]++;Check(Bar.Decode(0xE7,b)==null,"bad checksum");
        b[5]=58;Check(Bar.Decode(0xE7,b)==null,"bad size");
        var page=new byte[8192];page[10]=page[2048]=page[8191]=1;
        var wire=Bar.Encode(new[]{page,page},2,250);
        Check(wire.Length==2128 && wire[20]==1 && wire[276]==1 && wire[1063]==128 && wire[1066]==8,"A160 packing");
        var lrc=new Lyrics("[offset:+200]\n[00:01.20][00:03.2]one\n[00:02.200]two");
        Check(lrc.At(999)=="" && lrc.At(1000)=="one" && lrc.At(2000)=="two" && lrc.At(3000)=="one","LRC");
        #if SIMULATION
        Bar.Simulate();
        Check(catFrames.Count==8 && catFrames.Select(f=>Convert.ToBase64String(f)).Distinct().Count()==8,"cat animation");
        Check(NightShow.Lines.All(line=>Bar.Fit(line)==line),"intro");
#endif
        Console.WriteLine(stats.Read());
        string dir=Path.Combine(Path.GetTempPath(),"PixelStudioTest-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        Console.WriteLine(dir);
        Art.Save(Path.Combine(dir,"sheet.png"),frames);
        var sheet=Art.Load(Path.Combine(dir,"sheet.png"));
        Check(sheet.Count==frames.Count && sheet.Zip(frames,(a1,a2)=>a1.SequenceEqual(a2)).All(x=>x),"PNG roundtrip");
        string sample=Environment.GetEnvironmentVariable("PIXELBAR_REFERENCE");
        if(!string.IsNullOrEmpty(sample)){
            foreach(var name in new[]{"offline","idle","thinking","running","approval","error","done"}){
                var test=Art.Load(Path.Combine(sample,"animation",name+".gif"));
                var expected=File.ReadAllBytes(Path.Combine(sample,"device-animations",name+".bin"));
                var actual=Bar.Encode(test.ToArray(),expected[0],250);
                Check(expected.SequenceEqual(actual),name);Console.WriteLine(name+" differences "+actual.Zip(expected,(a1,a2)=>a1==a2?0:1).Sum()+" / "+expected.Length);
            }
        }
        ShowVolume(15);ShowEq(0);Say("health","USB    /    A160");Info("本地预览");
        w.ShowInTaskbar=false;w.ShowActivated=false;w.Opacity=0;w.Show();for(int i=0;i<6;i++){
            tabs.SelectedIndex=i;Draw();
            w.Dispatcher.Invoke(new Action(()=>w.UpdateLayout()),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var root=(FrameworkElement)w.Content;
            Check(root.ActualWidth>0,"render");Console.WriteLine("Tab "+i+" width "+root.ActualWidth+" height "+root.ActualHeight);
            var shot=new RenderTargetBitmap((int)w.Width,(int)w.Height,96,96,PixelFormats.Pbgra32);
            shot.Render(root);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(shot));
            using(var file=File.Create(Path.Combine(dir,i+".png")))png.Save(file);
        }
        w.Close();Console.WriteLine("Checks passed.");
    }
}
