using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Linq;

static class ExportStarCat {
    [STAThread] static void Main(){
        var frames=StarCat.Frames();
        Art.Save("星夜小猫.png",frames);
        var gif=new GifBitmapEncoder();
        foreach(var pixels in frames){
            var bm=Art.Preview(pixels,Color.FromRgb(255,206,148));
            var meta=new BitmapMetadata("gif");
            meta.SetQuery("/grctlext/Delay",(ushort)20);
            meta.SetQuery("/grctlext/Disposal",(byte)1);
            gif.Frames.Add(BitmapFrame.Create(bm,null,meta,null));
        }
        using(var ms=new MemoryStream()){
            gif.Save(ms);
            byte[] b=ms.ToArray();
            int n=13+((b[10]&128)!=0?3*(2<<(b[10]&7)):0);
            byte[] loop={33,255,11,78,69,84,83,67,65,80,69,50,46,48,3,1,0,0,0};
                        using(var output=File.Create("星夜小猫预览.gif")){
                output.Write(b,0,n);
                output.Write(loop,0,loop.Length);
                int i=n, count=0;
                while(i<b.Length && b[i]!=59){
                    if(b[i]==33 && b[i+1]==249)i+=8;
                    if(b[i]!=44)throw new InvalidDataException("Expected image descriptor");
                    var control=new byte[]{33,249,4,4,20,0,0,0};
                    output.Write(control,0,control.Length);
                    int start=i, packed=b[i+9];
                    i+=10+((packed&128)!=0?3*(2<<(packed&7)):0)+1;
                    while(b[i]!=0)i+=1+b[i];
                    i++;output.Write(b,start,i-start);count++;
                }
                if(count!=8)throw new InvalidDataException();
                output.WriteByte(59);
            }
        }
        var saved=Art.Load("星夜小猫.png");
        if(saved.Count!=8 || !saved.Zip(frames,(a,b)=>a.SequenceEqual(b)).All(ok=>ok))throw new Exception("PNG mismatch");
        Console.WriteLine("8 frame PNG verified.");
    }
}

