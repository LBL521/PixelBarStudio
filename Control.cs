using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Media;

sealed partial class Bar {
    public static readonly byte[] Slots={10,9,3,0,0,15};
    public static readonly byte[] Eqs={0,2,6};
    public static readonly string[] EqNames={"音乐","电影","游戏"};
    static void Require(bool ok,string message="音箱未确认设置，请刷新状态。"){
        if(!ok) throw new IOException(message);
    }
    public byte[] Volume(){
        var b=Query(0x66); Require(b.Length==2 && b[0]==16 && b[1]<=16,"音量范围不匹配。");return b;
    }
    public int Step(int delta){
        Require(delta==1 || delta==-1);
        int v=Volume()[1], target=Math.Min(16,Math.Max(0,v+delta));
        if(v!=target){
            Send(0x67,(byte)target);Thread.Sleep(45);Send(0x67,(byte)target);Thread.Sleep(260);
            Require(Volume()[1]==target);
        }
        return target;
    }
    void Repeat(byte op,params byte[] data){
        for(int i=0;i<3;i++){Send(op,data);Thread.Sleep(42);}
        Thread.Sleep(100);
    }
    public void Eq(byte index){
        Require(Eqs.Contains(index));Repeat(0xC4,index);
        var b=Query(0xD5);Require(b.Length>0 && b[0]==index);
    }
    public byte[] Lamp(){
        var b=Query(0x6A);
        Require(b.Length>=44 && b[1]>=1 && b[1]<=6 && b[38]==7,"灯效格式不匹配。");return b;
    }
    public void Lighting(int effect,Color c,int level,int speed){
        Require(effect>=1 && effect<=6 && level>=20 && level<=100 && speed>=1 && speed<=10);
        var prior=Lamp();
        Require(prior[0]==0x20,"此设备的灯效格式与 A160 不一致。");
        int p=2+6*(effect-1);
        Require(prior[p]==effect,"无法确认灯效编号。");
        byte rate=effect==1?(byte)speed:prior[p+5];
        if(effect!=1 && effect!=3)c=Color.FromRgb(prior[p+1],prior[p+2],prior[p+3]);
        var data=new byte[]{prior[0],(byte)effect,c.R,c.G,c.B,(byte)level,rate};
        var reply=Ask(0x6B,data);
        Require(reply.SequenceEqual(data),"音箱未确认灯效指令，请刷新状态。");
        Thread.Sleep(75);
        var b=Lamp();
        if(b[1]!=effect||b[p+4]!=level||((effect==1||effect==3)&&(b[p+1]!=c.R||b[p+2]!=c.G||b[p+3]!=c.B))){
            Thread.Sleep(375);b=Lamp();
        }
        Require(b[1]==effect && b[p+4]==level,"未确认灯效或亮度，请刷新。");
        if(effect==1 || effect==3)
            Require(b[p+1]==c.R && b[p+2]==c.G && b[p+3]==c.B,"未确认灯色，请刷新。");
    }
    public void Power(bool on){
        Lamp();Repeat(0x6B,0,0,0,0,(byte)(on?1:0),255,255);
        Require(Lamp()[41]==(on?1:0));
    }
    static Color Tint(byte[] b){return Color.FromRgb(b[1],b[2],b[3]);}
    void Setting(int type,Color c,int mode,int cat,int id){
        Send(0xEF,(byte)type,c.R,c.G,c.B,0,(byte)mode,(byte)cat,(byte)id,255);
        Thread.Sleep(95);
    }
    public void Paint(Color c){
        Setting(3,c,0,255,255);
        Require(Tint(Screen())==c,"未确认屏幕主题色。");
    }
    void Verify(int mode,int cat,int id){
        var b=Screen();Require(b[5]==mode && b[6]==cat && b[7]==id,"设备未确认显示模式，请检查屏幕。");
    }
    public void Pattern(int cat,int id){
        Require(id>=0 && ((cat==8 && id<4) || (cat==0 && id<11) || (cat>=1 && cat<=7 && id==SlotsFor(cat))));
        Setting(cat==0 || cat==8 ? 1:2,Tint(Screen()),1,cat,id);Thread.Sleep(275);Verify(1,cat,id);
    }
    static int SlotsFor(int cat){return cat==1?3:Slots[cat-2];}
    public static string Fit(string s){
        int w=0;
        for(int i=0;i<s.Length;i++){
            char c=s[i];
            if(char.IsControl(c)||char.IsSurrogate(c))return FilterCaption(s);
            w+=c<128?1:2;
            if(w>32)return s.Substring(0,i);
        }
        return s;
    }
    static string FilterCaption(string s){
        int w=0;
        var sb=new StringBuilder(32);
        foreach(char c in s){
            if(char.IsControl(c)||char.IsSurrogate(c)) continue;
            w+=c<128?1:2;
            if(w>32)break;
            sb.Append(c);
        }
        return sb.ToString();
    }
    void WriteText(byte[] raw){
        Require(raw.Length<=48);
        var reply=Ask(0xE8,new byte[]{0,(byte)raw.Length}.Concat(raw).ToArray());
        Require(reply.Length==1 && reply[0]==1,"音箱拒绝了文字。");
        Thread.Sleep(60);Require(Text().Skip(4).SequenceEqual(raw),"文字回读与发送内容不一致。");
    }
    public void Caption(string s,int align){
        Require(align>=0 && align<=3 && s.Length>0 && Fit(s)==s,"请使用最多 16 个汉字或 32 个英文字符，不含表情。");
        int cat=align==3?1:0,id=align==3?1:align;
        var b=Screen();
        if(b[5]!=2 || b[6]!=cat || b[7]!=id)Setting(1,Tint(b),2,cat,id);
        WriteText(Encoding.UTF8.GetBytes(s)); Verify(2,cat,id);
    }
    public sealed class Backup { public byte[] state, text; }
    public Backup Save(){
        var b=Screen();var t=Text();
        Require((b[5]==1 || b[5]==2) && t[3]<=48,"当前屏幕模式无法备份。");
        return new Backup{state=b,text=t};
    }
    public void Restore(Backup saved){
        var s=saved.state;
        if(!Text().Skip(4).SequenceEqual(saved.text.Skip(4)))WriteText(saved.text.Skip(4).ToArray());
        var c=Tint(s);
        if(Tint(Screen())!=c) Paint(c);
        Setting(s[5]==1 && s[6]>=1 && s[6]<=7?2:1,c,s[5],s[6],s[7]);Thread.Sleep(280);
        Verify(s[5],s[6],s[7]);
    }

    // A160: two 532-byte groups per frame. The first 8 rows of
    // each group need horizontal compensation relative to rows 8..15.
    public static byte[] Encode(byte[][] frames,int cat,int delay){
        Require(cat>=1 && cat<=7 && frames.Length>=1 && frames.Length<=8 && delay>=100 && delay<=1000);
        var b=new byte[1064*frames.Length];
        for(int i=0;i<frames.Length;i++){
            Require(frames[i].Length==8192);
            for(int j=0;j<2;j++){
                int start=(2*i+j)*532;
                b[start]=(byte)cat;b[start+2]=(byte)(8*i+j*4);
                b[start+3]=(byte)(delay>>8); b[start+4]=(byte)delay;
                for(int y=0;y<16;y++)for(int x=0;x<256;x++){
                    if(frames[i][(16*j+y)*256+x]==0)continue;
                    int col=y<8?(x+246)%256:x+256;
                    b[start+20+col]|=(byte)(1<<(y%8));
                }
            }
        }
        return b;
    }
    public void Upload(byte[][] frames,int cat,int delay){
        var data=Encode(frames,cat,delay);
        int slot=SlotsFor(cat);
        var color=Tint(Screen());
        bool pending=false;
        try{Receive(0x17,null,400);pending=true;}catch(TimeoutException){}
        Require(!pending,"已有图案正在传输，请稍后重试。");
        Setting(2,color,1,cat,255); Thread.Sleep(310);
        Setting(1,color,1,cat,slot);Thread.Sleep(160);
        Send(0x17,0,0,0,0,(byte)(data.Length>>8),(byte)data.Length);
        var ready=Receive(0x17,p=>p.Length==4 && p[0]==0 && p[1]==1,3000);
        int block=ready[2]*256+ready[3];Require(block>=1 && block<=53,"无效分块。");
        block=Math.Min(block,50);
        bool done=false;
        for(int pos=0,seq=0;pos<data.Length;pos+=block,seq++){
            int size=Math.Min(block,data.Length-pos);
            var chunk=new byte[size+4];
            chunk[1]=2;chunk[2]=(byte)(seq>>8);chunk[3]=(byte)seq;
            Array.Copy(data,pos,chunk,4,size);
            Send(0x17,chunk);
            var ack=Receive(0x17,p=>p.Length>=2 && p[0]==0 && (p[1]>=5 || (p[1]==3 &&
                (p.Length==2 || (p.Length==4 && p[2]*256+p[3]==seq)))),3000);
            if(ack[1]==5){Require(pos+size==data.Length,"音箱提前结束传输，图案可能不完整。");done=true;break;}
            Require(ack[1]==3,"图案分块被拒绝。");Thread.Sleep(32);
        }
        if(!done){
            Send(0x17,0,4);
            Receive(0x17,p=>p.Length>=2 && p[0]==0 && p[1]==5,5000);
        }
        Thread.Sleep(2500);Pattern(cat,slot);
    }
}
