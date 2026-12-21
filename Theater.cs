using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using Microsoft.Win32;

sealed partial class Studio {
    readonly List<byte[]> catFrames=StarCat.Frames();
    int catIndex,showLine=-1;
    bool catPlaying=true;
    DateTime catNext;
    CancellationTokenSource nightCancel;
    void CatTick(DateTime now){
        if(tabs.SelectedIndex!=5 || !catPlaying || nightCancel!=null || now<catNext)return;
        catNext=now.AddMilliseconds(speeds[Index("catSpeed")]);
        catIndex=(catIndex+1)%8;Draw();
    }
    void SetCatPlay(bool play){
        catPlaying=play;Btn("catPlay").Content=play?"暂停动画":"播放动画";
    }
    void BindCat(){
        Fill("catSpeed",2,speeds.Select(x=>x+" ms").ToArray());
        On("catPlay",()=>SetCatPlay(!catPlaying));
        On("catNext",()=>{SetCatPlay(false);catIndex=(catIndex+1)%8;Draw();});
        On("catEdit",()=>{
            Remember();frames=StarCat.Frames();selected=catIndex;
            Combo("speed").SelectedIndex=Index("catSpeed");tabs.SelectedIndex=0;Draw();
            Info("已将 8 帧复制到本地画布。可撤销，未上传。");
        });
        On("catSave",()=>{
            var dialog=new SaveFileDialog{Filter="PNG 帧图|*.png",FileName="星夜小猫.png"};
            if(dialog.ShowDialog(w)==true){Art.Save(dialog.FileName,catFrames);Info("帧图已保存，可导入画布继续编辑。");}
        });
        On("nightShow",async ()=>await PlayNight());
    }
    async Task PlayNight(){
        if(busy)return;
        Stop();busy=true;
        nightCancel=new CancellationTokenSource();
        Btn("refresh").IsEnabled=Btn("revert").IsEnabled=tabs.IsEnabled=false;
        Btn("stop").IsEnabled=true;Btn("stop").Content="停止演示";
        Info("正在读取演示前的文字与灯效…");
        try{
            var token=nightCancel.Token;
            var progress=new Progress<int>(i=>{
                if(nightCancel==null)return;
                showLine=i;Draw();Info("音箱已回读文字   "+(i+1)+" / 6     ·     "+NightShow.Lines[i]);
            });
            bool lights=await Task.Run(()=>NightShow.Play(token,((IProgress<int>)progress).Report));
            Info((lights?"文字和灯光演示":"文字演示")+"已结束，原显示已恢复。");
        }catch(Exception ex){Info(ex.Message+" 请检查音箱状态。");}
        finally{
            nightCancel.Dispose();nightCancel=null;showLine=-1;busy=false;
            Btn("refresh").IsEnabled=tabs.IsEnabled=true;Btn("revert").IsEnabled=saved!=null;
            Btn("stop").IsEnabled=false;Btn("stop").Content="停止同步";Draw();
        }
    }
}
