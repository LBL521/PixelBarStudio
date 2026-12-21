using System;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using System.IO;

static class NightShow {
    public static readonly string[] Lines={
        "*    (=^.^=)    *   晚上好",
        "  *  (=^o^=)  *     喵",
        "   (=^.^=)  *   看星星",
        "   (=-.-=)   *   许个愿",
        "*  (=^.^=)    *   愿望收到",
        "    (=^o^=)   *   晚安"
    };
    public static readonly Color[] Lights={Color.FromRgb(85,162,255),Color.FromRgb(105,230,189),Color.FromRgb(255,168,100)};
    static bool Match(byte[] l,Color c, int level){
        return l[1]==3 && l[15]==c.R && l[16]==c.G && l[17]==c.B && l[18]==level;
    }
    public static bool Play(CancellationToken cancel, Action<int> show) {
        using(var d=new Bar()){
            var start=d.Save();
            var original=d.Lamp();
            bool lit=original[1]==3 && original[41]==1 && original[18]>=20 && original[18]<=100;
            bool changed=false,written=false;
            foreach(var line in Lines)if(Bar.Fit(line)!=line)throw new Exception("演示文字过长。");
            try {
                for(int i=0;i<Lines.Length;i++){
                    if(cancel.IsCancellationRequested)break;
                    if(lit && i%2==0){
                        changed=true;
                        var c=Lights[i/2];
                        int v=Math.Min(60,(int)original[18]);
                        try{d.Lighting(3,c,v,8);}catch(IOException){lit=false;}
                        if(!Match(d.Lamp(),c,v))lit=false;
                    }
                    written=true;
                    d.Caption(Lines[i],1);
                    show(i);
                    if(cancel.WaitHandle.WaitOne(2350))break;
                }
            } finally {
                try {
                    if(written){
                        d.Restore(start);
                        if(!d.Text().SequenceEqual(start.text) || !d.Screen().Skip(1).Take(8).SequenceEqual(start.state.Skip(1).Take(8)))
                            throw new IOException("显示恢复未确认。");
                    }
                } finally {
                    if(changed && !d.Lamp().SequenceEqual(original)){
                        var c=Color.FromRgb(original[15],original[16],original[17]);
                        d.Lighting(3,c,original[18],8);
                        if(!d.Lamp().SequenceEqual(original))throw new IOException("灯光恢复未完全确认。");
                    }
                }
            }
            return lit;
        }
    }
}
