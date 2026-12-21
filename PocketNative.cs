using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Threading;

// A160 has a transient music overlay, separate from custom captions (source 0).
sealed partial class Bar {
    public byte[] ReadLyric(){
        var b=Ask(0xE7,14);
        Require(b.Length>=4 && b[0]==14 && b[2]>=48 && b[3]<=48 && b[3]<=b.Length-4,"原生歌词通道不可用，请选择自动分页。");
        return b.Skip(4).Take(b[3]).ToArray();
    }
    public void LyricEffect(byte[] state,byte enabled,byte style,byte effect){
        Require(state.Length==12 && enabled<=1 && style==0 && effect<=4);
        Send(0xEF,1,state[1],state[2],state[3],0,0,enabled,style,effect);
        Thread.Sleep(110);
    }
    public void SendLyric(byte[] line){
        Require(line.Length<=48);
        var ok=Ask(0xE8,new byte[]{14,(byte)line.Length}.Concat(line).ToArray());
        Require(ok.Length==1 && ok[0]==1,"音箱没有确认原生歌词，请切换到自动分页。");
    }
}

sealed partial class PocketDisplay {
    public const int Native=10;
    byte[] savedCue;
    bool Overlay {get{return savedCue!=null;}}
    static bool SameBase(Bar.Backup a,Bar.Backup b){
        return a.state.Skip(1).Take(8).SequenceEqual(b.state.Skip(1).Take(8)) && a.text.SequenceEqual(b.text);
    }
    void RestoreOverlay(Bar bar){
        if(intensity!=100)SetIntensity(bar,100);
        bar.SendLyric(savedCue);
        var s=original.state;
        bar.LyricEffect(s,s[9],s[10],s[11]);
        var restored=bar.Save();
        if(!Same(restored,original)){
            expected=restored;
            throw new IOException("歌词设置未恢复，请重试恢复。");
        }
        Clear();
    }
    bool SendOverlay(Bar bar,string line,int effect){
        if(effect<0 || effect>4 || line=="" || Bar.Fit(line)!=line)throw new ArgumentException("请检查歌词和动效。");
        if(!Overlay){
            var before=bar.Save();
            var s=before.state;
            if(s.Length!=12 || s[9]>1 || s[10]!=0 || s[11]>4)throw new IOException("此固件的歌词设置无法备份，请选择自动分页。");
            savedCue=bar.ReadLyric();
            original=expected=before;
        }
        var prior=expected;
        if(prior.state[9]!=1 || prior.state[11]!=effect){
            try{
                bar.LyricEffect(prior.state,1,0,(byte)effect);
                var got=bar.Save();
                if(!SameBase(prior,got)){Clear();return false;}
                expected=got;
                if(got.state.Length!=12 || got.state[9]!=1 || got.state[10]!=0 || got.state[11]!=effect)
                    throw new IOException("原生换句未生效，请选择自动分页。");
            }catch{
                if(Overlay){
                    try{var after=bar.Save();if(SameBase(prior,after))expected=after;}catch{}
                }
                throw;
            }
        }
        bar.SendLyric(Encoding.UTF8.GetBytes(line));
        return true;
    }
}
