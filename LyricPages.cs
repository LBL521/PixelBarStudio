using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

sealed class LyricPage {
    public string Display="",Original="",Translation="",Label="";
    public int Number,Total;
    public double Progress;
    public bool Scrolling;
}
sealed class Lyrics {
    sealed class Cue {
        public int time;
        public string original="",translation="";
        public int width;
        public string[] first,second;
        public int[] originalOffsets,translationOffsets;
        public int[] originalTime,translationTime;
    }
    readonly Cue[] cues;
    public int Count{get{return cues.Length;}}
    public int Translated{get{return cues.Count(q=>q.translation!="");}}
    public static readonly string[] Languages={"智能双语","只看原文","译文优先","双语轮播"};
    static readonly Regex Stamp=new Regex(@"\[(\d{1,3}):([0-5]\d)(?:[.:](\d{1,3}))?\]");
    static readonly Regex TimeTag=new Regex(@"<\d{1,3}:[0-5]\d(?:[.:]\d{1,3})?>");
    static readonly Regex Spaces=new Regex(@"\s+");
    static string Normalize(string s){
        s=TimeTag.Replace(s,"").Replace("\\n","\n").Replace('\u3000',' ');
        var b=new StringBuilder();
        foreach(char c in s){
            if(char.IsSurrogate(c) || c=='\uFE0F' || c=='\u200B' || c=='\u200D' || c=='\uFEFF')continue;
            if(!char.IsControl(c)||char.IsWhiteSpace(c))b.Append(c);
        }
        return Spaces.Replace(b.ToString()," ").Trim();
    }
    static IEnumerable<KeyValuePair<int,string>> Parse(string input){
        if(String.IsNullOrWhiteSpace(input))yield break;
        var shift=Regex.Match(input,@"\[offset:([+-]?\d{1,7})\]",RegexOptions.IgnoreCase);
        int offset=shift.Success?int.Parse(shift.Groups[1].Value):0;
        foreach(string row in input.Split('\n')){
            var text=Stamp.Replace(row,"").Trim();
            foreach(Match m in Stamp.Matches(row)){
                int at=int.Parse(m.Groups[1].Value)*60000+int.Parse(m.Groups[2].Value)*1000+int.Parse(m.Groups[3].Value.PadRight(3,'0'))-offset;
                yield return new KeyValuePair<int,string>(at,text);
            }
        }
    }
    static bool Han(string s){return s.Any(c=>c>='\u3400' && c<='\u9fff');}
    static void Merge(Cue q,string line){
        string s=Normalize(line);
        if(s==""||s==q.original||s==q.translation)return;
        if(q.original=="")q.original=s;
        else if(q.translation=="")q.translation=s;
        else q.translation+=" "+s;
    }
    public Lyrics(string input,string translated=null){
        var map=new SortedDictionary<int,Cue>();
        foreach(var entry in Parse(input)){
            Cue q;
            if(!map.TryGetValue(entry.Key,out q))map[entry.Key]=q=new Cue{time=entry.Key};
            string[] pair=Regex.Split(entry.Value,@"\\n|\s+[|/／]\s+");
            if(pair.Length==2 && (Han(pair[0])!=Han(pair[1]) || entry.Value.Contains("\\n"))){
                Merge(q,pair[0]);Merge(q,pair[1]);
            }else Merge(q,entry.Value);
        }
        cues=map.Values.ToArray();
        if(cues.Length==0)throw new System.IO.IOException("未找到带时间戳的歌词。");
        foreach(var entry in Parse(translated)){
            int i=Find(entry.Key);
            if(i<0 || (i+1<cues.Length && entry.Key-cues[i].time>cues[i+1].time-entry.Key))i++;
            if(i<cues.Length && Math.Abs(cues[i].time-entry.Key)<=350 && cues[i].original!="")Merge(cues[i],entry.Value);
        }
    }
    int Find(long ms){
        int lo=0,hi=cues.Length;
        while(lo<hi){int mid=(lo+hi)/2;if(cues[mid].time<=ms)lo=mid+1;else hi=mid;}
        return lo-1;
    }
    static int Weight(char c){return c<128?1:2;}
    const string Breaks=" ，。！？、；：,.!?;:—-…";
    static readonly string[] Starts={"可是","如果","因为","所以","只是","但是","还是","直到","然后","让我们","我想","你说","也许","就像","仿佛","是否","再也","却又","而我","原来","我们","你们","他们"};
    static int BreakCost(string s,int end){
        char before=s[end-1],after=s[end];
        if(Breaks.IndexOf(after)>0)return 70;
        if(Breaks.IndexOf(before)>0)return 0;
        if(before==' '||after==' ')return 2;
        if(before<128 && after<128)return 80;
        foreach(string w in Starts)
            if(end+w.Length<=s.Length && String.CompareOrdinal(s,end,w,0,w.Length)==0)return 3;
        if("了啊吧吗呢呀过着".IndexOf(before)>=0)return 5;
        if("的地得了着吗吧呢啊".IndexOf(after)>=0 || "把被和向在从与让这那".IndexOf(before)>=0 || before==after)return 24;
        return 10;
    }
    static int[] Timing(string[] parts){
        var ticks=new int[parts.Length+1];
        for(int i=0;i<parts.Length;i++)ticks[i+1]=ticks[i]+10+parts[i].Sum(c=>Weight(c));
        return ticks;
    }
    public static string[] Split(string value,int width){
        string s=Normalize(value);
        width=Math.Max(8,Math.Min(width,32));
        var parts=new List<string>();
        int pos=0,remaining=0;
        foreach(char c in s)remaining+=Weight(c);
        while(pos<s.Length){
            // Balance the final two pages so a one-word tail does not occupy half the cue.
            int end=pos,units=0;
            int target=remaining>width && remaining<=2*width?(remaining+1)/2:width;
            int balanced=0,closest=Int32.MaxValue;
            for(;end<s.Length && units+Weight(s[end])<=width;end++){
                units+=Weight(s[end]);
                if(remaining>width && units>=width/3 && end+1<s.Length){
                    int cost=BreakCost(s,end+1);
                    int score=Math.Abs(units-target)+cost;
                    if(remaining<=2*width && remaining-units>width && s[end+1]!=' ')score+=35;
                    if(remaining-units<width/4)score+=16;
                    if(score<closest){closest=score;balanced=end+1;}
                }
            }
            if(end<s.Length && balanced!=0)end=balanced;

            string page=s.Substring(pos,end-pos).Trim();
            if(page!="")parts.Add(page);
            while(end<s.Length && s[end]==' ')end++;
            while(pos<end)remaining-=Weight(s[pos++]);
        }
        return parts.ToArray();
    }
    // Prefix widths permit seeking directly to any time without replaying old windows.
    static int[] Offsets(string line){
        var a=new int[line.Length+1];
        for(int i=0;i<line.Length;i++)a[i+1]=a[i]+Weight(line[i]);
        return a;
    }
    static string Window(string line,int[] offsets,int width,double progress){
        int overflow=offsets[line.Length]-width;
        if(overflow<=0)return line;
        int target=(int)Math.Round(progress*overflow);
        int start=Array.BinarySearch(offsets,target);
        if(start<0)start=~start;
        int end=start;
        while(end<line.Length && offsets[end+1]-offsets[start]<=width)end++;
        return line.Substring(start,end-start).Trim();
    }
    // Hold the beginning and end so both edges are readable even at a slow refresh rate.
    static double Travel(double fraction){
        return Math.Min(1,Math.Max(0,(fraction-0.16)/0.68));
    }
    public LyricPage Page(long ms,int language=0,int width=28,long duration=0,int motion=0,bool hold=false){
        var result=new LyricPage();
        int i=Find(ms);
        if(hold)while(i>=0&&cues[i].original=="")i--;
        if(i<0)return result;
        var q=cues[i];
        if(q.original=="")return result;
        if(q.width!=width || q.first==null){
            q.first=Split(q.original,width);q.second=Split(q.translation,width);q.width=width;
            q.originalTime=Timing(q.first);q.translationTime=Timing(q.second);
            q.originalOffsets=Offsets(q.original);q.translationOffsets=Offsets(q.translation);
        }
        int left=q.first.Length,right=q.second.Length;
        long span=i+1<cues.Length?cues[i+1].time-q.time:
            duration>q.time?Math.Min(9000,duration-q.time):Math.Max(4000,1500*(left+right));
        span=Math.Max(1,span);
        bool native=motion>=3;
        if(native)span=Math.Min(span,Math.Max(5000,2300L*(left+right)));
        bool both=right>0 && (language==3 || (language==0 && span>=(native?1550L:1000L)*(left+right)));
        bool translate=right>0 && language==2;
        int total=both?left+right:translate?right:left;
        int index=(int)Math.Min(total-1,Math.Max(0L,ms-q.time)*total/span);
        if((native||hold) && total>1){
            var first=q.originalTime;var last=q.translationTime;
            int originalLength=translate?0:first[left];
            int durationUnits=originalLength+(both||translate?last[right]:0);
            double tick=Math.Max(0,ms-q.time)*(double)durationUnits/span;
            bool useSecond=translate || (both && tick>=originalLength);
            var stops=useSecond?last:first;
            if(useSecond)tick-=originalLength;
            int n=Array.BinarySearch(stops,(int)Math.Min(tick,stops[stops.Length-1]));
            if(n<0)n=~n-1;
            index=Math.Min(n,stops.Length-2)+(useSecond && both?left:0);
        }
        bool second=translate || (both && index>=left);
        result.Display=second?q.second[both?index-left:index]:q.first[index];
        result.Original=q.original;result.Translation=q.translation;
        result.Number=index+1;result.Total=total;
        double elapsed=Math.Max(0L,ms-q.time)/(double)span;
        result.Progress=Travel(elapsed);
        if(motion==2)result.Progress=1-result.Progress;
        int pages=second?right:left;
        if(!native && motion!=0 && pages>1){
            var offsets=second?q.translationOffsets:q.originalOffsets;
            var line=second?q.translation:q.original;
            double part=(elapsed*total-(both && second?left:0))/pages;
            double timeForLine=span*(double)pages/total;
            // Fall back to the balanced pages if each update would skip too much text.
            if(timeForLine>=Math.Max(900,(offsets[line.Length]-width)*500.0/width)){
                double fraction=Travel(part);
                result.Display=Window(line,offsets,width,motion==2?1-fraction:fraction);
                result.Scrolling=true;
                result.Label=(second?"译文":"原文")+(motion==2?" 右滚":" 左滚");
                return result;
            }
        }
        result.Label=(second?"译文":right==0 && language==2?"无译文·原文":"原文")+
            (total>1?" "+(index+1)+"/"+total:"");
        return result;
    }
    public string At(long time){return Page(time).Display;}
}
