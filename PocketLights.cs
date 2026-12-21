using System;
using System.Windows.Forms;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Microsoft.Win32;
using System.Threading.Tasks;

sealed partial class Pocket {
    LightSettings lights=LightSettings.Load(LightSettings.PathName);
    LyricMood mood;
    readonly MenuItem lightMenu=new MenuItem("智能灯光…");
    bool locked,forceLights,editingLights;
    int lightId,workingId;
    DateTime workChanged;
    void SetupLights(){
        mood=new LyricMood(lights);
        lightMenu.Click+=delegate{if(!editingLights)EditLights();};
    }
    void ChangedSession(object sender,SessionSwitchEventArgs e){
        if(e.Reason!=SessionSwitchReason.SessionLock && e.Reason!=SessionSwitchReason.SessionUnlock)return;
        if(quitting||IsDisposed||!IsHandleCreated)return;
        try{BeginInvoke(new Action(()=>ApplySession(e.Reason==SessionSwitchReason.SessionLock)));}catch(InvalidOperationException){}
    }
    async void ApplySession(bool isLocked){
        locked=isLocked;
        if(!active||!lights.Lock||!scenes.Lights)return;
        forceLights=true;
        while((busy||readingKey)&&!quitting&&!stopping)await Task.Delay(100);
        if(!quitting&&!stopping&&active)RefreshPreview();
    }
    LightCue ResolveLight(int tone,DateTime local){
        lightId=0;
        if(!scenes.Lights)return new LightCue();
        if(locked&&lights.Lock)return LightCue.Dark;
        int id=tone;
        if(tone==4&&music.Song!=null){
            var cue=mood.Music(music.Song,music.Current,local,lights,sentLight,out lightId);
            workingId=0;
            if(mood.Intro)lightId=4;
            return cue;
        }
        if(tone>=1 && tone<=3){
            if(!lights.Tasks)id=6;
            else if(tone==1){
                int next=activity.Phase==8||activity.Phase==9?activity.Phase:1;
                if(workingId==0||next==9||workingId==9||local<workChanged||(local-workChanged).TotalSeconds>=3){
                    if(workingId!=next)workChanged=local;
                    workingId=next;
                }
                id=workingId;
            }
        }
        if(tone!=1)workingId=0;
        if(id==0 && (Smart||modes.Mode==10||modes.Mode==6)){
            id=6;
            if(lights.Rei && sceneAlign==SceneRules.PatternBase+2 && (Smart||modes.Mode==10))
                id=local.Second<30?7:16;
        }
        lightId=id;
        return lights.Cue(id,local.Hour);
    }
    string LightStatus(){
        if(!scenes.Lights)return "自动切换中 · 智能灯光已关闭";
        if(locked && lights.Lock)return "锁屏 · 氛围灯已调为黑色";
        if(lightId==0||sentLight.Fx==0)return "自动切换中";
        string name=LightSettings.Names[lightId];
        if(lightId==4 && (sentLight.Fx==1||sentLight.Fx==3)){
            if(mood.Intro)name="换歌";
            else if(mood.TrackBase)name="曲目配色";
            name+="  #"+sentLight.RGB.ToString("X6");
        }
        return "智能灯光  /  "+name+"  ·  "+LightSettings.Effects[sentLight.Fx-1]+"  ·  "+sentLight.Level+"%";
    }

    void EditLights(){
        if(editingLights||quitting||stopping)return;
        editingLights=true;
        try{ShowLightOptions();}
        catch(Exception err){MessageBox.Show(this,err.Message,"智能灯光");}
        finally{editingLights=false;}
    }
    void ShowLightOptions(){
        var draft=lights.Copy();
        using(var dlg=Dialog("PixelBar Pocket    /    智能灯光",474)){
            dlg.ClientSize=new Size(Px(506),Px(474));
            dlg.StartPosition=Visible?FormStartPosition.CenterParent:FormStartPosition.CenterScreen;
            int page=-1;
            var groups=new List<Control>[] {new List<Control>(),new List<Control>(),new List<Control>()};
            Action<Control,int,int,int,int> put=(c,x,y,w,h)=>{
                Add(dlg,c,x,y,w,h);if(page>=0)groups[page].Add(c);
            };
            Func<string,int,int,int,Label> label=(text,x,y,w)=>{
                var c=new Label{Text=text,TextAlign=ContentAlignment.MiddleLeft,ForeColor=ash};
                put(c,x,y,w,27);return c;
            };
            Func<string,int,int,int,Button> button=(text,x,y,w)=>{
                var c=new Button{Text=text,FlatStyle=FlatStyle.Flat,BackColor=panel,ForeColor=Color.White,Cursor=Cursors.Hand};
                c.FlatAppearance.BorderSize=0;put(c,x,y,w,34);return c;
            };
            Func<string,bool,int,int,int,CheckBox> check=(text,value,x,y,w)=>{
                var c=new CheckBox{Text=text,Checked=value,ForeColor=Color.White,Cursor=Cursors.Hand};
                put(c,x,y,w,29);return c;
            };
            Func<int,int,int,int,int,int,NumericUpDown> num=(value,lo,hi,x,y,w)=>{
                var c=new NumericUpDown{Minimum=lo,Maximum=hi,Value=value,BackColor=ink,ForeColor=bright,
                    TextAlign=HorizontalAlignment.Center,BorderStyle=BorderStyle.FixedSingle};
                put(c,x,y,w,28);return c;
            };
            var title=label("智能灯光",20,12,168);
            title.Font=new Font(Font.FontFamily,14,FontStyle.Bold);title.ForeColor=bright;
            var master=check("启用灯光联动",scenes.Lights,337,11,151);
            var tabs=new[]{button("时段与亮度",20,53,150),button("任务与待机",178,53,150),button("歌词配色",336,53,150)};
            page=0;
            var auto=check("按时段调节氛围灯",draft.Auto,20,100,196);
            var power=check("锁屏熄灯，解锁恢复",draft.Lock,258,100,227);
            var dayName=new[]{"凌晨","白天","傍晚","夜间"};
            var hours=new NumericUpDown[4];var levels=new NumericUpDown[4];
            label("时段",20,139,80);label("开始时间",129,139,128);label("亮度",304,139,100);
            for(int i=0;i<4;i++){
                int y=169+33*i;
                label(dayName[i],20,y,80).ForeColor=Color.White;
                hours[i]=num(draft.Hours[i],0,23,129,y,74);label("时",212,y,30);
                levels[i]=num(draft.Levels[i],20,100,304,y,92);levels[i].Increment=5;
                label("%",405,y,36);
            }
            label("固定亮度",20,310,93);
            var fixedValue=num(draft.Fixed,20,100,129,310,74);label("%",212,310,25);
            label("点阵屏色强度",255,310,112);
            var screen=num(draft.Screen,20,100,369,310,80);label("%",457,310,26);
            Action reflect=()=>{
                for(int n=0;n<4;n++)hours[n].Enabled=levels[n].Enabled=auto.Checked;
                fixedValue.Enabled=!auto.Checked;
            };
            auto.CheckedChanged+=delegate{reflect();};reflect();
            label("时段按本机时间循环。关闭自动调节后使用固定亮度。",20,354,468);
            label("点阵屏按原色比例调暗，100% 保留接管前的颜色。",20,381,468);
            page=1;
            var tasks=check("跟随 Codex 任务",draft.Tasks,20,100,217);
            var rei=check("绫波丽专属灯效",draft.Rei,258,100,210);
            page=2;
            var trackColors=check("换歌变色",draft.TrackColors,20,100,111);
            var words=check("原文和译文配色",draft.Words,133,100,154);
            label("间隔",298,100,55);
            var hold=num(draft.Hold,4,60,353,100,75);label("秒",439,100,40);
            for(int j=1;j<=2;j++){
                page=j;
                int[] ids=j==1?new[]{6,7,16,8,1,9,2,3,5}:new[]{4,10,11,12,13,14,15};
                var list=new ListBox{BackColor=ink,ForeColor=Color.White,BorderStyle=BorderStyle.None,
                    IntegralHeight=false,DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=Px(j==1?29:37)};
                foreach(int i in ids)list.Items.Add(LightSettings.Names[i]);
                put(list,20,145,177,262);
                list.DrawItem+=(o,e)=>{
                    if(e.Index<0)return;
                    int k=ids[e.Index];bool selected=(e.State&DrawItemState.Selected)!=0;
                    using(var b=new SolidBrush(selected?panel:ink))e.Graphics.FillRectangle(b,e.Bounds);
                    using(var b=new SolidBrush(Color.FromArgb(draft.RGB[k] | unchecked((int)0xff000000))))
                        e.Graphics.FillEllipse(b,Px(10),e.Bounds.Top+(e.Bounds.Height-Px(10))/2,Px(10),Px(10));
                    TextRenderer.DrawText(e.Graphics,LightSettings.Names[k],dlg.Font,
                        new Rectangle(Px(29),e.Bounds.Top,e.Bounds.Width-Px(30),e.Bounds.Height),selected?bright:Color.White,
                        TextFormatFlags.VerticalCenter|TextFormatFlags.Left);
                };
                label("灯效",216,144,63);
                var fx=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,BackColor=panel,ForeColor=Color.White};
                fx.Items.AddRange(LightSettings.Effects);put(fx,291,144,194,31);
                label("颜色",216,188,65);
                var color=button("",291,184,194);
                label("呼吸速度",216,231,111);
                var rate=num(3,1,10,362,231,123);
                var note=label("",216,263,272);
                TextBox kw=null;
                if(j==2){
                    label("触发词 · 用空格分隔",216,294,270);
                    kw=new TextBox{BackColor=ink,ForeColor=Color.White,Multiline=true,MaxLength=256,ScrollBars=ScrollBars.Vertical};
                    put(kw,216,324,269,83);
                }else{
                    label("绫波丽两种颜色每 30 秒交替。",216,315,272);
                    label("点击色块选色。部分动态灯效",216,351,272);
                    label("仅支持音箱自带的配色。",216,377,272);
                }
                bool loading=false;int id=ids[0];
                Action update=()=>{
                    var c=Color.FromArgb(draft.RGB[id] | unchecked((int)0xff000000));
                    color.BackColor=c;color.ForeColor=c.GetBrightness()>.56?Color.Black:Color.White;
                    color.Text="#"+draft.RGB[id].ToString("X6");
                    bool automatic=id==4 && trackColors.Checked;
                    bool builtin=fx.SelectedIndex!=0&&fx.SelectedIndex!=2;
                    color.Enabled=!builtin&&!automatic;
                    if(!color.Enabled){color.Text=builtin?"设备内置配色":"随曲目换色";color.BackColor=panel;}
                    rate.Enabled=fx.SelectedIndex==0;
                    note.Text=builtin?"内置配色 · 可调亮度":automatic?"关闭「换歌变色」可指定默认色":"呼吸和常亮支持自定义色";
                    list.Invalidate();
                };
                if(j==2)trackColors.CheckedChanged+=delegate{update();};
                list.SelectedIndexChanged+=delegate{
                    if(list.SelectedIndex<0)return;
                    loading=true;id=ids[list.SelectedIndex];fx.SelectedIndex=draft.Fx[id]-1;
                    rate.Value=draft.Rate[id];
                    if(kw!=null){kw.Enabled=id>=10;kw.Text=id>=10?draft.Keywords[id-10]:"没有歌词匹配时使用此灯效";}
                    loading=false;update();
                };
                fx.SelectedIndexChanged+=delegate{if(!loading){draft.Fx[id]=fx.SelectedIndex+1;update();}};
                rate.ValueChanged+=delegate{if(!loading)draft.Rate[id]=(int)rate.Value;};
                if(kw!=null)kw.TextChanged+=delegate{if(!loading&&id>=10)draft.Keywords[id-10]=kw.Text;};
                color.Click+=delegate{
                    using(var pick=new ColorDialog{FullOpen=true,Color=color.BackColor}){
                        if(pick.ShowDialog(dlg)==DialogResult.OK){draft.RGB[id]=pick.Color.ToArgb()&0xffffff;update();}
                    }
                };
                list.SelectedIndex=1;
            }
            page=-1;
            Action<int> select=n=>{
                for(int i=0;i<3;i++){
                    tabs[i].BackColor=i==n?bright:panel;tabs[i].ForeColor=i==n?ink:Color.White;
                    foreach(var c in groups[i])c.Visible=n==i;
                }
            };
            for(int i=0;i<3;i++){int n=i;tabs[i].Click+=delegate{select(n);};}
            select(0);
            var cancel=button("取消",216,424,100);cancel.DialogResult=DialogResult.Cancel;dlg.CancelButton=cancel;
            var save=button("保存并应用",324,424,162);save.BackColor=bright;save.ForeColor=ink;
            label("按键切走后恢复原灯效",20,427,190);
            save.Click+=delegate{
                for(int i=0;i<4;i++){draft.Hours[i]=(int)hours[i].Value;draft.Levels[i]=(int)levels[i].Value;}
                draft.Auto=auto.Checked;draft.Lock=power.Checked;draft.Fixed=(int)fixedValue.Value;draft.Screen=(int)screen.Value;
                draft.Tasks=tasks.Checked;draft.Rei=rei.Checked;draft.Words=words.Checked;draft.TrackColors=trackColors.Checked;draft.Hold=(int)hold.Value;
                try{draft.Save(LightSettings.PathName);scenes.Lights=master.Checked;scenes.Save();}
                catch(Exception err){MessageBox.Show(dlg,err.Message,"智能灯光");return;}
                lights=draft;mood=new LyricMood(lights);forceLights=true;lamp.Reset();dlg.DialogResult=DialogResult.OK;
            };
#if POCKET_TEST
            dlg.Opacity=0;
            dlg.Shown+=delegate{
                for(int i=0;i<3;i++){
                    select(i);dlg.PerformLayout();
                    using(var bmp=new Bitmap(dlg.Width,dlg.Height)){
                        dlg.DrawToBitmap(bmp,new Rectangle(0,0,bmp.Width,bmp.Height));
                        bmp.Save(Path.Combine(Path.GetTempPath(),"Pocket-Lights"+i+".png"),System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
                dlg.DialogResult=DialogResult.Cancel;
            };
#endif
            if(dlg.ShowDialog(Visible?this:null)==DialogResult.OK){SceneButtons();Schedule();RefreshPreview();}
        }
    }
}
