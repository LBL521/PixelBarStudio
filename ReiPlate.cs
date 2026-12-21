using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

// Static 256 x 32 device plate. Quantize the portrait at panel resolution,
// with a tuned 1-bit glyph for fine facial details below the sampling grid.
static class ReiPlate {
    static readonly string[] glyphs={
        "01110100011000111111100011000110001", // A
        "11111100001000011110100001000011111", // E
        "11111001000010000100001000010011111", // I
        "10001110111010110101100011000110001", // M
        "10001110011010110101100111000110001", // N
        "11110100011000111110101001001010001", // R
        "10001100011000110001100010101000100", // V
        "10001100010101000100001000010000100", // Y
        "01110100011001110101110011000101110"  // 0
    };
    static byte[] a=new byte[8192];
    static void P(int x,int y){if(x>=0&&x<256&&y>=0&&y<32)a[y*256+x]=1;}
    static void Rect(int x,int y,int w,int h){
        for(int i=0;i<w;i++)for(int j=0;j<h;j++)P(x+i,y+j);
    }
    static void Write(int x,int y,string s,int dx,int dy,int gap){
        foreach(char c in s){
            int n="AEIMNRVY0".IndexOf(c);
            if(n>=0)for(int k=0;k<35;k++)if(glyphs[n][k]=='1')Rect(x+(k%5)*dx,y+k/5*dy,dx,dy);
            x+=5*dx+gap;
        }
    }
    static void Star(int x,int y,int d){Rect(x-d,y,d*2+1,1);Rect(x,y-d,1,d*2+1);}
    static void Portrait(){
        using(var original=Image.FromFile("绫波丽-原画.png"))
        using(var thumb=new Bitmap(32,32)){
            using(var g=Graphics.FromImage(thumb)){
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.DrawImage(original,0,0,32,32);
            }
            for(int y=0;y<32;y++)for(int x=0;x<32;x++)
                if(thumb.GetPixel(x,y).R>145)P(108+x,y);
        }
        // Dedicated rows preserve thin clips, fringe, eye glints and chin on the LED matrix.
        string[] rows={
            "      ##   ############   #     ",
            "     ##  ##  ########  ##  #    ",
            "     #  ##  ##########  ##  #   ",
            "    #  ##  ## #########  ## #   ",
            "    ##   #### ##########   ##   ",
            "   ####### ## ##### ##########  ",
            "   ####### #  ######  ########  ",
            "  ### #### ## # ####  #### ###  ",
            "  # # ####  # # ####   ### ###  ",
            " ## ###  ##  #  ## # #  #### ## ",
            " # #### ###  ## ##   #### ### # ",
            " # #### ######### ######## ## # ",
            " # #### #     ### ###     ###   ",
            "   ## # ## #  ### #### #  # #   ",
            "  ###  ###    ########    #  #  ",
            "   # # ####  ##########  ##  #  ",
            "     ###################### #   ",
            "     ### ######### ######## #   ",
            "     # ##  ###############  #   ",
            "     # ### ############## ##    ",
            "       ###### ###  #####  #     ",
            "       #  #  ##########  ##     ",
            "          #   ########  #       ",
            "            ##  #####  #        ",
            "            ###    # #          ",
            "           #  ####### #         ",
            "          ###   #  ####         ",
            "       ####  ## # ##  ###       "};
        for(int y=0;y<rows.Length;y++)for(int x=0;x<32;x++)
            a[(y+4)*256+x+108]=(byte)(x<rows[y].Length&&rows[y][x]=='#'?1:0);
    }
    static void Main(){
        Portrait();
        // Crescent above a sliver of water.
        for(int x=-8;x<=8;x++)for(int y=-8;y<=8;y++)
            if(x*x+y*y<=64 && (x-4)*(x-4)+(y+3)*(y+3)>55)P(20+x,11+y);
        Rect(4,22,29,1);Rect(10,24,7,1);Rect(20,24,8,1);Rect(15,26,9,1);Rect(18,28,4,1);
        Star(37,7,2);Star(8,5,1);Star(33,17,1);P(40,22);
        Write(49,13,"EVA",1,1,2);Rect(72,16,5,1);Write(81,13,"00",1,1,2);
        for(int k=0;k<9;k++)Rect(49+k*5,7,k%2==0?2:1,1);
        Rect(49,25,45,1);
        Star(102,12,1);Star(147,22,1);P(149,6);P(99,25);
        Write(157,6,"REI",2,2,3);
        Write(199,13,"AYANAMI",1,1,2);
        Rect(157,24,65,1);
        for(int q=0;q<6;q++)for(int i=0;i<4;i++)Rect(226+4*q-i,23+i,2,1);
        Art.Save("绫波丽-静态.png",new List<byte[]>{a});
        using(var b=new Bitmap(1280,160))
        using(var g=Graphics.FromImage(b))
        using(var led=new SolidBrush(Color.FromArgb(167,222,255))){
            g.Clear(Color.FromArgb(7,15,25));
            for(int i=0;i<a.Length;i++)if(a[i]!=0)g.FillRectangle(led,(i%256)*5,(i/256)*5,4,4);
            b.Save("绫波丽-点阵预览.png",ImageFormat.Png);
        }
    }
}
