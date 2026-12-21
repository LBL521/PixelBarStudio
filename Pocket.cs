using System;
using System.Windows.Forms;
using System.Drawing;
using System.Threading.Tasks;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Linq;

sealed partial class Pocket : Form {
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    static readonly uint Again=RegisterWindowMessage("PixelBarPocket.A160.Show.2026");
    float scale=1;
    int Px(int n){return (int)Math.Round(n*scale);}
    const string AppName="PixelBar Pocket";
    readonly Color bg=Color.FromArgb(18,23,27),panel=Color.FromArgb(39,49,57),
       bright=Color.FromArgb(189,250,124),ash=Color.FromArgb(177,193,200),ink=Color.FromArgb(11,16,20);
    readonly PocketModes modes=new PocketModes();
    readonly PocketDisplay display=new PocketDisplay();
    readonly Timer pulse=new Timer();
    readonly Timer usbWatch=new Timer{Interval=3000};
    bool WaitingForUsb {get{return usbWatch.Enabled && !active && !speakerPaused;}}
    int usbFailures;
    readonly NotifyIcon tray=new NotifyIcon();
    readonly Button[] choices=new Button[9],actions=new Button[3];
    readonly Label lcd=new Label(), state=new Label(),hint=new Label(),detail=new Label(),badge=new Label();
    readonly Button sync=new Button();
    readonly MenuItem stopMenu=new MenuItem("停止同步并恢复");
    bool active,busy,quitting,mediaPending,stopping;
    string shown="",sent="";
    DateTime nextMusic=DateTime.MinValue;
    static Icon CatIcon(){
        string[] lines={"..##........##..","..###......###..","..####....####..","..############..",".##############.",".##############.","###..######..###","###..######..###","#######..#######","################",".#####.##.#####.","..#####..#####..","...##########...",".....######.....","................","................"};
        using(var b=new Bitmap(32,32)){
            for(int y=0;y<32;y++)for(int x=0;x<32;x++)
                if(lines[y/2][x/2]=='#')b.SetPixel(x,y,Color.FromArgb(189,250,124));
            var h=b.GetHicon();try{using(var raw=Icon.FromHandle(h))return (Icon)raw.Clone();}finally{DestroyIcon(h);}
        }
    }
    void Place(Control c,int x,int y,int w,int h,string text){
        c.AutoSize=false;c.Text=text;Controls.Add(c);c.SetBounds(Px(x),Px(y),Px(w),Px(h));
    }
    Label LabelAt(Label l,int x,int y,int w,int h,string text,Color color){
        Place(l,x,y,w,h,text);l.ForeColor=color;l.TextAlign=ContentAlignment.MiddleLeft;l.AutoEllipsis=true;return l;
    }
    Button Make(Button b,int x,int y,int w,int h,string text,Action click){
        Place(b,x,y,w,h,text);b.UseVisualStyleBackColor=false;b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=0;
        b.Cursor=Cursors.Hand;b.BackColor=panel;b.ForeColor=ForeColor;
        b.Click+=delegate{try{click();}catch(Exception e){MessageBox.Show(this,e.Message,AppName);}};
        return b;
    }
    Pocket(){
        SuspendLayout();
        AutoScaleMode=AutoScaleMode.None;using(var g=Graphics.FromHwnd(IntPtr.Zero))scale=g.DpiX/96f;
        Text=AppName+"  /  花再随身控制台";Icon=CatIcon();
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;
        Font=new Font("Microsoft YaHei UI",10f);BackColor=bg;ForeColor=Color.White;
        ClientSize=new Size(Px(524),Px(522));
        LabelAt(new Label(),20,10,245,36,"PixelBar Pocket",Color.White).Font=new Font("Bahnschrift",18f,FontStyle.Bold);
        LabelAt(badge,265,12,240,32,"仅本机预览",bright).TextAlign=ContentAlignment.MiddleRight;
        LabelAt(lcd,20,55,484,70,"",Color.FromArgb(255,213,166));
        lcd.BackColor=ink;lcd.Font=new Font("Microsoft YaHei UI",15f,FontStyle.Bold);lcd.TextAlign=ContentAlignment.MiddleCenter;
        LabelAt(detail,20,127,484,26,"",ash);
        for(int i=0;i<9;i++){
            int n=i;
            choices[i]=Make(new Button(),20+164*(i%3),159+45*(i/3),156,38,PocketModes.Names[i],()=>SelectMode(n));
        }
        for(int i=0;i<3;i++){
            int n=i;
            actions[i]=Make(new Button(),20+i*164,308,156,34,"",()=>Act(n));
        }
        LabelAt(hint,20,347,484,32,"",ash);
        Make(sync,20,430,238,42,"同步到音箱",Toggle);
        Make(new Button(),266,430,114,42,"收进托盘",MinimizeToTray);
        Make(new Button(),388,430,116,42,"退出程序",ExitNow);
        LabelAt(state,20,476,484,34,"选择玩法后可先预览，再决定是否同步。",ash);
        tray.Icon=Icon;tray.Text=AppName+" · 单击打开";
        tray.MouseClick+=(o,e)=>{if(e.Button==MouseButtons.Left)Reveal();};
        stopMenu.Click+=delegate{Stop(false);};
        SetupScenes();
#if !POCKET_TEST
        tray.Visible=true;
        Microsoft.Win32.SystemEvents.SessionSwitch+=ChangedSession;
#endif
        pulse.Tick+=delegate{RefreshPreview();};
        usbWatch.Tick+=delegate{CheckConnection();};
        FormClosing+=(o,e)=>{
            if(quitting)return;
            if(e.CloseReason==CloseReason.UserClosing){
                e.Cancel=true;MinimizeToTray();
            }else if(HasBackup && !busy && !WaitingForUsb){try{RestoreScene();}catch{}}
        };
        Resize+=delegate{if(WindowState==FormWindowState.Minimized)MinimizeToTray();};
        VisibleChanged+=delegate{Schedule();if(Visible)RefreshPreview();};
        InitializePlus();SetupLibrary();InitCaptions();SelectMode(6);ResumeLayout(true);
    }
    void MinimizeToTray(){Hide();if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;Schedule();}
    void Reveal(){Show();WindowState=FormWindowState.Normal;Activate();BringToFront();}
    protected override void WndProc(ref Message msg){
        if(msg.Msg==0x312 && hotkeys.Checked && msg.WParam.ToInt32()>=KeyBase && msg.WParam.ToInt32()<KeyBase+4){
            RunKey(msg.WParam.ToInt32()-KeyBase);return;
        }
        if(msg.Msg==Again && !quitting){Reveal();return;}
        if(msg.Msg==0x219 && msg.WParam.ToInt32()==7 && usbWatch.Enabled && !quitting)
            BeginInvoke(new Action(CheckConnection));
        base.WndProc(ref msg);
    }
    void WatchForSpeaker(){
        usbWatch.Start();
        state.Text="等待 USB 音箱，连接后自动同步。";
        ControlsState();CheckConnection();
    }
    void CancelWatch(){
        if(WaitingForUsb){
            display.CancelDetached();lamp.Forget();
            state.Text="已取消本次自动连接。";
        }
        usbWatch.Stop();usbFailures=0;
    }
    void CheckConnection(){
        if(!usbWatch.Enabled || busy || quitting || stopping || !AutoUsb)return;
        UpdateConnection(Bar.Connected());
    }
    void UpdateConnection(bool present){
        if(!usbWatch.Enabled || busy || quitting || stopping || !AutoUsb)return;
        if(!present){
            usbFailures=0;
            if(!active)return;
            display.Detach();active=false;
            state.Text="USB 音箱已断开，重新连接后自动同步。";
            Schedule();ControlsState();return;
        }
        if(active||speakerPaused)return;
        sent="";sentAlign=-1;prevTone=-1;active=true;nextAgent=DateTime.MinValue;
        if(Smart && greetAfterConnect){greetUntil=DateTime.UtcNow.AddSeconds(3);greetAfterConnect=false;}
        state.Text="音箱已连接，正在更新显示…";
        ControlsState();Schedule();RefreshPreview();
    }
    void ControlsState(){
        SceneButtons();
        badge.Text=active?"正在同步  /  "+PocketModes.Names[modes.Mode]:HasBackup?"等待恢复":"仅本机预览";
        tray.Text=AppName+(active?" · "+PocketModes.Names[modes.Mode]:" · 单击打开");
        sync.Text=active?"停止同步并恢复":HasBackup?"重试恢复":"同步到音箱";
        sync.BackColor=active||HasBackup?panel:bright;sync.ForeColor=active||HasBackup?Color.White:ink;
        if(modes.Mode==8)sync.Text="仅本机像素预览";sync.Enabled=!busy && modes.Mode!=8;stopMenu.Enabled=(active||HasBackup||WaitingForUsb) && !busy;
        stopMenu.Text=WaitingForUsb?"取消自动连接":"停止同步并恢复";
        if(WaitingForUsb){
            badge.Text="等待 USB 音箱";tray.Text=AppName+" · 等待 USB 音箱";
            sync.Text="取消自动连接";
        }
        SpeakerControls();
        for(int i=0;i<9;i++){
            choices[i].BackColor=modes.Mode==i?bright:panel;choices[i].ForeColor=modes.Mode==i?ink:Color.White;
            choices[i].Enabled=!busy;
        }
    }
    void Schedule(){
        pulse.Stop();
        if((!Visible && !active)||quitting||stopping)return;
        if(modes.Mode==3||modes.Mode==4)return;
        if(modes.Mode==7 || (modes.Mode==8 && !animate))return;
        if(modes.Mode==10 && !Visible && !scenes.Lights)return;
        pulse.Interval=Visible && (Smart||modes.Mode==10) && sceneAlign==SceneRules.PatternBase+1?50:
            Smart?(Visible?100:sceneAlign<SceneRules.PatternBase?200:850):modes.Mode==10?(Visible?100:1000):modes.Mode==5?5000:modes.Mode==1?125:modes.Mode==0?2000:
            modes.Mode==6?(Visible && catPreview?200:1000):modes.Mode==8?200:1000;
        pulse.Start();
    }
    void SelectMode(int i){
        if(busy)return;
        if(speakerPaused && i==9){ResumeSmart();return;}
        if(speakerPaused){speakerPaused=false;ResetEntry();}
        if(i!=6 && i!=9)CancelWatch();
        else if(active && !usbWatch.Enabled)usbWatch.Start();
        if(i!=9)greetUntil=DateTime.MinValue;
        if(i==8 && (active||HasBackup)){Stop(false,8);return;}
        if(i==6||i==9)nextAgent=DateTime.MinValue;
        if(i==1||i==9)SetOnline(i==9?scenes.Online:playerOnline);
        modes.Mode=i;
        string[][] labels={
            new[]{"喂小鱼干","摸摸头","逗猫棒"},new[]{music.Online?"关闭联网歌词":"开启联网歌词","打开 LRC","校准进度"},
            new[]{"开始 25 分钟","开始 45 分钟","暂停 / 继续"},
            new[]{"抽一个","编辑清单",""},new[]{"双骰","二十面骰","抛硬币"},new[]{"刷新负载","",""},
            new[]{"自动跟随","固定会话…","自定义文字…"},new[]{"编辑文字","切换对齐","转成像素"},
            new[]{"导入图片 / GIF","暂停预览","打开画布编辑器"},
            new[]{"优先级","待机","灯光联动"},new[]{"上一张","选择壁纸 ▾","下一张"}};
        hint.Text=PocketModes.Hints[i];
        for(int n=0;n<3;n++){actions[n].Text=labels[i][n];actions[n].Visible=labels[i][n]!="";}
        nextMusic=DateTime.MinValue;
        ShowPixels(i);ExtraRow();ControlsState();Schedule();RefreshPreview();
    }
    void Act(int i){
        if(busy)return;
        switch(modes.Mode){
            case 0:modes.Pet(i,DateTime.UtcNow);break;
            case 1:case 6:case 7:case 8:ExtraAction(i);break;
            case 9:case 10:SceneAction(i);break;
            case 2:if(i==2)modes.Toggle(DateTime.UtcNow);else modes.Start(i==0?25:45,DateTime.UtcNow);break;
            case 3:
                if(i==1){
                    if(!File.Exists(PocketModes.Deck))modes.Pick();
                    Process.Start(new ProcessStartInfo("notepad.exe","\""+PocketModes.Deck+"\""){UseShellExecute=false});return;
                }
                modes.Pick();break;
            case 4:modes.Roll(i);break;
        }
        RefreshPreview();
    }
    async void PollInBackground(){await CheckAgent();}
    async void RefreshPreview(){
        if(quitting||stopping)return;
        var now=DateTime.UtcNow;
        int selected=modes.Mode;
        if(!Timed && (modes.Mode==6 || Smart) && (Visible||active)){
            if(Smart){if(!polling && now>=nextAgent)PollInBackground();}
            else await CheckAgent();
            if(quitting||stopping||modes.Mode!=selected||(!Smart&&!activity.Ready))return;
        }
        if(!Timed && (modes.Mode==1 || (Smart && scenes.Priority!=4)) && now>=nextMusic && !mediaPending && (Visible||active)){
            await UpdateMusic();
            if(quitting||stopping||modes.Mode!=selected)return;
        }
        try{DrawCurrent(DateTime.UtcNow);}catch(Exception e){state.Text=e.Message;return;}
        bool special=Smart||Timed||modes.Mode==10;
        int tone=special?sceneTone:scenes.Lights?(modes.Mode==6?activity.Pose:modes.Mode==1&&music.Song!=null&&music.Song.Playing?4:0):0;
        int align=special?sceneAlign:modes.Mode==7?alignment:modes.Mode==6?prefs.Align:modes.Mode==1 && music.Motion>=3?PocketDisplay.Native+music.Motion-3:
            modes.Mode==1 && music.Current.Scrolling?0:1;
        bool renew=Smart && align>=PocketDisplay.Native && align<SceneRules.PatternBase &&
            DateTime.UtcNow>=renewLyric;
        if(active && !busy && !readingKey && modes.Mode!=8 && !(modes.Mode==1 && mediaPending && music.Song==null)){
            var light=ResolveLight(tone,DateTime.Now);
            int level=scenes.Lights?lights.Screen:100;
            bool sendDisplay=shown!=sent||align!=sentAlign||renew||level!=sentIntensity||prevTone<0;
            if(sendDisplay||!light.Same(sentLight)||forceLights)
                await Send(shown,align,tone,light,level,sendDisplay);
        }
    }
    DateTime renewLyric=DateTime.MinValue;
    int sentAlign=-1;
    LightCue sentLight;
    int sentIntensity;
    async Task Send(string value,int align,int tone,LightCue light,int level,bool sendDisplay){
        busy=true;ControlsState();
        try{
            lampFailed=false;
            var started=DateTime.UtcNow;
            bool firstCue=Smart && started<keyReturnUntil && align>=PocketDisplay.Native && align<SceneRules.PatternBase;
            forceLights=false;
            bool ok=await ApplyScene(value,align,light,level,sendDisplay);
            if(ok){
                if(sendDisplay){
                    renewLyric=EntryDelay.RefreshAt(firstCue,started,DateTime.UtcNow);
                    if(firstCue)keyReturnUntil=DateTime.MinValue;
                }
                sentLight=light;sentIntensity=level;
                usbFailures=0;sent=value;sentAlign=align;prevTone=tone;state.Text=lampFailed?"显示已同步，灯光控制未确认。":lamp.Manual&&light.Fx>0?"显示已同步。保留音箱手动灯效。":Timed?"计时中，点击倒计时可取消关机。":Smart?LightStatus():modes.Mode==10?"已切换音箱壁纸，不重复写入。":modes.Mode==6?"状态文字已同步。停止同步可恢复原显示。":align>=PocketDisplay.Native?"音箱原生换句 · 长句分段 · 点动效菜单可切回滚动":modes.Mode==1?"电脑显示双语，音箱单行同步。点「整句对照」查看全文。":"文字已回读。停止时会恢复原显示。";}
            else WaitForEntry(display.External);
        }catch(Exception e){
            active=false;state.Text=e.Message;
            if(usbWatch.Enabled){
                if(!Bar.Connected()){
                    display.Detach();usbFailures=0;state.Text="等待 USB 音箱，连接后自动同步。";
                }else if(++usbFailures>=3){
                    usbWatch.Stop();state.Text="连接失败，自动同步已暂停。"+e.Message;
                }
            }else if(!Visible)tray.ShowBalloonTip(3000,AppName,e.Message,ToolTipIcon.Warning);
        }finally{busy=false;ControlsState();Schedule();}
    }
    void Toggle(){
        if(busy)return;
        if(speakerPaused){ResumeSmart();return;}
        if(active || HasBackup || WaitingForUsb){Stop(false);return;}
        lamp.Reset();active=true;sent="";state.Text="正在读取音箱原显示…";
        ControlsState();Schedule();RefreshPreview();
    }
    async void Stop(bool exit,int after=-1){
        if(busy){state.Text="请等待本次 USB 操作完成。";return;}
        CancelWatch();speakerPaused=false;ResetEntry();
        stopping=true;active=false;busy=true;Schedule();ControlsState();
        while(readingKey)await Task.Delay(20);
        try{
            if(HasBackup){
                var ok=await Task.Run(()=>RestoreScene());
                state.Text=ok?"原显示已恢复。":"音箱已切换，保留当前显示。";
            }
            if(exit){Finish();return;}if(after>=0){busy=false;stopping=false;SelectMode(after);}
        }catch(Exception e){
            state.Text=e.Message;Reveal();
            if(exit && MessageBox.Show(this,"恢复未确认。仍要退出并丢弃内存备份吗？",AppName,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes){Finish();return;}
        }finally{
            if(!quitting){stopping=false;busy=false;ControlsState();Schedule();}
        }
    }
    void ExitNow(){
        if(busy){state.Text="请等待本次 USB 操作完成。";return;}
        if(countdown.Armed){
            if(MessageBox.Show("退出会取消定时关机。仍要退出吗？",AppName,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            countdown.Cancel();powerTimer.Stop();SetTimerUi();
        }
        Stop(true);
    }
    void Finish(){quitting=true;Microsoft.Win32.SystemEvents.SessionSwitch-=ChangedSession;speakerPoll.Stop();speakerPoll.Dispose();if(hotkeys.Checked)SetKeys(false);powerTimer.Stop();powerTimer.Dispose();usbWatch.Stop();usbWatch.Dispose();pulse.Stop();tray.Visible=false;tray.Dispose();Close();Application.ExitThread();}
    [STAThread] static void Main(string[] args){
#if POCKET_TEST
        try{
        SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        using(var p=new Pocket()){
            var hwnd=p.Handle;
            p.ShowInTaskbar=false;p.Opacity=0;p.Show();p.PerformLayout();Application.DoEvents();p.SelectMode(8);p.LibraryChoice(0);Application.DoEvents();
            using(var rei=new Bitmap(p.Width,p.Height)){
                p.DrawToBitmap(rei,new Rectangle(0,0,rei.Width,rei.Height));
                rei.Save(Path.Combine(Path.GetTempPath(),"Pocket-Rei.png"),System.Drawing.Imaging.ImageFormat.Png);
            }
            p.monitor=new AgentMonitor();p.polling=true;p.scenes.Lights=true;p.scenes.Idle=2;
            p.activity=new AgentStatus{Pose=0,Ready=true};p.nextAgent=DateTime.MaxValue;p.mediaPending=true;
            p.SelectMode(9);p.activity.Pose=0;p.DrawCurrent(DateTime.UtcNow);
            if(!p.panelPixels.Visible||p.sceneAlign<21)throw new Exception("Missing wallpaper "+p.sceneAlign+" "+p.Visible+" "+p.panelPixels.Visible+" "+p.activity.Pose+" "+p.modes.Mode+" "+p.state.Text);
            using(var b=new Bitmap(p.Width,p.Height)){
                p.DrawToBitmap(b,new Rectangle(0,0,b.Width,b.Height));
                b.Save(Path.Combine(Path.GetTempPath(),"Pocket-Smart.png"),System.Drawing.Imaging.ImageFormat.Png);
            }
            p.scenes.Priority=0;p.scenes.VerseStyle=0;p.playerOnline=false;
            p.SelectMode(1);if(p.music.Online)throw new Exception("Song title preference");
            p.SelectMode(9);if(!p.music.Online||p.sceneAlign!=22)throw new Exception("Independent lyrics and idle wallpaper");
            var track=new Track{Name="Sample",Source="cloudmusic.exe",Playing=true,Id=55};
            p.music.Update(track,SongView.Now);p.music.SetLocal(new Lyrics("[00:00]Sample cue"));
            p.activity.Pose=2;p.DrawCurrent(DateTime.UtcNow);
            if(p.sceneAlign!=1||p.shown!="Sample cue")throw new Exception("Smart music priority");
            p.scenes.VerseStyle=SceneRules.Animated;p.music.Motion=4;p.DrawCurrent(DateTime.UtcNow);
            if(p.sceneAlign!=PocketDisplay.Native+1||p.shown!="Sample cue")throw new Exception("Native smart caption");
            p.nativeFallback=track.Key;p.DrawCurrent(DateTime.UtcNow);
            if(p.sceneAlign!=1)throw new Exception("Native fallback");
            p.nativeFallback=null;p.scenes.VerseStyle=0;
            p.activity.Pose=0;track.Playing=false;p.music.Update(track,SongView.Now);p.DrawCurrent(DateTime.UtcNow);
            if(p.sceneAlign!=22||p.shown!="绫波丽")throw new Exception("Resume idle");
            p.music.Update(null,SongView.Now);p.playerOnline=true;
            Console.WriteLine("Smart lyrics independent switch, active playback and Rei after pause passed.");
            p.lights=new LightSettings();p.mood=new LyricMood(p.lights);p.scenes.Lights=true;p.sceneAlign=22;
            var noon=new DateTime(2026,12,15,12,0,0);
            p.locked=true;if(!p.ResolveLight(0,noon).Same(LightCue.Dark))throw new Exception("Lock light");
            p.locked=false;
            if(!p.ResolveLight(0,noon).Same(p.lights.Cue(7,12))||!p.ResolveLight(0,noon.AddSeconds(30)).Same(p.lights.Cue(16,12)))throw new Exception("Idle palette");
            p.ShowLightOptions();p.ConfigurePower();p.DrawCurrent(DateTime.UtcNow);
            if(!p.shown.StartsWith("关机 ")||p.sceneTone!=5)throw new Exception("Timer preview");
            p.CancelPower();p.SelectMode(10);p.SceneAction(2);p.DrawCurrent(DateTime.UtcNow);
            if(p.sceneAlign!=23)throw new Exception("Gallery navigation");
            p.SceneAction(0);p.SceneAction(0);p.DrawCurrent(new DateTime(150*TimeSpan.TicksPerMillisecond,DateTimeKind.Utc));
            if(p.sceneAlign!=21||p.frame!=1||p.shown!="月下鸟居")throw new Exception("Moonlit gate playback");
            p.SelectMode(7);p.SelectMode(6);
            p.activity=new AgentStatus{Ready=true,Pose=1,Info="自动跟随  ·  演示会话"};
            p.DrawCurrent(DateTime.UtcNow);
            using(var b=new Bitmap(p.Width,p.Height)){
                p.DrawToBitmap(b,new Rectangle(0,0,b.Width,b.Height));
                b.Save(Path.Combine(Path.GetTempPath(),"Pocket-Agent.png"),System.Drawing.Imaging.ImageFormat.Png);
            }
            p.EditStates();p.mediaPending=true;p.SelectMode(1);
            p.music.SetLocal(new Lyrics("[00:00]A quiet tide reaches the shore\n[00:00]潮水轻轻漫过海岸\n[00:06]test"));
            p.DrawCurrent(DateTime.UtcNow);Application.DoEvents();
            using(var b=new Bitmap(p.Width,p.Height)){
                p.DrawToBitmap(b,new Rectangle(0,0,b.Width,b.Height));
                b.Save(Path.Combine(Path.GetTempPath(),"Pocket-layout.png"),System.Drawing.Imaging.ImageFormat.Png);
            }
            p.tray.Dispose();

        }
        PocketTests.Test();
        }catch(Exception ex){Console.WriteLine(ex.GetType().Name+" "+ex.Message);Environment.ExitCode=1;}
#else
        bool first;
        using(var gate=new System.Threading.Mutex(true,@"Local\PixelBarPocket_A160",out first)){
            if(!first){PostMessage(new IntPtr(0xffff),Again,IntPtr.Zero,IntPtr.Zero);return;}
            SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            using(var pocket=new Pocket()){
                var handle=pocket.Handle;
                if(args.Contains("--native"))pocket.music.Motion=4;
                var wallOption=args.FirstOrDefault(s=>s.StartsWith("--wallpaper="));
                if(wallOption!=null){
                    int id;
                    if(!int.TryParse(wallOption.Substring(12),out id)||id<1||id>7)return;
                    pocket.fixedArt=id;pocket.SelectMode(10);
                }else if(args.Contains("--music"))pocket.SelectMode(1);
                else if(args.Contains("--smart")){pocket.greetAfterConnect=true;pocket.SelectMode(9);}
                if(args.Contains("--native"))pocket.StoreSettings();
                if(!args.Contains("--tray"))pocket.Show();
                if((args.Contains("--codex")||args.Contains("--smart")) && args.Contains("--wait-usb") && !args.Contains("--music"))pocket.WatchForSpeaker();
                else if((wallOption!=null||args.Contains("--music")||args.Contains("--codex")||args.Contains("--smart")) && args.Contains("--sync"))pocket.Toggle();
                Application.Run();
            }
        }
#endif
    }
}
