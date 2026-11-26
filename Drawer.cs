using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class Shelf
{
    readonly Image brandMark=Image.FromStream(typeof(Shelf).Assembly.GetManifestResourceStream("Orbit.Mark"));
    readonly Timer drawerTimer=new Timer { Interval=45 };
    static readonly Rectangle drawerBounds=new Rectangle(190,50,220,135);
    int DrawerOffset { get { return PanelWidth-DefaultPanelWidth; } }
    static readonly string[] themes={"day","night"};
    static readonly string[] themeLabels={"日间","夜间"};
    static readonly string[] satelliteStyleLabels={"经典","光晕"};
    bool drawerOpen;
    int drawerHover=-1;
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("OrbitLayout.dll")] static extern void WatchDrawer(IntPtr owner);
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
        WatchDrawer(open?Handle:IntPtr.Zero);
        drawerTimer.Enabled=open; Invalidate();
    }
    void ChooseTheme(string value) {
        if(theme==value) return;
        var previous=theme; theme=value;
        if(!Save()) { theme=previous; return; }
        AnimateTheme();
    }
    void ChooseSatelliteStyle(bool halo) {
        if(satelliteHalo==halo) return;
        satelliteHalo=halo;
        if(!Save()) { satelliteHalo=!halo; return; }
        RefreshSatellites();
        Invalidate();
    }
    static Rectangle DrawerAction(int index) {
        if(index<2) return new Rectangle(200+index*100,75,100,25);
        if(index<4) return new Rectangle(276+(index-2)*62,107,62,22);
        return new Rectangle(200,134+(index-4)*23,200,23);
    }
    static int DrawerHit(Point p) {
        for(int i=0;i<6;i++) if(DrawerAction(i).Contains(p)) return i;
        return -1;
    }
    void UpdateDrawerHover(Point p) {
        p.Offset(-DrawerOffset,0);
        int action=DrawerHit(p);
        if(action==drawerHover) return;
        drawerHover=action; Invalidate();
    }
    void DrawerClick(Point p) {
        p.Offset(-DrawerOffset,0);
        int action=DrawerHit(p);
        if(action>=0 && action<2) { ChooseTheme(themes[action]); return; }
        if(action==2 || action==3) { ChooseSatelliteStyle(action==3); return; }
        if(action<0 && drawerBounds.Contains(p)) return;
        SetDrawer(false);
        if(action==4) Hide();
        if(action==5) Close();
    }
    void DrawDrawer(Graphics g) {
        using(var veil=new LinearGradientBrush(new Rectangle(0,Header,PanelWidth,PanelHeight-Header),
            Color.FromArgb(Blend(20,9),8,12,17),Color.FromArgb(Blend(38,18),8,12,17),LinearGradientMode.Vertical))
            g.FillRectangle(veil,0,Header,PanelWidth,PanelHeight-Header);
        var placement=g.Save();
        g.TranslateTransform(DrawerOffset,0);
        const int padding=10;
        if(drawerShadow==null)
            drawerShadow=SoftShadow(drawerBounds.Width+padding*2,drawerBounds.Height+padding*2,
                new RectangleF(padding,padding,drawerBounds.Width,drawerBounds.Height),10,2,8,47);
        var shadow=drawerBounds; shadow.Inflate(padding,padding);
        g.DrawImage(drawerShadow,shadow);
        using(var outline=Rounded(drawerBounds,10))
        using(var surfaceBrush=new LinearGradientBrush(drawerBounds,ThemeColor(0x30353c,0xf9fbfc),
            ThemeColor(0x292d33,0xf0f4f7),LinearGradientMode.Vertical))
        using(var edge=new Pen(Color.FromArgb(29,LineColor),1/scale)) {
            g.FillPath(surfaceBrush,outline); g.DrawPath(edge,outline);
        }
        TextLine(g,"颜色模式","Microsoft YaHei UI",11.5f,Muted,new RectangleF(204,55,160,17),StringAlignment.Near);
        using(var track=Rounded(new RectangleF(200,74,200,27),7))
        using(var trackBrush=new SolidBrush(ThemeColor(0x1d2025,0xe5ecf0))) g.FillPath(trackBrush,track);
        TextLine(g,"卫星外观","Microsoft YaHei UI",11.5f,Muted,new RectangleF(204,107,69,22),StringAlignment.Near);
        using(var track=Rounded(new RectangleF(276,106,124,24),7))
        using(var trackBrush=new SolidBrush(ThemeColor(0x1d2025,0xe5ecf0))) g.FillPath(trackBrush,track);
        for(int i=0;i<4;i++) {
            Rectangle box=DrawerAction(i);
            bool active=i<2?themes[i]==theme:(i==3)==satelliteHalo;
            if(active || drawerHover==i) {
                box.Inflate(-2,-2);
                using(var pill=Rounded(box,5))
                using(var fill=new SolidBrush(active?ThemeColor(0x3b4d53,0xcce2ea):Color.FromArgb(16,LineColor))) g.FillPath(fill,pill);
            }
            TextLine(g,i<2?themeLabels[i]:satelliteStyleLabels[i-2],"Microsoft YaHei UI",11,
                active?Ice:Muted,DrawerAction(i),StringAlignment.Center);
        }
        using(var divider=new Pen(Color.FromArgb(22,LineColor),1/scale)) g.DrawLine(divider,203,132,397,132);
        for(int i=4;i<=5;i++) {
            var box=DrawerAction(i);
            if(drawerHover==i) using(var row=Rounded(box,6))
            using(var fill=new SolidBrush(Color.FromArgb(17,LineColor))) g.FillPath(fill,row);
            float y=box.Top+box.Height/2f;
            using(var pen=new Pen(i==5?Muted:Ice,1.25f)) {
                pen.StartCap=pen.EndCap=LineCap.Round; pen.LineJoin=LineJoin.Round;
                if(i==4) {
                    g.DrawLines(pen,new[]{new PointF(208,y+2),new PointF(208,y+5),new PointF(222,y+5),new PointF(222,y+2)});
                    g.DrawLine(pen,215,y-7,215,y+1);
                    g.DrawLines(pen,new[]{new PointF(212,y-2),new PointF(215,y+1),new PointF(218,y-2)});
                } else {
                    g.DrawArc(pen,209,y-6,12,12,-59,298); g.DrawLine(pen,215,y-8,215,y-1);
                }
            }
            TextLine(g,i==4?"隐藏到托盘":"退出 Orbit","Microsoft YaHei UI",12,i==4?Ink:Muted,
                new RectangleF(235,box.Y,150,box.Height),StringAlignment.Near);
        }
        g.Restore(placement);
    }
}
