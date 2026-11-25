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
    readonly Dictionary<string,Bitmap> icons=new Dictionary<string,Bitmap>(StringComparer.OrdinalIgnoreCase);
    readonly string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Orbit","shelf.xml");
    readonly Image chassis=Image.FromStream(typeof(Shelf).Assembly.GetManifestResourceStream("Orbit.Chassis"));
    readonly Image wordmark=Image.FromStream(typeof(Shelf).Assembly.GetManifestResourceStream("Orbit.Wordmark"));
    readonly NotifyIcon tray=new NotifyIcon();
    readonly ContextMenuStrip menu=new ContextMenuStrip();
    readonly ToolTip tip=new ToolTip();
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer { Interval=2000 };
    readonly ToolStripMenuItem remove=new ToolStripMenuItem("移出暂存区");
    readonly Color cyan=Color.FromArgb(104,225,218);
    readonly EventWaitHandle reveal;
    float scale=1;
    int scroll;
    Entry selected,hover,held,exporting;
    bool returned;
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
    [DllImport("OrbitLayout.dll")] static extern IntPtr DesktopHost();
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr hwnd,IntPtr parent);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd,int index,int value);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr hwnd, ref Point p);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
        get {
            var p=base.CreateParams;
            p.ExStyle|=0x08000080; // No activation or taskbar button.
            return p;
        }
    }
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
        Region=new Region(Rectangle.Empty);
        LoadItems(); DockCorner();
        tray.Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath); tray.Text="Orbit 桌面暂存区"; tray.Visible=true;
        menu.Items.Add("打开暂存区",null,delegate { Reveal(); });
        menu.Items.Add(remove);
        var manual=menu.Items.Add("关闭桌面自动排列并腾出右上角",null,delegate { CheckLayout(2); });
        remove.Click+=delegate { RemoveEntry(selected); };
        menu.Items.Add("隐藏到托盘",null,delegate { Hide(); });
        menu.Items.Add("退出 Orbit",null,delegate { Close(); });
        menu.Opening+=delegate { remove.Visible=selected!=null; manual.Visible=autoArrangeConflict; };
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
            var root=XElement.Load(file);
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
            var root=new XElement("orbit",items.Select(i=>new XElement("entry",new XAttribute("x",i.Position.X),new XAttribute("y",i.Position.Y),i.Path)));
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
        var host=DesktopHost();
        if(host==IntPtr.Zero) return;
        if(GetParent(Handle)!=host) {
            SetWindowLong(Handle,-16,(GetWindowLong(Handle,-16)&0x7fffffff)|0x40000000);
            SetParent(Handle,host);
        }
        if(RectangleToScreen(ClientRectangle)!=target) {
            var pos=target.Location; ScreenToClient(host,ref pos);
            SetWindowPos(Handle,IntPtr.Zero,pos.X,pos.Y,w,h,0x10);
        }
    }
    void CheckLayout(int mode=1) {
        DockCorner();
        int blocked;
        int result=CheckCorner(new Edges(RectangleToScreen(ClientRectangle)),new Edges(Screen.PrimaryScreen.WorkingArea),mode,out blocked);
        autoArrangeConflict=result==1 && blocked>0;
        var host=DesktopHost();
        bool ok=host!=IntPtr.Zero && GetParent(Handle)==host && result>=0 && blocked==0;
        if(!ok && !obstructed) Notify(autoArrangeConflict?"桌面自动排列占用了右上角，可在托盘菜单中切换为手动排列。":"桌面右上角暂时无法腾空，Orbit 已收起。腾出空间后会自动显示。");
        obstructed=!ok; if(ok && Region!=null) Region=null; else if(!ok && Region==null) Region=new Region(Rectangle.Empty);
    }
    void Reveal() { Show(); CheckLayout(); }
    void RemoveEntry(Entry entry) {
        int index=items.IndexOf(entry); if(index<0) return;
        items.RemoveAt(index);
        if(!Save()) items.Insert(index,entry);
        else if(icons.ContainsKey(entry.Path)) { icons[entry.Path].Dispose(); icons.Remove(entry.Path); }
        selected=hover=null; SetScroll(scroll);
    }
    protected override void Dispose(bool disposing) {
        if(disposing) { timer.Dispose(); chassis.Dispose(); wordmark.Dispose(); tray.Dispose(); menu.Dispose(); tip.Dispose(); foreach(var i in icons.Values) i.Dispose(); }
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
        if(exporting!=null) {
            returned=true; exporting.Position=Clamp(p); if(!Save()) exporting.Position=original;
            return;
        }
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
            if(!ClientRectangle.Contains(e.Location)) {
                var item=held; held=null; item.Position=original; moving=false; Capture=false;
                exporting=item; returned=false; Invalidate();
                try {
                    var data=new DataObject(DataFormats.FileDrop,new[]{item.Path});
                    // Explorer makes a shortcut. Other drop targets can explicitly request a copy.
                    data.SetData("Preferred DropEffect",new MemoryStream(BitConverter.GetBytes((int)DragDropEffects.Link)));
                    var effect=DoDragDrop(data,DragDropEffects.Link | DragDropEffects.Copy);
                    if(effect!=DragDropEffects.None && !returned) RemoveEntry(item);
                } finally { exporting=null; dragging=false; Invalidate(); }
                return;
            }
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
    [DllImport("OrbitLayout.dll",CharSet=CharSet.Unicode)] static extern IntPtr FileIcon(string path,int pixels);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    Bitmap ItemIcon(string path) {
        Bitmap bitmap;
        if(icons.TryGetValue(path,out bitmap)) return bitmap;
        IntPtr handle=FileIcon(path,(int)Math.Ceiling(32*scale));
        if(handle==IntPtr.Zero) bitmap=SystemIcons.Application.ToBitmap();
        else { try { using(var icon=Icon.FromHandle(handle)) bitmap=icon.ToBitmap(); } finally { DestroyIcon(handle); } }
        icons[path]=bitmap; return bitmap;
    }
    void Label(Graphics g,string value,float size,Color color,RectangleF box,bool center) {
        using (var font=new Font(center ? "Microsoft YaHei UI" : "Consolas",size,FontStyle.Regular,GraphicsUnit.Pixel))
        using (var brush=new SolidBrush(color))
        using (var fmt=new StringFormat { Alignment=center ? StringAlignment.Center : StringAlignment.Near,LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap })
            g.DrawString(value,font,brush,box,fmt);
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g=e.Graphics; g.ScaleTransform(scale,scale); g.SmoothingMode=SmoothingMode.AntiAlias;
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        using(var edge=new Pen(Color.FromArgb(69,120,127)))
        using(var bright=new Pen(cyan,2))
        using(var hot=new SolidBrush(cyan))
        using(var shell=new SolidBrush(Color.FromArgb(140,39,74,79))) {
            g.DrawImage(chassis,new Rectangle(0,0,W,H));
            float markHeight=21f;
            g.DrawImage(wordmark,new RectangleF(18,10,markHeight*wordmark.Width/wordmark.Height,markHeight));
            Label(g,items.Count.ToString("00"),12,Color.FromArgb(161,204,205),new RectangleF(W-75,5,30,30),false);
            for(int n=0;n<3;n++) g.FillEllipse(hot,W-34+n*5,19,2.2f,2.2f);
            if(items.Count==0) {
                var center=new Point(W/2,103);
                g.DrawPolygon(edge,new[]{new Point(center.X-13,99),new Point(center.X-6,92),new Point(center.X+7,92),new Point(center.X+13,99),new Point(center.X+13,108),new Point(center.X+6,115),new Point(center.X-7,115),new Point(center.X-13,108)});
                g.DrawLine(bright,W/2-5,103,W/2+5,103); g.DrawLine(bright,W/2,98,W/2,108);
                Label(g,dragging?"松开以添加":"拖入文件或文件夹",14,Color.FromArgb(171,200,203),new RectangleF(0,124,W,27),true);
            }
            var state=g.Save(); g.SetClip(new Rectangle(0,Header,W,H-Header)); g.TranslateTransform(0,Header-scroll);
            foreach(var i in items) {
                var r=Box(i); if(r.Bottom<scroll || r.Top>scroll+H-Header) continue;
                if(i==hover || i==held) { g.FillRectangle(shell,r); g.DrawLine(bright,r.Left+8,r.Bottom-1,r.Right-8,r.Bottom-1); }
                g.DrawImage(ItemIcon(i.Path),new Rectangle(r.X+20,r.Y+2,32,32));
                var name=Path.GetFileName(i.Path);
                if(i.Path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)) name=Path.GetFileNameWithoutExtension(i.Path);
                Label(g,string.IsNullOrEmpty(name)?i.Path:name,12,Color.White,new RectangleF(r.X,r.Y+34,TileW,22),true);
            }
            g.Restore(state);
            if(MaxScroll()>0) {
                float view=H-Header,extent=view+MaxScroll();
                g.DrawLine(bright,W-3,Header+view*scroll/extent,W-3,Header+view*(scroll+view)/extent);
            }
            if(dragging) g.DrawRectangle(bright,6,Header,W-13,H-Header-8);

        }
    }
}
