// Compile with the production C# sources. Only pure functions are called.
// Keep user state, device handles and the network out of the reference run.
using System;
using System.IO;
using System.Linq;
using System.Text;

static class Reference {
    static string Hex(byte[] data) { return data==null ? "-" : BitConverter.ToString(data).Replace("-",""); }
    static string Text(string text) { return Hex(Encoding.UTF8.GetBytes(text)); }
    static void Main(string[] args) {
        using(var w = new StreamWriter(args[0],false,new UTF8Encoding(false))) {
            foreach(byte op in new byte[]{0,0x17,0x66,0xE7,0xE8,0xEE,0xEF,255}) {
                for(int len=0;len<=57;len++) {
                    var data=Enumerable.Range(0,len).Select(i=>(byte)(op+71*i)).ToArray();
                    var req=Bar.Frame(op,data);
                    w.WriteLine("frame\t{0}\t{1}\t{2}",op,Hex(data),Hex(req));
                    foreach(byte tag in new byte[]{187,204}) {
                        byte[] response=(byte[])req.Clone();
                        response[0]=47;response[1]=tag;
                        response[6+len]=(byte)(response[6+len]+tag-170);
                        w.WriteLine("decode\t{0}\t{1}\t{2}",op,Hex(response),Hex(Bar.Decode(op,response)));
                        response[6+len]^=1;
                        w.WriteLine("decode\t{0}\t{1}\t{2}",op,Hex(response),Hex(Bar.Decode(op,response)));
                    }
                }
            }
            for(int cat=1;cat<=7;cat++) {
                var art=Art.Load(SceneRules.ArtPath(".",cat)).ToArray();
                if(art.Length!=8)throw new Exception("Missing animation frames");
                int ms=SceneRules.FrameMs(cat);
                w.WriteLine("pixels\t{0}\t{1}\t{2}\t{3}",cat,ms,Hex(art.SelectMany(a=>a).ToArray()),Hex(Bar.Encode(art,cat,ms)));
            }
            var rules=new SceneRules();
            for(int p=0;p<SceneRules.Priorities.Length;p++)for(int pose=0;pose<4;pose++)for(int flags=0;flags<8;flags++) {
                rules.Priority=p;
                var kind=rules.Decide((flags&1)!=0,(flags&2)!=0,pose,(flags&4)!=0);
                w.WriteLine("scene\t{0}\t{1}\t{2}\t{3}\t{4}",p,pose,flags,(int)kind,SceneRules.Tone(kind));
            }
            foreach(string s in new[]{"","A\tB\n中🍋","PixelBar / A160 test — ok? 用户手动切换后，等待两次确认。",
                "  今天，我们一起检查桌面上的一排像素灯！  ","<0:11.2>Alpha\\n Beta　Gamma",
                "abcdefghijklmnopqrstuvwxy0123456789","当前场景如果仍在运行，请保持画面，然后让我们切到下一页。",
                "沿着 12345 号公路，慢速前进，直到下一个出口。","abcd 🤖🌃 🚀 / 42 ？",new string('像',42)}) {
                w.WriteLine("fit\t{0}\t{1}",Text(s),Text(Bar.Fit(s)));
                foreach(int width in new[]{1,8,11,16,21,28,32,48})
                    w.WriteLine("split\t{0}\t{1}\t{2}",width,Text(s),string.Join(",",Lyrics.Split(s,width).Select(Text)));
            }
            foreach(string lrc in new[]{File.ReadAllText("示例歌词.lrc"),File.ReadAllText("双语分页示例.lrc"),
                "[offset:+100]\n[00:01][00:07.3]Desk preview / 本机预览\n[00:05.00]\n[00:10.050]Idle"}) {
                var track=new Lyrics(lrc);
                foreach(int width in new[]{16,32}){
                    w.WriteLine("track\t{0}\t{1}",width,Text(lrc));
                    for(int lang=0;lang<4;lang++)foreach(bool hold in new[]{false,true})
                        foreach(int ms in new[]{0,217,899,900,1749,2450,2999,3000,4571,4900,5100,6180,7200,9999,10000,11500,15551,18000,24999,25000,30000}) {
                            var page=track.Page(ms,lang,width,31000,4,hold);
                            w.WriteLine("page\t{0}\t{1}\t{2}\t{3}\t{4}\t{5}",lang,hold?1:0,ms,page.Number,page.Total,Text(page.Display));
                        }
                }
            }
        }
    }
}
