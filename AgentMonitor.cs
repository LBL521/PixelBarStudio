using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Runtime.InteropServices;

// Only local rollout paths are selected. No prompt, message, title or output fields.
static class RecentCodex {
    const string Dll="winsqlite3.dll";
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_open_v2(byte[] file,out IntPtr db,int flags,IntPtr vfs);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int n,out IntPtr stmt,IntPtr unused);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text16(IntPtr stmt,int col);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_close(IntPtr db);
    static byte[] Utf(string s){return Encoding.UTF8.GetBytes(s+"\0");}
    public static List<string> Names(){
        var root=Path.GetDirectoryName(AgentDisplay.Root);
        var dbPath=Directory.GetFiles(root,"state_*.sqlite").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        var names=new List<string>();
        if(dbPath==null)return names;
        IntPtr db=IntPtr.Zero,stmt=IntPtr.Zero;
        try{
            if(sqlite3_open_v2(Utf(dbPath),out db,1,IntPtr.Zero)!=0)return names;
            var sql="SELECT rollout_path FROM threads WHERE archived=0 AND agent_role IS NULL AND updated_at>=CAST(strftime('%s','now') AS INTEGER)-3600 ORDER BY updated_at DESC LIMIT 8";
            if(sqlite3_prepare_v2(db,Utf(sql),-1,out stmt,IntPtr.Zero)!=0)return names;
            int status;
            while((status=sqlite3_step(stmt))==100){
                var full=Marshal.PtrToStringUni(sqlite3_column_text16(stmt,0));
                if(String.IsNullOrEmpty(full))continue;
                if(full.StartsWith(@"\\?\"))full=full.Substring(4);
                if(!full.StartsWith(AgentDisplay.Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))continue;
                var name=Path.GetFileName(full);
                if(name.StartsWith("rollout-") && name.EndsWith(".jsonl"))names.Add(name);
            }
            if(status!=101)names.Clear();
        }finally{
            if(stmt!=IntPtr.Zero)sqlite3_finalize(stmt);
            if(db!=IntPtr.Zero)sqlite3_close(db);
        }
        return names;
    }
}
sealed class AgentStatus {
    public int Pose,Phase;
    public string Info="正在检查本机会话";
    public bool Ready;
}
sealed class AgentMonitor {
    readonly Dictionary<string,AgentDisplay> readers=new Dictionary<string,AgentDisplay>();
    readonly AgentDisplay pinned=new AgentDisplay();
    // Poll reads sessions sequentially. The per-session unfinished line stays on AgentDisplay.
    readonly byte[] scratch=new byte[32768+384];
    internal static AgentDisplay MostRelevant(IEnumerable<AgentDisplay> list,DateTime now){
        // Show the latest transition, then resume any other task still running.
        return list.OrderByDescending(a=>a.State(now)!=0).ThenByDescending(a=>a.Stamp).FirstOrDefault();
    }
    public AgentStatus Poll(bool auto){
        var live=new List<AgentDisplay>();
        var now=DateTime.UtcNow;
        string source="固定会话";
        if(auto){
            try{
                var names=RecentCodex.Names();
                foreach(string old in readers.Keys.Except(names).ToArray())readers.Remove(old);
                foreach(var name in names){
                    try{
                        AgentDisplay a;
                        if(!readers.TryGetValue(name,out a))readers[name]=a=new AgentDisplay(name);
                        a.Watch(now,scratch);
                        if(a.Stamp!=DateTime.MinValue)live.Add(a);
                    }catch(IOException){}
                }
            }catch(Exception){readers.Clear();}
            source=live.Count>0?"自动跟随":"自动跟随 · 回退到固定会话";
        }
        if(live.Count==0){pinned.Watch(now,scratch);live.Add(pinned);}
        var pick=MostRelevant(live,now);
        int count=live.Count(x=>x.State(now)==1);
        var info=source+"  ·  "+(pick.Stamp==DateTime.MinValue?pick.Hint:
            pick.ShortId+"  ·  "+pick.Stamp.ToLocalTime().ToString("HH:mm:ss"));
        if(count>1 || (count>0 && pick.State(now)!=1))info+="  ·  "+count+" 个任务进行中";
        return new AgentStatus{Ready=true,Pose=pick.State(now),Phase=pick.Phase(now),Info=info};
    }
}
sealed class AgentPreferences {
    public static readonly string[] Labels={"待命","工作中","已完成","已中止"};
    public string[] Lines={"Codex 待命","Codex 正在工作","任务完成啦","任务已中止"};
    public bool Auto=true;
    public int Align=1;
    public string Message="今天也要开心呀";
    public int MessageAlign=1;
    public static string FileName {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PixelBarPocket","captions.txt");}}
    public static bool Valid(string s){
        return !String.IsNullOrWhiteSpace(s) && Bar.Fit(s)==s && Encoding.UTF8.GetByteCount(s)<=48;
    }
    public static AgentPreferences Load(string name){
        var p=new AgentPreferences();
        try{
            if(!File.Exists(name))return p;
            var rows=File.ReadAllLines(name,Encoding.UTF8);
            int a,b;
            if(rows.Length!=8 || !Int32.TryParse(rows[1],out a)||a<0||a>3||
               !Int32.TryParse(rows[2],out b)||b<0||b>3 || !rows.Skip(3).All(Valid))return p;
            p.Auto=rows[0]=="auto";p.Align=a;p.MessageAlign=b;p.Message=rows[3];p.Lines=rows.Skip(4).ToArray();
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return p;
    }
    public void Save(string name){
        if(!Valid(Message)||Lines.Length!=4||!Lines.All(Valid))throw new IOException("请检查文字长度。");
        Directory.CreateDirectory(Path.GetDirectoryName(name));
        string tmp=name+".tmp";
        File.WriteAllLines(tmp,new[]{Auto?"auto":"fixed",Align.ToString(),MessageAlign.ToString(),Message}.Concat(Lines),Encoding.UTF8);
        if(File.Exists(name))File.Replace(tmp,name,null);else File.Move(tmp,name);
    }
}
