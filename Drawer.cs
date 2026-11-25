using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class Shelf
{
    readonly Image brandMark=Image.FromStream(typeof(Shelf).Assembly.GetManifestResourceStream("Orbit.Mark"));
    readonly Timer drawerTimer=new Timer { Interval=45 };
    static readonly Rectangle drawerBounds=new Rectangle(190,50,220,128);
    static readonly string[] themes={"day","night"};
    static readonly string[] themeLabels={"日间","夜间"};
    bool drawerOpen;
    int drawerHover=-1;

    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    void InitializeDrawer() {
        drawerTimer.Tick+=delegate {
            bool outside=!ClientRectangle.Contains(PointToClient(Cursor.Position));
            if(!Visible || obstructed || (GetAsyncKeyState((int)Keys.Escape)&0x8000)!=0 ||
                (outside && Control.MouseButtons!=MouseButtons.None)) SetDrawer(false);
        };
    }
    void SetDrawer(bool open) {
        if(drawerOpen==open) return;
        drawerOpen=open; drawerHover=-1; hover=null; tip.SetToolTip(this,null);
        drawerTimer.Enabled=open; Invalidate();
    }
    void ChooseTheme(string value) {
        if(theme==value) return;
        var previous=theme; theme=value;
        if(!Save()) theme=previous;
        Invalidate();
    }
    static Rectangle DrawerAction(int index) {
        if(index<2) return new Rectangle(200+index*100,75,100,25);
        return new Rectangle(200,107+(index-2)*30,200,28);
    }
    static int DrawerHit(Point p) {
        for(int i=0;i<4;i++) if(DrawerAction(i).Contains(p)) return i;
        return -1;
    }
    void UpdateDrawerHover(Point p) {
        int action=DrawerHit(p);
        if(action==drawerHover) return;
        drawerHover=action; Invalidate();
    }
    void DrawerClick(Point p) {
        int action=DrawerHit(p);
        if(action>=0 && action<2) { ChooseTheme(themes[action]); return; }
        if(action<0 && drawerBounds.Contains(p)) return;
        SetDrawer(false);
        if(action==2) Hide();
        if(action==3) Close();
    }
    void DrawDrawer(Graphics g) {
        using(var veil=new SolidBrush(Color.FromArgb(IsDay?24:48,8,12,17))) g.FillRectangle(veil,5,Header,W-5,H-Header);
        using(var shadow=Rounded(new RectangleF(188,52,224,130),12))
        using(var shade=new SolidBrush(Color.FromArgb(36,0,0,0))) g.FillPath(shade,shadow);
        using(var outline=Rounded(drawerBounds,10))
        using(var surfaceBrush=new SolidBrush(IsDay?Color.FromArgb(245,248,250):Color.FromArgb(43,47,53)))
        using(var edge=new Pen(Color.FromArgb(42,LineColor),1/scale)) {
            g.FillPath(surfaceBrush,outline); g.DrawPath(edge,outline);
        }
        TextLine(g,"颜色模式","Microsoft YaHei UI",11.5f,Muted,new RectangleF(204,55,160,17),StringAlignment.Near);
        using(var track=Rounded(new RectangleF(200,74,200,27),7))
        using(var trackBrush=new SolidBrush(IsDay?Color.FromArgb(229,236,240):Color.FromArgb(29,32,37))) g.FillPath(trackBrush,track);
        for(int i=0;i<2;i++) {
            Rectangle box=DrawerAction(i); bool active=themes[i]==theme;
            if(active || drawerHover==i) {
                box.Inflate(-2,-2);
                using(var pill=Rounded(box,5))
                using(var fill=new SolidBrush(active?(IsDay?Color.FromArgb(204,226,234):Color.FromArgb(59,77,83)):Color.FromArgb(16,LineColor))) g.FillPath(fill,pill);
            }
            TextLine(g,themeLabels[i],"Microsoft YaHei UI",11,active?Ice:Muted,DrawerAction(i),StringAlignment.Center);
        }
        using(var divider=new Pen(Color.FromArgb(22,LineColor),1/scale)) g.DrawLine(divider,203,104,397,104);
        for(int i=2;i<=3;i++) {
            var box=DrawerAction(i);
            if(drawerHover==i) using(var row=Rounded(box,6))
            using(var fill=new SolidBrush(Color.FromArgb(17,LineColor))) g.FillPath(fill,row);
            float y=box.Top+box.Height/2f;
            using(var pen=new Pen(i==3?Muted:Ice,1.25f)) {
                pen.StartCap=pen.EndCap=LineCap.Round; pen.LineJoin=LineJoin.Round;
                if(i==2) {
                    g.DrawLines(pen,new[]{new PointF(208,y+2),new PointF(208,y+5),new PointF(222,y+5),new PointF(222,y+2)});
                    g.DrawLine(pen,215,y-7,215,y+1);
                    g.DrawLines(pen,new[]{new PointF(212,y-2),new PointF(215,y+1),new PointF(218,y-2)});
                } else {
                    g.DrawArc(pen,209,y-6,12,12,-59,298); g.DrawLine(pen,215,y-8,215,y-1);
                }
            }
            TextLine(g,i==2?"隐藏到托盘":"退出 Orbit","Microsoft YaHei UI",12,i==2?Ink:Muted,
                new RectangleF(235,box.Y,150,box.Height),StringAlignment.Near);
        }
    }
}
