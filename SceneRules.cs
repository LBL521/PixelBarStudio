using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Windows.Media;

enum SceneKind { Wallpaper, Lyrics, Working, Done, Aborted, Shutdown, Welcome }
sealed class SceneRules {
    public static readonly string[] Names={"","月下鸟居","绫波丽","星轨魔女","霓音歌姬","白兔信使","流光机师","潮汐精灵"};
    public static readonly string[] Priorities={"音乐优先","任务优先","只提醒完成","只看音乐","只看任务"};
    public const int PatternBase=20;
    public const int Animated=4;
    public static readonly string[] VerseStyles={"常显原文","常显译文","跟随动效","仅看歌名","原生换句"};
    public int Idle=2,Priority=0,VerseStyle=Animated;
    public bool SpeakerKey=true;
    public bool Online {get{return VerseStyle!=3;}}
    public bool Lights=true;
    public string Greeting="欢迎回来";
    public static string ArtPath(string dir,int id){
        return Path.Combine(id==2?dir:Path.Combine(dir,"角色动态图"),Names[id]+".png");
    }
    public static int FrameMs(int id){return id==1?150:200;}
    public static int Slot(int id){return id==1?3:Bar.Slots[id-2];}
    public SceneKind Decide(bool shutdown,bool welcome,int pose,bool playing){
        if(shutdown)return SceneKind.Shutdown;
        if(playing && (Priority==0||Priority==3))return SceneKind.Lyrics;
        if(welcome)return SceneKind.Welcome;
        if(Priority==3)pose=0;
        if(Priority==4)playing=false;
        if(pose==2)return SceneKind.Done;
        if(pose==3)return SceneKind.Aborted;
        if(pose==1 && Priority!=2 && (!playing||Priority==1))return SceneKind.Working;
        if(playing)return SceneKind.Lyrics;
        return SceneKind.Wallpaper;
    }
    public static int Tone(SceneKind scene){
        switch(scene){
            case SceneKind.Working:return 1;
            case SceneKind.Done:return 2;
            case SceneKind.Aborted:return 3;
            case SceneKind.Lyrics:return 4;
            case SceneKind.Shutdown:return 5;
            default:return 0;
        }
    }
    static string Settings {get{return Path.Combine(Path.GetDirectoryName(AgentPreferences.FileName),"scenes.txt");}}
    public static SceneRules Load(){
        var r=new SceneRules();
        try{
            if(File.Exists(Settings)){
                var rows=File.ReadAllLines(Settings);int p,i;
                if(rows.Length>=4 && int.TryParse(rows[0],out p)&&p>=0&&p<Priorities.Length&&int.TryParse(rows[1],out i)&&i>=0&&i<=7){
                    r.Priority=p;r.Idle=i;r.Lights=rows[2]=="1";
                    if(rows[3]==""||AgentPreferences.Valid(rows[3]))r.Greeting=rows[3];
                    int style;
                    if(rows.Length>4 && int.TryParse(rows[4],out style)&&style>=0&&style<VerseStyles.Length)r.VerseStyle=style;
                    if(rows.Length>5)r.SpeakerKey=rows[5]!="0";
                }
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return r;
    }
    public void Save(){
        Directory.CreateDirectory(Path.GetDirectoryName(Settings));
        File.WriteAllLines(Settings,new[]{Priority.ToString(),Idle.ToString(),Lights?"1":"0",Greeting,VerseStyle.ToString(),SpeakerKey?"1":"0"},Encoding.UTF8);
    }
}
