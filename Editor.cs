using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

sealed partial class Studio {
    List<byte[]> frames=Enumerable.Range(0,4).Select(Art.Start).ToList();
    readonly List<Tuple<int,List<byte[]>>> history=new List<Tuple<int,List<byte[]>>>();
    int selected;
    bool playing,dirty;
    DateTime nextFrame;
    byte[] Current{get{return frames[selected];}}
    void Draw(){
        var c=Color.FromRgb(240,180,200);
        try{c=Hex(Box(tabs.SelectedIndex==3?"rgb":"tint").Text);}catch(FormatException){}
        var pixels=Current;
        string desc="画布预览    /    左键绘制，右键擦除";
        switch(tabs.SelectedIndex){
            case 1:
                pixels=Art.Label(mode==1?meter:Bar.Fit(Box("message").Text),mode==1?1:Index("align"));
                desc=mode==1?"电脑状态    /    正在同步":"文字排版示意    /    实际字形以音箱为准";break;
            case 2:
                linePreview=CurrentLine();pixels=Art.Label(lyrics==null?"L R C":Bar.Fit(linePreview));
                desc="歌词预览    /    本地时间轴";break;
            case 3:
                pixels=new byte[8192];
                for(int x=0;x<256;x++)for(int y=0;y<32;y++)
                    if(x%5<4 && y>=17+6*Math.Sin(x*.25)+7*Math.Cos(x*.106))pixels[y*256+x]=1;
                desc="灯色与频谱示意    /    非实时波形";break;
            case 5:
                if(showLine>=0){
                    pixels=Art.Label(NightShow.Lines[showLine]);c=NightShow.Lights[showLine/2];
                    desc="音箱演示    /    文字与灯光";
                }else{
                    pixels=catFrames[catIndex];c=Color.FromRgb(255,206,148);
                    desc="星夜小猫    /    本地预览     "+(catIndex+1)+" / 8";
                }
                break;
            case 4:
                pixels=Art.Label("VOL   "+Get<System.Windows.Controls.TextBlock>("volume").Text);
                desc="音箱端音量    /    刷新设备可重新读取";break;
        }
        image.Source=Art.Preview(pixels,c);
        image.Cursor=tabs.SelectedIndex==0?Cursors.Cross:Cursors.Arrow;
        Say("caption",desc);Say("counter",(selected+1)+" / "+frames.Count);
        Btn("remove").IsEnabled=frames.Count>1;
        Btn("duplicate").IsEnabled=frames.Count<8;
        Btn("undo").IsEnabled=history.Count>0;
        Btn("play").IsEnabled=frames.Count>1;
    }
    void Pause(){playing=false;Btn("play").Content="预览动画";}
    void Next(int step){selected=(selected+frames.Count+step)%frames.Count;Draw();}
    void Remember(){
        Pause();history.Add(Tuple.Create(selected,frames.Select(f=>f.ToArray()).ToList()));
        if(history.Count>40)history.RemoveAt(0);
        dirty=true;
    }
    void Undo(){
        if(history.Count==0)return;
        Pause();var prev=history.Last();history.RemoveAt(history.Count-1);
        selected=prev.Item1;frames=prev.Item2;dirty=true;Draw();
    }
    int oldX,oldY;
    byte pen;
    void Stroke(MouseEventArgs e,bool start){
        var p=e.GetPosition(image);
        int x=Math.Max(0,Math.Min(255,(int)(p.X/4))),y=Math.Max(0,Math.Min(31,(int)(p.Y/4)));
        if(start){oldX=x;oldY=y;}
        int steps=Math.Max(1,Math.Max(Math.Abs(oldX-x),Math.Abs(oldY-y)));
        for(int i=0;i<=steps;i++)Current[256*(oldY+(y-oldY)*i/steps)+oldX+(x-oldX)*i/steps]=pen;
        oldX=x;oldY=y;Draw();
    }
    void BindArt(){
        image.MouseDown+=(o,e)=>{
            if(tabs.SelectedIndex!=0 || (e.ChangedButton!=MouseButton.Left && e.ChangedButton!=MouseButton.Right))return;
            Remember();pen=(byte)(e.ChangedButton==MouseButton.Left?1:0);image.CaptureMouse();Stroke(e,true);
        };
        image.MouseMove+=(o,e)=>{if(image.IsMouseCaptured)Stroke(e,false);};
        image.MouseUp+=delegate{image.ReleaseMouseCapture();};
        On("blank",()=>{Remember();frames=new List<byte[]>{new byte[8192]};selected=0;Draw();});
        On("clear",()=>{Remember();frames[selected]=new byte[8192];Draw();});
        On("invert",()=>{Remember();for(int i=0;i<8192;i++)Current[i]^=1;Draw();});
        On("undo",Undo);
        On("previous",()=>{Pause();Next(-1);});On("next",()=>{Pause();Next(1);});
        On("duplicate",()=>{Remember();frames.Insert(selected+1,Current.ToArray());Next(1);});
        On("remove",()=>{Remember();frames.RemoveAt(selected);selected=Math.Min(frames.Count-1,selected);Draw();});
        On("play",()=>{
            if(playing){Pause();return;}
            playing=true;Btn("play").Content="暂停预览";nextFrame=DateTime.UtcNow;
        });
        On("stamp",()=>{
            var s=Box("message").Text;
            if(string.IsNullOrWhiteSpace(s) || Bar.Fit(s)!=s)throw new IOException("请先检查文字长度和字符。");
            Remember();frames[selected]=Art.Label(s,Index("align"));tabs.SelectedIndex=0;Draw();
            Info("文字已替换当前帧，可继续手绘或撤销。");
        });
        On("open",()=>{
            var dlg=new OpenFileDialog{Filter="图像或帧图|*.png;*.gif;*.jpg;*.jpeg;*.bmp"};
            if(dlg.ShowDialog(w)!=true)return;
            var loaded=Art.Load(dlg.FileName);Remember();selected=0;frames=loaded;Draw();
            Info("已载入 "+frames.Count+" 帧。亮部点亮，暗部熄灭，可点击「反相」。");
        });
        On("export",()=>{
            var dlg=new SaveFileDialog{Filter="PNG 帧图|*.png",FileName="PixelBar.png"};
            if(dlg.ShowDialog(w)!=true)return;
            Art.Save(dlg.FileName,frames);dirty=false;Info("已导出全部帧。重新导入后可继续编辑。");
        });
        On("selectSlot",()=>{
            int i=Index("slot");Display(d=>{d.Pattern(i+1,i==0?3:Bar.Slots[i-1]);return "已确认选择已有图案。";});
        });
        On("upload",()=>{
            if(busy)return;
            Pause();
            int i=Index("slot"),ms=speeds[Index("speed")];
            if(!Yes("将把 "+frames.Count+" 帧写入「"+Combo("slot").Text+"」，覆盖这个位置原有的图案。\n\n原图无法备份或撤销。上传期间请勿拔线，且请先退出其他控制软件。确认覆盖吗？"))return;
            var copy=frames.Select(f=>f.ToArray()).ToArray();
            Display(d=>{d.Upload(copy,i+1,ms);return "音箱已确认传输完成和预设位置，请目视检查图案。";},"正在写入图案，请勿拔线或关闭窗口…");
        });
    }
}
