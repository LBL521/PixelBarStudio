using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Text;

sealed partial class Pocket {
    int extraY=347;
    Func<Button> auxButton=()=>new Button();
    readonly Button[] secondary=new Button[3];
    Button motionButton;
    readonly VersePanel versePanel=new VersePanel();
    static readonly string[] motions={"自动分页","向左滚动","向右滚动","原生上移","原生展开","原生横移","原生升降","原生下落"};
    readonly Button whaleButton=new Button();
    readonly ToolTip help=new ToolTip();
    readonly string preferences=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PixelBarPocket","lyrics.txt");
    string artTitle="星夜小猫";
    Form sheet;
    TextBox verses;
    void SetupLibrary(){
        try{
            if(File.Exists(preferences)){
                var parts=File.ReadAllLines(preferences);
                int lang,width;
                if(parts.Length>=2 && int.TryParse(parts[0],out lang) && lang>=0 && lang<4 &&
                   int.TryParse(parts[1],out width) && (width==24 || width==28 || width==32)){
                    music.Language=lang;music.Width=width;
                    int motion;
                    if(parts.Length>=3 && int.TryParse(parts[2],out motion) && motion>=0 && motion<motions.Length)music.Motion=motion;
                }
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        Make(whaleButton,389,extraY,115,32,"月海鲸",()=>{
            SetArt(Art.Load(Path.Combine(folder,"月海鲸.png")));artTitle="月海鲸";ExtraRow();Schedule();RefreshPreview();
        });
        whaleButton.Visible=false;whaleButton.BackColor=Color.FromArgb(29,40,44);whaleButton.ForeColor=bright;
        Place(versePanel,20,55,484,70,"");
        versePanel.BackColor=ink;versePanel.Padding=new Padding(Px(9),0,Px(9),0);versePanel.Visible=false;
        motionButton=auxButton();
        Make(motionButton,266,extraY,119,32,"",()=>LibraryChoice(3));
        motionButton.Visible=false;motionButton.BackColor=Color.FromArgb(29,40,44);motionButton.ForeColor=bright;
        help.SetToolTip(motionButton,"原生动效用音箱的歌词通道，长句按短语分段。也可以切回分页或滚动。");
        for(int i=0;i<3;i++){
            int n=i;
            var b=secondary[i]=Make(auxButton(),20+i*164,extraY,156,32,"",()=>LibraryChoice(n));
            b.Visible=false;b.BackColor=Color.FromArgb(29,40,44);b.ForeColor=bright;
        }
    }
    void ExtraRow(){
        bool isMusic=modes.Mode==1;
        bool pixels=modes.Mode==8;
        if(!isMusic && sheet!=null && !sheet.IsDisposed)sheet.Close();
        hint.Visible=!(isMusic||pixels);
        versePanel.Visible=isMusic;
        if(isMusic){lcd.Visible=false;versePanel.BringToFront();}
        whaleButton.Visible=pixels;
        motionButton.Visible=isMusic;
        if(isMusic){
            motionButton.SetBounds(Px(266),Px(extraY),Px(119),Px(32));
            help.SetToolTip(motionButton,"选择歌词显示动效。");
        }
        motionButton.Text=motions[music.Motion]+" ▾";
        var labels=isMusic?new[]{Lyrics.Languages[music.Language]+"  ▾","宽 "+music.Width/2+" 字 ▾","整句对照"}:new[]{"绫波丽","星夜小猫","星空烟花"};
        string[] tips={"选择音箱的语言。电脑预览会同时显示原文和译文。","按汉字数估算，英文最多为两倍。","同时查看完整的原文和译文，不影响音箱同步。"};
        for(int i=0;i<3;i++){
            var b=secondary[i];
            if(isMusic)b.SetBounds(Px(i==2?392:20+i*123),Px(extraY),Px(i==2?112:116),Px(32));
            else b.SetBounds(Px(20+i*123),Px(extraY),Px(116),Px(32));
            b.Visible=isMusic||pixels;b.Text=labels[i];help.SetToolTip(b,isMusic?tips[i]:"载入本地像素画，保留音箱预设。");
        }
        if(modes.Mode==6)AgentControls();
        if(pixels){
            actions[1].Enabled=true;
            actions[1].Text=artwork!=null && artwork.Length>1?(animate?"暂停预览":"播放预览"):"导出 PNG";
        }else actions[1].Enabled=true;
    }
    void StoreSettings(){
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(preferences));
            File.WriteAllLines(preferences,new[]{music.Language.ToString(),music.Width.ToString(),music.Motion.ToString()},Encoding.UTF8);
        }catch(Exception){state.Text="本次设置已生效，无法写入偏好文件。";}
        ExtraRow();RefreshPreview();
    }
    void LibraryChoice(int i){
        if(Smart){SmartExtra(i);return;}
        if(modes.Mode==6){AgentExtra(i);return;}
        if(modes.Mode==1){
            if(i==2){ShowVerses();return;}
            var menu=new ContextMenuStrip();
            var labels=i==0?new[]{"智能双语（时间短时优先原文）","只看原文","译文优先（缺译文时显示原文）","双语轮播（先原文后译文）"}:
                i==3?new[]{"自动分页","向左滚动（先看句首）","向右滚动（先看句尾）","原生 · 底部向上进入和退出","原生 · 中间展开，两侧收拢","原生 · 左进右出，反向收回","原生 · 向上进入，向下退出","原生 · 顶部落下，向左退出"}:
                new[]{"12 个汉字 / 24 个英文字符","14 个汉字 / 28 个英文字符","16 个汉字 / 32 个英文字符"};
            for(int k=0;k<labels.Length;k++){
                int selected=k;
                var item=new ToolStripMenuItem(labels[k]);
                item.Checked=i==0?music.Language==k:i==3?music.Motion==k:music.Width==24+4*k;
                item.Click+=delegate{if(i==0)music.Language=selected;else if(i==3)music.Motion=selected;else music.Width=24+4*selected;StoreSettings();};
                menu.Items.Add(item);
            }
            menu.Closed+=delegate{BeginInvoke(new Action(menu.Dispose));};
            var anchor=i==3?motionButton:secondary[i];menu.Show(anchor,new Point(0,anchor.Height));
        }else if(modes.Mode==8){
            if(i==0){SetArt(Art.Load(Path.Combine(folder,"绫波丽.png")));artTitle="绫波丽    /    REI AYANAMI";}
            else if(i==1){SetArt(StarCat.Frames());artTitle="星夜小猫";}
            else {OpenArtSample();return;}
            ExtraRow();Schedule();RefreshPreview();
        }
    }
    void ShowVerses(){
        if(sheet!=null && !sheet.IsDisposed){sheet.Activate();return;}
        sheet=Dialog("整句对照    /    PixelBar Pocket",246);
        sheet.FormBorderStyle=FormBorderStyle.Sizable;sheet.StartPosition=FormStartPosition.CenterScreen;
        sheet.ClientSize=new Size(Px(545),Px(240));sheet.MinimumSize=new Size(Px(350),Px(160));
        sheet.Padding=new Padding(Px(16));
        verses=new TextBox{Dock=DockStyle.Fill,Multiline=true,WordWrap=true,ReadOnly=true,BorderStyle=BorderStyle.None,
            ScrollBars=ScrollBars.Vertical,BackColor=bg,ForeColor=Color.FromArgb(255,219,170),Font=new Font("Microsoft YaHei UI",14f)};
        sheet.Controls.Add(verses);UpdateVerses();sheet.Show(this);
    }
    void UpdateVerses(){
        if(sheet==null||sheet.IsDisposed||verses==null)return;
        string text=music.Whole.Replace(Environment.NewLine,Environment.NewLine+Environment.NewLine);
        if(verses.Text!=text){verses.Text=text;verses.Select(0,0);verses.ScrollToCaret();}
    }
}
