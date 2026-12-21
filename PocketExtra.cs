using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Drawing;
using System.Text;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;

sealed partial class Pocket {

    readonly SongView music=new SongView();
    readonly PictureBox panelPixels=new PictureBox();
    readonly Bitmap[][] cats=new Bitmap[4][];
    Bitmap[] artwork;
    List<byte[]> raw;
    int frame,pose=-1,alignment=1;
    bool animate=true;
    string custom="今天也要开心呀";
    readonly string[] alignNames={"左对齐","居中","右对齐","向左滚动"};
    string folder=AppDomain.CurrentDomain.BaseDirectory;

    void InitializePlus(){
        panelPixels.BackColor=ink;
        panelPixels.Paint+=(o,e)=>{
            Bitmap b=(Smart||modes.Mode==10)?(thumbnails==null?null:thumbnails[frame%thumbnails.Length]):pose>=0?(cats[pose]!=null?cats[pose][frame%8]:null):artwork!=null?artwork[frame%artwork.Length]:null;
            if(b==null)return;
            e.Graphics.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            e.Graphics.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.Half;
            e.Graphics.DrawImage(b,panelPixels.ClientRectangle);
        };
        Place(panelPixels,20,59,484,61,"");panelPixels.Visible=false;
        panelPixels.BringToFront();
        lcd.UseMnemonic=detail.UseMnemonic=false;
        lcd.Font=new Font("Microsoft YaHei UI",14f,FontStyle.Bold);
    }
    void SetArt(List<byte[]> frames){
        var next=frames.Select(PocketPixels.Image).ToArray();
        if(artwork!=null)foreach(var b in artwork)b.Dispose();
        artwork=next;raw=frames;frame=0;pose=-1;animate=raw.Count>1;
    }
    void ShowPixels(int index){
        bool pixels=(index==6 && catPreview)||index==8;
        panelPixels.Visible=pixels;lcd.Visible=!pixels;
        if(index==8 && artwork==null){
            if(raw==null)SetArt(StarCat.Frames());else artwork=raw.Select(PocketPixels.Image).ToArray();
        }
        if(index==8){pose=-1;actions[1].Text=animate?"暂停预览":"播放预览";}
    }
    long nextMatch;
    int missedMedia;
    async Task UpdateMusic(){
        mediaPending=true;
        bool smartMode=Smart;
        try{
            string previous=music.Song==null||music.Song.Id==0 && SongView.Now>=nextMatch?null:music.Song.Key;
            var next=await Task.Run(()=>NowPlaying.Snapshot(previous,smartMode));
            if((modes.Mode!=1&&!Smart)||quitting||stopping||Smart!=smartMode)return;
            nextMusic=DateTime.UtcNow.AddMilliseconds(650);
            if(next==null||String.IsNullOrWhiteSpace(next.Name)){
                if(music.Song!=null && missedMedia++<2)return;
                next=null;
            }else{
                missedMedia=0;
                if(next.Id==0 && next.Key!=previous)nextMatch=SongView.Now+10000;
            }
            music.Update(next,SongView.Now);
        }catch{
            nextMusic=DateTime.UtcNow.AddSeconds(1);
            if(++missedMedia>=3){music.Update(null,SongView.Now);music.Note="未读到播放信息";}
            return;
        }finally{mediaPending=false;}
        // Slow requests must not block detection of a pause or track switch.
        await music.Lookup();
    }
    void ArtToEditor(){
        string exe=Path.Combine(folder,"PixelBarStudio2.exe");
        if(!File.Exists(exe))throw new FileNotFoundException("缺少 PixelBarStudio2.exe");
        string import=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PixelBarPocket","editor-preview.png");
        Directory.CreateDirectory(Path.GetDirectoryName(import));
        Art.Save(import,raw);
        Process.Start(new ProcessStartInfo(exe,"--art \""+import+"\""){WorkingDirectory=folder});
        state.Text="已传给画布编辑器。编辑完成后可导出 PNG 再导入。";
    }
    void EditMessage(){
        using(var dlg=Dialog("自定义文字",218)){
            var input=new TextBox{Text=custom,MaxLength=80,BackColor=ink,ForeColor=Color.White,Font=new Font(Font.FontFamily,13f),BorderStyle=BorderStyle.FixedSingle};
            var align=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
            align.Items.AddRange(alignNames);align.SelectedIndex=alignment;
            var note=new Label{ForeColor=ash,TextAlign=ContentAlignment.MiddleLeft};
            var ok=Accept(dlg,"应用文字",154);
            Add(dlg,input,18,22,404,35);Add(dlg,align,18,71,150,35);Add(dlg,note,18,108,410,32);
            Action validate=delegate{
                ok.Enabled=!String.IsNullOrWhiteSpace(input.Text) && Bar.Fit(input.Text)==input.Text;
                note.Text=ok.Enabled?"最多 16 个汉字或 32 个英文字符":"请缩短文字或去掉表情字符";
            };
            input.TextChanged+=delegate{validate();};validate();dlg.ActiveControl=input;
            if(dlg.ShowDialog(this)==DialogResult.OK){custom=input.Text.Trim();alignment=align.SelectedIndex;PersistCaptions();}
        }
    }
    Form Dialog(string title,int height){
        return new Form{Text=title,BackColor=bg,ForeColor=Color.White,Font=Font,AutoScaleMode=AutoScaleMode.None,
            ClientSize=new Size(Px(440),Px(height)),StartPosition=FormStartPosition.CenterParent,
            FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false};
    }
    void Add(Form dlg,Control c,int x,int y,int w,int h){dlg.Controls.Add(c);c.SetBounds(Px(x),Px(y),Px(w),Px(h));}
    Button Accept(Form dlg,string label,int y){
        var ok=new Button{Text=label,FlatStyle=FlatStyle.Flat,BackColor=bright,ForeColor=ink,DialogResult=DialogResult.OK};
        ok.FlatAppearance.BorderSize=0;Add(dlg,ok,267,y,154,40);dlg.AcceptButton=ok;return ok;
    }
    void AdjustClock(){
        var key=music.Song==null?null:music.Song.Key;
        using(var dlg=Dialog("对准播放器当前时间",240)){
            var input=new TextBox{Text=TimeSpan.FromMilliseconds(music.Millis(SongView.Now)).ToString(@"mm\:ss"),BackColor=ink,ForeColor=bright,Font=new Font("Consolas",17f)};
            Add(dlg,new Label{Text="输入当前进度，格式为 分:秒，例如 01:25",ForeColor=ash},18,16,410,30);
            Add(dlg,input,18,56,400,40);
            string[] offsets={"慢 3 秒","慢 1 秒","快 1 秒","快 3 秒"};
            for(int i=0;i<4;i++){
                int delta=new[]{-3,-1,1,3}[i];
                var btn=new Button{Text=offsets[i],BackColor=panel,FlatStyle=FlatStyle.Flat};
                btn.Click+=delegate{
                    if(key==(music.Song==null?null:music.Song.Key))music.Nudge(delta*1000);
                    dlg.DialogResult=DialogResult.Cancel;
                };
                Add(dlg,btn,18+102*i,106,96,34);
            }
            Add(dlg,new Label{Text="歌词超前选慢，滞后选快。",ForeColor=ash},18,172,244,36);
            var ok=Accept(dlg,"对准进度",170);
            input.TextChanged+=delegate{ok.Enabled=System.Text.RegularExpressions.Regex.IsMatch(input.Text,@"^\d{1,3}[:：][0-5]\d$");};
            dlg.ActiveControl=input;
            if(dlg.ShowDialog(this)==DialogResult.OK){
                if(key!=(music.Song==null?null:music.Song.Key))return;
                var parts=input.Text.Split(':','：');
                music.Seek((int.Parse(parts[0])*60+int.Parse(parts[1]))*1000L);
            }
        }
    }
    void ExtraAction(int i){
        if(modes.Mode==1){
            if(i==0){
                playerOnline=!music.Online;SetOnline(playerOnline);actions[0].Text=music.Online?"关闭联网歌词":"开启联网歌词";
            }else if(i==1){
                using(var dlg=new OpenFileDialog{Filter="带时间戳的歌词|*.lrc;*.txt"}){
                    if(dlg.ShowDialog(this)!=DialogResult.OK)return;
                    if(new FileInfo(dlg.FileName).Length>1048576)throw new IOException("请选择 1 MB 内的 LRC。");
                    string text;
                    try{text=File.ReadAllText(dlg.FileName,new UTF8Encoding(false,true));}
                    catch(DecoderFallbackException){text=File.ReadAllText(dlg.FileName,Encoding.GetEncoding(936));}
                    music.SetLocal(new Lyrics(text));
                }
            }else AdjustClock();
            nextMusic=DateTime.MinValue;
        }else if(modes.Mode==6){
            AgentAction(i);
        }else if(modes.Mode==7){
            if(i==0)EditMessage();
            else if(i==1){alignment=(alignment+1)%4;PersistCaptions();}
            else {SetArt(new List<byte[]>{Art.Label(custom,alignment)});artTitle="自定义文字";SelectMode(8);}
        }else if(modes.Mode==8){
            if(i==0){
                using(var dlg=new OpenFileDialog{Filter="帧图 / 动画 / 图片|*.png;*.gif;*.bmp;*.jpg;*.jpeg"}){
                    if(dlg.ShowDialog(this)!=DialogResult.OK)return;
                    SetArt(Art.Load(dlg.FileName));artTitle=Path.GetFileName(dlg.FileName);
                }
            }else if(i==1 && raw.Count==1){
                using(var dlg=new SaveFileDialog{Filter="PNG 点阵图|*.png",FileName="PixelBar-256x32.png"}){
                    if(dlg.ShowDialog(this)==DialogResult.OK)Art.Save(dlg.FileName,raw);
                }
            }else if(i==1)animate=!animate;
            else ArtToEditor();
            ExtraRow();Schedule();
        }
    }
    void OpenArtSample(){
        var art=new List<byte[]>();
        for(int f=0;f<8;f++){
            using(var b=PocketPixels.Cat(2,f))art.Add(Art.Raster(b,0));
        }
        SetArt(art);artTitle="星空烟花";SelectMode(8);
    }
    void DrawCurrent(DateTime now){
        int index=modes.Mode;
        if(Timed||Smart||index==10){DrawScene(now);return;}
        string full,sub="";
        if(index==6){
            pose=activity.Pose;
            if(catPreview&&Visible){
                if(cats[pose]==null)cats[pose]=Enumerable.Range(0,8).Select(f=>PocketPixels.Cat(pose,f)).ToArray();
                frame=(int)((now.Ticks/2000000)%8);panelPixels.Invalidate();
            }
            full=activity.Ready?prefs.Lines[pose]:"正在检查本机会话";
            if(!Visible){shown=PocketModes.Clean(full);return;}
            sub=AgentPreferences.Labels[pose]+"  ·  "+activity.Info;
            if(catPreview)sub=full+"  ·  "+sub;
        }else if(index==8){
            if(!Visible)return;
            if(artwork==null)ShowPixels(8);
            if(animate)frame=(frame+1)%artwork.Length;
            panelPixels.Invalidate();full="";sub=artTitle+"    ·    256 × 32    ·    "+(frame+1)+" / "+artwork.Length+" 帧";
        }else if(index==7){full=custom;sub="自定义文字   ·   "+alignNames[alignment];}
        else if(index==1){
            full=music.ReadLine(SongView.Now);
            if(Visible){sub=music.Status();versePanel.ShowCue(music.Current,full);}
            UpdateVerses();
        }
        else full=modes.Line(now);
        int layout=index==6?prefs.Align:index==7?alignment:1;
        lcd.TextAlign=layout==0?ContentAlignment.MiddleLeft:layout==2?ContentAlignment.MiddleRight:ContentAlignment.MiddleCenter;
        shown=PocketModes.Clean(full);if(!Visible)return;lcd.Text=shown;detail.Text=sub!=""?sub:full!=shown?full:"屏幕预览    /    "+PocketModes.Names[index];
    }
}
