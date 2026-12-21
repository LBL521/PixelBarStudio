using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Runtime.InteropServices;

sealed class StudioPanel:Panel {
    public StudioPanel(){DoubleBuffered=true;ResizeRedraw=true;}
}
static class Motion {
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action,uint param,out int value,uint flags);
    public static bool Allowed(){
        int value;
        return !SystemInformation.HighContrast&&!SystemInformation.TerminalServerSession&&
            SystemParametersInfo(0x1042,0,out value,0)&&value!=0;
    }
    public static double Ease(double t){
        t=1-Math.Max(0,Math.Min(1,t));return 1-t*t*t;
    }
    public static GraphicsPath Shape(Rectangle r,int radius){
        var path=new GraphicsPath();int s=Math.Min(Math.Min(r.Width,r.Height),Math.Max(2,radius*2));
        path.AddArc(r.Left,r.Top,s,s,180,90);path.AddArc(r.Right-s,r.Top,s,s,270,90);
        path.AddArc(r.Right-s,r.Bottom-s,s,s,0,90);path.AddArc(r.Left,r.Bottom-s,s,s,90,90);
        path.CloseFigure();return path;
    }
}
sealed class StudioButton:Button {
    public string Glyph;
    public Font Symbols;
    public bool Quiet;
    bool hover,down;
    public StudioButton(){DoubleBuffered=true;ResizeRedraw=true;UseMnemonic=false;UseVisualStyleBackColor=false;}
    protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
    protected override void OnMouseLeave(EventArgs e){hover=down=false;Invalidate();base.OnMouseLeave(e);}
    protected override void OnMouseDown(MouseEventArgs e){down=true;Invalidate();base.OnMouseDown(e);}
    protected override void OnMouseUp(MouseEventArgs e){down=false;Invalidate();base.OnMouseUp(e);}
    protected override void OnMouseCaptureChanged(EventArgs e){down=false;Invalidate();base.OnMouseCaptureChanged(e);}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;var client=ClientRectangle;
        if(Width<=3||Height<=3)return;
        g.Clear(Parent==null?BackColor:Parent.BackColor);
        float sc=g.DpiX/96;
        var fill=BackColor;
        if(Enabled&&hover)fill=ControlPaint.Light(fill,down?.24f:.10f);
        Color text=Enabled?ForeColor:Color.FromArgb(127,145,166);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var path=Motion.Shape(new Rectangle(1,1,Width-2,Height-2),(int)(8*sc))){
            using(var b=new SolidBrush(fill))g.FillPath(b,path);
            if(Focused&&ShowFocusCues||!Quiet&&fill.GetBrightness()<.5f){
                using(var pen=new Pen(Focused&&ShowFocusCues?Color.FromArgb(98,218,253):Color.FromArgb(42,145,177,208),Math.Max(1,sc*.65f)))g.DrawPath(pen,path);
            }
        }
        if(down)client.Offset(0,1);
        var flags=TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding;
        if(Glyph!=null){
            int inset=(int)(40*sc);
            TextRenderer.DrawText(g,Glyph,Symbols,new Rectangle(0,client.Top,inset,Height),text,flags|TextFormatFlags.HorizontalCenter);
            client.X+=inset;client.Width-=inset;
        }else flags|=TextFormatFlags.HorizontalCenter;
        TextRenderer.DrawText(g,Text,Font,client,text,flags);
    }
}

sealed class LightRibbon:Control {
    public int Value=0x65dcff;
    public double Reveal=1;
    public LightRibbon(){DoubleBuffered=true;ResizeRedraw=true;}
    protected override void OnPaint(PaintEventArgs e){
        if(Width<4||Height<3)return;
        var c=Tint.ColorOf(Value);var g=e.Graphics;
        int w=(int)(Width*(.08+.92*Reveal));
        g.SetClip(new Rectangle((Width-w)/2,0,w,Height));
        using(var brush=new LinearGradientBrush(ClientRectangle,Color.Black,c,0f)){
            brush.InterpolationColors=new ColorBlend{Colors=new[]{Color.FromArgb(12,c),c,Color.FromArgb(195,c),c,Color.FromArgb(12,c)},Positions=new[]{0f,.11f,.5f,.89f,1f}};
            g.FillRectangle(brush,0,0,Width,Math.Max(2,Height/4));
        }
        using(var glow=new LinearGradientBrush(ClientRectangle,Color.FromArgb(82,c),Color.Transparent,90f))
            g.FillRectangle(glow,0,Height/4,Width,Height);
    }
}
sealed partial class Pocket {
    readonly Timer transitions=new Timer{Interval=16};
    bool motionOn;
    double logoProgress=1;
    int markerFrom,markerAt,markerTo,stripFrom,stripTo=0x65dcff;
    long markerTime=-1000,stripTime=-1000,openTime=-1000;
    readonly System.Diagnostics.Stopwatch elapsed=System.Diagnostics.Stopwatch.StartNew();
    static double Part(long ms,long start,int duration){return Motion.Ease((ms-start)/(double)duration);}
    void SetupMotion(){
        transitions.Tick+=delegate{StepMotion(elapsed.ElapsedMilliseconds);};
        VisibleChanged+=delegate{
            if(!Visible){StopMotion();return;}
            motionOn=Motion.Allowed();
            if(motionOn){openTime=elapsed.ElapsedMilliseconds;logoProgress=strip.Reveal=0;rail.Invalidate();transitions.Start();}
            UpdateStrip();
        };
    }
    void StopMotion(){
        transitions.Stop();motionOn=false;markerAt=markerTo;strip.Value=stripTo;strip.Reveal=logoProgress=1;
        markerTime=stripTime=openTime=-1000;
    }
    void MoveMarker(int y){
        if(markerTo==y)return;
        markerFrom=markerAt;markerTo=y;
        if(!motionOn||!Visible||Control.MouseButtons==MouseButtons.None&&!mouseNav){
            markerAt=markerTo;markerTime=-1000;rail.Invalidate();return;
        }
        markerTime=elapsed.ElapsedMilliseconds;transitions.Start();
    }
    bool mouseNav;
    void SetRibbon(int rgb){
        if(stripTo==rgb)return;
        stripFrom=strip.Value;stripTo=rgb;
        if(!motionOn||!Visible){strip.Value=rgb;stripTime=-1000;if(Visible)strip.Invalidate();return;}
        stripTime=elapsed.ElapsedMilliseconds;transitions.Start();
    }
    void StepMotion(long now){
        if(!Visible||!motionOn){StopMotion();return;}
        double nav=Part(now,markerTime,185),color=Part(now,stripTime,160),open=Part(now,openTime,290);
        int pos=(int)Math.Round(markerFrom+(markerTo-markerFrom)*nav);
        if(pos!=markerAt){markerAt=pos;rail.Invalidate(new Rectangle(0,0,Px(10),rail.Height));}
        int rgb=Tint.Mix(stripFrom,stripTo,color);
        if(rgb!=strip.Value||strip.Reveal!=open){strip.Value=rgb;strip.Reveal=open;strip.Invalidate();}
        double logo=Math.Min(1,Math.Max(0,(now-openTime)/320d));
        if(logo!=logoProgress){logoProgress=logo;rail.Invalidate(new Rectangle(Px(12),Px(12),Px(36),Px(34)));}
        if(logo==1&&open==1&&nav==1&&color==1)transitions.Stop();
    }
}
sealed class LevelRail:Control {
    public Action<int> Apply;
    public Action<int> Preview;
    public int Level=100;
    public bool Dragging{get;private set;}
    public LevelRail(){
        DoubleBuffered=true;TabStop=true;AccessibleName="灯光亮度";AccessibleRole=AccessibleRole.Slider;Cursor=Cursors.Hand;
        SetStyle(ControlStyles.Selectable,true);
    }
    public void Set(int value){
        if(Level==value)return;Level=value;AccessibleDescription=Level+"%";Invalidate();
    }
    void Drag(int x){
        int inset=Height/3;
        Set(20+5*(int)Math.Round(16*Math.Max(0,Math.Min(1,(x-inset)/(double)Math.Max(1,Width-2*inset)))));
        Preview(Level);
    }
    protected override void OnMouseDown(MouseEventArgs e){
        if(e.Button!=MouseButtons.Left)return;
        Focus();Dragging=true;Capture=true;Drag(e.X);
    }
    protected override void OnMouseMove(MouseEventArgs e){if(Dragging)Drag(e.X);}
    protected override void OnMouseUp(MouseEventArgs e){
        if(!Dragging)return;Drag(e.X);Dragging=false;Capture=false;Apply(Level);
    }
    protected override void OnMouseCaptureChanged(EventArgs e){
        base.OnMouseCaptureChanged(e);if(!Capture&&Dragging){Dragging=false;Preview(-1);}
    }
    protected override bool IsInputKey(Keys k){
        return k==Keys.Left||k==Keys.Right||k==Keys.Home||k==Keys.End||base.IsInputKey(k);
    }
    protected override void OnKeyDown(KeyEventArgs e){
        int n=e.KeyCode==Keys.Left?Level-5:e.KeyCode==Keys.Right?Level+5:e.KeyCode==Keys.Home?20:e.KeyCode==Keys.End?100:-1;
        if(n<0){base.OnKeyDown(e);return;}
        e.Handled=true;Apply(Math.Max(20,Math.Min(100,n)));
    }
    protected override void OnGotFocus(EventArgs e){Invalidate();base.OnGotFocus(e);}
    protected override void OnLostFocus(EventArgs e){Invalidate();base.OnLostFocus(e);}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        int inset=Height/3,y=Height/2,r=Height/5,x=inset+(Width-2*inset)*(Level-20)/80;
        using(var p=new Pen(Color.FromArgb(50,67,89),Height/8f)){
            p.StartCap=p.EndCap=LineCap.Round;g.DrawLine(p,inset,y,Width-inset,y);
            p.Color=ForeColor;g.DrawLine(p,inset,y,x,y);
        }
        using(var b=new SolidBrush(ForeColor))g.FillEllipse(b,x-r,y-r,r*2,r*2);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle,ForeColor,BackColor);
    }
}
