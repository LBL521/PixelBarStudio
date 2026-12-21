using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Threading;
using System.Web.Script.Serialization;
using Windows.Media.Control;

sealed class Track {
    public string Name="",Artist="",Source="";
    public bool Playing;
    public Windows.Storage.Streams.IRandomAccessStreamReference Thumbnail;
    public long Position=-1,Started,Id,Duration;
    string key,oldName,oldArtist,oldSource;
    public string Key {
        get{
            if(key==null||Name!=oldName||Artist!=oldArtist||Source!=oldSource){
                key=Source+"\n"+Name+"\n"+Artist;oldName=Name;oldArtist=Artist;oldSource=Source;
            }
            return key;
        }
    }
    public string Caption {get{return Name+(Artist.Length>0?"  /  "+Artist:"");}}
}
static class Netease {
    const string DLL="winsqlite3.dll";
    [DllImport(DLL,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_open_v2(byte[] path,out IntPtr db,int flags,IntPtr vfs);
    [DllImport(DLL,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_prepare16_v2(IntPtr db,[MarshalAs(UnmanagedType.LPWStr)]string sql,int n,out IntPtr stmt,IntPtr tail);
    [DllImport(DLL,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_step(IntPtr stmt);
    [DllImport(DLL,CallingConvention=CallingConvention.Cdecl)]static extern IntPtr sqlite3_column_text16(IntPtr stmt,int i);
    [DllImport(DLL,CallingConvention=CallingConvention.Cdecl)]static extern long sqlite3_column_int64(IntPtr stmt,int i);
    [DllImport(DLL,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(DLL,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_close(IntPtr db);
    sealed class Artist {public string name {get;set;}}
    sealed class Song {public string name {get;set;} public long id{get;set;} public long duration{get;set;} public Artist[] artists{get;set;}}
    sealed class Reply {public Lrc lrc{get;set;} public Lrc tlyric{get;set;}}
    sealed class Lrc {public string lyric{get;set;}}
    [DllImport(DLL,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_bind_text16(IntPtr stmt,int index,[MarshalAs(UnmanagedType.LPWStr)]string value,int length,IntPtr destructor);
    // Older rows can identify a recording, but never give the current playback position.
    static string Artists(string value){
        return System.Text.RegularExpressions.Regex.Replace((value??"").Trim(),@"\s*(?:/|、|,|，|&|;|；)\s*","/").ToLowerInvariant();
    }
    static bool Matches(Track t,Song s,bool requireArtist){
        if(s==null||s.id<=0||!String.Equals((s.name??"").Trim(),t.Name.Trim(),StringComparison.OrdinalIgnoreCase))return false;
        if(String.IsNullOrWhiteSpace(t.Artist))return !requireArtist;
        if(s.artists==null||s.artists.Length==0)return false;
        var artists=String.Join("/",s.artists.Where(a=>a!=null).Select(a=>(a.name??"").Trim()));
        // CloudMusic SMTC often publishes only the first credited artist on collaborations.
        string reported=Artists(t.Artist);
        return Artists(artists)==reported || (s.artists.Length>1 && s.artists[0]!=null &&
               Artists(s.artists[0].name)==reported);
    }
    internal static bool MatchRecent(Track track,System.Collections.Generic.IEnumerable<string> rows){
        Song match=null;
        var serializer=new JavaScriptSerializer();
        foreach(string row in rows){
            Song s;
            try{s=serializer.Deserialize<Song>(row);}catch(ArgumentException){continue;}catch(InvalidOperationException){continue;}
            if(!Matches(track,s,true))continue;
            if(match!=null&&match.id!=s.id)return false;
            match=s;
        }
        if(match==null)return false;
        track.Id=match.id;track.Duration=match.duration;track.Started=0;return true;
    }
    static bool MatchTable(IntPtr db,Track t,string sql){
        IntPtr stmt=IntPtr.Zero;
        try{
            if(sqlite3_prepare16_v2(db,sql,-1,out stmt,IntPtr.Zero)!=0||
                sqlite3_bind_text16(stmt,1,new JavaScriptSerializer().Serialize(t.Name.Trim()),-1,new IntPtr(-1))!=0)return false;
            var rows=new System.Collections.Generic.List<string>();int result;
            while((result=sqlite3_step(stmt))==100){
                if(rows.Count>=64)return false;
                rows.Add(Marshal.PtrToStringUni(sqlite3_column_text16(stmt,0)));
            }
            return result==101 && MatchRecent(t,rows);
        }finally{if(stmt!=IntPtr.Zero)sqlite3_finalize(stmt);}
    }
    public static void Match(Track track,bool changed){
        IntPtr db=IntPtr.Zero,stmt=IntPtr.Zero;
        try{
            var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"NetEase\CloudMusic\Library\webdb.dat");
            if(!File.Exists(path)||sqlite3_open_v2(Encoding.UTF8.GetBytes(path+"\0"),out db,1,IntPtr.Zero)!=0)return;
            if(sqlite3_prepare16_v2(db,"SELECT playtime,jsonStr FROM historyTracks ORDER BY playtime DESC LIMIT 1",-1,out stmt,IntPtr.Zero)==0&&sqlite3_step(stmt)==100){
                var song=new JavaScriptSerializer().Deserialize<Song>(Marshal.PtrToStringUni(sqlite3_column_text16(stmt,1)));
                if(Matches(track,song,false)){
                    track.Id=song.id;track.Duration=song.duration;track.Started=sqlite3_column_int64(stmt,0);
                    return;
                }
            }
            if(stmt!=IntPtr.Zero){sqlite3_finalize(stmt);stmt=IntPtr.Zero;}
            if(!changed||String.IsNullOrWhiteSpace(track.Artist))return;
            // Look up the title locally. Never send a title or artist to a search service.
            const string clause=" WHERE instr(lower(jsonStr),lower(?1))>0 LIMIT 65";
            if(!MatchTable(db,track,"SELECT jsonStr FROM historyTracks"+clause))
                MatchTable(db,track,"SELECT jsonStr FROM dbTrack"+clause);
        }catch(Exception){/* Other clients may have a different cache schema. */}
        finally{if(stmt!=IntPtr.Zero)sqlite3_finalize(stmt);if(db!=IntPtr.Zero)sqlite3_close(db);}
    }
    public static Lyrics Fetch(long id,CancellationToken token){
        if(id<=0)return null;
        var req=(HttpWebRequest)WebRequest.Create("https://music.163.com/api/song/lyric?id="+id+"&lv=-1&kv=-1&tv=-1");
        req.Referer="https://music.163.com/";req.Timeout=6000;req.ReadWriteTimeout=6000;
        req.UserAgent="PixelBarPocket/3";req.AllowAutoRedirect=false;
        token.ThrowIfCancellationRequested();
        using(token.Register(req.Abort))
        using(var response=req.GetResponse())
        using(var stream=response.GetResponseStream())
        using(var reader=new StreamReader(stream,Encoding.UTF8)){
            char[] buffer=new char[4096];var body=new StringBuilder();int length;
            while((length=reader.Read(buffer,0,buffer.Length))>0){
                if(body.Length+length>=1048576)return null;
                body.Append(buffer,0,length);
            }
            token.ThrowIfCancellationRequested();
            var data=new JavaScriptSerializer().Deserialize<Reply>(body.ToString());
            if(data==null||data.lrc==null||String.IsNullOrWhiteSpace(data.lrc.lyric))return null;
            return new Lyrics(data.lrc.lyric,data.tlyric==null?null:data.tlyric.lyric);
        }
    }
}

static partial class NowPlaying {
    public static async Task<Track> Snapshot(string previous,bool onlyCloud=false){
        try{return await ReadTrack(previous,onlyCloud).ConfigureAwait(false);}
        catch{manager=null;throw;}
    }
    static async Task<Track> ReadTrack(string previous,bool onlyCloud){
        if(manager==null)manager=await Read(GlobalSystemMediaTransportControlsSessionManager.RequestAsync()).ConfigureAwait(false);
        var session=onlyCloud?null:manager.GetCurrentSession();
        foreach(var s in manager.GetSessions()){
            if(s.SourceAppUserModelId.IndexOf("cloudmusic",StringComparison.OrdinalIgnoreCase)<0)continue;
            var info=s.GetPlaybackInfo();
            if(info==null)continue;
            if(info.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing){session=s;break;}
            if(session==null)session=s;
        }
        if(session==null)return null;
        var m=await Read(session.TryGetMediaPropertiesAsync()).ConfigureAwait(false);
        var t=new Track{Name=m.Title??"",Artist=m.Artist??"",Source=session.SourceAppUserModelId??"",
            Playing=session.GetPlaybackInfo().PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing};
        try{if(t.Playing)t.Thumbnail=m.Thumbnail;}catch(COMException){}
        var timeline=session.GetTimelineProperties();
        if(timeline!=null && (timeline.EndTime.TotalSeconds>0 || timeline.Position.TotalSeconds>0)){
            t.Position=(long)timeline.Position.TotalMilliseconds;
            double lag=(DateTimeOffset.UtcNow-timeline.LastUpdatedTime).TotalMilliseconds;
            if(t.Playing && lag>0 && lag<3600000)t.Position+=(long)lag;
            if(timeline.EndTime.TotalSeconds>0)t.Position=Math.Min(t.Position,(long)timeline.EndTime.TotalMilliseconds);
        }
        if(t.Source.IndexOf("cloudmusic",StringComparison.OrdinalIgnoreCase)>=0 && t.Name.Length>0)Netease.Match(t,t.Key!=previous);
        return t;
    }
}
sealed class SongView {
    public bool Online=true,Manual;
    public Track Song;
    public Lyrics Content;
    public int Language,Width=28,Motion=1;
    public LyricPage Current=new LyricPage();
    public string Whole="";
    string wholeTop,wholeBottom,lastCaption,caption;
    int captionWidth;
    string[] titleParts;
    public string Note="等待读取播放器";
    long position,at,adjustment,attempt,retryAt;
    int retries;
    internal Func<long,CancellationToken,Lyrics> Fetch=Netease.Fetch;
    CancellationTokenSource pending;
    void InvalidateLookup(){
        generation++;
        var previous=pending;pending=null;
        if(previous!=null)previous.Cancel();
        Whole="";wholeTop=wholeBottom=lastCaption=caption=null;
        titleParts=null;Current=new LyricPage();
    }
    bool running;
    int generation;
    public static long Now {get{return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();}}
    public long Millis(long now){return Math.Max(0,position+adjustment+(running?now-at:0));}
    public void Seek(long ms){adjustment=ms-position-(running?Now-at:0);}
    public void Nudge(int ms){adjustment+=ms;}
    public void SetLocal(Lyrics file){
        InvalidateLookup();Content=file;Manual=true;Note="本地 LRC";
        if(Song==null){at=Now;position=adjustment=0;running=true;}
    }
    public void Reset(){InvalidateLookup();attempt=retryAt=0;retries=0;Manual=false;Content=null;Note=Online?"等待匹配歌词":"只显示曲名";}
    public void Update(Track t,long now){
        if(t==null){
            if(Song!=null){Reset();Song=null;running=false;}
            if(!Manual)Note="等待播放器";return;
        }
        bool fresh=Song==null||Song.Key!=t.Key||(t.Id>0 && Song.Id>0 && t.Id!=Song.Id);
        if(fresh){
            Reset();adjustment=0;
            long elapsed=now-t.Started;
            position=t.Started>0 && elapsed>=0 && elapsed<t.Duration?elapsed:0;
        }else{
            if(running)position+=Math.Max(0,now-at);
            // A track can be published before its playback row. Only trust a new start
            // if it arrived recently. Older entries identify tracks, not elapsed time.
            long elapsed=now-t.Started;
            if(t.Started>Song.Started && elapsed>=0 && elapsed<t.Duration && running && t.Playing &&
                ((Song.Started==0 && position<5000) || position>t.Duration-4000) && t.Started>=at-4000 && adjustment==0){
                position=elapsed;
            }
        }
        if(t.Position>=0)position=t.Position;
        if(!fresh && t.Id==0 && Song.Id>0){t.Id=Song.Id;t.Started=Song.Started;t.Duration=Song.Duration;}
        if(!fresh && t.Started==0 && t.Id==Song.Id)t.Started=Song.Started;
        Song=t;at=now;running=t.Playing;
        if(!Manual && t.Id<=0 && Online)Note="未匹配到歌曲编号，显示歌名";
    }
    public async Task Lookup(){
        if(!Online||Manual||Song==null||Song.Id<=0||attempt==Song.Id||Now<retryAt)return;
        long id=attempt=Song.Id;int ver=generation;
        Note=retries==0?"正在向网易云请求歌词":"正在重试歌词";
        var request=pending=new CancellationTokenSource();
        var token=request.Token;
        try{
            var lrc=await Task.Run(()=>Fetch(id,token),token);
            if(ver!=generation)return;
            Content=lrc;Note=lrc==null?"没有可用歌词":"网易云歌词";
        }catch{
            if(ver!=generation)return;
            if(retries<3){
                int seconds=new[]{2,6,15}[retries++];
                retryAt=Now+1000L*seconds;attempt=0;
                Note="歌词请求失败，"+seconds+" 秒后重试";
            }else Note="联网失败，可重新选择歌词模式重试";
        }finally{
            if(pending==request)pending=null;
            request.Dispose();
        }
    }
    public string ReadLine(long now,int fixedLanguage=-1,bool animate=false){
        long ms=Millis(now);
        Current=Content==null?new LyricPage():fixedLanguage<0?
            Content.Page(ms,Language,Width,Song==null?0:Song.Duration,Motion):
            Content.Page(ms,fixedLanguage,32,Song==null?0:Song.Duration,animate?4:0,true);
        if(Current.Original!=wholeTop||Current.Translation!=wholeBottom){
            wholeTop=Current.Original;wholeBottom=Current.Translation;
            Whole=wholeTop+(wholeBottom==""?"":Environment.NewLine+wholeBottom);
        }
        if(Current.Display.Length!=0)return Current.Display;
        if(Song==null)return Manual?"...":"等待播放音乐";
        wholeTop=null;
        if(titleParts==null||captionWidth!=Width||lastCaption!=Song.Key){
            lastCaption=Song.Key;captionWidth=Width;
            caption=Song.Name.Length==0?"播放器未提供曲名":Song.Caption;
            titleParts=Lyrics.Split(caption,Width);
        }
        Whole=caption;var parts=titleParts;
        if(parts.Length==0)return "...";
        int n=(int)((ms/2400)%parts.Length);
        Current.Label=parts.Length>1?"曲名 "+(n+1)+"/"+parts.Length:"曲名";
        return parts[n];
    }
    public string Status(){
        long s=Millis(Now)/1000;
        string clock=String.Format("{0:00}:{1:00}",s/60,s%60);
        string timing=Song==null?"独立计时":!running?"已暂停":adjustment!=0?"已校准":Song.Position>=0?"播放器进度":"估算进度";
        return Current.Label+"  ·  "+Note+"  ·  "+timing+" "+clock+(Song==null?"":"  ·  "+Song.Name);
    }
}
