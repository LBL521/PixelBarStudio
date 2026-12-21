using System;
class Probe {
 public static void Main(){
    using(var d=new Bar()){
        Console.WriteLine("Screen "+BitConverter.ToString(d.Screen()));
        Console.WriteLine("Lamp "+d.Lamp()[1]+" Volume "+d.Volume()[1]+" EQ "+d.Query(0xD5)[0]); var t=d.Save().text; Console.WriteLine("Text metadata "+BitConverter.ToString(t,0,4));
    }
    foreach(byte id in new byte[]{0x66,0x6A,0xD5}){
        try {using(var d=new Bar())Console.WriteLine(id.ToString("X2")+" "+BitConverter.ToString(d.Query(id)));}
        catch(Exception e){Console.WriteLine(e.Message);}
    }
 }
}

