using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

// 256 x 32 A160 rendition of the supplied dance. Lead poses 0..7, raised arms 17..24.
// Coordinates use a fixed baseline. The ears, wrists, torso and feet have separate motion.
sealed class BunnyDance {
    int f;
    bool[,] dots=new bool[256,32];
    static int Round(double x){return (int)Math.Round(x,MidpointRounding.AwayFromZero);}
    void Dot(int x,int y,bool white=true){if(x>=0&&x<256&&y>=0&&y<32)dots[x,y]=white;}
    void Box(int x,int y,int w,int h,bool on=true){
        for(int i=0;i<w;i++)for(int j=0;j<h;j++)Dot(x+i,y+j,on);
    }
    void Stamp(int x,int y,params string[] rows){
        foreach(string row in rows){
            for(int i=0;i<row.Length;i++)if(row[i]!=' ')Dot(x+i,y,row[i]=='#');
            y++;
        }
    }
    void Stroke(int x,int y,int u,int v,int w,bool white=true){
        int n=Math.Max(1,Math.Max(Math.Abs(u-x),Math.Abs(v-y)));
        for(int i=0;i<=n;i++)Box(x+Round((u-x)*i/(double)n)-w/2,y+Round((v-y)*i/(double)n)-w/2,w,w,white);
    }
    void Ear(int x,int y,int dx,int dy){
        int u=x+dx,v=y-dy;
        Stroke(x,y,u,v,4);
        Stroke(x,y,u,v,2,false);
        Box(u-1,v-2,2,1);Dot(u-2,v-2,false);Dot(u+1,v-2,false);
    }
    static readonly string[] face={
        "       #######       ",
        "    ###.......###    ",
        "   #..###..#.....#   ",
        "  #..###..##.#....#  ",
        " #...##.#......#...# ",
        " #.....###....##...# ",
        "#....#####.##.###...#",
        "#...##...####...##..#",
        "#..##..#..##..#..#..#",
        "#..###...####...##..#",
        " #..#############..# ",
        "  #.####.#.#.####.#  ",
        "  #..#####.#####..#  ",
        "   #..#########..#   ",
        "   ###..#####..###   "
    };
    void Dancer(int center,int dir,bool lead){
        int pose=lead?f:(f+1)%8;
        int lean=new[]{1,0,-1,-2,-1,0,1,2}[pose]*dir;
        int head=center+lean*2;
        int hip=center-lean-Round(lean*.5);
        int y=lead?new[]{8,8,8,9,9,9,9,9}[pose]:9;
        int skirt=24;
        for(int side=-1;side<=1;side+=2){
            int kick=lean*side;
            int ankle=hip+side*3+(kick>0?side:0);
            int end=30-(kick>0?1:0);
            Stroke(hip+side*3,skirt+1,ankle,end,3);
            Dot(ankle+side*2,end+1);
            int wrist=lead?head+side*(lean*side>0?12:14):head+side*13;
            int height=lead?y+10+lean*side*2:y+4+lean*side;
            Stroke(center+side*3,y+14,wrist,height,5);
            Stroke(center+side*3,y+14,wrist,height,3,false);
            Stamp(wrist-2,height-2,".###.","#####","#####","#####",".###.");
        }
        Stroke(center,y+12,hip,skirt,8);
        Stroke(center,y+12,hip,skirt,6,false);
        Stamp(hip-6,skirt,"  .........  "," .#########. ",".###.###.###.","###.#####.###"," ...#...#... ");
        Stamp(center-3,y+13,"##...##"," #####","..###..");
        int left=lead?new[]{-1,-2,3,4,2,-1,0,0}[f]:-2+lean*dir;
        int right=lead?new[]{3,2,6,7,4,3,3,3}[f]:3+lean*dir;
        Ear(head-4*dir,y+1,left*dir,y-2-(lead&&f==3?2:0));
        Ear(head+4*dir,y+1,right*dir,y-2-(lead?new[]{1,0,3,5,2,1,1,1}[f]:1));
        for(int r=0;r<face.Length;r++)for(int i=-10;i<=10;i++){
            char c=face[r][i+10];
            if(!lead && r>=7&&r<=9&& Math.Abs(i)>=2 && Math.Abs(i)<=5){
                c=r==8&& Math.Abs(i)>=3 && Math.Abs(i)<=4 || r==9&&(Math.Abs(i)==2||Math.Abs(i)==5)?'.':'#';
            }
            if(c!=' ')Dot(head+i,y+r+Round((lead?lean:lean*.65)*i/16.0),c=='#');
        }
    }
    void Spark(int x,int y,int r){
        Box(x-r,y,2*r+1,1);Box(x,y-r,1,2*r+1);
        if(r>=3){Box(x-1,y-1,3,3);Dot(x,y,false);}
    }
    void Decorations(){
        for(int side=-1;side<=1;side+=2){
            int origin=side<0?0:255;
            int d=-side;
            double a=f*Math.PI/4;
            for(int k=0;k<7;k++){
                int h=1+Round((1+Math.Cos(k*.92-a*2))*3.5);
                for(int j=0;j<h;j++)Box(origin+d*(k*4+3)-1,24-2*j,3,1);
            }
            int nx=origin+d*89,ny=9+Round(Math.Sin(a)*3);
            Stamp(nx-6,ny,"          ###","     ########","   ##########","   ##      ##","   ##      ##","   ##      ##","   ##      ##","   ##    ####"," ####   #####","#####   #### ","####         ");
            Spark(origin+d*74,6,1+Math.Abs((f+2)%4-2));
            Spark(origin+d*99,24,1+Math.Abs(f%4-2));
            Spark(origin+d*79,22,1);Dot(origin+d*107,5);
            Spark(origin+d*33,14,1+Math.Abs(f%4-2)/2);
            for(int i=0;i<3;i++)Dot(origin+d*(30+3*i),26);
            for(int k=0;k<2;k++){
                int w=origin+d*(10+17*k),h=4+Round(Math.Cos(a+Math.PI*k));
                Stamp(w-3,h," ## ## ","#######","#######"," ##### ","  ###  ","   #   ");
            }
        }
    }
    static void Main(string[] args){
        using(var sheet=new Bitmap(256,256)){
            for(int f=0;f<8;f++){
                var frame=new BunnyDance{f=f};
                frame.Decorations();
                frame.Dancer(128,1,true);frame.Dancer(54,1,false);frame.Dancer(201,-1,false);
                using(var preview=new Bitmap(1280,160))
                using(var g=Graphics.FromImage(preview))
                using(var light=new SolidBrush(Color.FromArgb(250,190,213))){
                    g.Clear(Color.FromArgb(9,13,25));
                    for(int j=0;j<32;j++)for(int i=0;i<256;i++){
                        bool on=frame.dots[i,j];
                        sheet.SetPixel(i,j+32*f,on?Color.White:Color.Black);
                        if(on)g.FillRectangle(light,5*i,5*j,4,4);
                    }
                    preview.Save(Path.Combine(args[0],"dance"+f+".png"),ImageFormat.Png);
                }
            }
            sheet.Save(Path.Combine(args[0],"兔耳摇摆.png"),ImageFormat.Png);
        }
    }
}
