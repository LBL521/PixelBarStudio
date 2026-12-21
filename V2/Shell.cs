using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.IO;

sealed partial class Pocket {
    readonly Panel canvas=new StudioPanel(),rail=new StudioPanel();
    readonly LevelRail slider=new LevelRail();
    readonly Font symbols=new Font("Segoe MDL2 Assets",11.5f);

    readonly Label section=new Label(),styleText=new Label(),lightNote=new Label();
    readonly LightRibbon strip=new LightRibbon();
    readonly Color sidebar=Color.FromArgb(10,17,28);
    readonly Button[] fastStyles=new Button[5];
    readonly int[] quickStyles={0,1,2,3,5};
    readonly string[] quickLabels={"歌词","律动","封面","沉浸","取色"};
    readonly Button undoStyle=new StudioButton{Quiet=true};
    readonly Button levelButton=new StudioButton{Quiet=true};
    static void DisposeFrames(Bitmap[] list){if(list!=null)foreach(var b in list)if(b!=null)b.Dispose();}
    void ReleasePreview(){
        DisposeFrames(thumbnails);thumbnails=null;wallCache=0;
        for(int i=0;i<cats.Length;i++){DisposeFrames(cats[i]);cats[i]=null;}
        DisposeFrames(artwork);artwork=null;
    }
    void SetupShell(){
        DoubleBuffered=true;extraY=248;auxButton=()=>new StudioButton{Quiet=true};
        SetupMotion();
        FormClosed+=delegate{symbols.Dispose();};
        ClientSize=new Size(Px(690),Px(554));
        Controls.Add(rail);rail.SetBounds(0,0,Px(166),Px(554));rail.BackColor=sidebar;
        Controls.Add(canvas);canvas.SetBounds(Px(166),0,Px(524),Px(554));canvas.BackColor=bg;
        var brand=new Label{Text="PIXELBAR",ForeColor=Color.White,Font=new Font("Bahnschrift",15f,FontStyle.Bold),TextAlign=ContentAlignment.MiddleLeft};
        rail.Controls.Add(brand);brand.SetBounds(Px(47),Px(14),Px(117),Px(30));
        rail.Paint+=(o,e)=>{
            if(markerAt>0){
                using(var marker=new SolidBrush(bright))
                using(var path=Motion.Shape(new Rectangle(Px(4),markerAt-Px(9),Px(3),Px(18)),Px(1)))e.Graphics.FillPath(marker,path);
            }
            int[] h={9,19,26,14};
            for(int i=0;i<h.Length;i++)using(var b=new SolidBrush(Tint.ColorOf(Tint.Mix(0x59e1ff,0x998aff,i/3d)))){
                int length=Px(4+(int)Math.Round((h[i]-4)*Motion.Ease((logoProgress*1.5-i*.16))));
                e.Graphics.FillRectangle(b,Px(17+i*6),Px(29)-length/2,Px(4),length);
            }
        };
        NavCaption("Halo A160    /    2.2",46);
        NavCaption("显示场景",79);NavCaption("桌面工具",270);
        LabelAt(section,20,10,226,37,"智能场景",Color.White).Font=new Font(Font.FontFamily,15,FontStyle.Bold);
        LabelAt(badge,244,13,260,30,"仅本机预览",bright).TextAlign=ContentAlignment.MiddleRight;
        Place(strip,20,125,484,13,"");
        LabelAt(new Label(),20,170,190,32,"显示设置",Color.White).Font=new Font(Font,FontStyle.Bold);
        LabelAt(new Label(),20,298,90,32,"氛围灯",Color.White).Font=new Font(Font,FontStyle.Bold);
        LabelAt(styleText,111,298,393,32,"",bright).TextAlign=ContentAlignment.MiddleRight;
        for(int i=0;i<5;i++){
            int k=i;
            fastStyles[i]=Make(new StudioButton(),20+i*74,336,68,35,quickLabels[i],()=>{
                var d=options.Copy();d.Mode=quickStyles[k];SaveStyle(d);
            });
        }
        Make(new StudioButton(),390,336,114,35,"全部灯效…",EditAmbience);
        LabelAt(lightNote,20,376,484,28,"",ash);
        Make(undoStyle,398,376,106,27,"上个灯效",()=>{if(previousStyle!=null)SaveStyle(previousStyle.Copy());});
        undoStyle.ForeColor=bright;undoStyle.BackColor=bg;undoStyle.Visible=false;
        LabelAt(new Label(),20,412,54,33,"亮度",ash);
        Place(slider,66,413,196,30,"");slider.ForeColor=bright;
        slider.Preview=n=>{if(n<0)UpdateStrip();else levelButton.Text=n+"%";};
        slider.Apply=SetLevel;
        Make(levelButton,265,412,94,33,"100%  ▾",ChooseLevel);
        Make(new StudioButton(),368,412,136,33,"智能灯光…",EditLights);
        help.SetToolTip(slider,"拖动调节，松开生效。也可以用方向键调节。");
        canvas.Paint+=(o,e)=>{
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var p=Motion.Shape(new Rectangle(Px(12),Px(47),Px(500),Px(91)),Px(12)))
            using(var b=new SolidBrush(ink))
            using(var pen=new Pen(Color.FromArgb(43,64,83),Math.Max(1,scale*.6f))){
                g.FillPath(b,p);g.DrawPath(pen,p);
            }
            using(var b=new SolidBrush(panel))foreach(int y in new[]{290,454})g.FillRectangle(b,Px(20),Px(y),Px(484),1);
        };
        strip.BackColor=ink;
    }
    void NavCaption(string text,int y){
        var l=new Label{Text=text,ForeColor=ash,Font=new Font(Font.FontFamily,8.5f),TextAlign=ContentAlignment.MiddleLeft};
        rail.Controls.Add(l);l.SetBounds(Px(19),Px(y),Px(145),Px(23));
    }
    void Nav(Button b,string text,int y){
        rail.Controls.Add(b);b.SetBounds(Px(10),Px(y),Px(146),Px(36));b.Text=text;
        var item=b as StudioButton;
        if(item!=null){
            int key=b==smart?9:b==wall?10:Array.IndexOf(choices,b);
            var glyphs=new[]{"\uE899","\uE8D6","\uE916","","","\uE9D9","\uE943","\uE8D2","\uE80A","\uE80F","\uEB9F"};
            item.Glyph=glyphs[key];item.Symbols=symbols;item.Quiet=true;
            item.MouseDown+=(s,e)=>mouseNav=e.Button==MouseButtons.Left;
            item.MouseUp+=delegate{mouseNav=false;};
            item.MouseLeave+=delegate{mouseNav=false;};
        }
        b.TextAlign=ContentAlignment.MiddleLeft;b.Padding=new Padding(Px(10),0,0,0);
        b.FlatAppearance.MouseOverBackColor=Color.FromArgb(44,70,98);
    }
    void SetupNavigation(){
        int[] order={1,6,2,5,7,8,0};
        int[] rows={144,224,295,335,375,415,455};
        for(int i=0;i<order.Length;i++){
            int n=order[i];
            var b=choices[n]=Make(new StudioButton(),0,0,1,1,"",()=>SelectMode(n));
            Nav(b,PocketModes.Names[n],rows[i]);
        }
    }
    void FinishShell(){
        Nav(smart,"智能场景",104);Nav(wall,"角色壁纸  ›",184);
        Nav(timerButton,timerButton.Text,505);timerButton.BackColor=panel;timerButton.TextAlign=ContentAlignment.MiddleCenter;
        timerButton.Padding=Padding.Empty;
        help.SetToolTip(fastStyles[4],"同步时在本机采集屏幕颜色。切回歌词可关闭。");
        help.SetToolTip(fastStyles[1],"跟随 Windows 默认播放设备的音频，不使用麦克风。");
        help.SetToolTip(fastStyles[3],"组合专辑封面、歌词和电脑输出音频。");
        help.SetToolTip(fastStyles[0],"沿用原先的换歌变色、歌词情绪和任务状态。");
        UpdateStyle();
    }
    void UpdateStyle(){
        undoStyle.Visible=previousStyle!=null;
        lightNote.Width=Px(previousStyle!=null?372:484);
        if(previousStyle!=null)help.SetToolTip(undoStyle,"切回"+AmbienceOptions.Names[previousStyle.Mode]);
        for(int i=0;i<5;i++){
            bool on=options.Mode==quickStyles[i];
            fastStyles[i].BackColor=on?bright:panel;fastStyles[i].ForeColor=on?ink:Color.White;
        }
        UpdateStrip();
    }
    void UpdateShell(){
        section.Text=PocketModes.Names[modes.Mode];
        for(int i=0;i<=10;i++){
            Button b=i==9?smart:i==10?wall:choices[i];if(b==null)continue;
            bool on=modes.Mode==i;
            b.BackColor=on?Color.FromArgb(27,59,82):sidebar;b.ForeColor=on?bright:Color.FromArgb(205,218,236);
            if(on)MoveMarker(b.Top+b.Height/2);
            b.Enabled=!stopping;
        }
        UpdateStrip();
    }
    void UpdateStrip(){
        bool live=active&&scenes.Lights&&!lamp.Manual&&sentLight.Fx!=0;
        int rgb=live?sentLight.RGB:0x416486;
        if(!active&&scenes.Lights&&!speakerPaused)rgb=options.Mode>=6?options.Gradient(0):Swatch(options,options.Mode,0);
        SetRibbon(rgb);
        string tip=(audition!=null?"试亮 · ":"")+AmbienceOptions.Names[CurrentStyle.Mode];
        if(live)tip+="     "+(sentLight.Fx==1||sentLight.Fx==3?"#"+rgb.ToString("X6"):"内置配色")+"     "+sentLight.Level+"%";
        if(styleText.Text!=tip)styleText.Text=tip;
        string status=!scenes.Lights?"联动已关闭，可在「智能灯光」中开启。":!active?"同步后启用所选灯效。":lamp.Manual?"保留手动灯效。请切到常亮后重新同步。":
            lightFailures>0?"灯光未确认，请检查连接。":locked&&lights.Lock?"锁屏熄灯":ambience.IsDynamic?ambience.Status:
            options.Mode>0&&options.Mode<=4&&options.MusicOnly?"等待音乐播放，当前跟随场景。":"跟随显示场景与任务状态";
        if(lightNote.Text!=status)lightNote.Text=status;
        if(!slider.Dragging){
            int n=lights.Bright(DateTime.Now.Hour);slider.Set(n);
            string t=(lights.Auto?"自动 ":"")+n+"%  ▾";
            if(levelButton.Text!=t)levelButton.Text=t;
        }
    }
    void SetLevel(int n){
        if((n<0&&lights.Auto)||(!lights.Auto&&lights.Fixed==n)){UpdateStrip();return;}
        var next=lights.Copy();next.Auto=n<0;if(n>=0)next.Fixed=n;
        try{next.Save(LightSettings.PathName);}
        catch(Exception err){state.Text=err.Message;UpdateStrip();return;}
        lights=next;forceLights=true;UpdateStrip();RefreshPreview();
    }
    void ChooseLevel(){
        int[] n={20,40,60,80,100};
        MenuPick(levelButton,new[]{"20%","40%","60%","80%","100%","分时调节"},lights.Auto?5:Array.IndexOf(n,lights.Fixed),i=>{
            SetLevel(i==5?-1:n[i]);
        });
    }
}
