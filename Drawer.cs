using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class Shelf
{
    readonly Image brandMark=Image.FromStream(typeof(Shelf).Assembly.GetManifestResourceStream("Orbit.Mark"));
    readonly Timer drawerTimer=new Timer { Interval=45 };
    static readonly Rectangle drawerBounds=new Rectangle(190,50,220,134);
    int DrawerOffset { get { return PanelWidth-DefaultPanelWidth; } }
    static readonly string[] themes={"day","night"};
    static readonly string[] themeLabels={"日间","夜间"};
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
        if(open) FinishPanelResizeMotion();
        if(drawerOpen==open) return;
        if(open) {
            if(notebookMotion.Enabled) FinishNotebookFlip();
            if(noteLayoutMotion.Enabled) FinishNoteLayout();
        }
        drawerOpen=open; drawerHover=-1; hover=null; tip.SetToolTip(this,null);
        if(open) ResetBrandInteraction();
        WatchDrawer(open?Handle:IntPtr.Zero);
        drawerTimer.Enabled=open;
        SyncNotebookEditor();
        Invalidate();
    }
    void ChooseTheme(string value) {
        FinishPanelResizeMotion();
        if(theme==value) return;
        var previous=theme; theme=value;
        if(!Save()) { theme=previous; return; }
        AnimateTheme();
    }
    static Rectangle DrawerAction(int index) {
        if(index<2) return new Rectangle(200+index*100,75,100,24);
        return new Rectangle(200,108+(index-2)*24,200,24);
    }
    static int DrawerHit(Point p) {
        for(int i=0;i<5;i++) if(DrawerAction(i).Contains(p)) return i;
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
        if(action==2 && !CanRestoreNote) return;
        if(action<0 && drawerBounds.Contains(p)) return;
        SetDrawer(false);
        if(action==2) RestoreLastNote();
        if(action==3) Hide();
        if(action==4) Close();
    }
    static void DrawerLabel(Graphics g,string text,float size,Color color,RectangleF box,bool centered=false) {
        using(var family=new FontFamily("Microsoft YaHei UI"))
        using(var path=new GraphicsPath())
        using(var ink=new SolidBrush(color)) {
            path.AddString(text,family,(int)FontStyle.Regular,size,PointF.Empty,StringFormat.GenericTypographic);
            var bounds=path.GetBounds();
            var aligned=g.Save();
            g.TranslateTransform((centered?box.Left+(box.Width-bounds.Width)*.5f:box.Left)-bounds.Left,
                box.Top+box.Height*.5f-bounds.Top-bounds.Height*.5f);
            g.FillPath(ink,path); g.Restore(aligned);
        }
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
        DrawerLabel(g,"颜色模式",11.5f,Muted,new RectangleF(204,55,160,18));
        using(var track=Rounded(new RectangleF(200,75,200,24),7))
        using(var trackBrush=new SolidBrush(ThemeColor(0x1d2025,0xe5ecf0))) g.FillPath(trackBrush,track);
        for(int i=0;i<2;i++) {
            Rectangle box=DrawerAction(i);
            bool active=themes[i]==theme;
            if(active || drawerHover==i) {
                box.Inflate(-2,-2);
                using(var pill=Rounded(box,5))
                using(var fill=new SolidBrush(active?ThemeColor(0x3b4d53,0xcce2ea):Color.FromArgb(16,LineColor))) g.FillPath(fill,pill);
            }
            DrawerLabel(g,themeLabels[i],11,active?Ice:Muted,DrawerAction(i),true);
        }
        using(var divider=new Pen(Color.FromArgb(22,LineColor),1/scale)) g.DrawLine(divider,203,103,397,103);
        for(int i=2;i<=4;i++) {
            var box=DrawerAction(i);
            bool enabled=i!=2 || CanRestoreNote;
            if(enabled && drawerHover==i) using(var row=Rounded(box,6))
            using(var fill=new SolidBrush(Color.FromArgb(17,LineColor))) g.FillPath(fill,row);
            float y=box.Top+box.Height/2f;
            Color rowInk=enabled?(i==4?Muted:Ink):Alpha(Muted,.45f);
            using(var pen=new Pen(enabled?(i==4?Muted:Ice):Alpha(Muted,.45f),1.25f)) {
                pen.StartCap=pen.EndCap=LineCap.Round; pen.LineJoin=LineJoin.Round;
                if(i==2) {
                    if(daylight>.01f) using(var badge=new SolidBrush(Alpha(Color.FromArgb(77,92,104),(enabled?.66f:.22f)*daylight)))
                        g.FillEllipse(badge,206,y-9,18,18);
                    PaintNotebookStar(g,new PointF(215,y),6,Color.White,enabled?1:.30f);
                } else using(var icon=new GraphicsPath()) {
                    if(i==3) {
                        icon.AddLines(new[]{new PointF(-7,2),new PointF(-7,5),new PointF(7,5),new PointF(7,2)});
                        icon.StartFigure(); icon.AddLine(0,-7,0,1);
                        icon.StartFigure(); icon.AddLines(new[]{new PointF(-3,-2),new PointF(0,1),new PointF(3,-2)});
                    } else {
                        icon.AddArc(-6,-6,12,12,-59,298); icon.StartFigure(); icon.AddLine(0,-8,0,-1);
                    }
                    var ink=icon.GetBounds();
                    var aligned=g.Save(); g.TranslateTransform(215-ink.Left-ink.Width*.5f,y-ink.Top-ink.Height*.5f);
                    g.DrawPath(pen,icon); g.Restore(aligned);
                }
            }
            DrawerLabel(g,i==2?"恢复上一条日志":i==3?"隐藏到托盘":"退出 Orbit",12,rowInk,
                new RectangleF(235,box.Y,150,box.Height));
        }
        g.Restore(placement);
    }
}
