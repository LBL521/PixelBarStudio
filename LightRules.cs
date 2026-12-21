using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Media;

struct LightCue {
    public int Fx,RGB,Level,Speed;
    public LightCue(int fx,int rgb,int level,int speed=3){Fx=fx;RGB=rgb;Level=level;Speed=speed;}
    public bool Same(LightCue b){return Fx==b.Fx && RGB==b.RGB && Level==b.Level && Speed==b.Speed;}
    public static LightCue Dark{get{return new LightCue(3,0,20);}}
}

sealed class LightSettings {
    public static readonly string[] Names={"","执行任务","任务完成","失败 / 中止","音乐默认","关机计时","普通待机","绫波丽 · 冰蓝","思考中","等待确认",
        "爱意","孤独","星夜","晴天","热烈","海风","绫波丽 · 淡紫"};
    public static readonly string[] Effects={"呼吸","潮汐","常亮","波纹","流光","动态"};
    public bool Tasks=true,Words=true,Rei=true,Auto=true,Lock=true,TrackColors=true;
    public int Fixed=60,Screen=100,Hold=8;
    public int[] Hours={0,7,18,22},Levels={20,80,60,40};
    public int[] RGB={0,0x3695ff,0x43eb91,0xff495c,0xb179fa,0xff9945,0x72d8ff,0x67d9ff,0x945aff,0xffbe36,
        0xff81ac,0x355cfa,0x8270ff,0xffb334,0xff4d31,0x25e5c2,0xbe9aff};
    public int[] Fx={0,5,3,1,3,3,1,1,1,1,3,3,3,3,3,3,1};
    public int[] Rate={0,5,5,8,4,4,2,2,4,8,3,3,3,3,3,3,2};
    public string[] Keywords={
        "爱你 喜欢 拥抱 心动 亲吻 浪漫 深爱 想你 恋爱 love loving kiss heart darling baby hug",
        "孤独 孤单 难过 哭泣 眼泪 悲伤 寂寞 分手 遗憾 心碎 离开 lonely alone tears sad cry goodbye broken heartbreak",
        "月亮 月光 星空 夜晚 深夜 星星 黑夜 星辰 夜空 moon night star stars midnight starlight moonlight",
        "阳光 希望 清晨 日出 太阳 明天 晨曦 温暖 sun sunshine sunrise hope morning tomorrow golden",
        "愤怒 燃烧 烈火 火焰 战斗 怒火 疯狂 fire burning burn fight rage anger flame flames wild",
        "大海 海浪 海风 自由 海洋 浪花 蓝天 微风 远航 海边 ocean waves sea wind breeze free freedom tide blue"};
    public LightSettings Copy(){
        var j=new JavaScriptSerializer();return j.Deserialize<LightSettings>(j.Serialize(this));
    }
    public int Bright(int hour){
        if(!Auto)return Fixed;
        for(int i=3;i>=0;i--)if(hour>=Hours[i])return Levels[i];
        return Levels[3];
    }
    public LightCue Cue(int id,int hour){
        return id==0?new LightCue():new LightCue(Fx[id],RGB[id],Bright(hour),Rate[id]);
    }
    public void Validate(){
        if(Hours.Length!=4||Levels.Length!=4||Hours.Any(x=>x<0||x>23)||Hours.Distinct().Count()!=4||
           !Hours.SequenceEqual(Hours.OrderBy(i=>i)))throw new IOException("四个起始小时要从早到晚排列，不能重复。");
        if(Fixed<20||Fixed>100||Levels.Any(x=>x<20||x>100)||Screen<20||Screen>100||Hold<4||Hold>60||
           RGB.Length!=Names.Length||Fx.Length!=Names.Length||Rate.Length!=Names.Length||
           RGB.Any(x=>x<0||x>0xffffff)||Fx.Skip(1).Any(x=>x<1||x>6)||Rate.Skip(1).Any(x=>x<1||x>10)||
           Keywords.Length!=6||Keywords.Any(x=>x==null||x.Length>256))throw new IOException("灯光设置超出范围。");
    }
    public static string PathName {get{return Path.Combine(Path.GetDirectoryName(AgentPreferences.FileName),"lights.json");}}
    public static LightSettings Load(string path){
        try{
            if(File.Exists(path)&&new FileInfo(path).Length<32768){
                var p=new JavaScriptSerializer().Deserialize<LightSettings>(File.ReadAllText(path,Encoding.UTF8));
                p.Validate();return p;
            }
        }catch(Exception){}
        return new LightSettings();
    }
    public void Save(string path){
        Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string tmp=path+".tmp";
        File.WriteAllText(tmp,new JavaScriptSerializer().Serialize(this),Encoding.UTF8);
        if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
    }
}

// Score full original and translated lines once. Paging or repeating a cue is not another vote.
sealed class LyricMood {
    readonly string[][] words;
    string song,last,translated;
    int current=4,pending,count;
    DateTime changed,hit;
    public LyricMood(LightSettings settings){
        words=settings.Keywords.Select(s=>Regex.Split(s.Trim().ToLowerInvariant(),@"[\s,，、;；]+")
            .Where(x=>x.Length>0).Distinct().ToArray()).ToArray();
    }
    static bool Latin(char x){return x>='a'&&x<='z';}
    static bool Contains(string line,string term){
        for(int pos=0;(pos=line.IndexOf(term,pos,StringComparison.Ordinal))>=0;pos++){
            int end=pos+term.Length;
            if(Latin(term[0])&&pos>0&&Latin(line[pos-1]))continue;
            if(Latin(term[term.Length-1])&&end<line.Length&&Latin(line[end]))continue;
            return true;
        }
        return false;
    }
    internal int Classify(string line){
        line=line.ToLowerInvariant();
        int best=0,result=4;
        for(int i=0;i<words.Length;i++){
            int n=0;foreach(string w in words[i])if(Contains(line,w))n++;
            if(n>best){best=n;result=10+i;}
        }
        return result;
    }
    // Use the last sent color for contrast, even when two songs share a lyric theme.
    static readonly int[] Palette={0x00edcf,0xff6438,0x407aff,0xffc124,0xc058ff,0x49ee60,0xff3684};
    int paletteIndex=-1;
    long trackId;
    DateTime introUntil;
    bool wasBreathing;
    public bool Intro,TrackBase;
    static int Distance(int a,int b){
        int r=(a>>16)-(b>>16),g=((a>>8)&255)-((b>>8)&255),blue=(a&255)-(b&255);
        return r*r+g*g+blue*blue;
    }
    public LightCue Music(Track track,LyricPage page,DateTime now,LightSettings settings,LightCue previous,out int id){
        string key=track.Key;
        if(key!=song || (track.Id>0 && trackId>0 && track.Id!=trackId)){
            song=null;trackId=track.Id;
            int next=(paletteIndex+1)%Palette.Length;
            for(int i=0;i<Palette.Length-1 && Distance(Palette[next],previous.RGB)<180*180;i++)
                next=(next+1)%Palette.Length;
            paletteIndex=next;
            wasBreathing=previous.Fx==1;
            introUntil=now.AddSeconds(5);
        }else if(track.Id>0)trackId=track.Id;
        // Keep matching full lines during the intro so early keywords are not lost.
        id=Choose(key,settings.Words?page:null,now,settings.Hold);
        Intro=settings.TrackColors && now<introUntil && now>=introUntil.AddSeconds(-5);
        TrackBase=settings.TrackColors && !Intro && id==4;
        if(Intro){
            // Brief steady contrast when rapidly skipping between breathing intros.
            int effect=wasBreathing && now<introUntil.AddSeconds(-4)?3:1;
            return new LightCue(effect,Palette[paletteIndex],settings.Bright(now.Hour),6);
        }
        var result=settings.Cue(id,now.Hour);
        if(TrackBase && (result.Fx==1||result.Fx==3))result.RGB=Palette[paletteIndex];
        return result;
    }
    public int Choose(string key,LyricPage cue,DateTime now,int hold){
        if(key!=song){song=key;last=translated=null;current=4;pending=count=0;changed=hit=DateTime.MinValue;}
        if(cue!=null && (last!=cue.Original||translated!=cue.Translation)){
            last=cue.Original;translated=cue.Translation;
            int idea=Classify(last+" "+translated);
            if(idea!=4){
                hit=now;
                if(idea==current){pending=count=0;}
                else if(current==4){current=idea;changed=now;pending=count=0;}
                else if(pending==idea)count++;
                else{pending=idea;count=1;}
            }
        }
        if((now-hit).TotalSeconds>Math.Max(22,hold)){current=4;pending=count=0;}
        else if(count>=2&&(now-changed).TotalSeconds>=hold){current=pending;pending=count=0;changed=now;}
        return current;
    }
}

// Each A160 effect owns its own settings bank. Restore changed banks, active one last.
sealed class SceneLamp {
    byte[] original,expected;
    readonly bool[] touched=new bool[7];
    bool manual;
    public bool Owned{get{return original!=null;}}
    public bool Manual{get{return manual;}}
    public void Reset(){manual=false;}
    public void Forget(){manual=false;original=expected=null;Array.Clear(touched,0,touched.Length);}
    static bool Same(byte[] a,byte[] b){return a.Take(42).SequenceEqual(b.Take(42));}
    static LightCue Read(byte[] raw,int fx){
        int p=2+6*(fx-1);
        return new LightCue(fx,(raw[p+1]<<16)|(raw[p+2]<<8)|raw[p+3],raw[p+4],fx==1?raw[p+5]:1);
    }
    static bool Custom(int fx){return fx==1||fx==3;}
    void Write(Bar bar,byte[] before,LightCue cue){
        var saved=Read(before,cue.Fx);
        if(!Custom(cue.Fx))cue.RGB=saved.RGB;
        if(cue.Fx!=1)cue.Speed=1;
        if(before[1]==cue.Fx&&saved.Same(cue)){expected=before;return;}
        touched[cue.Fx]=true;
        var c=Color.FromRgb((byte)(cue.RGB>>16),(byte)(cue.RGB>>8),(byte)cue.RGB);
        try{bar.Lighting(cue.Fx,c,cue.Level,cue.Speed);}
        finally{expected=bar.Lamp();}
    }
    public void Apply(Bar bar,LightCue cue){
        if(manual||(!Owned&&cue.Fx==0))return;
        var before=bar.Lamp();
        if((expected!=null&&!Same(before,expected))||before[41]!=1||(!Owned&&before[1]!=3)){
            Forget();manual=true;return;
        }
        if(original==null)original=before;
        if(cue.Fx!=0){
            var slot=Read(original,cue.Fx);
            if(slot.Level<20||slot.Level>100||slot.Speed<1||slot.Speed>10)cue.Fx=3;
            Write(bar,before,cue);return;
        }
        for(int i=1;i<=6;i++)if(touched[i]&&i!=original[1]){
            Write(bar,before,Read(original,i));before=expected;touched[i]=false;
        }
        Write(bar,before,Read(original,original[1]));Forget();
    }
    public void Set(LightCue cue){
        if(!Owned&&cue.Fx==0)return;
        using(var bar=new Bar())Apply(bar,cue);
    }
    public void Release(){Set(new LightCue());}
}
