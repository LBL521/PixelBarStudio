using System;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Linq;

sealed partial class Pocket {
    AgentMonitor monitor=new AgentMonitor();
    AgentStatus activity=new AgentStatus();
    AgentPreferences prefs=AgentPreferences.Load(AgentPreferences.FileName);
    DateTime nextAgent=DateTime.MinValue;
    bool polling,catPreview;
    void InitCaptions(){
        custom=prefs.Message;alignment=prefs.MessageAlign;
    }
    void PersistCaptions(){
        prefs.Message=custom;prefs.MessageAlign=alignment;
        prefs.Save(AgentPreferences.FileName);
    }
    void ResetMonitor(bool auto){
        prefs.Auto=auto;
        monitor=new AgentMonitor();activity=new AgentStatus();nextAgent=DateTime.MinValue;
        PersistCaptions();AgentControls();RefreshPreview();
    }
    async Task CheckAgent(){
        if(polling || DateTime.UtcNow<nextAgent)return;
        polling=true;
        var reader=monitor;bool auto=prefs.Auto;
        try{
            var found=await Task.Run(()=>reader.Poll(auto));
            if(reader==monitor){activity=found;nextAgent=DateTime.UtcNow.AddMilliseconds(850);}
        }catch(Exception){nextAgent=DateTime.UtcNow.AddSeconds(2);if(reader==monitor)activity.Info="会话暂时不可用，稍后重试"; }
        finally{polling=false;}
    }
    void AgentControls(){
        actions[0].Text=prefs.Auto?"自动跟随  ✓":"自动跟随";
        actions[1].Text=prefs.Auto?"固定会话…":"固定会话  ✓";
        var labels=new[]{catPreview?"文字预览":"小猫预览","回到桌面猫","烟花帧图"};
        hint.Visible=false;
        for(int i=0;i<3;i++){
            var b=secondary[i];b.Visible=true;b.SetBounds(Px(20+i*164),Px(extraY),Px(156),Px(32));
            b.Text=labels[i];help.SetToolTip(b,i==0?"在本机切换预览，音箱仍显示状态文字。":i==1?"切换为桌面猫。":"停止同步后在本机查看烟花。");
        }
    }
    void AgentAction(int i){
        if(i==0){ResetMonitor(true);return;}
        if(i==1){
            using(var dlg=new OpenFileDialog{Filter="Codex 会话|rollout-*.jsonl",InitialDirectory=AgentDisplay.Root}){
                if(dlg.ShowDialog(this)!=DialogResult.OK)return;
                new AgentDisplay().Choose(dlg.FileName);ResetMonitor(false);
            }
        }else EditStates();
    }
    void AgentExtra(int i){
        if(i==1){SelectMode(0);return;}
        if(i==2){OpenArtSample();return;}
        catPreview=!catPreview;ShowPixels(6);AgentControls();Schedule();RefreshPreview();
    }
    void EditStates(){
        using(var dlg=Dialog("Codex 联动    /    自定义状态文字",392)){
            var fields=new TextBox[4];
            var counters=new Label[4];
            Add(dlg,new Label{Text="每种状态可单独修改。完成和中止提示停留 18 秒。",ForeColor=ash},18,16,410,27);
            for(int i=0;i<4;i++){
                int y=53+i*51;
                Add(dlg,new Label{Text=AgentPreferences.Labels[i],TextAlign=ContentAlignment.MiddleLeft,ForeColor=i==activity.Pose?bright:Color.White},18,y,66,32);
                fields[i]=new TextBox{MaxLength=80,Text=prefs.Lines[i],BackColor=ink,ForeColor=Color.White,BorderStyle=BorderStyle.FixedSingle,Font=new Font(Font.FontFamily,11.5f)};
                Add(dlg,fields[i],84,y,276,34);
                counters[i]=new Label{TextAlign=ContentAlignment.MiddleRight};
                Add(dlg,counters[i],360,y,62,32);
            }
            var align=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};align.Items.AddRange(alignNames);align.SelectedIndex=prefs.Align;
            Add(dlg,new Label{Text="对齐",TextAlign=ContentAlignment.MiddleLeft},18,257,66,33);Add(dlg,align,84,257,152,35);
            var def=new Button{Text="恢复默认文字",FlatStyle=FlatStyle.Flat,ForeColor=ash};Add(dlg,def,267,255,155,34);
            def.Click+=delegate{var defaults=new AgentPreferences();for(int k=0;k<4;k++)fields[k].Text=defaults.Lines[k];align.SelectedIndex=1;};
            var note=new Label{TextAlign=ContentAlignment.MiddleLeft};
            Add(dlg,note,18,293,410,32);
            var ok=Accept(dlg,"保存并应用",339);
            var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel,FlatStyle=FlatStyle.Flat,ForeColor=ash};
            Add(dlg,cancel,151,339,105,40);dlg.CancelButton=cancel;
            Action validate=delegate{
                bool valid=true;
                for(int k=0;k<4;k++){
                    string line=fields[k].Text.Trim();bool fits=AgentPreferences.Valid(line);
                    int size=line.Sum(c=>c<128?1:2);
                    counters[k].Text=size+"/32";counters[k].ForeColor=fits?ash:Color.Salmon;
                    valid&=fits;
                }
                ok.Enabled=valid;note.ForeColor=valid?ash:Color.Salmon;
                note.Text=valid?"汉字占 2 格，半角英文占 1 格。设置保存在本机。":"请勿留空、超出 32 格或输入表情符号。";
            };
            foreach(var text in fields)text.TextChanged+=delegate{validate();};
            validate();dlg.ActiveControl=fields[activity.Pose];
#if POCKET_TEST
            dlg.Opacity=0;
            dlg.Shown+=delegate{
                using(var img=new Bitmap(dlg.Width,dlg.Height)){
                    dlg.DrawToBitmap(img,new Rectangle(0,0,dlg.Width,dlg.Height));
                    img.Save(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Pocket-StateEditor.png"),System.Drawing.Imaging.ImageFormat.Png);
                }
                fields[0].Text="";if(ok.Enabled)throw new Exception("Empty state accepted");
                fields[0].Text="Ready";if(!ok.Enabled)throw new Exception("Valid caption rejected");
                dlg.DialogResult=DialogResult.Cancel;
            };
#endif
            if(dlg.ShowDialog(this)!=DialogResult.OK)return;
            prefs.Lines=fields.Select(f=>f.Text.Trim()).ToArray();prefs.Align=align.SelectedIndex;
            PersistCaptions();state.Text="四种状态文字已保存。";
        }
    }
}
