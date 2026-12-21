using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

sealed class AmbienceOptions {
    public int Mode,Area,From=0x54dffc,To=0x9870ff,Period=18;
    public bool MusicOnly=true,Alerts=true;
    public string Monitor="";
    public static readonly string[] Names={"换歌与歌词","鼓点律动","专辑配色","沉浸音乐","柔和音乐","屏幕取色",
        "零号机","赛博东京","月下鸟居","深海","落日","极光","电竞","阅读","自定义渐变"};
    public static readonly string[] Regions={"全屏","底部","两侧"};
    public static readonly int[][] Themes={
        new[]{0x67dbff,0xcdeeff,0xab82ff}, new[]{0xff349d,0x9122ff,0x008aff}, new[]{0xd32d41,0xff782a,0xe2ca9a},
        new[]{0x145be4,0x00bcee,0x00d3a6},new[]{0xffcd52,0xff6832,0xe23555},new[]{0x2effad,0x12c8ff,0x8b4aff},
        new[]{0xff174e,0x9504ff,0x006aff},new[]{0xffb878,0xffb878,0xffb878}
    };
    public AmbienceOptions Copy(){return (AmbienceOptions)MemberwiseClone();}
    public bool Valid(){return Mode>=0&&Mode<Names.Length&&Area>=0&&Area<3&&Period>=6&&Period<=120&&
        From>=0&&To>=0&&From<=0xffffff&&To<=0xffffff&&Monitor!=null&&Monitor.Length<=256;}
    public static string FileName{get{return Path.Combine(Path.GetDirectoryName(AgentPreferences.FileName),"ambience.json");}}
    public static AmbienceOptions Load(string path){
        try{
            if(File.Exists(path)&&new FileInfo(path).Length<4096){
                var a=new JavaScriptSerializer().Deserialize<AmbienceOptions>(File.ReadAllText(path,Encoding.UTF8));
                if(a!=null&&a.Valid())return a;
            }
        }catch(Exception){}
        return new AmbienceOptions();
    }
    public void Save(string path){
        if(!Valid())throw new IOException("请检查灯效参数。");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string tmp=path+".tmp";
        File.WriteAllText(tmp,new JavaScriptSerializer().Serialize(this),Encoding.UTF8);
        if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
    }
    public int Gradient(double seconds){
        double cycle=seconds/(Mode==12?6:Period);
        if(Mode==14)return Tint.Mix(From,To,.5-.5*Math.Cos(2*Math.PI*cycle));
        int[] colors=Themes[Mode-6];double p=(cycle-Math.Floor(cycle))*colors.Length;
        int idx=(int)p;
        return Tint.Mix(colors[idx],colors[(idx+1)%colors.Length],.5-.5*Math.Cos((p-idx)*Math.PI));
    }
}

sealed class AmbientEngine : IDisposable {
    readonly Sampler sampler=new Sampler();
    readonly System.Diagnostics.Stopwatch clock=System.Diagnostics.Stopwatch.StartNew();
    Task<int[]> pending;
    string coverKey,requested;
    int[] cover;
    long retryAt;
    int tries;
    public string Status="";
    public int Current;
    public bool IsDynamic{get{return Current!=0;}}
    public bool Sampling{get{return sampler.Running;}}
    public void Pause(){
        Current=0;Status="";sampler.Request(0);
    }
    public void Dispose(){sampler.Dispose();}
    void Cover(Track song){
        string key=song==null?null:song.Key;
        if(coverKey!=key){coverKey=key;cover=null;tries=0;retryAt=0;}
        if(pending!=null&&pending.IsCompleted){
            try{var value=pending.GetAwaiter().GetResult();if(requested==key)cover=value;}catch(Exception){}
            pending=null;
        }
        if(cover!=null||song==null||pending!=null||song.Thumbnail==null||tries>=3||clock.ElapsedMilliseconds<retryAt)return;
        requested=key;tries++;retryAt=clock.ElapsedMilliseconds+5000;
        var thumb=song.Thumbnail;
        pending=Task.Run(async delegate{
            try{return await NowPlaying.Palette(thumb).ConfigureAwait(false);}catch(Exception){return null;}
        });
    }
    public static int Effect(int style,AmbienceOptions o,int fallback,int[] art,int screen,double t,float beat){
        if(style==5)return screen>=0?screen:fallback;
        if(style>=6)return o.Gradient(t);
        if(style==1)return Tint.Mix(0x225aff,0xff365b,beat);
        if(style==4)return Tint.Mix(fallback,0x82ddff,.38+.32*Math.Cos(t*.32));
        int a=art==null?fallback:art[0],b=art==null?0x38dff2:art[1];
        if(style==2)return art==null?fallback:Tint.Mix(a,b,.32-.32*Math.Cos(t*.45));
        return Tint.Mix(Tint.Mix(a,fallback,.36),b,beat*.92);
    }
    public LightCue Resolve(AmbienceOptions o,LightCue basis,int brightness,bool playing,Track song){
        Current=o.Mode;
        if(Current==0||Current<=4&&o.MusicOnly&&!playing){Pause();return basis;}
        int sensor=Current==5?2:Current==1||Current==3?1:0;
        sampler.Request(sensor,o.Monitor,o.Area);
        bool album=Current==2||Current==3;
        if(album)Cover(song);
        int fallback=basis.Fx==0?0x68baff:basis.RGB;
        int rgb=Effect(Current,o,fallback,cover,sampler.RGB,clock.Elapsed.TotalSeconds,sampler.Beat);
        Status=AmbienceOptions.Names[Current];
        if(album&&cover==null)Status+=pending!=null?" · 读取封面":" · 无封面，使用场景色";
        if(sensor!=0&&sampler.Info!="")Status+=" · "+sampler.Info;
        return new LightCue(3,rgb,brightness);
    }
}

sealed partial class Pocket {
    readonly AmbientEngine ambience=new AmbientEngine();
    AmbienceOptions options=AmbienceOptions.Load(AmbienceOptions.FileName);
    AmbienceOptions audition,previousStyle;
    AmbienceOptions CurrentStyle{get{return audition??options;}}
    bool CanTry{get{return active&&!speakerPaused&&!locked&&!Timed&&scenes.Lights&&!lamp.Manual&&lightFailures<3&&!stopping&&!quitting;}}
    void Trial(AmbienceOptions value){
        if(value==null&&audition==null)return;
        audition=value;
        themeDirty=forceLights=true;
        ambience.Pause();
        if(!quitting&&!stopping){Schedule();if(active)RefreshPreview();}
    }
    DateTime alertEnd,lightNext,lightRetry;
    int alerted,lightFailures;
    bool themeDirty;
    LightCue ComputeCue(int tone,DateTime local,DateTime utc){
        var basis=ResolveLight(tone,local);
        if(!scenes.Lights||locked||Timed||lamp.Manual||lightFailures>=3){
            ambience.Pause();return basis;
        }
        if(audition==null&&Smart&&options.Alerts&&lights.Tasks&&scenes.Priority!=3&&tone==4){
            int notice=activity.Pose==1&&activity.Phase==9?9:activity.Pose==2?2:activity.Pose==3?3:0;
            if(notice!=alerted){alerted=notice;alertEnd=utc.AddSeconds(5);}
            if(notice!=0&&utc<alertEnd){
                ambience.Pause();lightId=notice;return lights.Cue(notice,local.Hour);
            }
        }else alerted=0;
        var track=(Smart||modes.Mode==1)?music.Song:null;
        var cue=ambience.Resolve(CurrentStyle,basis,lights.Bright(local.Hour),tone==4,track);
        if(ambience.IsDynamic&&!themeDirty&&cue.Fx==sentLight.Fx&&cue.Level==sentLight.Level&&prevTone==tone&&
            (utc<lightNext||Tint.Difference(sentLight.RGB,cue.RGB)<9))return sentLight;
        return cue;
    }
    string StudioStatus(){
        if(!ambience.IsDynamic)return LightStatus();
        return ambience.Status+"   /   "+sentLight.Level+"%";
    }
    void SaveStyle(AmbienceOptions draft){
        try{draft.Save(AmbienceOptions.FileName);}
        catch(Exception e){System.Windows.Forms.MessageBox.Show(this,e.Message,"灯光设置");return;}
        audition=null;
        if(options.Mode!=draft.Mode||options.Period!=draft.Period||options.Monitor!=draft.Monitor||
           options.Area!=draft.Area||options.From!=draft.From||options.To!=draft.To||options.MusicOnly!=draft.MusicOnly)
            previousStyle=options;
        options=draft;themeDirty=true;forceLights=true;lightFailures=0;lightRetry=DateTime.MinValue;
        ambience.Pause();UpdateStyle();Schedule();RefreshPreview();
    }
}
