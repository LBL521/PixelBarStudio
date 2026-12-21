using System;
using System.Windows.Forms;
using System.Drawing;
using System.Drawing.Drawing2D;

sealed partial class Pocket {
    bool editingAmbience;
    static int Swatch(AmbienceOptions opt,int mode,int k){
        if(mode>=6&&mode<=13)return AmbienceOptions.Themes[mode-6][k];
        if(mode==14)return Tint.Mix(opt.From,opt.To,k*.5);
        switch(mode){
            case 0:return new[]{0xff81ac,0x8270ff,0x25e5c2}[k];
            case 1:return new[]{0x225aff,0x8342ff,0xff365b}[k];
            case 2:return new[]{0xf29c4a,0xffdf84,0xcb624b}[k];
            case 3:return new[]{0x18eac3,0x386cff,0xe945dc}[k];
            case 4:return new[]{0xacc0ff,0xc7bdf4,0x82ddff}[k];
            default:return new[]{0xd07cff,0x76edb9,0xf5cc78}[k];
        }
    }
    void EditAmbience(){
        if(editingAmbience||quitting||stopping)return;
        editingAmbience=true;
        try{ShowEffects();}catch(Exception e){MessageBox.Show(this,e.Message,AppName);}
        finally{Trial(null);editingAmbience=false;}
    }
    void ShowEffects(){
        var draft=options.Copy();
        using(var pulsePreview=new Timer{Interval=60})
        using(var dlg=Dialog("PixelBar Studio    /    氛围与律动",562)){
            dlg.ClientSize=new Size(Px(532),Px(562));if(!Visible)dlg.StartPosition=FormStartPosition.CenterScreen;
            Action<string,int,int,int> label=(txt,x,y,w)=>Add(dlg,new Label{Text=txt,ForeColor=ash,TextAlign=ContentAlignment.MiddleLeft},x,y,w,28);
            label("音乐与取色",18,7,200);label("氛围主题",18,142,200);
            var tiles=new Button[15];
            var sample=new LightRibbon{BackColor=bg};
            Add(dlg,sample,19,463,493,20);
            var source=new Label{ForeColor=ash,TextAlign=ContentAlignment.MiddleLeft};
            Add(dlg,source,18,492,192,22);
            var watch=System.Diagnostics.Stopwatch.StartNew();
            long deadline=0;
            bool motion=Motion.Allowed();
            var info=new Label{ForeColor=bright,TextAlign=ContentAlignment.MiddleLeft};
            Add(dlg,info,18,331,496,36);
            var screens=Screen.AllScreens;
            var monitor=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat};
            monitor.Items.Add("主显示器");int index=0;
            for(int i=0;i<screens.Length;i++){
                var s=screens[i];monitor.Items.Add("屏幕 "+(i+1)+"   "+s.Bounds.Width+" × "+s.Bounds.Height);
                if(s.DeviceName==draft.Monitor)index=i+1;
            }
            monitor.SelectedIndex=index;Add(dlg,monitor,18,374,240,30);
            var region=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat};
            region.Items.AddRange(AmbienceOptions.Regions);region.SelectedIndex=draft.Area;Add(dlg,region,270,374,244,30);
            var only=new CheckBox{Text="仅在播放音乐时启用",Checked=draft.MusicOnly,ForeColor=Color.White};
            Add(dlg,only,18,372,435,31);
            var alerts=new CheckBox{Text="听歌时用灯光提示 Codex 完成、中止或等待确认",Checked=draft.Alerts,ForeColor=Color.White};
            Add(dlg,alerts,18,414,497,32);
            var period=new NumericUpDown{Value=draft.Period,Minimum=6,Maximum=120,BackColor=ink,ForeColor=Color.White};
            var duration=new Label{Text="循环秒数",TextAlign=ContentAlignment.MiddleRight,ForeColor=ash};
            Add(dlg,duration,322,372,95,31);Add(dlg,period,428,374,86,31);
            Func<string,int,int,Button> btn=(txt,x,w)=>{
                var b=new StudioButton{FlatStyle=FlatStyle.Flat,Text=txt,BackColor=panel,ForeColor=Color.White};
                b.FlatAppearance.BorderSize=0;Add(dlg,b,x,371,w,33);return b;
            };
            var from=btn("",18,141);var to=btn("",169,141);
            Action end=()=>{deadline=0;Trial(null);};
            Action show=()=>{
                end();
                int mode=draft.Mode;
                for(int i=0;i<tiles.Length;i++){
                    tiles[i].BackColor=mode==i?Color.FromArgb(38,74,100):panel;
                    tiles[i].FlatAppearance.BorderSize=mode==i?Px(1):0;tiles[i].Invalidate();
                }
                monitor.Visible=region.Visible=mode==5;only.Visible=mode>=1&&mode<=4;
                from.Visible=to.Visible=mode==14;period.Visible=duration.Visible=mode>=6&&mode!=12&&mode!=13;
                from.Text="起点  #"+draft.From.ToString("X6");to.Text="终点  #"+draft.To.ToString("X6");
                from.ForeColor=Tint.ColorOf(draft.From).GetBrightness()>.25?Tint.ColorOf(draft.From):Color.White;
                to.ForeColor=Tint.ColorOf(draft.To).GetBrightness()>.25?Tint.ColorOf(draft.To):Color.White;
                info.Text=mode<6?new[]{
                    "换歌先变色，再按原文和译文配色。可在智能灯光中调整。",
                    "分析默认输出的低音与节奏，蓝色随强拍转为红色。",
                    "从系统媒体封面提取双色。播放器未提供封面时沿用场景色。",
                    "组合封面、歌词和音频能量。音频仅在本机分析。",
                    "在歌词色和冰蓝之间缓慢过渡，不采集音频。",
                    "在本机缩小采样，暗场保留上次颜色。不保存画面。"}[mode]:
                    mode==13?"暖色常亮，保持当前亮度。":mode==12?"每 6 秒轮换一圈，屏幕内容不变。":
                    mode==14?"点击起点和终点调色。循环时长包含往返。":"主题独立于屏幕内容，按设定的时长循环。";
            };
            for(int i=0;i<tiles.Length;i++){
                int n=i;
                var b=tiles[i]=new Button{Text=AmbienceOptions.Names[i],ForeColor=Color.White,FlatStyle=FlatStyle.Flat,
                    Cursor=Cursors.Hand,Padding=new Padding(0,Px(7),0,0)};
                b.FlatAppearance.BorderColor=bright;
                Add(dlg,b,18+(n%3)*168,(n<6?37:68)+(n/3)*53,160,46);
                b.Paint+=(s,e)=>{
                    var r=new Rectangle(Px(11),Px(7),Px(138),Px(4));
                    using(var grad=new LinearGradientBrush(r,Color.Black,Color.White,0f)){
                        grad.InterpolationColors=new ColorBlend{Colors=new[]{Tint.ColorOf(Swatch(draft,n,0)),Tint.ColorOf(Swatch(draft,n,1)),Tint.ColorOf(Swatch(draft,n,2))},Positions=new[]{0f,.5f,1f}};
                        e.Graphics.FillRectangle(grad,r);
                    }
                };
                b.Click+=delegate{draft.Mode=n;show();};
            }
            Action<bool> pick=first=>{
                using(var color=new ColorDialog{FullOpen=true,Color=Tint.ColorOf(first?draft.From:draft.To)}){
                    if(color.ShowDialog(dlg)!=DialogResult.OK)return;
                    if(first)draft.From=color.Color.ToArgb()&0xffffff;else draft.To=color.Color.ToArgb()&0xffffff;show();
                }
            };
            from.Click+=delegate{pick(true);};to.Click+=delegate{pick(false);};
            var close=btn("取消",238,108);close.Top=Px(507);close.DialogResult=DialogResult.Cancel;dlg.CancelButton=close;
            var save=btn("保存并应用",356,158);save.Top=Px(507);save.BackColor=bright;save.ForeColor=ink;
            save.DialogResult=DialogResult.OK;dlg.AcceptButton=save;
            var test=btn("试亮 8 秒",18,172);test.Top=Px(507);
            source.Top=Px(480);source.Width=Px(486);
            Action collect=()=>{
                draft.Period=(int)period.Value;draft.Alerts=alerts.Checked;draft.MusicOnly=only.Checked;
                draft.Monitor=monitor.SelectedIndex==0?"":screens[monitor.SelectedIndex-1].DeviceName;
                draft.Area=region.SelectedIndex;
            };
            Action tick=()=>{
                int mode=draft.Mode;
                long ms=watch.ElapsedMilliseconds;
                if(deadline>0&&(ms>=deadline||!CanTry||audition==null))end();
                bool live=audition!=null;
                test.Enabled=CanTry;
                string labelText=live?"停止试亮 · "+((deadline-ms+999)/1000)+" 秒":"试亮 8 秒";
                if(test.Text!=labelText)test.Text=labelText;
                double t=motion?ms/1000.0:0;
                int rgb;
                if(live)rgb=sentLight.RGB;
                else if(mode>=6)rgb=draft.Gradient(t);
                else{
                    double u=.5-.5*Math.Cos(t*(mode==1?5:1.7));
                    rgb=Tint.Mix(Swatch(draft,mode,0),Swatch(draft,mode,2),u);
                }
                if(rgb!=sample.Value){sample.Value=rgb;sample.Invalidate();}
                string caption=live?"音箱试亮中，结束后自动恢复":!CanTry?"本地预览 · 同步且开启灯光后可试亮":
                    mode<6?"配色示意 · 试亮时使用实际来源":"本地预览 · 点击试亮可在音箱上体验";
                if(source.Text!=caption)source.Text=caption;
            };
            period.ValueChanged+=delegate{end();draft.Period=(int)period.Value;};
            monitor.SelectedIndexChanged+=delegate{end();};region.SelectedIndexChanged+=delegate{end();};
            only.CheckedChanged+=delegate{end();};
            test.Click+=delegate{
                if(audition!=null)end();
                else if(CanTry){
                    collect();
                    var preview=draft.Copy();preview.MusicOnly=false;
                    deadline=watch.ElapsedMilliseconds+8000;Trial(preview);
                }
                tick();
            };
            pulsePreview.Interval=motion?60:250;
            pulsePreview.Tick+=delegate{tick();};
            dlg.FormClosing+=delegate{pulsePreview.Stop();if(dlg.DialogResult!=DialogResult.OK)end();};
            show();tick();pulsePreview.Start();
#if POCKET_TEST
            dlg.Opacity=0;
            dlg.Shown+=delegate{
                tiles[14].PerformClick();tick();
                if(!measuring)using(var image=new Bitmap(dlg.Width,dlg.Height)){
                    dlg.DrawToBitmap(image,new Rectangle(0,0,image.Width,image.Height));
                    image.Save(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"PixelBar-Effects.png"),System.Drawing.Imaging.ImageFormat.Png);
                }
                dlg.DialogResult=DialogResult.Cancel;
            };
#endif
            if(dlg.ShowDialog(Visible?this:null)!=DialogResult.OK)return;
            collect();SaveStyle(draft);
        }
    }
}
