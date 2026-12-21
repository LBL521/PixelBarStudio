using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Windows.Media.Control;
using Windows.Foundation;

static partial class NowPlaying {
    static GlobalSystemMediaTransportControlsSessionManager manager;
    static async Task<T> Read<T>(IAsyncOperation<T> op){
        var info=(IAsyncInfo)op;
        try {
            for(int i=0;i<50 && info.Status==AsyncStatus.Started;i++)await Task.Delay(40).ConfigureAwait(false);
            if(info.Status==AsyncStatus.Started){info.Cancel();throw new TimeoutException();}
            return op.GetResults();
        } finally {if(info.Status!=AsyncStatus.Started)info.Close();}
    }
    public static async Task<string> Get(){
        try{
            if(manager==null)manager=await Read(GlobalSystemMediaTransportControlsSessionManager.RequestAsync()).ConfigureAwait(false);
            var session=manager.GetCurrentSession();
            if(session==null)return "等待播放音乐";
            var info=session.GetPlaybackInfo();
            if(info==null || info.PlaybackStatus!=GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                return "播放已暂停";
            var meta=await Read(session.TryGetMediaPropertiesAsync()).ConfigureAwait(false);
            string title=meta.Title??"";
            if(String.IsNullOrWhiteSpace(title))return "播放器未提供标题";
            return String.IsNullOrWhiteSpace(meta.Artist)?title:title+"  /  "+meta.Artist;
        }catch{manager=null;return "媒体信息暂不可用";}
    }
}

sealed class PocketModes {
    [StructLayout(LayoutKind.Sequential)] struct InputTime{public uint size,ticks;}
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref InputTime value);
    public static readonly string[] Names={"桌面猫","正在播放","专注时钟","抽签盒","掷骰子","电脑状态","Codex 联动","自定义文字","像素画","智能场景","角色壁纸"};
    public static readonly string[] Hints={
        "离开键鼠 2 分钟后小猫会打盹，回来时它会打招呼。",
        "自动向网易云查询匹配的歌曲编号。拖动后可手动校准。",
        "专注结束后自动休息 5 分钟，休息结束后停止计时。",
        "每行一个选项。保存清单后，再抽一次就会使用新内容。",
        "两颗六面骰，一颗定输赢的二十面骰，或者抛枚硬币。",
        "每 5 秒读取 CPU 和内存占用，同时显示本地时间。",
        "电脑显示敲键盘的小猫和烟花，音箱显示动态字符。",
        "支持静态对齐和滚动。转成像素后可在画布中编辑。",
        "预览不写入音箱。手绘、导出和上传请打开画布编辑器。",
        "完成或中止时提示 18 秒，随后自动回到音乐或壁纸。",
        "调用音箱已有图案，切换不会重新写入动画。"};
    public static readonly string Deck=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"抽签盒.txt");
    public int Mode;
    readonly Stats stats=new Stats();
    readonly Random rng=new Random();
    public bool Counting,Paused;
    public int FocusMinutes=25;
    DateTime end,reactUntil=DateTime.MinValue;
    TimeSpan left;
    string reaction="",choice="",dice="";
    bool wasIdle;
    int treats;
    public string Title="";
    public void Pet(int action,DateTime utc){
        if(action==0){
            treats++;
            reaction="(=^o^=)  小鱼干 x"+treats;
        }else if(action==1)reaction="(=^.^=)  呼噜呼噜";
        else reaction="(=O.O=)  追到光点啦";
        reactUntil=utc.AddSeconds(8);
    }
    public string Cat(DateTime utc,uint idle){
        if(idle>=120000){wasIdle=true;return "(-.-) z Z   "+utc.ToLocalTime().ToString("HH:mm");}
        if(wasIdle){wasIdle=false;reaction="(=^o^=)  欢迎回来";reactUntil=utc.AddSeconds(8);}
        if(utc<reactUntil)return reaction;
        var local=utc.ToLocalTime();
        var face=new[]{"(=^.^=)","(=o.o=)","(=^.^=)","(=-.-=)"}[local.Second/15];
        return face+"   "+local.ToString("HH:mm")+"   "+(local.Hour<6?"夜猫子":local.Hour<12?"早上好":local.Hour<18?"下午好":"晚上好");
    }
    static uint Idle(){
        var t=new InputTime{size=8};
        return GetLastInputInfo(ref t)?unchecked((uint)Environment.TickCount-t.ticks):0;
    }
    public void Start(int minutes,DateTime utc){
        FocusMinutes=minutes;Counting=true;Paused=false;end=utc.AddMinutes(minutes);
    }
    public void Toggle(DateTime utc){
        if(!Counting){Start(FocusMinutes,utc);return;}
        if(Paused)end=utc+left;else left=end-utc;
        Paused=!Paused;
    }
    public string Clock(DateTime utc){
        if(!Counting)return "准备专注   "+FocusMinutes+" 分钟";
        double s=(Paused?left:end-utc).TotalSeconds;
        if(s<=-300){Counting=Paused=false;return "休息结束  干得好";}
        bool rest=s<=0;
        int remaining=(int)Math.Ceiling(rest?s+300:s);
        var label=Paused?"已暂停":rest?"休息":"专注";
        int filled=Math.Max(0,Math.Min(8,8- (int)Math.Ceiling(8.0*remaining/(rest?300:FocusMinutes*60))));
        return String.Format("{0} {1:00}:{2:00} [{3}{4}]",label,remaining/60,remaining%60,new string('=',filled),new string('-',8-filled));
    }
    public void Pick(){
        if(!File.Exists(Deck))File.WriteAllLines(Deck,new[]{"散步五分钟","泡一杯茶","放首喜欢的歌","伸个懒腰","看看窗外","给猫一条小鱼干"},Encoding.UTF8);
        if(new FileInfo(Deck).Length>65536)throw new IOException("抽签清单超过 64 KB。");
        var all=File.ReadAllLines(Deck,Encoding.UTF8).Select(s=>s.Trim()).Where(s=>s.Length>0).Distinct().ToArray();
        if(all.Length==0)throw new IOException("请在抽签盒里写下至少一个选项。");
        var choices=all.Length==1?all:all.Where(s=>s!=choice).ToArray();
        choice=choices[rng.Next(choices.Length)];
    }
    public void Roll(int which){
        if(which==0){
            int x=rng.Next(1,7),y=rng.Next(1,7);
            dice=String.Format("[ {0} ] + [ {1} ] = {2}",x,y,x+y);
        }else if(which==1){
            int n=rng.Next(1,21);
            dice="D20   [ "+n+" ]"+(n==20?"  大成功":n==1?"  大失败":"");
        }else dice=rng.Next(2)==0?"硬币   /   正面":"硬币   /   反面";
    }
    public string Line(DateTime utc){
        switch(Mode){
            case 0:return Cat(utc,Idle());
            case 1:return Title.Length==0?"正在读取播放器":Title;
            case 2:return Clock(utc);
            case 3:return choice.Length==0?"今天做什么？":choice;
            case 4:return dice.Length==0?"[ ? ]    [ ? ]":dice;
            default:return stats.Read();
        }
    }
    public static string Clean(string s){
        var text=Bar.Fit(s.Replace('\n',' ').Replace('\r',' ').Trim());
        return string.IsNullOrWhiteSpace(text)?"...":text;
    }
}

// Only native text is sent. Yield to physical buttons or another controller
// if the mode, text or screen color has changed since our last write.
sealed partial class PocketDisplay {
    Bar.Backup original,expected;
    public bool Owned {get{return original!=null;}}
    static bool Same(Bar.Backup a,Bar.Backup b){
        return a.state.Skip(1).SequenceEqual(b.state.Skip(1)) && a.text.SequenceEqual(b.text);
    }
    bool detached;
    // Keep a previous backup only if the same caption is still present on reconnect.
    public void Detach(){detached=true;}
    public void CancelDetached(){if(detached)Clear();}
    void Clear(){intensity=100;detached=false;savedCue=null;original=expected=null;}
    int intensity=100;
    public bool Apply(string line,int align=1,int level=100){
        using(var bar=new Bar()){
            if(!Apply(bar,line,align))return false;
            if(line!=null&&Owned&&level!=intensity)SetIntensity(bar,level);
            return true;
        }
    }
    internal void SetIntensity(Bar bar,int level){
        if(!Owned||level<20||level>100)throw new ArgumentOutOfRangeException();
        var s=original.state;
        var c=System.Windows.Media.Color.FromRgb((byte)(s[1]*level/100),(byte)(s[2]*level/100),(byte)(s[3]*level/100));
        if(!Same(expected,bar.Save()))throw new IOException("屏幕已手动切换。");
        bar.Paint(c);
        expected=bar.Save();intensity=level;
    }
    public bool Apply(Bar bar,string line,int align=1){
        External=null;
        var now=bar.Save();
        if(detached){
            if(Owned && !Same(now,expected))Clear();
            detached=false;
        }
        if(Owned && !Same(now,expected)){YieldScreen(bar,now.state);return false;}
        bool native=line!=null && align>=Native && align<SceneRules.PatternBase;
        if(Owned && native!=Overlay){
            if(Overlay)RestoreOverlay(bar);
            else if(!Apply(bar,null))return false;
            if(line==null)return true;
            now=bar.Save();
        }
        if(native)return SendOverlay(bar,line,align-Native);
        if(!Owned){original=now;expected=now;}
        if(line==null){
            if(!Same(original,now)){
                bar.Restore(original);
                if(!Same(bar.Save(),original))throw new IOException("请检查音箱是否已恢复原显示。");
            }
            Clear();return true;
        }
        if(align>SceneRules.PatternBase && align<=SceneRules.PatternBase+7){
            int cat=align-SceneRules.PatternBase,slot=SceneRules.Slot(cat);
            if(now.state[5]!=1 || now.state[6]!=cat || now.state[7]!=slot)bar.Pattern(cat,slot);
            expected=bar.Save();
            if(expected.state[5]!=1||expected.state[6]!=cat||expected.state[7]!=slot){Clear();return false;}
            return true;
        }
        try {
            bar.Caption(line,align);
            var got=bar.Save();
            if(got.state[5]!=2 || got.state[6]!=(align==3?1:0) || got.state[7]!=(align==3?1:align) ||
               !got.text.Skip(4).SequenceEqual(Encoding.UTF8.GetBytes(line))){
                Clear();return false;
            }
            expected=got;
        }catch{
            // A failed write can leave the screen in text mode before the text arrives.
            try{
                var after=bar.Save();
                if(after.state[5]==2 && after.state[6]==(align==3?1:0) && after.state[7]==(align==3?1:align) &&
                   (after.text.SequenceEqual(now.text) || after.text.Skip(4).SequenceEqual(Encoding.UTF8.GetBytes(line))))
                    expected=after;
            }catch{}
            throw;
        }
        return true;
    }
}
