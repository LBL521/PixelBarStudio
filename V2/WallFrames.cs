using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// Only the bundled monochrome strips use this path. Keep the editor's raw canvas intact.
static class WallFrames {
    public static Bitmap[] Read(string path){
        using(var source=new Bitmap(path)){
            if(source.Width!=256||source.Height<32||source.Height>256||source.Height%32!=0)
                throw new System.IO.InvalidDataException("壁纸帧图格式无效。");
            var frames=new Bitmap[source.Height/32];
            byte[] scan=new byte[1024],packed=new byte[1024];
            try{
                var data=source.LockBits(new Rectangle(0,0,256,source.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                try{
                    for(int n=0;n<frames.Length;n++){
                        for(int y=0;y<32;y++){
                            Marshal.Copy(IntPtr.Add(data.Scan0,(n*32+y)*data.Stride),scan,0,scan.Length);
                            for(int x=0;x<32;x++){
                                int bits=0;
                                for(int p=x*32;p<x*32+32;p+=4){
                                    int luminance=(3*scan[p+2]+6*scan[p+1]+scan[p])*scan[p+3];
                                    bits=(bits<<1)|(luminance>=1150*255?1:0);
                                }
                                packed[y*32+x]=(byte)bits;
                            }
                        }
                        var frame=frames[n]=new Bitmap(256,32,PixelFormat.Format1bppIndexed);
                        var colors=frame.Palette;
                        colors.Entries[0]=Color.FromArgb(11,16,20);colors.Entries[1]=Color.FromArgb(255,210,149);
                        frame.Palette=colors;
                        var dst=frame.LockBits(new Rectangle(0,0,256,32),ImageLockMode.WriteOnly,PixelFormat.Format1bppIndexed);
                        try{
                            if(dst.Stride!=32)throw new InvalidOperationException("点阵行宽不支持。");
                            Marshal.Copy(packed,0,dst.Scan0,packed.Length);
                        }finally{frame.UnlockBits(dst);}
                    }
                }finally{source.UnlockBits(data);}
                return frames;
            }catch{
                foreach(var f in frames)if(f!=null)f.Dispose();
                throw;
            }
        }
    }
}
