using System;
using System.Windows.Forms;
using System.Drawing;
using System.Diagnostics;
using System.IO;

sealed class PowerCountdown {
    public DateTime? End {get;private set;}
    public bool Armed{get{return End.HasValue;}}
    public void Start(DateTime now,int minutes){
        if(minutes<1||minutes>1440)throw new ArgumentOutOfRangeException();
        End=now.AddMinutes(minutes);
    }
    public void Cancel(){End=null;}
    public int Seconds(DateTime now){return Armed?(int)Math.Max(0,Math.Ceiling((End.Value-now).TotalSeconds)):0;}
    public string Text(DateTime now){
        int n=Seconds(now);
        return String.Format("{0:00}:{1:00}:{2:00}",n/3600,n/60%60,n%60);
    }
    public bool Due(DateTime now){
        if(!Armed||now<End.Value)return false;
        bool fresh=(now-End.Value).TotalSeconds<60;
        Cancel();return fresh;
    }
}
sealed partial class Pocket {
    readonly PowerCountdown countdown=new PowerCountdown();
    readonly Timer powerTimer=new Timer{Interval=500};
    readonly Button timerButton=new Button();
    readonly MenuItem timerMenu=new MenuItem("定时关机…");
    readonly MenuItem cancelTimer=new MenuItem("取消关机倒计时");
    void SetTimerUi(){
        string s=countdown.Armed?"关机 "+countdown.Text(DateTime.UtcNow):"定时关机…";
        if(timerButton.Text!=s)timerButton.Text=timerMenu.Text=s;
        timerButton.ForeColor=countdown.Armed?Color.FromArgb(255,199,115):Color.White;
        cancelTimer.Enabled=countdown.Armed;
    }
    void CancelPower(){
        countdown.Cancel();powerTimer.Stop();SetTimerUi();
        state.Text="关机倒计时已取消。";ShowPixels(modes.Mode);ExtraRow();SceneButtons();Schedule();RefreshPreview();
    }
    void ConfigurePower(){
        if(countdown.Armed){
            CancelPower();
            return;
        }
        using(var dlg=Dialog("定时关机",244)){
            var input=new NumericUpDown{Minimum=1,Maximum=1440,Value=60,BackColor=ink,ForeColor=bright,Font=new Font("Consolas",15)};
            Add(dlg,new Label{Text="多少分钟后关闭电脑？",ForeColor=Color.White},18,17,400,27);
            Add(dlg,input,18,55,120,40);
            int x=151;
            foreach(int minutes in new[]{30,60,90,120}){
                int m=minutes;var q=new Button{Text=m.ToString(),FlatStyle=FlatStyle.Flat,BackColor=panel};
                q.Click+=delegate{input.Value=m;};Add(dlg,q,x,54,63,36);x+=69;
            }
            var msg=new Label{ForeColor=ash};
            Add(dlg,msg,18,104,405,76);
            Action update=delegate{msg.Text="预计 "+DateTime.Now.AddMinutes((int)input.Value).ToString("MM 月 dd 日 HH:mm")+" 关机，请先保存工作。\r\n计时期间请保留托盘程序。音箱同步时会显示倒计时，可在托盘取消。";};
            input.ValueChanged+=delegate{update();};update();
            var close=new Button{Text="返回",FlatStyle=FlatStyle.Flat,DialogResult=DialogResult.Cancel};
            Add(dlg,close,140,187,110,39);dlg.CancelButton=close;
            Accept(dlg,"确认定时关机",187);dlg.AcceptButton=null;dlg.ActiveControl=input;
#if POCKET_TEST
            dlg.Opacity=0;dlg.Shown+=delegate{
                using(var bmp=new Bitmap(dlg.Width,dlg.Height)){
                    dlg.DrawToBitmap(bmp,new Rectangle(0,0,bmp.Width,bmp.Height));
                    bmp.Save(Path.Combine(Path.GetTempPath(),"Pocket-Shutdown.png"),System.Drawing.Imaging.ImageFormat.Png);
                }
                dlg.DialogResult=DialogResult.OK;
            };
#endif
            if(dlg.ShowDialog(this)!=DialogResult.OK)return;
            countdown.Start(DateTime.UtcNow,(int)input.Value);
            powerTimer.Start();SetTimerUi();RefreshPreview();
        }
    }
    void PowerTick(){
        if(!countdown.Armed)return;
        var now=DateTime.UtcNow;
        if(countdown.Seconds(now)>0){
            SetTimerUi();
            if((Visible||active)&&!busy&&modes.Mode!=8)RefreshPreview();
            return;
        }
        powerTimer.Stop();bool due=countdown.Due(now);SetTimerUi();ShowPixels(modes.Mode);ExtraRow();SceneButtons();Schedule();
        if(!due){
            tray.ShowBalloonTip(5000,AppName,"已错过预定关机时间，计时已取消。",ToolTipIcon.Info);
            RefreshPreview();return;
        }
#if !POCKET_TEST
        try{
            using(var p=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"shutdown.exe"),"/s /t 0"){
                UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden})){
                if(p.WaitForExit(1200) && p.ExitCode!=0)throw new IOException("Windows 未接受关机请求。");
            }
        }catch(Exception e){state.Text=e.Message;tray.ShowBalloonTip(5000,AppName,e.Message,ToolTipIcon.Warning);}
#endif
    }
}
