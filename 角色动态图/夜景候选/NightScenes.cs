using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Collections.Generic;

// Sprites from key-zxy/hermes-pixelbar. Skyline profile adapted from
// lankongtongmeng/dsh-pixelbar-studio/pixelbar/sprite.py. MIT, see THIRD_PARTY.txt.
class NightScenes {
    static int f;
    static List<byte[]> sleep,run;
    static byte[] a;
    static int Round(double n){return (int)Math.Round(n);}
    static void Pixel(int x,int y,bool lit=true){
        if(x>=0&&y>=0&&x<256&&y<32)a[x+256*y]=(byte)(lit?1:0);
    }
    static void Box(int x,int y,int w,int h,bool lit=true){
        for(int j=0;j<h;j++)for(int i=0;i<w;i++)Pixel(x+i,y+j,lit);
    }
    static void Line(int x,int y,int u,int v,bool lit=true){
        int n=Math.Max(1,Math.Max(Math.Abs(x-u),Math.Abs(y-v)));
        for(int i=0;i<=n;i++)Pixel(x+Round((u-x)*i/(double)n),y+Round((v-y)*i/(double)n),lit);
    }
    static void Circle(int x,int y,double r,bool lit=true){
        for(int j=-17;j<=17;j++)for(int i=-17;i<=17;i++)
            if(i*i+j*j<=r*r)Pixel(x+i,y+j,lit);
    }
    static void Star(int x,int y,int k){
        Box(x-k,y,2*k+1,1);Box(x,y-k,1,k*2+1);
        if(k>2){Box(x-1,y-1,3,3);Pixel(x,y,false);}
    }
    static void Stars(int seed,int count,int height){
        Random r=new Random(seed);
        for(int j=0;j<count;j++){
            int x=r.Next(2,254),y=r.Next(1,height);
            int sz=(j+f)%8;
            Star(x,y,j%7==1?(sz>5?1:sz==5?2:0):0);
        }
    }
    static void Pine(int x,int baseY,int size){
        Box(x,baseY-size,1,size+1);
        for(int i=2;i<size-1;i++){
            int n=(i+2)/4+(i%4==0?1:0);
            Box(x-n,baseY-size+i,n*2+1,1);
            if(i%4==1)Box(x-n,baseY-size+i,2*n+1,1,false);
            Pixel(x,baseY-size+i);
        }
    }
    static void Actor(List<byte[]> src,int x,int y,int frame){
        byte[] b=src[frame%4];
        for(int pass=0;pass<2;pass++)for(int j=0;j<32;j++)for(int i=0;i<46;i++)
            if(b[j*256+i]!=0){if(pass==0)Box(x+i-1,j+y-1,3,3,false);else Pixel(x+i,y+j);}
    }
    static void Summit(){
        Stars(17,46,17);
        Circle(53,9,7.5);Circle(56,6,7.3,false);
        int t=f*4;
        if(f<7){int tail=Math.Min(Math.Min(f*2,8),2*(7-f));Line(190-t,2+t/2,190-t+tail,2+(t-tail)/2);Pixel(190-t,3+t/2);}
        int[] h={21,15,22,17,21,9,19,13,20,22,23,20,12,17,8,19,14,20};
        for(int i=0;i<h.Length-1;i++){
            int x=i*15;
            for(int j=0;j<15;j++){
                int y=Round(h[i]+(h[i+1]-h[i])*j/15.0)+((x+j)%7==1?1:0);
                int d=Math.Abs(y-Math.Min(h[i],h[i+1]));
                Box(x+j,y,1,32-y,false);Pixel(x+j,y);
                if(y<=15 && h[i]<h[i+1])Box(x+j,y,1,1+(j*7%4));
                if(y<=16 && h[i]>h[i+1] && j%3==1)Pixel(x+j,y+2);
            }
        }
        for(int x=0;x<256;x++){
            int y=Round(26.0+Math.Sin(.086*x)*1.7);
            if(Math.Abs(x-128)<22)y=28;
            Box(x,y,1,4,false);Pixel(x,y);
            if((x*11%17)<7)Pixel(x,y+2);
        }
        foreach(int x in new[]{3,10,17,22,34,62,69,88,94,103,154,161,175,184,207,217,228,236,245,251}){
            int h0=4+x%7+(x<20||x>235?7:0);
            Pine(x,Round(26+Math.Sin(.086*x)*1.7),h0);
        }
        Box(111,4,34,23,false);Actor(sleep,101,-2,f/2);
    }
    static void City(){
        Stars(481,33,11);
        Circle(186,8,6.5);Circle(189,6,6.1,false);
        int[] high={3,7,2,9,4,11,5,8,2,6,10,4,7,3,9,5};
        for(int i=0;i<32;i++){
            int x=i*8,y=24-high[i%16];
            Box(x,y,8,1);
            if(i%5==3){Box(x+3,y-4,1,4);Pixel(x+3,y-6,((f+i)%8)<4);}
            Line(x,24-high[(i+15)%16],x,y);
            for(int j=y+2;j<24;j+=2)for(int l=2;l<=6;l+=2)if((j*7+i*11+l*2)%9<4)Pixel(x+l,j);
        }
        for(int x=-3*f;x<256;x+=24){
            Box(x,26,24,1);Box(x,30,14,1);Pixel(x+16,30);Box(x+20,24,1,2);
        }
        for(int x=1;x<256;x+=52){
            Box(x,9,1,17);Box(x,8,6,1);Box(x+3,9,3,1);
        }
        Box(108,1,39,25,false);
        Actor(run,102,-4,f);
    }
    static void Gate(int x,int y){
        Box(x-10,y,21,2);Box(x-14,y-1,5,2);Box(x+10,y-1,5,2);
        Box(x-16,y-2,3,2);Box(x+14,y-2,3,2);
        Box(x-13,y+4,27,1);Box(x-1,y+1,3,3);
        for(int d=-1;d<=1;d+=2){Box(x+8*d-1,y+1,3,18-y);Box(x+8*d-2,18,5,2);}
    }
    static void Sea(){
        Stars(928,26,11);
        Circle(142,10,9.5);
        for(int x=0;x<256;x++){
            int y=Round(17+Math.Cos(x*.1)*1.5+Math.Sin(x*.05)*2+Math.Cos(x*.33)*.8);
            if(x>100&&x<175)continue;
            Pixel(x,y);
            if(x%4==1)Box(x,y,1,2);
        }
        Gate(102,5);
        for(int j=0;j<6;j++) {
            int x=142+Round(3*Math.Sin(f*Math.PI/4+j*2.3));
            Box(x-9+j,20+j*2,18-j*2,1);
            Box(x+(j%2==0?1:-4),20+j*2,3,1,false);
        }
        for(int i=0;i<3;i++){
            int x=170+10*i,y=7+i%2*4;
            int dy=Round(2*Math.Cos(f*Math.PI/4+i*.6));
            Line(x-3,y-dy,x,y);Line(x,y,x+3,y-dy);
        }
        for(int x=0;x<256;x++){
            if(x%37<33 && (x<124||x>159))Pixel(x,20);
            if(x>121&&x<155)continue;
            for(int j=0;j<5;j++){
                int phase=(x+24+3*f+j*7)%24;
                if(phase==0||phase>18+j%3)Pixel(x,22+2*j);
            }
        }
        for(int s=0;s<2;s++){
            int start=s==0?0:255,dir=s==0?1:-1;
            for(int i=0;i<45;i++)Box(start+dir*i,16+i/10,1,6-i/10,true);
            foreach(int k in new[]{2,8,13,21,27,35})Pine(start+dir*k,17+k/10,17-k/3+k%3);
        }
    }
    static void Main(string[] args){
        sleep=Art.Load(Path.Combine(args[0],"offline.gif"));
        run=Art.Load(Path.Combine(args[0],"running.gif"));
        var names=new[]{"星夜小憩","夜跑","月下鸟居"};
        for(int n=0;n<3;n++){
            var frames=new List<byte[]>();
            for(f=0;f<8;f++){
                a=new byte[8192];if(n==0)Summit();else if(n==1)City();else Sea();
                frames.Add(a);
                using(var bmp=new Bitmap(1024,128))
                using(var g=Graphics.FromImage(bmp))
                using(var lamp=new SolidBrush(Color.FromArgb(255,185,209))){
                    g.Clear(Color.FromArgb(7,12,20));
                    for(int i=0;i<a.Length;i++)if(a[i]!=0)g.FillRectangle(lamp,i%256*4,i/256*4,3,3);
                    bmp.Save(Path.Combine(args[1],"shot"+n+f+".png"),System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            Art.Save(Path.Combine(args[1],names[n]+".png"),frames);
        }
    }
}
