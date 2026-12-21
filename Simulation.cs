// Built only into Check.exe. There is no USB handle in the simulated session.
using System;
using System.Linq;
using System.IO;
using System.Windows.Media;

sealed partial class Bar {
    readonly Sim sim;
    Bar(Sim device){sim=device;}
    sealed class Sim {
        byte[] screen={0,240,180,200,0,1,1,0,255}, text={0,16,50,1,65};
        byte[] cue={14,80,50,0};
        public int lyricSettings;
        public byte[] lamp=new byte[44];
        byte volume=15,eq;
        int total,received,seq;
        byte[] reply;
        byte replyId;
        public bool badText=false;
        public Sim(){screen=screen.Concat(new byte[]{1,0,0}).ToArray();lamp[0]=32;lamp[1]=3;for(int i=0;i<7;i++)lamp[2+i*6]=(byte)(i+1);lamp[19]=255;}
        public void OnMessage(byte op,byte[] data){
            replyId=op;reply=null;
            switch(op){
                case 0xEE:reply=screen.ToArray();break;
                case 0xEF:
                    if(data[0]==3)Array.Copy(data,1,screen,1,3);
                    else if(data[5]==0){lyricSettings++;Array.Copy(data,6,screen,9,3);}
                    else Array.Copy(data,0,screen,0,9);break;
                case 0xE7: reply=data[0]==14?cue.ToArray():text.ToArray();if(badText)reply[4]^=1;break;
                case 0xE8: if(data[0]==14){cue=new byte[]{14,80,50}.Concat(data.Skip(1)).ToArray();reply=new byte[]{1};break;}
                    text=new byte[]{0,16,50}.Concat(data.Skip(1)).ToArray();reply=new byte[]{1};break;
                case 0x66:reply=new byte[]{16,volume};break;
                case 0x67:volume=data[0];break;
                case 0xD5:reply=new byte[]{eq};break;
                case 0xC4:eq=data[0];break;
                case 0x6A:reply=lamp.ToArray();break;
                case 0x6B:
                    if(data[0]==0)lamp[41]=data[4];
                    else {Require(data[0]==0x20);reply=data.ToArray();lamp[1]=data[1];data.Skip(1).ToArray().CopyTo(lamp,2+6*(data[1]-1));}
                    break;
                case 0x17:
                    if(data[1]==0){
                        total=data[4]*256+data[5];received=seq=0;reply=new byte[]{0,1,0,50};
                    }else if(data[1]==2){
                        Require(data[2]*256+data[3]==seq++ && data.Length<=54);
                        received+=data.Length-4;reply=new byte[]{0,3,data[2],data[3]};
                    }else{
                        Require(received==total && data[1]==4);
                        reply=new byte[]{0,5};
                    }
                    break;
                default:throw new Exception("Unexpected command");
            }
        }
        public byte[] Read(byte op,Func<byte[],bool> filter){
            if(reply==null || replyId!=op || (filter!=null && !filter(reply)))throw new TimeoutException();
            var data=reply;reply=null;return data;
        }
    }
    public static void Simulate(){
        var sim=new Sim();
        using(var d=new Bar(sim)){
            var original=d.Save();
#if POCKET_TEST
            var pocket=new PocketDisplay();
            for(int n=0;n<5;n++){
                Require(pocket.Apply(d,"原生歌词",PocketDisplay.Native+n));
                Require(d.Screen()[11]==n && d.Text().SequenceEqual(original.text));
                int count=sim.lyricSettings;
                Require(pocket.Apply(d,"下一句",PocketDisplay.Native+n) && sim.lyricSettings==count);
            }
            Require(pocket.Apply(d,null) && d.ReadLyric().Length==0 && d.Screen().Skip(1).SequenceEqual(original.state.Skip(1)));
            Require(pocket.Apply(d,"test") && pocket.Apply(d,"A",PocketDisplay.Native+1) && pocket.Apply(d,"B") && pocket.Apply(d,null));
            Require(d.Screen().Skip(1).SequenceEqual(original.state.Skip(1)) && d.ReadLyric().Length==0 && d.Text().SequenceEqual(original.text));
            Console.WriteLine("Native overlay, 5 effects, caption isolation and restore passed.");
            Require(pocket.Apply(d,"喵") && pocket.Apply(d,"test") && pocket.Apply(d,null));
            Require(d.Screen().Skip(1).SequenceEqual(original.state.Skip(1)) && d.Text().SequenceEqual(original.text));
            for(int i=0;i<4;i++)Require(pocket.Apply(d,"hello",i));
            Require(pocket.Apply(d,"clock"));d.Pattern(0,1);
            Require(!pocket.Apply(d,"next") && !pocket.Owned && d.Screen()[5]==1);
            d.Restore(original);Console.WriteLine("Text restore, handoff verified");
            Require(pocket.Apply(d,"running"));
            pocket.Detach();
            Require(pocket.Apply(d,"ready") && pocket.Apply(d,null));
            Require(d.Screen().Skip(1).SequenceEqual(original.state.Skip(1)) && d.Text().SequenceEqual(original.text));
            Require(pocket.Apply(d,"running"));pocket.Detach();d.Pattern(2,10);
            Require(pocket.Apply(d,"resumed") && pocket.Apply(d,null));
            Require(d.Screen()[6]==2 && d.Screen()[7]==10);
            Require(pocket.Apply(d,"last"));pocket.Detach();pocket.CancelDetached();
            Require(!pocket.Owned);
            Console.WriteLine("Reconnect with retained or changed scene, cancellation passed.");
            d.Pattern(2,10);
            Require(PocketDisplay.Entry(d.Screen())&&!PocketDisplay.Entry(null));
            Require(pocket.Apply(d,"测试",PocketDisplay.Native+1)&&d.ReadLyric().Length>0);
            var here=d.Screen();d.Pattern(3,9);
            Require(PocketDisplay.Moved(here,d.Screen())&&!PocketDisplay.Entry(d.Screen()));
            Require(!pocket.Apply(d,"下一句",PocketDisplay.Native+1)&&!pocket.Owned);
            Require(d.Screen()[6]==3&&d.Screen()[7]==9&&pocket.External[6]==3&&d.ReadLyric().Length==0);
            d.Pattern(2,10);
            Require(pocket.Apply(d,"wall",22)&&!pocket.Changed(d.Screen())&&pocket.External==null);
            d.Pattern(0,0);
            Require(pocket.Changed(d.Screen()));pocket.YieldScreen(d,d.Screen());
            Require(!pocket.Owned&&d.Screen()[6]==0);
            Console.WriteLine("Speaker key, native cue handoff, clock and Rei entry passed.");
            d.Pattern(2,10);
            Require(pocket.Apply(d,"wall",21)&&d.Screen()[6]==1);
            Require(pocket.Apply(d,"music",11)&&d.Screen()[11]==1);
            Require(pocket.Apply(d,"done",1)&&d.Screen()[5]==2);
            Require(pocket.Apply(d,"wall",27)&&d.Screen()[7]==15);
            Require(pocket.Apply(d,null)&&d.Screen()[6]==2&&d.Screen()[7]==10);
            sim.lamp[0]=32;sim.lamp[1]=3;sim.lamp[41]=1;sim.lamp[18]=60;
            Require(pocket.Apply(d,"cue",11));pocket.SetIntensity(d,50);Require(d.Screen()[1]==120);
            Require(pocket.Apply(d,null)&&d.Screen()[1]==240);
            sim.lamp[6]=100;sim.lamp[7]=8;sim.lamp[30]=100;sim.lamp[31]=255;sim.lamp[27]=2;
            var banks=d.Lamp().ToArray();
            var light=new SceneLamp();
            light.Apply(d,new LightCue(1,0xabcdef,20,2));Require(d.Lamp()[3]==0xab&&d.Lamp()[6]==20&&d.Lamp()[7]==2);
            light.Apply(d,new LightCue(5,0x123456,40));Require(d.Lamp()[1]==5&&d.Lamp()[27]==2&&d.Lamp()[30]==40);
            light.Apply(d,LightCue.Dark);Require(d.Lamp()[1]==3&&d.Lamp()[15]==0&&d.Lamp()[18]==20);
            light.Apply(d,new LightCue());Require(d.Lamp().SequenceEqual(banks));
            Console.WriteLine("Screen brightness, breathing, flow, dark and all bank restoration passed.");
            var steady=new LightCue(3,0x3695ff,60);
            var green=new LightCue(3,0x43eb91,60);
            var release=new LightCue();
            light.Apply(d,steady);Require(d.Lamp()[17]==255 && d.Lamp()[18]==60);
            light.Apply(d,green);Require(d.Lamp()[16]==235);
            light.Apply(d,release);Require(d.Lamp()[15]==0 && !light.Owned);
            light.Apply(d,steady);sim.lamp[16]=33;
            light.Apply(d,release);Require(d.Lamp()[16]==33&&light.Manual);
            Console.WriteLine("Gallery, native lyrics, notifications and external lamp handoff passed.");
            return;
#else
            d.Caption("你好",1);
            d.Paint(Colors.Lime);
            d.Pattern(8,2);
            d.Pattern(0,1);
            d.Restore(original);
            Require(d.Screen().Skip(1).SequenceEqual(original.state.Skip(1)) && d.Text().SequenceEqual(original.text));
            d.Eq(6);Require(d.Step(1)==16 && d.Step(1)==16 && d.Step(-1)==15);
            d.Lighting(3,Colors.Pink,60,5);d.Power(true);d.Power(false);
            d.Upload(new[]{Art.Start(0),Art.Start(1)},2,250);
            sim.badText=true;
            bool failed=false;
            try{d.Caption("test",1);}catch(IOException){failed=true;}
            Require(failed,"Failed to reject mismatched readback");
            Console.WriteLine("Simulated device tests passed");
#endif
        }
    }
}
