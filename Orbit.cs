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
    const int Capacity = 10;
    readonly List<string> paths = new List<string>();
    readonly Dictionary<string,Icon> icons = new Dictionary<string,Icon>(StringComparer.OrdinalIgnoreCase);
    readonly string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Orbit", "shelf.xml");
    readonly NotifyIcon tray = new NotifyIcon();
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    readonly ToolTip tip = new ToolTip();
    readonly ToolStripMenuItem remove = new ToolStripMenuItem("移出暂存区");
    readonly ToolStripMenuItem pin = new ToolStripMenuItem("始终置顶");
    readonly Color cyan = Color.FromArgb(98,233,218), amber = Color.FromArgb(255,178,84);
    float scale;
    int hover = -1, selected = -1;
    bool dragging;

    [STAThread]
    static void Main() {
        bool first;
        using (var mutex = new Mutex(true, @"Local\Orbit.Desktop.Shelf", out first)) {
            if (!first) return;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var shelf = new Shelf()) Application.Run(shelf);
        }
    }
    public Shelf() {
        Text = "Orbit"; FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual; ShowInTaskbar = false;
        DoubleBuffered = true; AllowDrop = true; AutoScaleMode = AutoScaleMode.None;
        using (var g = CreateGraphics()) scale = g.DpiX / 96f;
        ClientSize = new Size((int)Math.Ceiling(380*scale),(int)Math.Ceiling(207*scale));
        BackColor = Color.FromArgb(16,23,29);
        if (File.Exists(file)) {
            try {
                var root = XElement.Load(file);
                paths.AddRange(root.Elements("entry").Select(x => x.Value).Distinct(StringComparer.OrdinalIgnoreCase).Take(Capacity));
                TopMost = (bool?)root.Attribute("topmost") == true;
            } catch (Exception ex) { string warning = ex.Message; Shown += delegate { Notify("无法读取暂存区：" + warning); }; }
        }
        DockCorner();
        tray.Icon = SystemIcons.Application; tray.Text = "Orbit 桌面暂存区"; tray.Visible = true;
        menu.Items.Add("显示暂存区", null, delegate { Reveal(); });
        menu.Items.Add(remove); menu.Items.Add(pin);
        remove.Click += delegate { var next = new List<string>(paths); next.RemoveAt(selected); Commit(next,TopMost); };
        pin.Click += delegate { Commit(new List<string>(paths), !TopMost); };
        menu.Items.Add("隐藏到托盘", null, delegate { Hide(); });
        menu.Items.Add("退出 Orbit", null, delegate { Close(); });
        menu.Opening += delegate { pin.Checked = TopMost; remove.Visible = selected >= 0 && selected < paths.Count; };
        tray.ContextMenuStrip = menu;
        tray.MouseDown += delegate { selected = -1; };
        tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Reveal(); };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplayChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += PreferenceChanged;
    }
    void Reveal() { Show(); WindowState = FormWindowState.Normal; DockCorner(); Activate(); }
    void DisplayChanged(object s, EventArgs e) { AnchorLater(); }
    void PreferenceChanged(object s, Microsoft.Win32.UserPreferenceChangedEventArgs e) { AnchorLater(); }
    void AnchorLater() { if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(DockCorner)); }
    void DockCorner() { var area = Screen.PrimaryScreen.WorkingArea; int gap = (int)(14*scale); Location = new Point(area.Right-Width-gap, area.Top+gap); }
    protected override void Dispose(bool disposing) {
        if (disposing) {
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplayChanged;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= PreferenceChanged;
            tray.Dispose(); menu.Dispose(); tip.Dispose();
            foreach (var icon in icons.Values) icon.Dispose();
        }
        base.Dispose(disposing);
    }
    void Notify(string message) { tray.ShowBalloonTip(3500,"Orbit",message,ToolTipIcon.Info); }
    void Commit(List<string> next, bool pinned) {
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            new XElement("orbit",new XAttribute("topmost",pinned),next.Select(p => new XElement("entry",p))).Save(file+".tmp");
            if (File.Exists(file)) File.Replace(file+".tmp",file,file+".bak"); else File.Move(file+".tmp",file);
            paths.Clear(); paths.AddRange(next); TopMost = pinned;
            foreach (string key in icons.Keys.Except(paths,StringComparer.OrdinalIgnoreCase).ToArray()) { icons[key].Dispose(); icons.Remove(key); }
            hover = -1; tip.SetToolTip(this,null); Invalidate();
        } catch (Exception ex) { Notify("保存失败：" + ex.Message); }
    }
    protected override void OnDragEnter(DragEventArgs e) {
        base.OnDragEnter(e);
        if (e.Data.GetDataPresent(DataFormats.FileDrop)) {
            e.Effect = (e.AllowedEffect & DragDropEffects.Link) != 0 ? DragDropEffects.Link : (e.AllowedEffect & DragDropEffects.Copy);
            dragging = e.Effect != DragDropEffects.None; Invalidate();
        }
    }
    protected override void OnDragLeave(EventArgs e) { base.OnDragLeave(e); dragging=false; Invalidate(); }
    protected override void OnDragDrop(DragEventArgs e) {
        base.OnDragDrop(e); dragging=false; Invalidate();
        var incoming = e.Data.GetData(DataFormats.FileDrop) as string[];
        if (incoming == null) return;
        var unique = incoming.Where(p => File.Exists(p) || Directory.Exists(p)).Except(paths,StringComparer.OrdinalIgnoreCase).ToList();
        int free = Capacity-paths.Count;
        if (free>0 && unique.Count>0) Commit(paths.Concat(unique.Take(free)).ToList(),TopMost);
        if (unique.Count>free) Notify("暂存区已满，多出的 "+(unique.Count-free)+" 项未加入。");
    }
    Rectangle Cell(int i) { return new Rectangle(13+(i%5)*72,57+(i/5)*70,66,63); }
    int Hit(Point point) {
        var p = new Point((int)(point.X/scale),(int)(point.Y/scale));
        for (int i=0;i<Capacity;i++) if (Cell(i).Contains(p)) return i;
        return -1;
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e); int n = Hit(e.Location); if (n==hover) return;
        hover=n; tip.SetToolTip(this,n>=0 && n<paths.Count ? paths[n] : null); Invalidate();
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover=-1; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e); selected = Hit(e.Location);
        if (e.Button==MouseButtons.Right || (e.Button==MouseButtons.Left && e.Y<49*scale && e.X>334*scale)) menu.Show(this,e.Location);
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e) {
        base.OnMouseDoubleClick(e); int i=Hit(e.Location);
        if (e.Button!=MouseButtons.Left || i<0 || i>=paths.Count) return;
        try {
            var p=paths[i]; if (!Directory.Exists(p) && !File.Exists(p)) { Notify("找不到原位置："+p); return; }
            Process.Start(new ProcessStartInfo(p) { UseShellExecute=true });
        } catch (Exception ex) { Notify(ex.Message); }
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
        using (var border=new Pen(dragging ? cyan : Color.FromArgb(66,87,96)))
        using (var accent=new Pen(cyan,2))
        using (var dim=new Pen(Color.FromArgb(62,80,87)))
        using (var plate=new SolidBrush(Color.FromArgb(24,34,41)))
        using (var mark=new SolidBrush(amber)) {
            g.DrawRectangle(border,1,1,377,204);
            g.DrawLines(accent,new[]{new Point(13,33),new Point(22,16),new Point(33,16),new Point(24,33),new Point(13,33)});
            Label(g,"ORBIT",23,Color.White,new RectangleF(41,7,100,35),false);
            Label(g,string.Format("{0:00} / 10",paths.Count),13,cyan,new RectangleF(258,9,68,32),false);
            for(int k=0;k<3;k++) g.FillRectangle(mark,345+k*6,23,3,3);
            g.DrawLine(dim,13,46,366,46); g.DrawLine(accent,13,46,83,46);
            for(int i=0;i<Capacity;i++) {
                var r=Cell(i); int x=r.X,y=r.Y;
                var corners=new[]{new Point(x,y),new Point(r.Right-7,y),new Point(r.Right,y+7),new Point(r.Right,r.Bottom),new Point(x+6,r.Bottom),new Point(x,r.Bottom-6)};
                g.FillPolygon(plate,corners); g.DrawPolygon(i==hover || dragging ? accent : dim,corners);
                if(i<paths.Count) {
                    g.DrawIcon(ItemIcon(paths[i]),new Rectangle(x+19,y+4,28,28));
                    var name=Path.GetFileName(paths[i]); Label(g,string.IsNullOrEmpty(name)?paths[i]:name,11,Color.White,new RectangleF(x+2,y+34,62,25),true);
                } else {
                    g.DrawLine(dim,x+28,y+30,x+38,y+30); g.DrawLine(dim,x+33,y+25,x+33,y+35);
                    Label(g,(i+1).ToString("00"),9,Color.FromArgb(126,148,155),new RectangleF(x+4,y+1,24,14),false);
                }
            }
        }
    }
}
