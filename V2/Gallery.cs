using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Linq;

sealed partial class Pocket {
    // Read the local copies only. No writes occur until the user selects a row.
    int ChooseWallpaper(bool idle,int chosen){
        var frames=new Bitmap[8][];
        try{
            using(var dlg=Dialog(idle?"选择待机壁纸":"角色壁纸",idle?530:477))
            using(var timer=new Timer{Interval=150}){
                dlg.ClientSize=new Size(Px(526),Px(idle?530:477));
                int selected=-1,focus=chosen;
                var rows=new Button[8];var run=System.Diagnostics.Stopwatch.StartNew();
                Add(dlg,new Label{Text=idle?"选好后，空闲时自动显示这张壁纸。":"选择要显示的壁纸，悬停可预览动画。",ForeColor=ash,TextAlign=ContentAlignment.MiddleLeft},18,7,490,32);
                bool animateRows=Motion.Allowed();
                Action<int> animate=n=>{
                    int old=focus;focus=n;
                    if(old>=0&&rows[old]!=null)rows[old].Invalidate();
                    if(n>=0&&rows[n]!=null)rows[n].Invalidate();
                };
                for(int i=1;i<=(idle?8:7);i++){
                    int n=i%8;
                    string title=n==0?"每分钟轮播":SceneRules.Names[n];
                    if(n>0){
                        try{frames[n]=WallFrames.Read(SceneRules.ArtPath(folder,n));}
                        catch(Exception){frames[n]=null;}
                    }
                    var row=rows[n]=new Button{FlatStyle=FlatStyle.Flat,AccessibleName=title,Cursor=Cursors.Hand,BackColor=n==chosen?Color.FromArgb(29,64,84):panel};
                    row.FlatAppearance.BorderColor=bright;row.FlatAppearance.BorderSize=n==chosen?1:0;
                    row.FlatAppearance.MouseOverBackColor=Color.FromArgb(38,62,86);
                    Add(dlg,row,18,46+(i-1)*58,490,52);
                    row.Paint+=(s,e)=>{
                        var g=e.Graphics;
                        var area=new Rectangle(Px(10),Px(7),Px(304),Px(38));
                        if(n>0&&frames[n]!=null&&frames[n].Length>0){
                            int k=focus==n&&animateRows?(int)(run.ElapsedMilliseconds/SceneRules.FrameMs(n)%frames[n].Length):0;
                            g.InterpolationMode=InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;
                            g.DrawImage(frames[n][k],area);
                        }else TextRenderer.DrawText(g,n==0?"依次展示全部 7 张壁纸":"本地预览不可用",Font,area,ash,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                        TextRenderer.DrawText(g,title+(chosen==n?"    ✓":""),Font,new Rectangle(Px(338),0,Px(145),row.Height),
                            n==chosen?bright:Color.White,TextFormatFlags.Left|TextFormatFlags.VerticalCenter);
                    };
                    row.MouseEnter+=delegate{animate(n);};row.MouseLeave+=delegate{animate(chosen);};
                    row.GotFocus+=delegate{animate(n);};
                    row.Click+=delegate{selected=n;dlg.DialogResult=DialogResult.OK;};
                }
                if(chosen>=0&&chosen<8)dlg.ActiveControl=rows[chosen];
                timer.Tick+=delegate{if(focus>0)rows[focus].Invalidate();};
                if(animateRows)timer.Start();
                dlg.KeyPreview=true;
                dlg.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape){e.Handled=true;dlg.DialogResult=DialogResult.Cancel;}};
#if POCKET_TEST
                dlg.Opacity=0;
                dlg.Shown+=delegate{
                    if(!measuring)using(var image=new Bitmap(dlg.Width,dlg.Height)){
                        dlg.DrawToBitmap(image,new Rectangle(0,0,image.Width,image.Height));
                        image.Save(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Studio-Walls.png"),System.Drawing.Imaging.ImageFormat.Png);
                    }
                    dlg.DialogResult=DialogResult.Cancel;
                };
#endif
                return dlg.ShowDialog(this)==DialogResult.OK?selected:-1;
            }
        }finally{foreach(var f in frames)DisposeFrames(f);}
    }
}
