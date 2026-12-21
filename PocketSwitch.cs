using System;
using System.Windows.Forms;
using System.IO;
using System.Threading.Tasks;

// The physical picture key advances the A160's built-in list. Only react to a change
// in the display address. A software selection already matches expected.
sealed partial class PocketDisplay {
    internal static bool Entry(byte[] s){
        return s!=null && s.Length>=8 && s[5]==1 && s[6]==2 && s[7]==10;
    }
    internal static bool Moved(byte[] before,byte[] after){
        return before!=null && after!=null && before.Length>=8 && after.Length>=8 &&
            (before[5]!=after[5] || before[6]!=after[6] || before[7]!=after[7]);
    }
    internal bool Changed(byte[] observed){return Owned && Moved(expected.state,observed);}
    internal byte[] External {get;private set;}
    internal void YieldScreen(Bar bar,byte[] current){
        bool moved=Changed(current);
        External=moved?current:null;
        try{
            // Remove the short-lived lyrics when the hardware has switched away.
            // Do not select the old screen or change the new preset.
            if(moved && intensity!=100 && current[1]==expected.state[1] && current[2]==expected.state[2] && current[3]==expected.state[3]){
                var baseColor=original.state;
                bar.Paint(System.Windows.Media.Color.FromRgb(baseColor[1],baseColor[2],baseColor[3]));
            }
            if(moved && Overlay && current[5]==1 && current.Length==12 &&
                current[9]==expected.state[9] && current[11]==expected.state[11]){
                try{
                    bar.SendLyric(new byte[0]);
                    if(original.state[9]!=current[9]||original.state[11]!=current[11])
                        bar.LyricEffect(intensity==100?current:original.state,original.state[9],original.state[10],original.state[11]);
                }catch(IOException){}catch(TimeoutException){}
            }
        }finally{Clear();}
    }
    internal byte[] CheckKey(){
        using(var bar=new Bar()){
            var current=bar.Screen();
            if(Changed(current))YieldScreen(bar,current);
            return current;
        }
    }
}

// Require two matching reads. Only check faster while confirming the entry.
sealed class EntryDelay {
    public const int NormalMs=460,ConfirmMs=240;
    DateTime? first;
    public int Interval{get{return first.HasValue?ConfirmMs:NormalMs;}}
    public void Reset(){first=null;}
    public bool Confirm(bool entry,DateTime now){
        if(!entry){Reset();return false;}
        if(!first.HasValue || now<first.Value || (now-first.Value).TotalSeconds>2){
            first=now;return false;
        }
        if((now-first.Value).TotalMilliseconds<ConfirmMs-15)return false;
        Reset();return true;
    }
    // A preset change can temporarily cover a newly accepted lyric. Refresh the
    // current page once after entry, never queue a copy of the old lyric.
    public static DateTime RefreshAt(bool entering,DateTime started,DateTime finished){
        return entering?started.AddMilliseconds(1250):finished.AddMilliseconds(3500);
    }
}

sealed partial class Pocket {
    readonly Timer speakerPoll=new Timer{Interval=EntryDelay.NormalMs};
    readonly EntryDelay entryDelay=new EntryDelay();
    readonly MenuItem keyOption=new MenuItem("音箱切到绫波丽时进入智能场景");
    bool speakerPaused,readingKey;
    DateTime keyReturnUntil=DateTime.MinValue;
    void ResetEntry(){
        entryDelay.Reset();
        speakerPoll.Interval=entryDelay.Interval;
        keyReturnUntil=DateTime.MinValue;
    }
    void SetupSpeakerKey(){
        keyOption.Checked=scenes.SpeakerKey;
        keyOption.Click+=delegate{
            scenes.SpeakerKey=keyOption.Checked=!keyOption.Checked;
            try{scenes.Save();}catch(Exception e){state.Text=e.Message;}
            if(!scenes.SpeakerKey && speakerPaused){speakerPaused=false;CancelWatch();}
            ControlsState();
        };
        speakerPoll.Tick+=delegate{CheckSpeakerKey();};
    }
    void SpeakerControls(){
        if(speakerPaused){
            badge.Text="音箱手动切换";
            tray.Text=AppName+" · 切到绫波丽恢复智能场景";
            sync.Text="恢复智能场景";
            stopMenu.Text="停止按键联动";stopMenu.Enabled=!busy;
        }
        if(scenes.SpeakerKey && (speakerPaused||active) && !quitting && !stopping){
            if(!speakerPoll.Enabled)speakerPoll.Start();
        }else speakerPoll.Stop();
    }
    void WaitForEntry(byte[] observed){
        active=false;
        speakerPaused=scenes.SpeakerKey && observed!=null;
        ResetEntry();
        if(!speakerPaused)CancelWatch();
        state.Text=speakerPaused?"已让出屏幕 · 音箱切到绫波丽后自动恢复智能场景。":"检测到外部切换，已让出音箱屏幕。";
    }
    void ResumeSmart(){
        if(busy||stopping||quitting)return;
        speakerPaused=false;ResetEntry();
        keyReturnUntil=DateTime.UtcNow.AddSeconds(4);
        sent="";sentAlign=-1;prevTone=-1;greetUntil=DateTime.MinValue;
        lamp.Reset();active=true;nextMusic=DateTime.MinValue;
        state.Text="已从音箱进入智能场景。";
        SelectMode(9);
    }
    async void CheckSpeakerKey(){
        if(!scenes.SpeakerKey||readingKey||quitting||stopping||busy||
            (!speakerPaused && (!active||!display.Owned)))return;
        readingKey=true;
        try{
            bool wasPaused=speakerPaused;
            var mode=await Task.Run(()=>display.CheckKey());
            if(quitting||stopping||busy||!scenes.SpeakerKey||speakerPaused!=wasPaused)return;
            if(!wasPaused){
                if(!active||display.Owned||display.External==null)return;
                WaitForEntry(mode);
                busy=true;
                try{
                    if(lamp.Owned)await Task.Run(()=>lamp.Release());
                }finally{busy=false;ControlsState();Schedule();}
            }
            if(!speakerPaused)return;
            bool ready=entryDelay.Confirm(PocketDisplay.Entry(mode),DateTime.UtcNow);
            speakerPoll.Interval=entryDelay.Interval;
            if(ready)ResumeSmart();
        }catch(IOException){KeyUnavailable();}
        catch(TimeoutException){KeyUnavailable();}
        finally{readingKey=false;}
    }
    void KeyUnavailable(){
        ResetEntry();
        if(speakerPaused && !Bar.Connected()){
            speakerPaused=false;
            if(Smart)usbWatch.Start();
            ControlsState();Schedule();
        }
    }
}
