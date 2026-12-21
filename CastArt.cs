// Six original, two-tone character loops for 256 x 32. No hardware access.
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Drawing.Drawing2D;
class CastArt {
    Graphics g;
    int f,k;
    double t;
    static Brush W=Brushes.White,B=Brushes.Black;
    int Move(double p,double a){return (int)Math.Round(Math.Sin(p+t)*a);}
    void R(int x,int y,int w=1,int h=1,Brush a=null){g.FillRectangle(a??W,x,y,w,h);}
    void E(int x,int y,int w,int h,Brush a=null){g.FillEllipse(a??W,x,y,w,h);}
    void L(int x,int y,int u,int v,Brush b=null,int n=1){
        using(var p=new Pen(b??W,n))g.DrawLine(p,x,y,u,v);
    }
    void P(Brush a,params int[] x){g.FillPolygon(a,Enumerable.Range(0,x.Length/2).Select(i=>new Point(x[i*2],x[i*2+1])).ToArray());}
    void Spark(int x,int y,int s){R(x-s,y,2*s+1);R(x,y-s,1,2*s+1);if(s>=3)R(x-1,y-1,3,3);}
    void Ring(int x,int y,int r){g.DrawEllipse(Pens.White,x-r,y-r,2*r,2*r);}
    void Blossom(int x,int y){
        for(int i=0;i<5;i++){double q=i*2*Math.PI/5+.22*t;E(x+(int)Math.Round(3*Math.Cos(q))-2,y+(int)Math.Round(3*Math.Sin(q))-2,4,4);}
        R(x-1,y-1,2,2,B);
    }
    void Gate(int x){
        P(W,x-17,6,x-10,8,x+10,8,x+17,6,x+14,10,x-14,10);
        R(x-15,13,31,2);R(x-1,10,3,3);
        for(int i=-1;i<=1;i+=2){R(x+i*10-1,10,3,19);R(x+i*10-2,26,5,4);R(x+i*14,16,1,5);R(x+i*14-1,19,3,3);}
        R(x-21,30,43);
    }
    void Jelly(int x,int y){
        E(x-8,y-6,17,13);R(x-9,y+2,19,6,B);
        for(int j=-5;j<=5;j+=5){
            for(int m=0;m<9;m++)R(x+j+Move(.65*m+j,1.6),y+m+3,2,1);
            R(x+j-1,y+1,4,3);
        }
        R(x-4,y-2,2,3,B);R(x+3,y-2,2,3,B);
    }
    void Scenery(){
        for(int side=0;side<2;side++){
            var save=g.Save();
            if(side==1){g.TranslateTransform(255,0);g.ScaleTransform(-1,1);}
            if(k==0){
                Gate(34);
                for(int j=0;j<5;j++){
                    int x=65+9*j+Move(j,2),y=(j*17+f*4+side*7)%32;
                    R(x,y,3,1);R(x+1,y+1);
                }
                Blossom(78,15+Move(0,2));Blossom(8,8+Move(2,1));
                L(51,2,83,2);L(5,30,75,30);R(55,27,6);R(67,27,2);
            }
            if(k==1){
                E(16,4,23,23);E(22,2,21,20,B);
                Ring(68,16,10);Ring(68,16,4);Spark(68,16,2);
                int x=68+(int)Math.Round(10*Math.Cos(t)),y=16+Move(0,10);Spark(x,y,2);
                for(int j=0;j<6;j++)Spark(6+j*18,4+(j*13+side*7)%24,1+Move(j,1));
                if(f<=5){L(108-f*6,3+f*3,97-f*6,7+f*3);Spark(97-f*6,7+f*3,1);}
            }
            if(k==2){
                for(int i=0;i<16;i++){
                    int n=3+Math.Abs(Move(i*1.5+side,6)+Move(.42*i,6));
                    for(int z=0;z<n;z+=3){R(4+i*6,15-z,4,2);if(z>0)R(4+i*6,15+z,4,2);}
                }
                for(int j=0;j<3;j++){int x=16+j*33,y=4+Move(j,2);R(x,y,1,6);R(x,y,4);E(x-3,y+4,4,3);}
            }
            if(k==3){
                for(int i=0;i<3;i++){
                    int x=18+i*32+Move(i,3),y=14+Move(2*i+side,4);
                    var ss=g.Save();g.TranslateTransform(x,y);g.RotateTransform((i%2==0?1:-1)*14);
                    R(-10,-6,21,14);R(-9,-5,19,12,B);L(-9,-5,0,2);L(0,2,9,-5);
                    R(-2,0,5,3);R(-1,3,3);R(0,4);g.Restore(ss);
                    R(x-13,y-2,3);R(x-16,y+2,5);
                    Spark(x+6,27,1+Move(i,1));
                }
            }
            if(k==4){
                for(int i=0;i<9;i++){
                    int x=5+i*10;
                    if((i+f)%4==0)continue;
                    P(W,x,9,x+4,9,x+10,16,x+4,23,x,23,x+6,16);
                }
                for(int i=0;i<3;i++){int x=4+((f*11+33*i)%88);R(x,5,13);R(92-x,27,9);}
                R(2,2,90);R(2,30,90);
            }
            if(k==5){
                Jelly(26,14+Move(2*side,3));Jelly(83,14+Move(3+side,2));
                for(int i=0;i<9;i++){int x=6+(i*39)%97,y=(40+i*21-4*f)%32;Ring(x+Move(i,2),y,1+i%3);}
                for(int x=1;x<104;x++)R(x,29+Move(.24*x,2));
            }
            g.Restore(save);
        }
    }
    void Hero(){
        g.TranslateTransform(128,k==2?Move(.3,1):Move(k,1));
        int a=Move(0,2),b=Move(1,2);
        // Back hair, side braids and the collar.
        if(k==2||k==3||k==5)for(int s=-1;s<=1;s+=2){
            var save=g.Save();g.ScaleTransform(s,1);
            E(10,8,10,10);E(12,10,6,6,B);
            if(k==2){P(W,13,13,21,13,23+a,24,19+a,29,19+a,25,13,30,16,22);L(16,16,19+a,24,B);}
            if(k==3)P(W,12,17,21,18,24+b,25,17,22,16+a,27);
            if(k==5){for(int j=0;j<3;j++)E(11+j+Move(.7*j,2),15+5*j,7-j,7-j);}
            g.Restore(save);
        }
        if(k==0||k==1||k==5){
            P(W,-11,10,-14,18,-13+a,29,-9,25,-5,29,7,28,11,24,16+b,29,13,12);
            P(B,-11,16,-12+a,24,-8,20,10,22,13+b,26,10,13);
        }
        E(-12,27,25,14);P(B,-8,27,0,31,8,27,3,34,-4,34);
        R(-1,28,3,3);R(0,29,1,1,B);
        E(-14,5,29,22,B);E(-13,5,27,21);E(-12,7,25,18,B);
        E(-11,9,23,19);R(-8,24,17,2);R(-5,26,11,2);
        E(-12,7,25,13,B);
        E(-10,13,21,13);
        if(k==0||k==3){
            P(W,-12,17,-11,10,-6,6,0,5,8,7,12,12,12,19,7,13,3,16,1,12,-3,17,-5,13,-11,18);
            L(-10,16,-5,11,B);L(-5,11,-3,16,B);L(-3,16,2,10,B);L(2,10,4,15,B);L(5,14,7,12,B);L(7,12,10,17,B);
            R(-7,9,4);R(3,9,4);
        }else{
            P(B,-12,13,-8,8,8,9,12,15,9,18,6,13,4,16,2,12,-2,17,-3,13,-8,17,-7,13);
            L(-8,12,-4,9);L(-5,12,0,9);L(0,11,4,10);
        }
        // Face and expressions
        for(int s=-1;s<=1;s+=2){
            var save=g.Save();g.ScaleTransform(s,1);
            if(f==5 || (k==3 && s==1 && f>=4)) {
                L(3,20,6,19,B);L(6,19,8,21,B);
            }else {
                R(3,18,5,1,B);R(4,19,4,4,B);R(8,17,1,2,B);
                R(5,19,1,1);R(7,22);R(3,17,3,1,B);
            }
            R(8,23,1,1,B);R(6,23,1,1,B);
            g.Restore(save);
        }
        if(k==2 && f%4<2)E(-1,23,3,3,B);else {R(-1,24,3,1,B);if(k==3)R(0,25,1,1,B);}
        if(k==0)for(int s=-1;s<=1;s+=2){
            var save=g.Save();g.ScaleTransform(s,1);
            P(W,5,7,15,1,13,13);P(B,8,7,13,4,12,10);
            Blossom(13,14);R(14,18,1,6);E(12+a,22,5,5);R(13+a,24,3,1,B);
            g.Restore(save);
        }
        if(k==1){
            P(W,-18,12,-8,8,-4,3,6,0,14+a,4,6,4,10,9,18,11,18,13,-18,13);
            P(B,-11,10,-6,9,-3,5,4,2,2,5,6,9,10,10);
            R(-14,12,28,1,B);Spark(-4,7,3);R(10,13,1,4);Spark(13,16,2);
        }
        if(k==2){
            g.DrawArc(Pens.White,-13,2,26,24,180,180);
            for(int s=-1;s<=1;s+=2){int x=s*13;R(x-2,14,5,10,B);R(x-1,15,3,8);R(x,16,1,5,B);}
            L(12,22,6,26,B);R(4,25,4,2,B);
            R(-2,4,4);R(0,3);
        }
        if(k==3){
            for(int s=-1;s<=1;s+=2){
                var save=g.Save();g.ScaleTransform(s,1);
                P(W,3,7,7,0,12,1,10+a,8);L(7,6,9+a,2,B,2);
                g.Restore(save);
            }
            P(B,-14,10,-9,5,7,4,13,9,11,12,-12,12);R(-10,9,22);R(-6,7,4);R(-5,6,2);
        }
        if(k==4){
            for(int s=-1;s<=1;s+=2){
                var save=g.Save();g.ScaleTransform(s,1);
                P(W,6,8,18,2,15,9,20,7,13,16,16,20,10,26,9,12);
                L(11,11,15,6,B);R(12,17,2,3,B);
                g.Restore(save);
            }
            R(-11,16,23,7,B);R(-10,17,21);R(-9,22,19);
            int h=Move(0,5);L(h-4,21,h-1,18);L(h-1,21,h+2,18);L(h+4,21,h+7,18);
            R(-4,5,9,2);L(-2,4,2,4);
        }
        if(k==5){
            for(int s=-1;s<=1;s+=2){
                var save=g.Save();g.ScaleTransform(s,1);
                P(W,10,16,21,11+a,17,18,21,19,12,22);L(12,18,17,15+a,B);L(12,20,17,19,B);
                g.Restore(save);
            }
            P(W,-7,8,-8,2,-3,5,0,0,3,5,8,2,7,8);R(-3,6,7,1,B);Spark(0,9,2);
        }
        g.ResetTransform();
    }
    static readonly string[] names={"樱铃狐巫","星轨魔女","霓音歌姬","白兔信使","流光机师","潮汐精灵"};
    static void Main(string[] args){
        int[] colors={0xffb3c6,0xc0b0ff,0x71f5df,0xffd391,0xa8ee78,0x83ccff};
        Directory.CreateDirectory("角色动态图");
        for(int f=0;f<8;f++){
            using(var view=new Bitmap(1024,6*142))
            using(var v=Graphics.FromImage(view)){
                v.Clear(Color.FromArgb(6,13,24));
                for(int k=0;k<6;k++)using(var bmp=new Bitmap(256,32))
                using(var g=Graphics.FromImage(bmp))
                using(var lamp=new SolidBrush(Color.FromArgb(colors[k]|unchecked((int)0xff000000)))){
                    g.Clear(Color.Black);g.SmoothingMode=SmoothingMode.None;g.PixelOffsetMode=PixelOffsetMode.Half;
                    var a=new CastArt{f=f,k=k,t=f*Math.PI/4,g=g};
                    a.Scenery();a.Hero();
                    for(int i=0;i<8192;i++)if(bmp.GetPixel(i%256,i/256).R>0)v.FillRectangle(lamp,4*(i%256),7+k*142+4*(i/256),3,3);
                    var path=Path.Combine("角色动态图",names[k]+".png");
                    using(var sheet=new Bitmap(256,256)){
                        using(var s=Graphics.FromImage(sheet)){
                            if(f>0)using(var prev=new Bitmap(path))s.DrawImageUnscaled(prev,0,0);
                            s.DrawImageUnscaled(bmp,0,f*32);
                        }
                        sheet.Save(path,System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
                view.Save(Path.Combine(args[0],"art"+f+".png"),System.Drawing.Imaging.ImageFormat.Png);
            }
        }
    }
}
