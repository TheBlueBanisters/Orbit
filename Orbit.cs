using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Linq;

sealed class Shelf : Form
{
    const int W=420,H=236, Header=44, TileW=72,TileH=58;
    sealed class Entry {
        public string Path;
        public Point Position;
    }
    readonly List<Entry> items=new List<Entry>();
    readonly Dictionary<string,Icon> icons=new Dictionary<string,Icon>(StringComparer.OrdinalIgnoreCase);
    readonly string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Orbit","shelf.xml");
    readonly NotifyIcon tray=new NotifyIcon();
    readonly ContextMenuStrip menu=new ContextMenuStrip();
    readonly ToolTip tip=new ToolTip();
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer { Interval=2000 };
    readonly ToolStripMenuItem remove=new ToolStripMenuItem("移出暂存区"),pin=new ToolStripMenuItem("始终置顶");
    readonly Color cyan=Color.FromArgb(102,229,211), amber=Color.FromArgb(247,171,80);
    readonly EventWaitHandle reveal;
    float scale=1;
    int scroll;
    Entry selected,hover,held;
    Point grab,down,original;
    bool moving,dragging,obstructed,autoArrangeConflict;
    string loadError;
    [StructLayout(LayoutKind.Sequential)]
    struct Edges {
        public int Left,Top,Right,Bottom;
        public Edges(Rectangle r) { Left=r.Left;Top=r.Top;Right=r.Right;Bottom=r.Bottom; }
    }
    [DllImport("OrbitLayout.dll")] static extern int CheckCorner(Edges panel,Edges work,int mode,out int blocked);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
    [STAThread]
    static void Main() {
        bool first;
        using(var mutex=new Mutex(true,@"Local\Orbit.Desktop.Shelf",out first))
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Orbit.Desktop.Reveal")) {
            if(!first) { signal.Set(); return; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using(var shelf=new Shelf(signal)) Application.Run(shelf);
        }
    }
    public Shelf(EventWaitHandle signal) {
        reveal=signal; Text="Orbit"; FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.Manual; ShowInTaskbar=false; DoubleBuffered=true;
        AllowDrop=true; AutoScaleMode=AutoScaleMode.None; BackColor=Color.FromArgb(19,26,34);
        Opacity=0;
        LoadItems(); DockCorner();
        tray.Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath); tray.Text="Orbit 桌面暂存区"; tray.Visible=true;
        menu.Items.Add("打开暂存区",null,delegate { Reveal(); });
        menu.Items.Add(remove); menu.Items.Add(pin);
        var manual=menu.Items.Add("关闭桌面自动排列并腾出右上角",null,delegate { CheckLayout(2); });
        remove.Click+=delegate {
            var old=selected; int index=items.IndexOf(old); if(index<0) return;
            items.RemoveAt(index);
            if(!Save()) items.Insert(index,old); else if(icons.ContainsKey(old.Path)) { icons[old.Path].Dispose(); icons.Remove(old.Path); }
            selected=hover=null; SetScroll(scroll); Invalidate();
        };
        pin.Click+=delegate { TopMost=!TopMost; if(!Save()) TopMost=!TopMost; };
        menu.Items.Add("隐藏到托盘",null,delegate { Hide(); });
        menu.Items.Add("退出 Orbit",null,delegate { Close(); });
        menu.Opening+=delegate { pin.Checked=TopMost; remove.Visible=selected!=null; manual.Visible=autoArrangeConflict; };
        tray.ContextMenuStrip=menu;
        tray.MouseDown+=delegate { selected=null; };
        tray.MouseClick+=delegate(object s,MouseEventArgs e){ if(e.Button==MouseButtons.Left) Reveal(); };
        Shown+=delegate { CheckLayout(); if(loadError!=null) Notify(loadError); timer.Start(); };
        timer.Tick+=delegate {
            if(reveal.WaitOne(0)) Reveal(); else if(Visible && !Capture && !menu.Visible) CheckLayout();
        };
    }
    void LoadItems() {
        if(!File.Exists(file)) return;
        try {
            var root=XElement.Load(file); TopMost=(bool?)root.Attribute("topmost")==true;
            foreach(var node in root.Elements("entry")) {
                if(items.Any(i=>StringComparer.OrdinalIgnoreCase.Equals(i.Path,node.Value))) continue;
                int index=items.Count;
                items.Add(new Entry { Path=node.Value,Position=Clamp(new Point((int?)node.Attribute("x")??(12+index%5*80),(int?)node.Attribute("y")??(8+index/5*64))) });
            }
        } catch(Exception ex) { loadError="读取布局失败："+ex.Message; }
    }
    bool Save() {
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var root=new XElement("orbit",new XAttribute("topmost",TopMost),items.Select(i=>new XElement("entry",new XAttribute("x",i.Position.X),new XAttribute("y",i.Position.Y),i.Path)));
            root.Save(file+".tmp");
            if(File.Exists(file)) File.Replace(file+".tmp",file,file+".bak"); else File.Move(file+".tmp",file);
            return true;
        } catch(Exception ex) { Notify("保存失败："+ex.Message); return false; }
    }
    void Notify(string msg) { tray.ShowBalloonTip(3500,"Orbit",msg,ToolTipIcon.Info); }
    void DockCorner() {
        var area=Screen.PrimaryScreen.WorkingArea;
        float dpi=GetDpiForWindow(Handle)/96f;
        scale=Math.Max(.1f,Math.Min(dpi,Math.Min(area.Width*.46f/W,area.Height*.43f/H)));
        int w=(int)Math.Round(W*scale),h=(int)Math.Round(H*scale);
        var target=new Rectangle(area.Right-w,area.Top,w,h);
        if(Bounds!=target) Bounds=target;
    }
    void CheckLayout(int mode=1) {
        DockCorner();
        int blocked;
        int result=CheckCorner(new Edges(Bounds),new Edges(Screen.PrimaryScreen.WorkingArea),mode,out blocked);
        autoArrangeConflict=result==1 && blocked>0;
        bool ok=result>=0 && blocked==0;
        if(!ok && !obstructed) Notify(autoArrangeConflict?"桌面自动排列占用了右上角，可在托盘菜单中切换为手动排列。":"桌面右上角暂时无法腾空，Orbit 已收起。腾出空间后会自动显示。");
        obstructed=!ok; double opacity=ok?1:0; if(Opacity!=opacity) Opacity=opacity;
    }
    void Reveal() { Show(); WindowState=FormWindowState.Normal; CheckLayout(); if(!obstructed) Activate(); }
    protected override void Dispose(bool disposing) {
        if(disposing) { timer.Dispose(); tray.Dispose(); menu.Dispose(); tip.Dispose(); foreach(var i in icons.Values) i.Dispose(); }
        base.Dispose(disposing);
    }
    Point Logical(Point p) { return new Point((int)(p.X/scale),(int)(p.Y/scale)); }
    Point Canvas(Point p) { var q=Logical(p); return new Point(q.X,q.Y-Header+scroll); }
    static Point Clamp(Point p) { return new Point(Math.Max(3,Math.Min(W-TileW-3,p.X)), Math.Max(2,p.Y)); }
    Rectangle Box(Entry i) { return new Rectangle(i.Position,new Size(TileW,TileH)); }
    int MaxScroll() { return items.Count==0?0:Math.Max(0,items.Max(i=>i.Position.Y)+TileH+4-(H-Header)); }
    void SetScroll(int n) { scroll=Math.Max(0,Math.Min(MaxScroll(),n)); Invalidate(); }
    Entry Hit(Point p) { return Logical(p).Y<Header?null:items.LastOrDefault(i=>Box(i).Contains(Canvas(p))); }
    Point FreeSpot(Point wanted) {
        wanted=Clamp(wanted);
        Func<Point,bool> free=p=>!items.Any(i=>Box(i).IntersectsWith(new Rectangle(p,new Size(TileW,TileH))));
        if(free(wanted)) return wanted;
        for(int y=scroll+4;;y+=TileH+3)
            for(int x=6;x<=W-TileW;x+=TileW+6) if(free(new Point(x,y))) return new Point(x,y);
    }
    protected override void OnDragEnter(DragEventArgs e) {
        base.OnDragEnter(e);
        if(e.Data.GetDataPresent(DataFormats.FileDrop)) {
            e.Effect=(e.AllowedEffect&DragDropEffects.Link)!=0?DragDropEffects.Link:e.AllowedEffect&DragDropEffects.Copy;
            dragging=e.Effect!=DragDropEffects.None; Invalidate();
        }
    }
    protected override void OnDragLeave(EventArgs e) { base.OnDragLeave(e); dragging=false; Invalidate(); }
    protected override void OnDragDrop(DragEventArgs e) {
        base.OnDragDrop(e); dragging=false; Invalidate();
        var files=e.Data.GetData(DataFormats.FileDrop) as string[]; if(files==null) return;
        Point p=Canvas(PointToClient(new Point(e.X,e.Y))); p.Offset(-TileW/2,-18);
        int old=items.Count;
        foreach(var path in files) {
            if(items.Any(i=>StringComparer.OrdinalIgnoreCase.Equals(i.Path,path)) || !(File.Exists(path)||Directory.Exists(path))) continue;
            items.Add(new Entry { Path=path,Position=FreeSpot(p) });
        }
        if(items.Count>old && !Save()) items.RemoveRange(old,items.Count-old);
    }
    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e); selected=Hit(e.Location);
        if(e.Button!=MouseButtons.Left || selected==null || e.Clicks>1) return;
        held=selected; down=e.Location; original=held.Position; var p=Canvas(e.Location);
        grab=new Point(p.X-original.X,p.Y-original.Y); Capture=true;
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        if(held!=null) {
            if(!moving && Math.Abs(e.X-down.X)+Math.Abs(e.Y-down.Y)<SystemInformation.DragSize.Width) return;
            moving=true; var p=Canvas(e.Location);
            held.Position=Clamp(new Point(p.X-grab.X,Math.Min(scroll+H-Header-TileH,p.Y-grab.Y))); Invalidate(); return;
        }
        var hit=Hit(e.Location); if(hover==hit) return;
        hover=hit; tip.SetToolTip(this,hit==null?null:hit.Path); Invalidate();
    }
    protected override void OnMouseCaptureChanged(EventArgs e) {
        base.OnMouseCaptureChanged(e);
        if(!Capture && held!=null) { held.Position=original; held=null; moving=false; Invalidate(); }
    }
    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e); if(held!=null && moving && !Save()) held.Position=original;
        held=null; moving=false; Capture=false; selected=Hit(e.Location);
        var p=Logical(e.Location);
        if(e.Button==MouseButtons.Right || (e.Button==MouseButtons.Left && p.Y<Header && p.X>W-45)) menu.Show(this,e.Location);
    }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); SetScroll(scroll-e.Delta/3); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover=null; Invalidate(); }
    protected override void OnMouseDoubleClick(MouseEventArgs e) {
        base.OnMouseDoubleClick(e); var i=Hit(e.Location); if(e.Button!=MouseButtons.Left || i==null) return;
        try { if(!Directory.Exists(i.Path) && !File.Exists(i.Path)) { Notify("找不到原位置："+i.Path); return; }
            Process.Start(new ProcessStartInfo(i.Path){UseShellExecute=true});
        } catch(Exception ex) { Notify(ex.Message); }
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct ShellInfo { public IntPtr icon; public int index; public uint attrs;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)] public string type; }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SHGetFileInfo(string path,uint attrs,out ShellInfo info,uint size,uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    Icon ItemIcon(string path) {
        Icon icon; if (icons.TryGetValue(path,out icon)) return icon;
        ShellInfo info; SHGetFileInfo(path,0,out info,(uint)Marshal.SizeOf(typeof(ShellInfo)),0x100);
        if (info.icon==IntPtr.Zero) icon=(Icon)SystemIcons.Application.Clone();
        else { try { icon=(Icon)Icon.FromHandle(info.icon).Clone(); } finally { DestroyIcon(info.icon); } }
        icons[path]=icon; return icon;
    }
    void Label(Graphics g,string value,float size,Color color,RectangleF box,bool center) {
        using (var font=new Font(center ? "Microsoft YaHei UI" : "Consolas",size,FontStyle.Regular,GraphicsUnit.Pixel))
        using (var brush=new SolidBrush(color))
        using (var fmt=new StringFormat { Alignment=center ? StringAlignment.Center : StringAlignment.Near,LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap })
            g.DrawString(value,font,brush,box,fmt);
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g=e.Graphics; g.ScaleTransform(scale,scale); g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var fill=new LinearGradientBrush(new Rectangle(0,0,W,H),Color.FromArgb(32,44,54),Color.FromArgb(13,21,28),48f))
        using(var edge=new Pen(Color.FromArgb(70,93,101)))
        using(var faint=new Pen(Color.FromArgb(42,57,65)))
        using(var bright=new Pen(cyan,2))
        using(var hot=new SolidBrush(amber))
        using(var shell=new SolidBrush(Color.FromArgb(30,41,49))) {
            g.FillRectangle(fill,0,0,W,H); g.FillRectangle(shell,0,0,W,Header);
            g.DrawLines(bright,new[]{new Point(15,29),new Point(24,13),new Point(37,13),new Point(28,29),new Point(15,29)});
            g.FillRectangle(hot,32,25,5,4);
            Label(g,"ORBIT",22,Color.White,new RectangleF(44,2,105,37),false);
            Label(g,items.Count.ToString("00"),14,cyan,new RectangleF(W-91,3,42,36),false);
            for(int n=0;n<3;n++) g.FillRectangle(hot,W-33+n*6,20,3,3);
            g.DrawLine(edge,0,Header-1,W,Header-1); g.DrawLine(bright,0,Header-1,76,Header-1);
            for(int y=Header+12;y<H;y+=14) for(int x=10;x<W;x+=14) g.DrawLine(faint,x,y,x+1,y);
            if(items.Count==0) {
                g.DrawEllipse(edge,W/2-14,89,28,28); g.DrawLine(bright,W/2-6,103,W/2+6,103); g.DrawLine(bright,W/2,97,W/2,109);
                Label(g,dragging?"松开以添加":"拖入文件或文件夹",15,Color.FromArgb(184,204,210),new RectangleF(0,124,W,27),true);
            }
            var state=g.Save(); g.SetClip(new Rectangle(0,Header,W,H-Header)); g.TranslateTransform(0,Header-scroll);
            foreach(var i in items) {
                var r=Box(i); if(r.Bottom<scroll || r.Top>scroll+H-Header) continue;
                if(i==hover || i==held) { g.FillRectangle(shell,r); g.DrawLine(bright,r.Left+8,r.Bottom-1,r.Right-8,r.Bottom-1); }
                g.DrawIcon(ItemIcon(i.Path),new Rectangle(r.X+20,r.Y+2,32,32));
                var name=Path.GetFileName(i.Path);
                if(i.Path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)) name=Path.GetFileNameWithoutExtension(i.Path);
                Label(g,string.IsNullOrEmpty(name)?i.Path:name,12,Color.White,new RectangleF(r.X,r.Y+34,TileW,22),true);
            }
            g.Restore(state);
            if(MaxScroll()>0) {
                float view=H-Header,extent=view+MaxScroll();
                g.DrawLine(bright,W-3,Header+view*scroll/extent,W-3,Header+view*(scroll+view)/extent);
            }
            g.DrawRectangle(dragging?bright:edge,0,0,W-1,H-1);
            for(int k=0;k<4;k++) g.DrawLine(edge,9+k*6,H-4,13+k*6,H-8);
        }
    }
}
