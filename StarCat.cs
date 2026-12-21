using System;
using System.Linq;
using System.Collections.Generic;

sealed class StarCat {
    readonly byte[] a=new byte[256*32];
    void Dot(int x,int y,int z=1){if(x>=0 && y>=0 && x<256 && y<32)a[256*y+x]=(byte)z;}
    void Box(int x,int y,int w,int h,int z=1){
        for(int r=0;r<h;r++)for(int c=0;c<w;c++)Dot(x+c,y+r,z);
    }
    void Line(int x,int y,int u,int v,int size=1){
        int n=Math.Max(1,Math.Max(Math.Abs(x-u),Math.Abs(y-v)));
        for(int i=0;i<=n;i++)Box(x+(u-x)*i/n,y+(v-y)*i/n,size,size);
    }
    void Star(int x,int y,int t){
        int s=new[]{0,1,1,2,1,1,0,0}[t%8];
        Box(x-s,y,2*s+1,1);Box(x,y-s,1,2*s+1);
    }
    void Sky(int f){
        for(int y=0;y<19;y++)for(int x=10;x<33;x++){
            int u=x-21,v=y-10;
            if(u*u+v*v<=56 && (u-4)*(u-4)+(v+3)*(v+3)>48)Dot(x,y);
        }
        int[] stars={4,8,36,12,47,5,63,13,78,4,97,12,109,5,142,3,164,10,183,4,202,13,219,6,232,14,248,4};
        for(int i=0;i<stars.Length;i+=2)Star(stars[i],stars[i+1],f+i*3);
        if(f<=5){
            int x=205-7*f,y=2+2*f;
            for(int n=0;n<=Math.Min(16,4*f+3);n++)if(n<9 || n%3!=1)Dot(x+n,y-n/4);
            Star(x,y,1+f);
        }
        var rnd=new Random(1309);
        for(int x=-2;x<256;){
            int w=rnd.Next(6,14),h=rnd.Next(4,14);
            if(x<94 || x>156){
                int y=32-h;
                Box(x,y,w,h);
                if(h>=11){Box(x+2,y-2,3,2);Box(x+3,y-5,1,3);}
                for(int j=2;j<h-1;j+=3)for(int i=1;i<w-1;i+=3)
                    if(rnd.Next(4)!=0)Box(x+i,y+j,2,2,0);
            }
            x+=w+1;
        }
        Box(0,30,256,2);
        Box(91,28,74,2);Box(94,29,68,1,0);
    }
    void Cat(int f){
        // A curled tail sweeps behind the body, then the cat blinks.
        int dx=new[]{0,2,3,2,0,-2,-3,-2}[f];
        int dy=new[]{0,-1,0,1,2,1,0,-1}[f];
        Line(131,24,140,24,3);Line(140,24,144+dx,21+dy,3);
        Line(144+dx,21+dy,144+dx,17+dy,3);Line(144+dx,17+dy,141+dx,16+dy,3);
        Box(119,16,13,10);Box(117,21,17,6);Box(119,26,13,2);
        Box(121,22,1,6,0);Box(125,24,1,4,0);Box(129,22,1,6,0);
        Box(117,27,4,1);Box(130,27,4,1);
        int y0=(f==4 || f==5)?1:0;
        string[] head={
            ".##.............##.",
            ".###...........###.",
            ".####.........####.",
            ".##.###########.##.",
            ".##..#########..##.",
            ".#################.",
            "###################",
            "###################",
            "###################",
            "###################",
            "###################",
            ".#################.",
            "..###############..",
            "....###########....",
            "......#######......"};
        int y=4+y0;
        for(int r=0;r<head.Length;r++)for(int x=0;x<19;x++)if(head[r][x]=='#')Dot(116+x,y+r);
        Box(119,y+14,13,1,0);
        for(int i=0;i<2;i++){
            int x=120+i*9;
            if(f==4)Box(x,y+8,3,1,0);
            else {Box(x,y+7,3,3,0);Dot(x+((f<3)?2:0),y+7);}
        }
        Box(124,y+9,3,1,0);Dot(125,y+10,0);Dot(124,y+11,0);Dot(126,y+11,0);
        Box(112,y+9,3,1);Box(136,y+9,3,1);
        Box(113,y+11,3,1);Box(135,y+11,3,1);
    }
    public static byte[] Frame(int f){
        var scene=new StarCat();scene.Sky(f);scene.Cat(f);return scene.a;
    }
    public static List<byte[]> Frames(){return Enumerable.Range(0,8).Select(Frame).ToList();}
}
