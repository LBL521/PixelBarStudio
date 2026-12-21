using System;
using System.Drawing;
using System.IO;

static class MoonWhale {
    static void Star(Graphics g,int x,int y,int size){
        g.FillRectangle(Brushes.White,x-size,y,size*2+1,1);
        g.FillRectangle(Brushes.White,x,y-size,1,size*2+1);
        if(size>=3)g.DrawRectangle(Pens.White,x-1,y-1,2,2);
    }
    static void Draw(Graphics g,int f){
        double t=Math.PI*f/4;
        var w=Brushes.White;var b=Brushes.Black;
        g.Clear(Color.Black);
        int[] stars={7,6,20,15,53,5,64,18,78,11,86,4,114,2,138,3,159,4,172,20,190,16,197,2,233,16,248,8};
        for(int i=0;i<stars.Length;i+=2)
            Star(g,stars[i],stars[i+1],(int)(1.65+1.48*Math.Cos(t+i*1.3)));
        g.FillEllipse(w,28,2,18,18);g.FillEllipse(b,33,0,16,16);
        for(int i=0;i<4;i++){
            int r=(int)Math.Round(2*Math.Cos(t+1.5*i));
            g.FillRectangle(w,22+i*3+r,22+i*2,27-6*i,1);
        }
        for(int x=0;x<256;x++){
            if(x>17 && x<52)continue;
            int y=26+(int)Math.Round(1.3*Math.Sin(x*Math.PI/16+t));
            if((x+4*f)%16<9)g.FillRectangle(w,x,y,1,1);
            if((x+2*f)%8<3)g.FillRectangle(w,x,30-(int)Math.Round(Math.Cos(t+x*.21)),1,1);
        }
        int sx=226-5*f,sy=1+2*f;
        for(int j=1;j<Math.Min(19,3+4*f);j++)if(j<11 || (j&1)==0)g.FillRectangle(w,sx+j,sy-j/3,1,1);
        Star(g,sx,sy,f==7?0:2);
        int y0=14+(int)Math.Round(1.5*Math.Sin(t));
        int tail=y0-2+(int)Math.Round(4*Math.Sin(t-1.2));
        g.TranslateTransform(97,y0);
        int dy=tail-y0;
        g.FillPolygon(w,new[]{new Point(20,-6),new Point(31,-5),new Point(43,-1),new Point(50,dy),new Point(53,dy-3),
            new Point(56,dy-2),new Point(52,dy+3),new Point(42,5),new Point(25,8)});
        g.FillPolygon(w,new[]{new Point(52,dy),new Point(46,dy-3),new Point(45,dy-7),new Point(50,dy-6),new Point(54,dy-3),
            new Point(58,dy-6),new Point(65,dy-6),new Point(62,dy-2),new Point(55,dy+1)});
        g.FillEllipse(w,0,-8,38,17);
        g.FillPolygon(w,new[]{new Point(23,6),new Point(30,6),new Point(37,11+(int)Math.Round(2*Math.Cos(t))),new Point(30,11)});
        g.FillEllipse(b,1,0,9,4);g.FillRectangle(w,1,-1,10,3);
        g.FillRectangle(b,13,-2,3,f==5?1:3);
        if(f!=5)g.FillRectangle(w,13,-2,1,1);
        g.DrawLine(Pens.Black,18,3,29,5);
        for(int i=0;i<4;i++)g.FillRectangle(b,25+i*3,-4+i/2,2,1);
        g.ResetTransform();
        for(int i=0;i<3;i++){
            int z=(f+i*3)%8;
            g.DrawEllipse(Pens.White,93-z*2,14-z*2+i*2,1+z/3,1+z/3);
        }
    }
    public static void Main(string[] args){
        using(var strip=new Bitmap(256,256))
        using(var all=Graphics.FromImage(strip))
        for(int f=0;f<8;f++){
            using(var frame=new Bitmap(256,32))
            using(var g=Graphics.FromImage(frame))
            using(var led=new Bitmap(1024,128))
            using(var view=Graphics.FromImage(led))
            using(var blue=new SolidBrush(Color.FromArgb(168,226,255))){
                Draw(g,f);
                all.DrawImageUnscaled(frame,0,f*32);
                view.Clear(Color.FromArgb(7,15,26));
                for(int i=0;i<8192;i++)if(frame.GetPixel(i%256,i/256).R>127)view.FillRectangle(blue,4*(i%256),4*(i/256),3,3);
                led.Save(Path.Combine(args[0],"Moon"+f+".png"));
                if(f==7)strip.Save("月海鲸.png",System.Drawing.Imaging.ImageFormat.Png);
            }
        }
    }
}
