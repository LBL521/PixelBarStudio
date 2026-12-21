using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using G=System.Drawing;

static class Art {
    public static byte[] Raster(G.Image image,int offset=-1){
        using(var bmp=new G.Bitmap(256,32)){
            using(var g=G.Graphics.FromImage(bmp)){
                g.Clear(G.Color.Black);
                if(offset>=0)g.DrawImage(image,new G.Rectangle(0,0,256,32),0,offset,256,32,G.GraphicsUnit.Pixel);
                else{
                    double scale=Math.Min(256.0/image.Width,32.0/image.Height);
                    int w=Math.Max(1,(int)Math.Round(scale*image.Width)),h=Math.Max(1,(int)Math.Round(scale*image.Height));
                    g.InterpolationMode=G.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(image,new G.Rectangle((256-w)/2,(32-h)/2,w,h),0,0,image.Width,image.Height,G.GraphicsUnit.Pixel);
                }
            }
            var pixels=new byte[8192];
            for(int i=0;i<pixels.Length;i++){
                var c=bmp.GetPixel(i%256,i/256);
                if(c.R*3+c.G*6+c.B>=1150)pixels[i]=1;
            }
            return pixels;
        }
    }
    public static List<byte[]> Load(string path){
        var result=new List<byte[]>();
        using(var file=G.Image.FromFile(path)){
            var time=G.Imaging.FrameDimension.Time;
            if(file.FrameDimensionsList.Contains(time.Guid)){
                int n=file.GetFrameCount(time);
                if(n>8)throw new IOException("动画超过 8 帧，请先截取。");
                for(int i=0;i<n;i++){file.SelectActiveFrame(time,i);result.Add(Raster(file));}
            }else if(file.Width==256 && file.Height%32==0 && file.Height<=256){
                for(int i=0;i<file.Height;i+=32)result.Add(Raster(file,i));
            }else result.Add(Raster(file));
        }
        return result;
    }
    public static void Save(string path,List<byte[]> frames){
        using(var im=new G.Bitmap(256,32*frames.Count)){
            for(int j=0;j<frames.Count;j++)for(int i=0;i<8192;i++)
                im.SetPixel(i%256,j*32+i/256,frames[j][i]==0?G.Color.Black:G.Color.White);
            im.Save(path,G.Imaging.ImageFormat.Png);
        }
    }
    public static byte[] Label(string s,int alignment=1){
        using(var bmp=new G.Bitmap(256,32))
        using(var g=G.Graphics.FromImage(bmp)){
            g.Clear(G.Color.Black);
            g.TextRenderingHint=G.Text.TextRenderingHint.AntiAliasGridFit;
            using(var fmt=new G.StringFormat()){
                fmt.FormatFlags=G.StringFormatFlags.NoWrap;
                fmt.Alignment=alignment==0?G.StringAlignment.Near:alignment==2?G.StringAlignment.Far:G.StringAlignment.Center;
                fmt.LineAlignment=G.StringAlignment.Center;
                for(int size=23;size>=8;size--){
                    using(var font=new G.Font("Microsoft YaHei UI",size,G.FontStyle.Bold,G.GraphicsUnit.Pixel)){
                        if(g.MeasureString(s,font).Width>254 && size>8)continue;
                        g.DrawString(s,font,G.Brushes.White,new G.RectangleF(0,0,256,32),fmt);break;
                    }
                }
            }
            return Raster(bmp,0);
        }
    }
    public static byte[] Start(int frame){
        var a=Label("PIXEL   /   LAB");
        for(int x=4;x<44;x+=4){
            int h=2+(int)(11*(.5+.5*Math.Cos(.32*x+frame*1.57))*Math.Sin(x*.069));
            for(int y=16-h;y<16+h;y++)for(int l=0;l<2;l++)a[256*y+x+l]=a[256*y+255-x-l]=1;
        }
        return a;
    }
    public static BitmapSource Preview(byte[] pixels,Color c){
        var data=new int[1024*128];
        int bright=(c.R<<16)|(c.G<<8)|c.B;
        for(int y=0;y<32;y++)for(int x=0;x<256;x++){
            int value=pixels[y*256+x]!=0?bright:0x1A252B;
            for(int i=0;i<3;i++)for(int j=0;j<3;j++)data[(4*y+i)*1024+4*x+j]=value;
        }
        return BitmapSource.Create(1024,128,96,96,PixelFormats.Bgr32,null,data,4096);
    }
}
sealed class Stats {
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In,Out] uint[] status);
    ulong prevTotal, prevIdle;
    public string Read(){
        ulong idle,kernel,user;
        uint[] mem=new uint[16]; mem[0]=64;
        if(!GetSystemTimes(out idle,out kernel,out user) || !GlobalMemoryStatusEx(mem)) throw new IOException("无法读取电脑负载。");
        ulong total=kernel+user;
        string cpu=prevTotal==0 || total<=prevTotal?"--":Math.Max(0,Math.Min(100,Math.Round(100*(1-(idle-prevIdle)/(double)(total-prevTotal))))).ToString();
        prevTotal=total;prevIdle=idle;
        return string.Format("CPU {0}%   RAM {1}%   {2:HH:mm}",cpu,mem[1],DateTime.Now);
    }
}


