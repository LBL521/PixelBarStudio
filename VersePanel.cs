using System;
using System.Drawing;
using System.Windows.Forms;

// The desktop can draw two independent lines, even while the USB caption is a single line.
sealed class VersePanel : Control {
    readonly Font primary=new Font("Microsoft YaHei UI",13f,FontStyle.Bold);
    readonly Font secondary=new Font("Microsoft YaHei UI",11.5f,FontStyle.Regular);
    const TextFormatFlags Flags=TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|
        TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|TextFormatFlags.PreserveGraphicsClipping;
    string top="",bottom="";
    int topWidth,bottomWidth,offset1,offset2;
    public VersePanel(){
        DoubleBuffered=true;
        SetStyle(ControlStyles.ResizeRedraw,true);
        AccessibleRole=AccessibleRole.StaticText;
    }
    protected override void Dispose(bool disposing){
        if(disposing){primary.Dispose();secondary.Dispose();}
        base.Dispose(disposing);
    }
    static int Measure(string s,Font f){
        return TextRenderer.MeasureText(s,f,new Size(Int32.MaxValue,Int32.MaxValue),Flags).Width;
    }
    int Offset(int width,double progress){
        int room=ClientSize.Width-2*Padding.Left;
        return width<=room?(room-width)/2:-(int)Math.Round((width-room)*progress);
    }
    public void ShowCue(LyricPage cue,string caption){
        string a=cue.Original.Length==0?caption:cue.Original,b=cue.Translation;
        bool changed=top!=a || bottom!=b;
        if(changed){
            top=a;bottom=b;
            topWidth=Measure(a,primary);bottomWidth=Measure(b,secondary);
        }
        int x=Offset(topWidth,cue.Progress),y=Offset(bottomWidth,cue.Progress);
        if(AccessibleName!=caption)AccessibleName=caption;
        if(changed || offset1!=x || offset2!=y){
            offset1=x;offset2=y;Invalidate();
        }
    }
    void Row(Graphics g,string text,Font font,Color color,int width,int x,int y,int h){
        var r=new Rectangle(Padding.Left,y,Width-Padding.Horizontal,h);
        var state=g.Save();g.SetClip(r);
        TextRenderer.DrawText(g,text,font,new Rectangle(r.Left+x,y,width+4,h),color,Flags);
        g.Restore(state);
    }
    protected override void OnPaint(PaintEventArgs e){
        int h=Height/2;
        Row(e.Graphics,top,primary,Color.FromArgb(255,220,177),topWidth,offset1,bottom==""?0:2,bottom==""?Height:h);
        if(bottom!="")Row(e.Graphics,bottom,secondary,Color.FromArgb(165,218,240),bottomWidth,offset2,h-1,h);
    }
}
