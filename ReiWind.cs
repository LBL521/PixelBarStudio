// Draw the user's windblown portrait as independent cel layers.
// Run the generator with a staging directory. Never write to hardware.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Collections.Generic;
class ReiWind {
    readonly Graphics g;
    readonly double t;
    readonly bool mono;
    readonly int scale;
    readonly Brush[] ink;
    const int Night=0,Dark=1,Deep=2,Denim=3,Blue=4,Sky=5,Ice=6,Light=7,Shade=8,Blush=9,Skin=10,Red=11,Pink=12;
    static readonly int[] rgb={0x040d26,0x06122e,0x0d2453,0x19458b,0x3172c4,0x7ebcff,0xbde7ff,0xf2fcff,0x4b6191,0xa7a4c8,0xfff0e9,0xd9385c,0xff9499};
    ReiWind(Graphics canvas,double phase,int zoom){
        g=canvas;t=phase;scale=zoom;mono=zoom==1;
        ink=rgb.Select((v,n)=>(Brush)new SolidBrush(mono?("5679A".Contains(n.ToString("X"))?Color.White:Color.Black):Color.FromArgb(unchecked((int)0xff000000)|v))).ToArray();
        g.SmoothingMode=SmoothingMode.None;g.PixelOffsetMode=PixelOffsetMode.Half;
    }
    void Shape(int c,params float[] pts){
        using(var p=new GraphicsPath()){
            for(int i=2;i<pts.Length;i+=6)
                p.AddBezier(pts[i-2],pts[i-1],pts[i],pts[i+1],pts[i+2],pts[i+3],pts[i+4],pts[i+5]);
            p.CloseFigure();g.FillPath(ink[c],p);
        }
    }
    void Stroke(int c,float thick,params float[] pts){
        using(var p=new Pen(ink[c],thick)){
            for(int i=2;i<pts.Length;i+=6)
                g.DrawBezier(p,pts[i-2],pts[i-1],pts[i],pts[i+1],pts[i+2],pts[i+3],pts[i+4],pts[i+5]);
        }
    }
    void Oval(int c,float x,float y,float w,float h){g.FillEllipse(ink[c],x,y,w,h);}
    float Wind(double offset,int size){return (float)(Math.Sin(t+offset)*size);}
    void HairBack(){
        float a=Wind(0,26),b=Wind(-1.1,21),d=Wind(-1.6,12);
        Shape(Deep,1117,28, 964,98,970,155,928+a,202+b, 880+a,277+b,1026,280,929+a,369+b,
            982,350,983,319,1018,330, 1032,412,1110,405,1142,466,
            1197,420,1409,545,1500,411, 1586,324,1547,137,1450,89, 1333,-1,1243,-21,1117,28);
        Shape(Blue,1098,86, 999,151,929+a,161,916+a,230+b, 909+a,276+b,953+a,280+b,986,276, 916+a,258+b,969+a,191+b,1098,86);
        Shape(Light,1110,65, 1012,147,884+a,172+b,929+a,259+b, 922+a,210+b,965+a,201+b,1000,180, 951+a,231+b,954+a,279+b,1012+a,286+b,
            921+a,208+b,1083,157,1110,65);
        Shape(Ice,1103,116, 1015,186,1031,270,929+a,290+b, 902+a,300+b,895+a,322+b,891+a,345+b,
            898+a,310+b,979+a,308+b,1018,256, 973+a,327+b,1011+a,343+b,1041+a,345+b, 989+a,293+b,1071,203,1103,116);
        Shape(Denim,1098,138, 1044,226,1085,242,971+a,302+b, 946+a,325+b,939+a,379+b,986+a,395+b, 918+a,305+b,1107,316,1098,138);
        Shape(Sky,1032,251, 1003,296,892+a,320+b,921+a,407+b, 925+a,331+b,1008,315,1032,251);
        Stroke(Ice,mono?10:5,1024,261,980,309,912+a,336+b,986+a,403+b);
        Shape(Light,1153,242, 1121,280,1011+b,312+d,1082+b,357+d, 1025+b,300+d,1149,302,1153,242);
        Shape(Sky,1140,310, 1097,339,1058+b,356+d,1001+b,340+d, 1041+b,384+d,1122,353,1140,310);
        Shape(Ice,1137,329, 1070,401,1016+b,398+d,990+b,381+d, 1021+b,380+d,1048,378,1070,358, 1037+b,403+d,1065+b,416+d,1054+b,447+d, 1087+b,410+d,1085,368,1137,329);
        Stroke(Sky,mono?13:7,1144,356,1094+b,398+d,1089+b,425+d,1128+b,454+d);
        Shape(Blue,1340,331, 1448,349,1556,285,1490+b,174, 1564+b,243,1534+b,335+d,1482+b,367+d,
            1504+b,349+d,1520+b,347+d,1534+b,311+d, 1528+b,410+d,1345,448,1305,389);
        Shape(Ice,1521,161, 1545,236,1578+b,343,1487+b,415+d, 1511+b,372+d,1565+b,301,1521,161);
        Stroke(Sky,mono?10:5,1545,258,1551,311,1593+b,320,1574+b,383+d);
        Shape(Sky,1386,407, 1445,390,1461+b,384+d,1483+b,350+d, 1467+b,397+d,1452+b,397+d,1386,407);
    }
    void Face(){
        Shape(Deep,1160,340, 1183,408,1218,438,1184,543, 1238,564,1341,507,1344,505, 1330,454,1352,360,1390,333);
        Stroke(Blush,15,1174,407,1203,434,1192,470,1199,489);
        Shape(Shade,1134,162, 1125,209,1144,247,1108,268, 1117,292,1098,320,1115,349, 1126,372,1117,423,1143,428,
          1224,440,1328,381,1366,317, 1444,114,1255,67,1134,162);
        Shape(Denim,1141,160, 1109,225,1165,253,1183,263, 1221,211,1302,267,1374,227, 1371,129,1217,83,1141,160);
        Shape(Blush,1110,269, 1147,251,1168,265,1190,248, 1242,197,1300,204,1325,225,
          1269,270,1213,289,1185,302, 1166,298,1129,281,1110,269);
        Shape(Skin,1111,268, 1145,264,1155,233,1177,263, 1190,239,1204,251,1226,232, 1254,198,1293,227,1311,223,
          1266,229,1250,267,1183,296, 1159,290,1136,277,1111,268);
        Stroke(Skin,mono?13:7,1113,263,1125,294,1094,328,1117,353, 1126,391,1108,439,1170,427);
        Stroke(Blush,mono?10:4,1168,427,1190,427,1228,417,1258,402);
        Shape(Dark,1126,334,1139,323,1144,332,1155,334,1144,334,1138,330,1126,334);
        Stroke(Skin,mono?11:5,1126,336,1138,333,1141,333,1146,336);
        Shape(Deep,1233,362,1277,319,1294,350,1358,294,1307,365,1275,348,1233,362);
    }
    void Eyes(){
        double blink=Math.Abs(t-5*Math.PI/4);
        float shut=(float)Math.Max(0,1-blink/0.59);
        Stroke(Dark,6,1183,201,1204,183,1242,175,1276,190);
        Stroke(Dark,6,1118,230,1127,228,1148,218,1158,223);
        if(shut<.92){
            Shape(Light,1202,243, 1215,215,1247,205,1267,221, 1255,237,1230,254,1202,243);
            Oval(Dark,1214,214,29,31);Oval(Red,1216,220,23,23);Oval(Pink,1220,233,15,10);Oval(Deep,1222,220,10,16);
            Oval(Light,1220,222,6,5);
            Shape(Ice,1119,261,1128,239,1144,233,1158,246,1146,259,1134,265,1119,261);
            Oval(Dark,1125,240,20,22);Oval(Red,1127,247,14,13);Oval(Pink,1128,254,8,6);
            if(shut>0){
                Shape(Shade,1190,208, 1210,183,1281,169,1279,220, 1250,217+27*shut,1238,198+52*shut,1190,246);
                Shape(Shade,1115,229, 1130,222,1159,219,1159,246+10*shut, 1142,234+27*shut,1127,242+16*shut,1115,262);
            }
        }
        Stroke(Dark,mono?13:9,1200,243,1218,210+48*shut,1256,214+31*shut,1276,219+5*shut);
        Stroke(Dark,mono?12:7,1117,258,1129,232+33*shut,1146,239+20*shut,1157,245+10*shut);
        if(shut<.92)Stroke(Dark,5,1246,219,1263,217,1266,216,1280,210);
    }
    void HairFront(){
        float a=Wind(.1,15),b=Wind(1.5,14),c=Wind(-.8,11);
        Shape(Denim,1049,139, 1140,12,1199,21,1262,20, 1295,-23,1533,69,1538,221,
            1494,254,1405,276,1382,315, 1361,244,1403,227,1358,183, 1332,223,1305,240,1267+a,250+c,
            1308,211,1291,199,1293,154, 1273,169,1261,185,1218+a,191+c,1239,174,1236,153,1231,141,
            1201,190,1172,173,1210+a,217+c, 1187,212,1174,195,1176,172,1154,195,1170,214,1171+a,226+c,
            1144,204,1146,191,1145,186, 1129,217,1155,223,1151+a,238+c, 1133,222,1124,215,1118,197,
            1099,211,1067,270,1107+a,277+c, 1053,276,1044,234,1049,139);
        Shape(Ice,983+a,229+c, 1028,87,1174,-4,1253,22, 1269,13,1279,-7,1323,26, 1390,47,1504,66,1533,217,
            1510,177,1506,147,1471,119, 1499,175,1482,211,1453,229, 1494,147,1418,129,1429,78,
            1401,119,1430,110,1428,154, 1397,129,1398,101,1366,79, 1390,140,1356,160,1369,199,
            1336,144,1344,92,1282,43, 1329,102,1292,132,1264,177, 1273,155,1267,109,1263,91,
            1256,115,1204,151,1192+a,190+c, 1178,148,1210,122,1211,105, 1198,129,1163,157,1156+a,197+c,
            1144,183,1148,157,1153,142, 1127,157,1102,212,1106+a,232+c,
            1090,219,1092,190,1097,166, 1050,241,1028,241,1072+a,296+c,
            1021+a,266+c,1037,209,1065,169, 1032,200,1007,198,983+a,229+c);
        Shape(Light,1019,162,1112,53,1209,24,1225,38,1141,49,1117,123,1101,152,
            1099,116,1119,95,1126,83,1094,124,1061,150,1019,162);
        Shape(Denim,1021,148, 1128,65,1140,17,1260,32,1165,12,1121,45,1021,148);
        Shape(Blue,1103+a,194+c,1103,129,1197,42,1242,42,1160,66,1120,154,1103+a,194+c);
        Shape(Denim,1130+a,204+c, 1138,138,1191,74,1238,52,1173,75,1146,146,1130+a,204+c);
        Shape(Deep,1168+a,180+c,1166,130,1232,63,1266,47,1211,93,1194,115,1168+a,180+c);
        Shape(Light,1162,140,1179,87,1235,35,1270,49,1222,51,1195,105,1162,140);
        Shape(Blue,1207+a,180+c,1228,119,1256,139,1266,62,1250,126,1221,93,1207+a,180+c);
        Shape(Deep,1240,201,1263,169,1318,131,1271,54,1325,125,1285,163,1240,201);
        Shape(Deep,1317,205,1341,150,1324,67,1278,33,1348,77,1365,164,1317,205);
        Shape(Light,1318,32,1368,73,1384,135,1373,166,1370,116,1345,77,1318,32);
        Shape(Blue,1424,76,1455,105,1474,154,1398+b,218+c,1475,181,1464,107,1424,76);
        Shape(Light,1446,116,1461,144,1447,191,1391+b,218+c,1435+b,216+c,1467,177,1446,116);
        Shape(Deep,1465,195,1417,264,1290,259,1235+a,289+c,1273+a,295+c,1294,281,1304,285,
            1235+a,320+c,1223+a,336+c,1182+a,309+c, 1215+a,359+c,1327,325,1380,295,
            1315,341,1306,373,1319+b,407+c,1330,354,1372,352,1404,305,1439,287,1464,235,1465,195);
        Shape(Ice,1358,225,1319,252,1267+a,256+c,1241+a,245+c,1287+a,275+c,1316,253,1358,225);
        Shape(Blue,1411,231,1347,304,1270,308,1211+a,325+c,1309,325,1375,296,1411,231);
        Shape(Sky,1325,281,1280,302,1218+a,292+c,1198+a,264+c,1230+a,316+c,1284,307,1325,281);
        Stroke(Ice,mono?12:6,1329,299,1282,309,1236+a,358+c,1193+a,321+c);
        Shape(Sky,1404,322,1371,353,1409,391,1339+b,414+c,1420,406,1383,356,1404,322);
        Stroke(Blue,6,1454,273,1450,319,1449+b,370+c,1403+b,382+c);
    }
    void Box(int c,int x,int y,int w=1,int h=1){g.FillRectangle(ink[c],x*scale,y*scale,w*scale,h*scale);}
    static readonly string[] font={
        "01110100011000111111100011000110001",
        "11111100001000011110100001000011111",
        "11111001000010000100001000010011111",
        "10001110111010110101100011000110001",
        "10001110011010110011100011000110001",
        "11110100011000111110101001001010001",
        "10001100010101000100001000010000100",
        "01110100011000110001100011000101110"
    };
    void Type(int x,int y,string str,int size,int gap,int color){
        foreach(char ch in str){
            int n="AEIMNRY0".IndexOf(ch);
            for(int i=0;i<35;i++)if(font[n][i]=='1')Box(color,x+size*(i%5),y+size*(i/5),size,size);
            x+=size*5+gap;
        }
    }
    // The single-bit panel needs dedicated eye pixels so the iris survives the bright stripe.
    void PanelDetail(){
        bool closed=Math.Abs(t-5*Math.PI/4)<.3;
        string[] face=closed?new[]{
            "..........#####....",
            "........##.....##..",
            ".........########..",
            "....#...########...",
            "..####..##.......#.",
            ".#####.###...####..",
            "...############....",
            ".###########.......",
            ".....######........",
            ".......##.........."
        }:new[]{
            "..........#####....",
            "........##.....##..",
            ".........#.........",
            "....#...#..#..####.",
            "..#....####...###..",
            "..#..#.####..###...",
            ".##.###########....",
            ".###########.......",
            ".....######........",
            ".......##.........."
        };
        for(int i=0;i<face.Length;i++)for(int j=0;j<face[i].Length;j++)
            Box(face[i][j]=='#'?Light:Night,142+j,12+i);
        Box(Night,141,17,2,1);Box(Light,143,18);Box(Light,142,19);Box(Light,143,20);Box(Light,143,21);
        Box(Night,142,22,3,6);Box(Light,142,22,1,3);Box(Light,143,25,1,3);
        Box(Light,144,24,2);Box(Light,146,24);
        Box(Light,143,28,1,2);Box(Light,144,30);
        Box(Night,153,23,10,1);
        Box(Ice,152,23,5);Box(Ice,157,22,3);Box(Ice,160,21,2);
        Box(Ice,161,16,3);Box(Ice,164,15,2);
        Box(Ice,165,14,2);Box(Ice,167,13,2);
        for(int i=0;i<4;i++)Box(Sky,163+i,25-i,2);
        Box(Ice,167,21,1,2);Box(Ice,168,20);Box(Ice,168,18);Box(Ice,169,17);
        Box(Sky,169,27,2);Box(Sky,171,26,1,2);Box(Sky,172,23,1,3);Box(Sky,173,21,1,2);
        Box(Sky,165,19,2);Box(Sky,162,20,3);
        Box(Sky,153,24,1,1);
    }
    void Scene(){
        g.Clear(mono?Color.Black:Color.FromArgb(4,13,38));
        if(!mono)for(int i=0;i<256*scale;i++){
            double u=(i/(double)scale-151)/42;
            double f=Math.Exp(-u*u);
            using(var br=new SolidBrush(Color.FromArgb(3+(int)(14*f),12+(int)(39*f),38+(int)(73*f))))
                g.FillRectangle(br,i,0,1,32*scale);
        }
        int[] stars={5,4,12,22,64,6,83,7,108,8,118,21,98,27,188,5,201,21,249,8,243,25};
        for(int i=0;i<stars.Length;i+=2){
            int x=stars[i],y=stars[i+1],s=(int)(1.35+1.28*Math.Sin(t+i*1.71));
            Box(s>0?Ice:Blue,x-s,y,1+2*s,1);Box(s>0?Ice:Blue,x,y-s,1,1+2*s);
        }
        for(int i=0;i<27;i++){
            int x=(int)(i*37+256-t*16/Math.PI)%32+32*(i%8);
            int y=(i*17+6)%30+1;
            if(x>113 && x<208 && (x<117 || x>182))Box(i%4==0?Sky:Blue,x,y,(i%4)+1,1);
        }
        Type(21,9,"REI",2,3,Light);Type(64,16,"AYANAMI",1,2,Ice);
        Box(Blue,21,26,43,1);
        for(int i=0;i<6;i++)Box(i==((int)(3*t/Math.PI)%6)?Light:Blue,22+i*6,5,3,1);
        Type(213,9,"00",2,2,Sky);
        for(int j=0;j<2;j++)for(int k=0;k<6;k++)Box(Ice,215+j*12+k,18-k);
        for(int i=0;i<5;i++)Box(i==2?Light:Blue,213+i*5,26,2,1);
        g.TranslateTransform(150*scale,16*scale);
        g.ScaleTransform(scale/12.5f,scale/12.5f);g.TranslateTransform(-1200,-230);
        HairBack();Face();Eyes();HairFront();g.ResetTransform();if(mono)PanelDetail();
        foreach(var brush in ink)brush.Dispose();
    }
    static void Main(string[] args){
        string folder=args[0];
        using(var sheet=new Bitmap(256,256))
        using(var atlas=Graphics.FromImage(sheet)){
            foreach(int zoom in new[]{1,3}){
                int frames=8*zoom;
                for(int f=0;f<frames;f++)
                using(var im=new Bitmap(256*zoom,32*zoom))
                using(var g=Graphics.FromImage(im)){
                    new ReiWind(g,2*Math.PI*f/frames,zoom).Scene();
                    if(zoom==3)im.Save(Path.Combine(folder,"color"+f+".png"),ImageFormat.Png);
                    else{
                        atlas.DrawImageUnscaled(im,0,32*f);
                        using(var led=new Bitmap(1280,160))
                        using(var v=Graphics.FromImage(led))
                        using(var lamp=new SolidBrush(Color.FromArgb(172,223,255))){
                            v.Clear(Color.FromArgb(6,15,26));
                            for(int i=0;i<8192;i++)if(im.GetPixel(i%256,i/256).R>0)v.FillRectangle(lamp,5*(i%256),5*(i/256),4,4);
                            led.Save(Path.Combine(folder,"panel"+f+".png"),ImageFormat.Png);
                        }
                    }
                }
            }
            sheet.Save(Path.Combine(folder,"strip.png"),ImageFormat.Png);
        }
    }
}
