using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class Shelf
{
    readonly Image brandMark=Image.FromStream(typeof(Shelf).Assembly.GetManifestResourceStream("Orbit.Mark"));
    readonly Timer drawerTimer=new Timer { Interval=45 };
    static readonly Rectangle drawerBounds=new Rectangle(190,50,220,171);
    static readonly string[] materials={"system","glass","solid"};
    static readonly string[] materialLabels={"跟随系统","半透明","纯色"};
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
    void ChooseMaterial(string value) {
        if(material==value) return;
        var previous=material; material=value;
        if(!Save()) material=previous;
        Invalidate();
    }
    static Rectangle DrawerAction(int index) {
        if(index<3) return new Rectangle(201+index*66,84,66,31);
        return new Rectangle(200,128+(index-3)*39,200,38);
    }
    static int DrawerHit(Point p) {
        for(int i=0;i<5;i++) if(DrawerAction(i).Contains(p)) return i;
        return -1;
    }
    void UpdateDrawerHover(Point p) {
        int action=DrawerHit(p);
        if(action==drawerHover) return;
        drawerHover=action; Invalidate();
    }
    void DrawerClick(Point p) {
        int action=DrawerHit(p);
        if(action>=0 && action<3) { ChooseMaterial(materials[action]); return; }
        if(action<0 && drawerBounds.Contains(p)) return;
        SetDrawer(false);
        if(action==3) Hide();
        if(action==4) Close();
    }
    void DrawDrawer(Graphics g) {
        using(var veil=new SolidBrush(Color.FromArgb(48,8,12,17))) g.FillRectangle(veil,5,Header,W-5,H-Header);
        using(var shadow=Rounded(new RectangleF(188,52,224,173),12))
        using(var shade=new SolidBrush(Color.FromArgb(36,0,0,0))) g.FillPath(shade,shadow);
        using(var outline=Rounded(drawerBounds,10))
        using(var surfaceBrush=new SolidBrush(Color.FromArgb(43,47,53)))
        using(var edge=new Pen(Color.FromArgb(42,Color.White),1/scale)) {
            g.FillPath(surfaceBrush,outline); g.DrawPath(edge,outline);
        }
        TextLine(g,"窗口材质","Microsoft YaHei UI",11.5f,Muted,new RectangleF(204,56,160,24),StringAlignment.Near);
        using(var track=Rounded(new RectangleF(200,83,200,33),7))
        using(var trackBrush=new SolidBrush(Color.FromArgb(29,32,37))) g.FillPath(trackBrush,track);
        for(int i=0;i<3;i++) {
            Rectangle box=DrawerAction(i); bool active=materials[i]==material;
            if(active || drawerHover==i) {
                box.Inflate(-2,-2);
                using(var pill=Rounded(box,5))
                using(var fill=new SolidBrush(active?Color.FromArgb(59,77,83):Color.FromArgb(50,55,61))) g.FillPath(fill,pill);
            }
            TextLine(g,materialLabels[i],"Microsoft YaHei UI",11,active?Color.FromArgb(194,234,235):Muted,DrawerAction(i),StringAlignment.Center);
        }
        using(var divider=new Pen(Color.FromArgb(22,Color.White),1/scale)) g.DrawLine(divider,203,123,397,123);
        for(int i=3;i<=4;i++) {
            var box=DrawerAction(i);
            if(drawerHover==i) using(var row=Rounded(box,6))
            using(var fill=new SolidBrush(Color.FromArgb(17,Color.White))) g.FillPath(fill,row);
            float y=box.Top+box.Height/2f;
            using(var pen=new Pen(i==4?Muted:Ice,1.25f)) {
                pen.StartCap=pen.EndCap=LineCap.Round; pen.LineJoin=LineJoin.Round;
                if(i==3) {
                    g.DrawLines(pen,new[]{new PointF(208,y+2),new PointF(208,y+5),new PointF(222,y+5),new PointF(222,y+2)});
                    g.DrawLine(pen,215,y-7,215,y+1);
                    g.DrawLines(pen,new[]{new PointF(212,y-2),new PointF(215,y+1),new PointF(218,y-2)});
                } else {
                    g.DrawArc(pen,209,y-6,12,12,-59,298); g.DrawLine(pen,215,y-8,215,y-1);
                }
            }
            TextLine(g,i==3?"隐藏到托盘":"退出 Orbit","Microsoft YaHei UI",12,i==3?Ink:Muted,
                new RectangleF(235,box.Y,150,box.Height),StringAlignment.Near);
        }
    }
}
