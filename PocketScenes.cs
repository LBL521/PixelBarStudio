using System;
using System.Windows.Forms;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;

sealed partial class Pocket {
    readonly SceneRules scenes=SceneRules.Load();
    readonly SceneLamp lamp=new SceneLamp();
    readonly Button smart=new Button(),wall=new Button();
    readonly MenuItem quickSmart=new MenuItem("智能场景");
    readonly MenuItem hotkeys=new MenuItem("全局快捷键   Ctrl + Alt + 1～4");
    const int KeyBase=0x3B40;
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr handle,int id,uint modifiers,uint key);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr handle,int id);
    void SetKeys(bool on){
        for(int i=0;i<4;i++)UnregisterHotKey(Handle,KeyBase+i);
        hotkeys.Checked=false;
        if(!on)return;
        for(int i=0;i<4;i++){
            if(!RegisterHotKey(Handle,KeyBase+i,0x4003,(uint)(49+i))){
                SetKeys(false);
                tray.ShowBalloonTip(4000,AppName,"快捷键已被占用，本次未启用。",ToolTipIcon.Info);return;
            }
        }
        hotkeys.Checked=true;
        tray.ShowBalloonTip(4000,AppName,"Ctrl + Alt + 1 智能场景，2 歌词，3 Codex，4 下一张壁纸。",ToolTipIcon.Info);
    }
    void RunKey(int i){
        if(busy||quitting||stopping||!Enabled)return;
        if(i==3){fixedArt=fixedArt%7+1;SelectMode(10);}
        else SelectMode(new[]{9,1,6}[i]);
    }
    int fixedArt=2,wallCache,sceneAlign,sceneTone,prevTone=-1;
    Bitmap[] thumbnails;
    DateTime greetUntil=DateTime.MinValue;
    bool greetAfterConnect;
    bool Smart {get{return modes.Mode==9;}}
    bool AutoUsb {get{return modes.Mode==6||Smart;}}
    bool Timed {get{return countdown.Armed&&modes.Mode!=8;}}
    bool HasBackup {get{return display.Owned || lamp.Owned;}}
    void SetupScenes(){
        SetupSpeakerKey();SetupLights();
        Make(smart,20,385,156,36,"智能场景",()=>SelectMode(9));
        Make(wall,184,385,156,36,"角色壁纸 ▾",()=>PickArt(wall,false));
        Make(timerButton,348,385,156,36,"定时关机…",ConfigurePower);
        timerMenu.Click+=delegate{ConfigurePower();};cancelTimer.Click+=delegate{CancelPower();};
        powerTimer.Tick+=delegate{PowerTick();};SetTimerUi();
        hotkeys.Click+=delegate{SetKeys(!hotkeys.Checked);};
        quickSmart.Click+=delegate{if(!busy)SelectMode(9);};
        var gallery=new MenuItem("角色壁纸");
        for(int k=1;k<=7;k++){
            int id=k;gallery.MenuItems.Add(new MenuItem(SceneRules.Names[id],delegate{if(!busy){fixedArt=id;SelectMode(10);}}));
        }
        tray.ContextMenu=new ContextMenu(new[]{new MenuItem("打开控制台",(o,e)=>Reveal()),quickSmart,lightMenu,gallery,keyOption,hotkeys,timerMenu,cancelTimer,
            new MenuItem("-"),stopMenu,new MenuItem("退出并恢复",(o,e)=>ExitNow())});
    }
    bool playerOnline=true;
    void SetOnline(bool on){
        if(music.Online==on)return;
        music.Online=on;
        if(!music.Manual)music.Reset();
        nextMusic=DateTime.MinValue;
    }
    void SceneButtons(){
        smart.BackColor=Smart?bright:panel;smart.ForeColor=Smart?ink:Color.White;
        wall.BackColor=modes.Mode==10?bright:panel;wall.ForeColor=modes.Mode==10?ink:Color.White;
        smart.Enabled=wall.Enabled=!busy;
        if(Smart){
            actions[0].Text=SceneRules.Priorities[scenes.Priority]+" ▾";
            actions[1].Text="待机 · "+(scenes.Idle==0?"轮播":SceneRules.Names[scenes.Idle])+" ▾";
            actions[2].Text=scenes.Lights?"智能灯光  ▾":"智能灯光  关";
            hint.Visible=false;
            motionButton.Visible=true;
            motionButton.SetBounds(Px(20),Px(347),Px(125),Px(32));
            motionButton.Text=SceneRules.VerseStyles[scenes.VerseStyle]+" ▾";
            help.SetToolTip(motionButton,"原生换句使用音箱自带动画。常显模式保留本句到下一句。");
            for(int n=0;n<3;n++){
                var b=secondary[n];b.Visible=true;b.SetBounds(Px(151+n*119),Px(347),Px(113),Px(32));
                b.Text=new[]{"欢迎语…","校准进度","状态文字…"}[n];help.SetToolTip(b,"设置智能场景");
            }
        }
    }
    void MenuPick(Button anchor,string[] labels,int current,Action<int> choose){
        var menu=new ContextMenuStrip();
        for(int i=0;i<labels.Length;i++){
            int n=i;
            var entry=new ToolStripMenuItem(labels[i]){Checked=i==current};
            entry.Click+=delegate{
                try{choose(n);}catch(Exception err){MessageBox.Show(this,err.Message,AppName);}
            };
            menu.Items.Add(entry);
        }
        menu.Closed+=delegate{if(!IsDisposed)BeginInvoke(new Action(menu.Dispose));};
        menu.Show(anchor,new Point(0,anchor.Height));
    }
    void PickArt(Button anchor,bool idle){
        var names=SceneRules.Names.Skip(1).Select((s,i)=>s+"    "+(i+1)+" / "+SceneRules.Slot(i+1)).ToArray();
        if(idle)names=names.Concat(new[]{"每分钟轮换一张"}).ToArray();
        MenuPick(anchor,names,idle?(scenes.Idle==0?7:scenes.Idle-1):fixedArt-1,n=>{
            if(idle){scenes.Idle=(n+1)%8;SaveScenes();}
            else{fixedArt=n+1;SelectMode(10);}
        });
    }
    void SaveScenes(){
        scenes.Save();SceneButtons();RefreshPreview();
    }
    void SceneAction(int i){
        if(modes.Mode==10){
            if(i==1){PickArt(actions[1],false);return;}
            fixedArt=(fixedArt+(i==0?5:7))%7+1;RefreshPreview();return;
        }
        if(i==0)MenuPick(actions[0],SceneRules.Priorities,scenes.Priority,n=>{scenes.Priority=n;SaveScenes();});
        else if(i==1)PickArt(actions[1],true);
        else EditLights();
    }
    void SmartExtra(int i){
        if(i==3){
            MenuPick(motionButton,SceneRules.VerseStyles,scenes.VerseStyle,n=>{
                nativeFallback=null;scenes.VerseStyle=n;SetOnline(scenes.Online);SaveScenes();
            });return;
        }
        if(i==1){AdjustClock();RefreshPreview();return;}
        if(i==2){EditStates();RefreshPreview();return;}
        using(var dlg=Dialog("连接欢迎语",178)){
            var input=new TextBox{Text=scenes.Greeting,ForeColor=bright,BackColor=ink,MaxLength=64};
            Add(dlg,input,18,22,404,36);
            Add(dlg,new Label{Text="连接时显示 3 秒，可留空关闭。最多 16 个汉字。",ForeColor=ash},18,67,410,35);
            var ok=Accept(dlg,"保存",115);
            input.TextChanged+=delegate{ok.Enabled=input.Text.Trim()==""||AgentPreferences.Valid(input.Text.Trim());};
            if(dlg.ShowDialog(this)==DialogResult.OK){scenes.Greeting=input.Text.Trim();SaveScenes();}
        }
    }
    void DrawScene(DateTime now){
        int id=fixedArt;
        var kind=SceneKind.Wallpaper;
        if(Smart || Timed){
            bool playing=music.Song!=null && music.Song.Playing && music.Song.Source.IndexOf("cloudmusic",StringComparison.OrdinalIgnoreCase)>=0;
            kind=scenes.Decide(Timed,now<greetUntil&&scenes.Greeting!="",activity.Pose,playing);
            id=scenes.Idle==0?1+(int)(now.Ticks/TimeSpan.TicksPerMinute%7):scenes.Idle;
        }
        sceneTone=scenes.Lights?SceneRules.Tone(kind):0;sceneAlign=1;
        bool pic=kind==SceneKind.Wallpaper;
        versePanel.Visible=kind==SceneKind.Lyrics;panelPixels.Visible=pic;lcd.Visible=!pic&&!versePanel.Visible;
        if(pic){
            sceneAlign=SceneRules.PatternBase+id;
            shown=SceneRules.Names[id];
            if(Visible){
                if(wallCache!=id){
                    var next=Art.Load(SceneRules.ArtPath(folder,id)).Select(PocketPixels.Image).ToArray();
                    if(thumbnails!=null)foreach(var b in thumbnails)b.Dispose();
                    thumbnails=next;wallCache=id;
                }
                frame=(int)(now.Ticks/(TimeSpan.TicksPerMillisecond*SceneRules.FrameMs(id))%thumbnails.Length);
                panelPixels.Invalidate();
            }
            detail.Text=(Smart?"待机":"角色壁纸")+"  ·  "+shown+"  ·  "+id+" / "+SceneRules.Slot(id);return;
        }
        if(kind==SceneKind.Lyrics){
            bool follow=scenes.VerseStyle==2;
            bool animated=scenes.VerseStyle==SceneRules.Animated;
            if(nativeFallback!=music.Song.Key)nativeFallback=null;
            shown=PocketModes.Clean(follow?music.ReadLine(SongView.Now):music.ReadLine(SongView.Now,scenes.VerseStyle==1?2:1,animated));
            versePanel.ShowCue(music.Current,shown);
            sceneAlign=follow && music.Motion>=3?PocketDisplay.Native+music.Motion-3:music.Current.Scrolling?0:1;
            if(animated && nativeFallback==null)sceneAlign=PocketDisplay.Native+(music.Motion>=3?music.Motion-3:1);
            detail.Text=(animated && nativeFallback!=null?"已改常显 · ":"")+music.Status();return;
        }
        if(kind==SceneKind.Shutdown){
            shown="关机 "+countdown.Text(now);detail.Text="预计 "+countdown.End.Value.ToLocalTime().ToString("HH:mm:ss")+" 关机  ·  点击倒计时取消";
        }else if(kind==SceneKind.Welcome){shown=scenes.Greeting;detail.Text="已连接  ·  智能场景";}
        else{
            shown=prefs.Lines[activity.Pose];sceneAlign=prefs.Align;detail.Text=AgentPreferences.Labels[activity.Pose]+"  ·  "+activity.Info;
        }
        lcd.TextAlign=sceneAlign==0?ContentAlignment.MiddleLeft:sceneAlign==2?ContentAlignment.MiddleRight:ContentAlignment.MiddleCenter;
        lcd.Text=shown;
    }
    string nativeFallback;
    async Task<bool> ApplyScene(string line,int align,LightCue light,int intensity,bool sendDisplay){
        bool animated=Smart && scenes.VerseStyle==SceneRules.Animated && align>=PocketDisplay.Native && align<SceneRules.PatternBase;
        string songKey=animated && music.Song!=null?music.Song.Key:null;
        bool fallback=false;
        bool result=await Task.Run(()=>{
            bool ok;
            try{ok=!sendDisplay||display.Apply(line,align,intensity);}
            catch(IOException){
                if(!animated)throw;
                ok=display.Apply(line,1,intensity);fallback=ok;
            }
            try{if(ok)lamp.Set(light);else lamp.Release();}catch(IOException){lampFailed=true;}catch(TimeoutException){lampFailed=true;}
            return ok;
        });
        if(fallback)nativeFallback=songKey;
        return result;
    }
    volatile bool lampFailed;

    bool RestoreScene(){
        try{return !display.Owned || display.Apply(null);}
        finally{lamp.Release();lamp.Reset();prevTone=-1;}
    }
}
