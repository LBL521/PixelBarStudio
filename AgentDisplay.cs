using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Drawing;
using System.Drawing.Drawing2D;

sealed class AgentDisplay {
    static readonly string Data=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Codex-session.txt");
    public static string Root {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),@".codex\sessions");}}
    static readonly Regex Marker=new Regex(@"^\{""timestamp"":""([^""]+)"",(""(ordinal|seq)"":\d+,)?""type"":""event_msg"",""payload"":\{""type"":""(task_started|task_complete|turn_aborted|task_aborted|task_failed|turn_failed)""");
    string path="";
    long offset;
    DateTime activity=DateTime.MinValue;
    readonly byte[] prefix=new byte[384];
    int length;
    DateTime next=DateTime.MinValue,stamp=DateTime.MinValue;
    string kind="";
    static readonly Regex Transition=new Regex(@"^\{""timestamp"":""([^""]+)"",(?:""(?:ordinal|seq)"":\d+,)?""type"":""(?:event_msg|response_item)"",""payload"":\{""type"":""([a-z_]+)""");
    int phase=8;
    DateTime lastStep,executionUntil;
    public int Phase(DateTime now){
        if(State(now)!=1)return 0;
        // A fast command can start and finish between polls. Keep it visible briefly.
        if(phase==8 && now<executionUntil)return 1;
        return phase==1 && (now-lastStep).TotalSeconds>90?8:phase;
    }
    public string Hint="未选择会话";
    public DateTime Stamp {get{return stamp;}}
    public string ShortId {get{return path.Length<13?"":Path.GetFileNameWithoutExtension(path).Substring(Path.GetFileNameWithoutExtension(path).Length-6);}}
    public AgentDisplay(string name){SetPath(name);}
    public AgentDisplay(){
        try{if(File.Exists(Data))SetPath(File.ReadAllText(Data).Trim());}catch{}
    }
    void SetPath(string name){
        var m=Regex.Match(name,@"^rollout-(\d{4})-(\d\d)-(\d\d)T[\d-]+-[a-f0-9-]+\.jsonl$",RegexOptions.IgnoreCase);
        if(!m.Success)throw new IOException("请选择 Codex 会话文件。");
        path=Path.Combine(Root,m.Groups[1].Value,m.Groups[2].Value,m.Groups[3].Value,name);
        offset=length=0;kind="";stamp=activity=next=DateTime.MinValue;
    }
    public void Choose(string file){
        if(!Path.GetFullPath(file).StartsWith(Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("请选择 .codex 的 sessions 目录内的会话。");
        string name=Path.GetFileName(file);SetPath(name);
        File.WriteAllText(Data,name,Encoding.ASCII);
    }
    internal void Parse(string header){
        var change=Transition.Match(header);
        DateTimeOffset step;
        if(change.Success && DateTimeOffset.TryParse(change.Groups[1].Value,out step)){
            var signal=change.Groups[2].Value;
            lastStep=activity=step.UtcDateTime;
            switch(signal){
                case "task_started":phase=8;executionUntil=DateTime.MinValue;break;
                case "reasoning":case "function_call_output":case "custom_tool_call_output":
                case "exec_command_end":case "agent_message":phase=8;break;
                case "function_call":case "custom_tool_call":case "exec_command_begin":
                    phase=Regex.IsMatch(header,@"^.{0,175}""name"":""(?:functions\.)?request_user_input(?:_async)?""")?9:1;
                    executionUntil=phase==1?lastStep.AddSeconds(4):DateTime.MinValue;break;
                case "request_user_input":case "exec_approval_request":case "apply_patch_approval_request":
                case "approval_request":phase=9;executionUntil=DateTime.MinValue;break;
            }
        }
        var m=Marker.Match(header);
        if(!m.Success && header.Contains("event_msg")){
            DateTimeOffset when;
            int a=header.IndexOf("\"timestamp\":\"",StringComparison.Ordinal);
            if(a==1){
                int end=header.IndexOf('"',14);
                if(end>14 && DateTimeOffset.TryParse(header.Substring(14,end-14),out when))activity=when.UtcDateTime;
            }
        }
        DateTimeOffset t;
        if(m.Success && DateTimeOffset.TryParse(m.Groups[1].Value,out t)){
            stamp=activity=t.UtcDateTime;kind=m.Groups[4].Value;
        }
    }
    public void Watch(DateTime utc,byte[] chunk){
        if(utc<next)return;
        next=utc.AddSeconds(1);
        try{
            if(path.Length==0){Hint="未绑定会话，请选择本机 Codex 会话文件";return;}
            var file=new FileInfo(path);
            if(!file.Exists){kind="";offset=length=0;stamp=activity=DateTime.MinValue;Hint="未绑定会话，请选择本机 Codex 会话文件";return;}
            if(offset>0&&file.Length==offset)return;
            using(var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,1)){
                if(s.Length<offset){offset=0;length=0;kind="";stamp=activity=DateTime.MinValue;}
                if(offset==0 && s.Length>262144)offset=TailStart(s,chunk);
                s.Position=offset;
                long end=s.Length;
                while(s.Position<end){
                    int n=s.Read(chunk,0,(int)Math.Min(chunk.Length,end-s.Position));
                    if(n<=0)break;
                    int i=0;
                    while(i<n){
                        int j=Array.IndexOf(chunk,(byte)10,i,n-i);
                        int take=Math.Min(prefix.Length-length,(j<0?n:j)-i);
                        if(take>0){Buffer.BlockCopy(chunk,i,prefix,length,take);length+=take;}
                        if(j<0)break;
                        Parse(Encoding.UTF8.GetString(prefix,0,length));length=0;i=j+1;
                    }
                }
                offset=s.Position;
            }
            Hint=kind==""?"等待下一次任务":("会话 "+Path.GetFileName(path).Substring(8,10)+"  ·  "+stamp.ToLocalTime().ToString("HH:mm:ss")+"  "+(kind=="task_started"?"任务开始":kind=="task_complete"?"任务完成":"任务中止"));
        }catch(IOException){Hint="会话正在更新，稍后重读";}catch(UnauthorizedAccessException){kind="";Hint="无法读取选中的会话";}
    }
    // Seek backwards in bounded blocks so a large image or a tool result
    // between the latest task marker and EOF does not hide a running turn.
    internal static long TailStart(FileStream stream,byte[] buffer){
        long high=stream.Length;
        if(buffer.Length<=384)throw new ArgumentException("Buffer too small");
        while(high>0){
            long low=Math.Max(0,high-(buffer.Length-384));
            stream.Position=low;
            int size=0,read;
            while(size<buffer.Length && (read=stream.Read(buffer,size,buffer.Length-size))>0)size+=read;
            for(int i=size-1;i>=0;i--){
                if(buffer[i]!=123 || (i==0?low!=0:buffer[i-1]!=10))continue;
                int n=Math.Min(384,size-i);
                if(n<60)continue;
                int lf=Array.IndexOf(buffer,(byte)10,i,n);
                if(lf>=0)n=lf-i;
                if(Marker.IsMatch(Encoding.UTF8.GetString(buffer,i,n)))return low+i;
            }
            high=low;
        }
        return 0;
    }
    public int State(DateTime utc){
        if(kind=="task_started")return (utc-activity).TotalMinutes<30?1:0;
        if(kind=="task_complete" && (utc-stamp).TotalSeconds<18)return 2;
        if((kind.EndsWith("aborted")||kind.EndsWith("failed")) && (utc-stamp).TotalSeconds<18)return 3;
        return 0;
    }
    public static string Message(int state,long ticks){
        int phase=(int)((ticks/TimeSpan.TicksPerSecond/2)%3);
        if(state==1)return new[]{"(=^.^=)  Codex  [=  ]","(=o.o=)  Codex  [ = ]","(=^.^=)  Codex  [  =]"}[phase];
        if(state==2)return new[]{"*   任务完成   *","* +  任务完成  + *","* + * 任务完成 * + *"}[phase];
        return state==3?"(=o.o=)  已中止":"(=-.-=)  Codex 待命";
    }
}

static class PocketPixels {
    public static Bitmap Image(byte[] raw){
        var b=new Bitmap(256,32);
        using(var g=Graphics.FromImage(b))g.Clear(Color.FromArgb(11,16,20));
        for(int i=0;i<8192;i++)if(raw[i]!=0)b.SetPixel(i%256,i/256,Color.FromArgb(255,210,149));
        return b;
    }
    public static Bitmap Cat(int state,int f){
        var a=StarCat.Frame(f);
        for(int y=0;y<32;y++)for(int x=0;x<256;x++){
            if(x>=111&&x<150)continue;
            if((x>=86&&x<169) || state==2)a[y*256+x]=0;
        }
        if(state==1){
            for(int j=0;j<5;j++)for(int x=111;x<=139;x++)
                a[(26+j)*256+x]=(byte)(j%2==0 || x%3==0?1:0);
            for(int i=0;i<2;i++)for(int x=0;x<5;x++)for(int y=0;y<4;y++)
                a[(22+y+(i==f%2?2:0))*256+117+x+i*11]=1;
            for(int i=0;i<4;i++)for(int x=0;x<11;x++)
                if(x<2+(f+i*4)%10)a[(7+4*i)*256+94+x]=1;
        }
        if(state==2){
            for(int k=0;k<4;k++){
                int radius=(f+3*k)%8+1;
                for(int j=0;j<12;j++){
                    double angle=j*Math.PI/6;
                    int x=new[]{28,81,174,227}[k]+(int)(radius*2*Math.Cos(angle));
                    int y=14+(int)(radius*1.55*Math.Sin(angle));
                    a[y*256+x]=a[y*256+x+1]=1;
                }
            }
        }
        return Image(a);
    }
}
