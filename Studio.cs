using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

sealed partial class Studio {
    readonly Window w;
    readonly Image image;
    readonly TabControl tabs;
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(50)};
    readonly Stats stats=new Stats();
    readonly Stopwatch song=new Stopwatch();
    long shift;
    Lyrics lyrics;
    Bar.Backup saved;
    bool busy;
    int mode; // 0 manual, 1 computer, 2 lyrics
    string last="",meter="";
    DateTime nextTick=DateTime.MinValue, nextSend=DateTime.MinValue;
    readonly int[] speeds={100,150,200,250,400,500,750,1000};
    T Get<T>(string id) where T:class {return (T)w.FindName(id);}
    TextBox Box(string id){return Get<TextBox>(id);}
    Button Btn(string id){return Get<Button>(id);}
    ComboBox Combo(string id){return Get<ComboBox>(id);}
    int Index(string id){return Combo(id).SelectedIndex;}
    void Say(string id,string s){Get<TextBlock>(id).Text=s;}
    void Info(string s){Say("status",s);}
    void Fill(string id,int index,params string[] names){
        Combo(id).ItemsSource=names;Combo(id).SelectedIndex=index;
    }
    void On(string id,Action action){
        Btn(id).Click+=delegate{try{action();}catch(Exception ex){Info(ex.Message);}};
    }
    bool Yes(string msg){return MessageBox.Show(w,msg,"PixelBar Studio",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;}
    static Color Hex(string text){
        if(!System.Text.RegularExpressions.Regex.IsMatch(text,"^#[0-9A-Fa-f]{6}$")) throw new FormatException("请输入 # 加六位十六进制颜色值。");
        return (Color)ColorConverter.ConvertFromString(text);
    }
    void Pick(string id){
        using(var d=new System.Windows.Forms.ColorDialog{FullOpen=true}){
            try{var c=Hex(Box(id).Text);d.Color=System.Drawing.Color.FromArgb(c.R,c.G,c.B);}catch(FormatException){}
            if(d.ShowDialog()==System.Windows.Forms.DialogResult.OK)Box(id).Text=string.Format("#{0:X2}{1:X2}{2:X2}",d.Color.R,d.Color.G,d.Color.B);
        }
    }
    string Summary(byte[] s){
        return s[5]==2?"自定义文字":s[6]==0?"时钟":s[6]==8?"频谱":"场景 "+s[6]+" / "+s[7];
    }
    void ShowVolume(int value){Say("volume",value+" / 16");Draw();}
    void ShowEq(int number){
        int i=Array.IndexOf(Bar.Eqs,(byte)number);
        if(i>=0)Combo("eq").SelectedIndex=i;
        Say("eqNow","当前音效   "+(i<0?"编号 "+number:Bar.EqNames[i]));
    }
    async Task<bool> Run(Func<Bar,string> task,bool backup=false,bool sync=false,string notice="正在与音箱通信…"){
        if(busy){Info("上一次操作尚未完成，请稍后重试。");return false;}
        busy=true;Info(notice);
        Btn("refresh").IsEnabled=false;
        try{
            string result=await Task.Run(delegate{
                using(var d=new Bar()){
                    if(backup && saved==null)saved=d.Save();
                    return task(d);
                }
            });
            Say("health","●   USB 已连接");
            if(!sync || mode!=0)Info(result);
            return true;
        }catch(Exception ex){
            if(sync)Stop();
            Say("health","请刷新设备");Info(ex.Message);return false;
        }finally{busy=false;Btn("refresh").IsEnabled=true;Btn("revert").IsEnabled=saved!=null;}
    }
    async Task Refresh(){
        byte[] s=null,l=null;int v=0,e=0;
        if(!await Run(d=>{
            s=d.Screen();v=d.Volume()[1];l=d.Lamp();e=d.Query(0xD5)[0];
            return "当前显示   "+Summary(s)+"     ·     氛围灯"+(l[41]==1?"已开":"已关")+"     ·     硬件音量 "+v+"/16";
        }))return;
        ShowVolume(v);ShowEq(e);
        Box("tint").Text=string.Format("#{0:X2}{1:X2}{2:X2}",s[1],s[2],s[3]);
        int i=l[1]-1,p=2+6*i;
        Combo("effect").SelectedIndex=i;
        Box("rgb").Text=string.Format("#{0:X2}{1:X2}{2:X2}",l[p+1],l[p+2],l[p+3]);
        Combo("brightness").SelectedIndex=Math.Max(0,Math.Min(4,l[p+4]/20-1));
        Combo("rate").SelectedIndex=Math.Max(0,Math.Min(9,l[7]-1));
        Draw();
    }
    async void Display(Func<Bar,string> task,string notice="正在更新显示…"){
        if(busy)return;
        Stop();await Run(task,true,false,notice);
    }
    async void Volume(int delta){
        int val=0;
        if(await Run(d=>{val=d.Step(delta);return "硬件音量已回读   "+val+"/16";}))ShowVolume(val);
    }
    void ShowClock(){
        int id=Index("clock");
        Display(d=>{d.Pattern(0,id);return "已确认时钟模式 "+(id+1);});
    }
    void Stop(){ if(nightCancel!=null){nightCancel.Cancel();Info("正在恢复演示前的状态…");return;}
        song.Stop();mode=0;last="";Btn("sync").Content="开始同步";Btn("stop").IsEnabled=false;
        Info("已停止同步，保留音箱最后显示的内容。");Draw();
    }
    void Start(int type){
        if(busy)return;
        Stop();mode=type;Btn("stop").IsEnabled=true;nextTick=nextSend=DateTime.MinValue;
        if(type==2){song.Start();Btn("sync").Content="暂停同步";}
        else meter=stats.Read();
        Tick();
    }
    long SongMs{get{return Math.Max(0,shift+song.ElapsedMilliseconds);}}
    string CurrentLine(){return lyrics==null?"":lyrics.At(SongMs);}
    long lastShown=-1; void ShowLine(){
        long ms=SongMs;
        Say("elapsed",string.Format("{0:00}:{1:00}",ms/60000,ms/1000%60));
        string s=CurrentLine();
        Say("line",lyrics==null?"尚未加载歌词":s==""?"♪   间奏":s);
        if(tabs.SelectedIndex==2 && s!=linePreview)Draw();
    }
    string linePreview="";
    async void Tick(){try{await Update();}catch(Exception e){Stop();Info(e.Message);}}
    async Task Update(){
        var now=DateTime.UtcNow;
        CatTick(now);if(playing && now>=nextFrame){Next(1);nextFrame=now.AddMilliseconds(speeds[Index("speed")]);}
        if(mode==2 && SongMs/100!=lastShown){lastShown=SongMs/100;ShowLine();}
        if(busy || mode==0 || now<nextSend)return;
        if(mode==1){
            if(now<nextTick)return;
            meter=stats.Read();nextTick=now.AddSeconds(3);Draw();
        }
        string s=mode==1?meter:Bar.Fit(CurrentLine());
        if(string.IsNullOrWhiteSpace(s))s=" ";
        if(s==last)return;
        last=s;nextSend=now.AddMilliseconds(mode==2?180:500);
        string label=mode==1?"电脑状态":"歌词";
        await Run(d=>{d.Caption(s,1);return "正在同步"+label+"     ·     "+s;},true,true);
    }
    void BindDevice(){
        On("refresh",async ()=>await Refresh());
        On("stop",Stop);
        On("revert",()=>{if(saved!=null)Display(d=>{d.Restore(saved);return "已恢复本次连接前的屏幕模式、颜色和文字。";});});
        On("sendText",()=>{
            string s=Box("message").Text;int a=Index("align");
            if(string.IsNullOrWhiteSpace(s) || Bar.Fit(s)!=s){Info("文字超长或含不支持的字符，请缩短后再试。");return;}
            Display(d=>{d.Caption(s,a);return "文字已发送，设备回读一致。";});
        });
        On("pickScreen",()=>Pick("tint"));
        On("applyTint",()=>{var c=Hex(Box("tint").Text);Display(d=>{d.Paint(c);return "已确认屏幕色。";});});
        On("showClock",ShowClock);
        On("monitor",()=>Start(1));
        On("loadLyrics",()=>{
            var dlg=new OpenFileDialog{Filter="时间轴歌词|*.lrc;*.txt"};
            if(dlg.ShowDialog(w)!=true)return;
            if(new FileInfo(dlg.FileName).Length>1024*1024)throw new IOException("歌词文件过大。");
            string data;
            try{data=File.ReadAllText(dlg.FileName,new UTF8Encoding(false,true));}
            catch(DecoderFallbackException){data=File.ReadAllText(dlg.FileName,Encoding.GetEncoding(936));}
            var parsed=new Lyrics(data);Stop();lyrics=parsed;song.Reset();shift=0;
            Say("lyricsName",Path.GetFileName(dlg.FileName)+"    ·    "+lyrics.Count+" 行");ShowLine();Draw();
            Info("歌词已加载，播放歌曲时点击「开始同步」。");
        });
        On("back",()=>{shift-=Math.Min(1000,SongMs);ShowLine();});
        On("forward",()=>{shift+=1000;ShowLine();});
        On("reset",()=>{Stop();song.Reset();shift=0;ShowLine();});
        On("sync",()=>{if(lyrics==null)Info("请先选择 LRC 文件。");else if(mode==2)Stop();else Start(2);});
        On("pick",()=>Pick("rgb"));
        On("applyLight",()=>{
            var c=Hex(Box("rgb").Text);int fx=Index("effect")+1,b=20*(Index("brightness")+1),r=Index("rate")+1;
            Apply(d=>{d.Lighting(fx,c,b,r);return "灯效模式和亮度已回读。";});
        });
        On("lightOn",()=>Apply(d=>{d.Power(true);return "氛围灯已开。";}));
        On("lightOff",()=>Apply(d=>{d.Power(false);return "氛围灯已关。";}));
        On("showSpectrum",()=>{
            int id=Index("spectrum");Display(d=>{d.Pattern(8,id);return "已回读频谱模式，请播放音乐查看。";});
        });
        On("down",()=>Volume(-1));On("up",()=>Volume(1));
        On("applyEq",async ()=>{
            byte eq=Bar.Eqs[Index("eq")];
            if(await Run(d=>{d.Eq(eq);return "音效模式已回读。";})) ShowEq(eq);
        });
        w.PreviewKeyDown+=(o,e)=>{
            if(e.Key==Key.Escape){Stop();return;}
            if(Keyboard.Modifiers!=ModifierKeys.Control || e.IsRepeat || busy)return;
            switch(e.Key){
                case Key.Up:Volume(1);break;
                case Key.Down:Volume(-1);break;
                case Key.T:ShowClock();break;
                case Key.M:Start(1);break;
                case Key.Z:if(tabs.SelectedIndex==0)Undo();else return;break;
                default:return;
            }
            e.Handled=true;
        };
    }
    async void Apply(Func<Bar,string> task){await Run(task);}
    public Studio(){
        using(var stream=typeof(Studio).Assembly.GetManifestResourceStream("Studio.xaml"))w=(Window)XamlReader.Load(stream);
        image=Get<Image>("preview");tabs=Get<TabControl>("tabs");
        Fill("align",1,"左对齐","居中","右对齐","向左滚动");
        Fill("slot",0,"月下鸟居  ·  1 / 3","绫波丽  ·  2 / 10","星轨魔女  ·  3 / 9","霓音歌姬  ·  4 / 3","白兔信使  ·  5 / 0","流光机师  ·  6 / 0","潮汐精灵  ·  7 / 15");
        Fill("speed",3,speeds.Select(x=>x+" ms").ToArray());
        Fill("clock",0,Enumerable.Range(1,11).Select(x=>"样式 "+x).ToArray());
        Fill("spectrum",0,"频谱 1","频谱 2","频谱 3","频谱 4");
        Fill("effect",2,"呼吸","潮汐","常亮","波纹","流光","动态");
        Fill("rate",4,Enumerable.Range(1,10).Select(x=>x.ToString()).ToArray());
        Fill("brightness",2,"20%","40%","60%","80%","100%");
        Fill("eq",0,Bar.EqNames);
        BindArt();BindDevice();BindCat();
        tabs.SelectionChanged+=(o,e)=>{if(e.OriginalSource==tabs){Pause();Draw();}};
        foreach(string name in new[]{"message","tint","rgb"})Box(name).TextChanged+=delegate{Draw();};
        Combo("align").SelectionChanged+=delegate{Draw();};
        Combo("effect").SelectionChanged+=delegate{Combo("rate").IsEnabled=Index("effect")==0;};
        Combo("rate").IsEnabled=false;
        Btn("stop").IsEnabled=Btn("revert").IsEnabled=false;
        ShowLine();Draw();
        tabs.SelectedIndex=5;
        timer.Tick+=delegate{try{Tick();}catch(Exception ex){Stop();Info(ex.Message);}};
        w.Closing+=(o,e)=>{
            if(busy){e.Cancel=true;if(nightCancel!=null)Stop();else Info("请等本次 USB 操作结束再关闭。");return;}
            if(dirty && !Yes("画布有未导出的修改，仍然关闭吗？")){e.Cancel=true;return;}
            timer.Stop();
        };
    }
    [STAThread] static void Main(string[] args){
        var app=new Application();
        try{
            var studio=new Studio();
            if(args.Length==1 && args[0]=="--test"){studio.Test();return;}
            if(args.Length==2 && args[0]=="--art"){
                var path=Path.GetFullPath(args[1]);
                var source=Art.Load(path);
                studio.frames=source;studio.selected=0;studio.tabs.SelectedIndex=0;
                studio.Combo("speed").SelectedIndex=2;studio.Draw();
            }
            bool first;
            using(var mutex=new System.Threading.Mutex(true,@"Local\PixelBarStudioA160v2"+(args.Length==2 && args[0]=="--art"?Guid.NewGuid().ToString("N"):""),out first)){
                if(!first){MessageBox.Show("PixelBar Studio 已在运行。");return;}
                studio.w.Loaded+=async delegate{studio.timer.Start();await studio.Refresh();};
                app.Run(studio.w);
            }
        }catch(Exception ex){
            if(args.Length>0){Console.Error.WriteLine(ex);Environment.ExitCode=1;}
            else MessageBox.Show(ex.Message,"PixelBar Studio");
        }
    }
}
