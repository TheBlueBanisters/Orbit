using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Linq;
using Microsoft.Win32;

sealed partial class Shelf : Form
{
    const int DefaultPanelWidth=420,DefaultPanelHeight=236,Header=44,TileW=72,TileH=58;
    const int OrganizeButtonWidth=32;
    int OrganizeButtonX { get { return PanelWidth-152; } }
    sealed class Entry {
        public readonly string Path,Label;
        public Point Position;

        public Entry(string path,Point position) {
            Path=path;
            Position=position;
            string name=path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)
                ?System.IO.Path.GetFileNameWithoutExtension(path):System.IO.Path.GetFileName(path);
            Label=string.IsNullOrEmpty(name)?path:name;
        }
    }
    readonly List<Entry> items=new List<Entry>();
    readonly Dictionary<string,Bitmap> icons=new Dictionary<string,Bitmap>(StringComparer.OrdinalIgnoreCase);
    readonly string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Orbit","shelf.xml");
    readonly NotifyIcon tray=new NotifyIcon();
    readonly ContextMenuStrip menu=new ContextMenuStrip();
    readonly ToolTip tip=new ToolTip();
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer { Interval=2000 };
    readonly System.Windows.Forms.Timer organizeTimer=new System.Windows.Forms.Timer { Interval=60 };
    readonly Stopwatch organizeClock=new Stopwatch();

    readonly EventWaitHandle reveal, organize;
    RegisteredWaitHandle organizeWait;
    float scale=1;
    int scroll;
    Entry hover,held,exporting;
    bool returned,toolbarPressed;
    Point grab,down,original;
    bool dragging,obstructed,autoArrangeConflict,organizing,shuttingDown,organizeHover,nextTypeDescending;
    IntPtr desktopTypeOrder;
    int queuedOrganizes,layoutFailureStreak;
    string loadError;
    [StructLayout(LayoutKind.Sequential)]
    struct Edges {
        public int Left,Top,Right,Bottom;
        public Edges(Rectangle r) { Left=r.Left;Top=r.Top;Right=r.Right;Bottom=r.Bottom; }
    }
    [DllImport("OrbitLayout.dll")] static extern int CheckCorner(Edges panel,Edges work,int mode,out int blocked);
    [DllImport("OrbitLayout.dll")] static extern int BeginDesktopTypeSort(int descending,out IntPtr order);
    [DllImport("OrbitLayout.dll")] static extern int OrganizeDesktop(Edges panel,Edges work,IntPtr order);
    [DllImport("OrbitLayout.dll")] static extern void ReleaseDesktopTypeSort(IntPtr order);
    [DllImport("OrbitLayout.dll")] static extern int RestoreDesktopSorting();
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("OrbitLayout.dll",CharSet=CharSet.Unicode)] static extern int DragEntry(IntPtr hwnd,string path,out DragDropEffects effect);
    [DllImport("OrbitLayout.dll")] static extern IntPtr DesktopHost();
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr hwnd,IntPtr parent);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd,int index,int value);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr hwnd, ref Point p);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string type,string title);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    static extern int SetCurrentProcessExplicitAppUserModelID(string id);
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
        get {
            var p=base.CreateParams;
            p.ExStyle|=0x08000080; // No activation or taskbar button.
            return p;
        }
    }
    [STAThread]
    static int Main(string[] args) {
        bool organizeDesktop=args.Length==1 && args[0]=="--arrange-desktop";
        bool closeExisting=args.Length==1 && args[0]=="--close";
        bool first;
        using(var mutex=new Mutex(true,@"Local\Orbit.Desktop.Shelf",out first))
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Orbit.Desktop.Reveal"))
        using(var arrange=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Orbit.Desktop.Arrange")) {
            if(closeExisting) {
                if(first) return 0;
                var host=DesktopHost();
                var shelf=FindWindowEx(host,IntPtr.Zero,null,"Orbit");
                return shelf!=IntPtr.Zero && PostMessage(shelf,0x0010,IntPtr.Zero,IntPtr.Zero)?0:1;
            }
            if(organizeDesktop) arrange.Set();
            if(!first) { if(!organizeDesktop) signal.Set(); return 0; }
            PrepareNotificationIdentity();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using(var shelf=new Shelf(signal,arrange)) Application.Run(shelf);
            return 0;
        }
    }
    public Shelf(EventWaitHandle signal,EventWaitHandle arrange) {
        reveal=signal; organize=arrange; Text="Orbit"; FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.Manual; ShowInTaskbar=false; DoubleBuffered=true;
        AllowDrop=true; AutoScaleMode=AutoScaleMode.None; BackColor=Color.FromArgb(19,26,34);
        Region=new Region(Rectangle.Empty);
        LoadItems(); DockCorner(); InitializeAppearance();
        tray.Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath); tray.Text="Orbit"; tray.Visible=true;
        menu.Items.Add("打开暂存区",null,delegate { Reveal(); });
        menu.Items.Add("整理桌面图标",null,delegate { OrganizeIcons(); });
        var manual=menu.Items.Add("暂停桌面自动排列",null,delegate { CheckLayout(2,true); });
        menu.Items.Add(themeMenu);
        menu.Items.Add("隐藏到托盘",null,delegate { HideToTray(); });
        menu.Items.Add("退出 Orbit",null,delegate { Close(); });
        menu.Opening+=delegate { manual.Visible=autoArrangeConflict; };
        tray.ContextMenuStrip=menu;
        InitializeNotebook();
        tray.MouseClick+=delegate(object s,MouseEventArgs e){ if(e.Button==MouseButtons.Left) Reveal(); };
        Shown+=delegate {
            UpdateMemoryPressure();
            CheckLayout(1,true); if(loadError!=null) Notify(loadError); timer.Start();
            organizeWait=ThreadPool.RegisterWaitForSingleObject(organize,delegate {
                try { BeginInvoke(new Action(OrganizeIcons)); }
                catch(InvalidOperationException) { }
            },null,Timeout.Infinite,false);
        };
        organizeTimer.Tick+=delegate { PollDesktopTypeSort(); };
        timer.Tick+=delegate {
            if(organizing || shuttingDown) return;
            UpdateMemoryPressure();
            if(reveal.WaitOne(0)) Reveal(); else if(Visible && !Capture && exporting==null && !menu.Visible) CheckLayout();
        };
    }
    void LoadItems() {
        if(!File.Exists(file)) return;
        try {
            var root=XElement.Load(file); theme=(string)root.Attribute("theme")=="day"?"day":"night";
            LoadPanelSize(root);
            foreach(var node in root.Elements("entry")) {
                if(items.Any(i=>StringComparer.OrdinalIgnoreCase.Equals(i.Path,node.Value))) continue;
                int index=items.Count;
                var position=new Point((int?)node.Attribute("x")??(12+index%5*80),
                    (int?)node.Attribute("y")??(8+index/5*64));
                items.Add(new Entry(node.Value,Clamp(position)));
            }
        } catch(Exception ex) { loadError="读取布局失败："+ex.Message; }
    }
    bool Save() {
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var root=new XElement("orbit",new XAttribute("theme",theme),
                new XAttribute("panelWidth",preferredPanelSize.Width),new XAttribute("panelHeight",preferredPanelSize.Height),
                new XAttribute("notebookHeight",RememberedNotebookHeight),new XAttribute("notebookBaseHeight",preferredNotebookHeight),
                new XAttribute("notebookCompact",notebookCompact),
                items.Select(i=>new XElement("entry",new XAttribute("x",i.Position.X),new XAttribute("y",i.Position.Y),i.Path)));
            root.Save(file+".tmp");
            if(File.Exists(file)) File.Replace(file+".tmp",file,file+".bak"); else File.Move(file+".tmp",file);
            savedNotebookHeight=RememberedNotebookHeight; savedNotebookBaseHeight=preferredNotebookHeight; savedNotebookCompact=notebookCompact;
            return true;
        } catch(Exception ex) { Notify("保存失败："+ex.Message); return false; }
    }
    static void PrepareNotificationIdentity() {
        const string appId="Orbit.Desktop";
        try {
            byte[] mark;
            using(var source=typeof(Shelf).Assembly.GetManifestResourceStream("Orbit.Mark"))
            using(var buffer=new MemoryStream()) {
                source.CopyTo(buffer);
                mark=buffer.ToArray();
            }
            string signature;
            using(var sha=SHA256.Create())
                signature=BitConverter.ToString(sha.ComputeHash(mark)).Replace("-","").ToLowerInvariant();
            string directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Orbit");
            string icon=Path.Combine(directory,"notification-mark-"+signature+".png");
            if(!File.Exists(icon)) {
                Directory.CreateDirectory(directory);
                string pending=icon+".tmp";
                File.WriteAllBytes(pending,mark);
                File.Move(pending,icon);
            }
            // Windows resolves the notification sender's name and icon separately from the tray icon.
            using(var sender=Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\"+appId)) {
                if(sender==null) return;
                if((sender.GetValue("DisplayName") as string)!="Orbit")
                    sender.SetValue("DisplayName","Orbit",RegistryValueKind.ExpandString);
                if((sender.GetValue("IconUri") as string)!=icon)
                    sender.SetValue("IconUri",icon,RegistryValueKind.ExpandString);
            }
            Marshal.ThrowExceptionForHR(SetCurrentProcessExplicitAppUserModelID(appId));
        } catch(Exception ex) {
            Debug.WriteLine("Unable to register the notification sender: "+ex.Message);
        }
    }
    void Notify(string msg) { tray.ShowBalloonTip(3500,"Orbit",msg,ToolTipIcon.Info); }
    bool DockCorner() {
        var area=Screen.PrimaryScreen.WorkingArea;
        float dpi=GetDpiForWindow(Handle)/96f;
        scale=Math.Max(.1f,Math.Min(dpi,Math.Min(area.Width*.46f/DefaultPanelWidth,area.Height*.43f/DefaultPanelHeight)));
        int gap=(int)Math.Round(12*dpi-(composition?ShadowInset*scale:0));
        var size=FitPanelSize(preferredPanelSize,area,gap);
        size.Height=NotebookPanelHeight(size.Height);
        size=FitPanelSize(size,area,gap);
        var target=PanelScreenBounds(size,area.Right-gap,area.Top+gap);
        var host=DesktopHost();
        if(host==IntPtr.Zero) return false;
        if(GetParent(Handle)!=host) {
            SetWindowLong(Handle,-16,(GetWindowLong(Handle,-16)&0x7fffffff)|0x40000000);
            SetParent(Handle,host);
            if(GetParent(Handle)!=host) return false;
        }
        if(RectangleToScreen(ClientRectangle)==target || MovePanel(target,host)) UsePanelSize(size);
        return true;
    }
    void CheckLayout(int mode=1,bool immediate=false) {
        if(shuttingDown || resizing!=ResizeEdge.None || notebookMotion.Enabled || noteLayoutMotion.Enabled || panelResizeFrames.Enabled) return;
        bool docked=DockCorner();
        int blocked=0;
        int result=docked?CheckCorner(new Edges(RectangleToScreen(ClientRectangle)),
            new Edges(Screen.PrimaryScreen.WorkingArea),mode,out blocked):-1;
        bool conflict=result==1 && blocked>0;
        bool ok=result>=0 && blocked==0;
        if(ok) {
            layoutFailureStreak=0;
            autoArrangeConflict=false;
            obstructed=false;
            UpdateMask(true);
            return;
        }
        layoutFailureStreak++;
        int required=result<0?3:2;
        if(!obstructed && !immediate && layoutFailureStreak<required) return;
        autoArrangeConflict=conflict;
        if(!obstructed) Notify(autoArrangeConflict?"桌面自动排列占用了右上角，可在托盘菜单中暂停。Orbit 退出时恢复。":"桌面右上角暂时无法腾空，Orbit 已收起。腾出空间后会自动显示。");
        obstructed=true; UpdateMask(false);
    }
    void HideToTray() {
        SetDrawer(false);
        if(composition && Visible && maskVisible==true) {
            panelDirty=true;
            PaintLayeredPanel();
        }
        Hide();
    }
    void Reveal() {
        SetDrawer(false);
        panelDirty=true;
        Show();
        CheckLayout(1,true);
        if(composition && Visible && maskVisible==true) PaintLayeredPanel();
    }
    void OrganizeIcons() {
        FinishPanelResizeMotion();
        if(shuttingDown || resizing!=ResizeEdge.None) return;
        if(organizing) { queuedOrganizes++; return; }
        if(notebookMotion.Enabled) FinishNotebookFlip();
        if(noteLayoutMotion.Enabled) FinishNoteLayout();
        organizing=true;
        if(!DockCorner()) {
            organizing=false;
            queuedOrganizes=0;
            Notify("等待 Windows 桌面就绪后再整理。");
            return;
        }
        IntPtr order;
        int result=BeginDesktopTypeSort(nextTypeDescending?1:0,out order);
        if(shuttingDown) {
            if(order!=IntPtr.Zero) ReleaseDesktopTypeSort(order);
            return;
        }
        desktopTypeOrder=order;
        if(result!=0 || desktopTypeOrder==IntPtr.Zero) {
            EndDesktopTypeSort(result==0?-1:result);
            return;
        }
        organizeClock.Restart();
        organizeTimer.Start();
    }
    void PollDesktopTypeSort() {
        if(shuttingDown || desktopTypeOrder==IntPtr.Zero || resizing!=ResizeEdge.None || dragging || exporting!=null ||
            notebookMotion.Enabled || noteLayoutMotion.Enabled) return;
        organizeTimer.Stop();
        int result=DockCorner()?OrganizeDesktop(new Edges(RectangleToScreen(ClientRectangle)),
            new Edges(Screen.PrimaryScreen.WorkingArea),desktopTypeOrder):-1;
        if(shuttingDown) return;
        const int pending=unchecked((int)0x800703e5);
        if(result==pending && organizeClock.ElapsedMilliseconds<2500) organizeTimer.Start();
        else EndDesktopTypeSort(result);
    }
    void ClearDesktopTypeSort() {
        organizeTimer.Stop();
        organizeClock.Reset();
        var order=desktopTypeOrder;
        desktopTypeOrder=IntPtr.Zero;
        if(order!=IntPtr.Zero) ReleaseDesktopTypeSort(order);
    }
    void EndDesktopTypeSort(int result) {
        ClearDesktopTypeSort();
        if(result==0) {
            nextTypeDescending=!nextTypeDescending;
            if(Visible && !shuttingDown) CheckLayout();
            organizing=false;
            if(queuedOrganizes>0) { queuedOrganizes--; OrganizeIcons(); }
            return;
        }
        organizing=false;
        queuedOrganizes=0;
        if(result==1) Notify("请在桌面右键菜单的「查看」中关闭自动排列，再使用 Orbit 整理。");
        else if(result==unchecked((int)0x8007007a)) Notify("剩余桌面网格不足，整理已取消。");
        else if(result==unchecked((int)0x80070015)) Notify("请先在桌面右键菜单中显示桌面图标。");
        else Notify("桌面图标暂时无法整理，请稍后重试。");
    }
    bool RemoveEntry(Entry entry) {
        int index=items.IndexOf(entry); if(index<0) return false;
        items.RemoveAt(index);
        bool saved=Save();
        Bitmap icon;
        if(!saved) items.Insert(index,entry);
        else if(icons.TryGetValue(entry.Path,out icon)) {
            icon.Dispose();
            icons.Remove(entry.Path);
        }
        hover=null;
        RefreshItemLayout();
        return saved;
    }
    void StopDesktopLayout() {
        if(shuttingDown) return;
        shuttingDown=true;
        timer.Stop();
        ClearDesktopTypeSort();
        if(organizeWait!=null) { organizeWait.Unregister(null); organizeWait=null; }
    }
    protected override void OnFormClosing(FormClosingEventArgs e) {
        base.OnFormClosing(e);
        if(e.Cancel) return;
        FinishPanelResizeMotion();
        if(!FlushNotebook() && e.CloseReason==CloseReason.UserClosing) { e.Cancel=true; return; }
        if(NotebookSizeDirty) { notebookWindowHeight=RememberedNotebookHeight; Save(); }
        StopDesktopLayout();
        FinishResize(false);
        UpdateMask(false);
        RestoreDesktopSorting();
    }
    protected override void Dispose(bool disposing) {
        if(disposing && !IsDisposed) {
            StopDesktopLayout();
            int result=RestoreDesktopSorting();
            if(result<0) Debug.WriteLine("Unable to restore Explorer auto-arrange: "+result.ToString("X8"));
            timer.Dispose(); organizeTimer.Dispose(); DisposeNotebook(); DisposeAppearance(); tray.Dispose(); menu.Dispose(); tip.Dispose(); foreach(var i in icons.Values) i.Dispose();
        }
        base.Dispose(disposing);
    }
    Point Logical(Point p) { return new Point((int)(p.X/scale),(int)(p.Y/scale)); }
    bool OrganizeHit(Point p) {
        return p.Y>=0 && p.Y<Header && p.X>=OrganizeButtonX && p.X<OrganizeButtonX+OrganizeButtonWidth;
    }
    Point Canvas(Point p) { var q=Logical(p); return new Point(q.X,q.Y-Header+scroll); }
    Point Clamp(Point p) { return new Point(Math.Max(3,Math.Min(PanelWidth-TileW-3,p.X)),Math.Max(2,p.Y)); }
    Rectangle Box(Entry i) { return new Rectangle(i.Position,new Size(TileW,TileH)); }
    int MaxScroll() { return items.Count==0?0:Math.Max(0,items.Max(i=>i.Position.Y)+TileH+4-(PanelHeight-Header)); }
    int ClampScroll(int position) { return Math.Max(0,Math.Min(MaxScroll(),position)); }
    void RefreshItemLayout() {
        scroll=ClampScroll(scroll);
        Invalidate();
    }
    Entry Hit(Point client) {
        var point=Logical(client);
        if(point.Y<Header) return null;
        point.Offset(0,scroll-Header);
        for(int i=items.Count-1;i>=0;i--) {
            var item=items[i];
            if(Box(item).Contains(point)) return item;
        }
        return null;
    }
    Point FreeSpot(Point wanted,Entry moving=null) {
        wanted=Clamp(wanted);
        Func<Point,bool> free=p=>!items.Any(i=>i!=moving && Box(i).IntersectsWith(new Rectangle(p,new Size(TileW,TileH))));
        if(free(wanted)) return wanted;
        for(int y=scroll+4;;y+=TileH+3)
            for(int x=6;x<=PanelWidth-TileW-3;x+=TileW+6) if(free(new Point(x,y))) return new Point(x,y);
    }
    protected override void OnDragEnter(DragEventArgs e) {
        FinishPanelResizeMotion();
        base.OnDragEnter(e);
        if(NotebookActive) { e.Effect=DragDropEffects.None; return; }
        SetDrawer(false);
        if(e.Data.GetDataPresent(DataFormats.FileDrop)) {
            e.Effect=(e.AllowedEffect&DragDropEffects.Link)!=0?DragDropEffects.Link:e.AllowedEffect&DragDropEffects.Copy;
            dragging=e.Effect!=DragDropEffects.None;
            if(dragging && exporting!=null) ShowRecycler();
            Invalidate();
        }
    }
    Point DragPosition(Point client) {
        var p=Canvas(client); return Clamp(new Point(p.X-grab.X,Math.Min(scroll+PanelHeight-Header-TileH,p.Y-grab.Y)));
    }
    protected override void OnDragOver(DragEventArgs e) {
        base.OnDragOver(e);
        if(NotebookActive) { e.Effect=DragDropEffects.None; return; }
        if(exporting==null) return;
        var client=PointToClient(new Point(e.X,e.Y));
        if(!TrackRecyclerTarget(client)) exporting.Position=DragPosition(client);
        if(dragging) QueueMovingItem();
        else Invalidate();
    }
    protected override void OnDragLeave(EventArgs e) { base.OnDragLeave(e); dragging=recycleHot=false; Invalidate(); }
    protected override void OnDragDrop(DragEventArgs e) {
        base.OnDragDrop(e); dragging=false; Invalidate();
        if(NotebookActive) { e.Effect=DragDropEffects.None; return; }
        var client=PointToClient(new Point(e.X,e.Y));
        if(exporting!=null) {
            returned=true;
            if(TrackRecyclerTarget(client)) RecycleEntry(exporting,client);
            else { exporting.Position=DragPosition(client); if(!Save()) exporting.Position=original; }
            return;
        }
        var files=e.Data.GetData(DataFormats.FileDrop) as string[]; if(files==null) return;
        Point p=Canvas(client); p.Offset(-TileW/2,-18);
        int old=items.Count;
        foreach(var path in files) {
            if(items.Any(i=>StringComparer.OrdinalIgnoreCase.Equals(i.Path,path)) || !(File.Exists(path)||Directory.Exists(path))) continue;
            items.Add(new Entry(path,FreeSpot(p)));
        }
        if(items.Count>old && !Save()) items.RemoveRange(old,items.Count-old);
    }
    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e);
        if(panelResizeFrames.Enabled) FinishPanelResizeMotion();
        if(e.Button==MouseButtons.Left && !notebookMotion.Enabled && BeginResize(e.Location)) return;
        if(NotebookActive && Logical(e.Location).Y>=Header) {
            if(e.Button==MouseButtons.Left) BeginNoteTap(e.Location);
            return;
        }
        if(e.Button==MouseButtons.Left) {
            var point=Logical(e.Location);
            brandPressed=!drawerOpen && ResizeHit(e.Location)==ResizeEdge.None && BrandHit(point);
            toolbarPressed=!brandPressed && point.Y<Header;
            if(brandPressed) { tip.Hide(this); Invalidate(); return; }
            brandTaps.Clear();
        }
        if(drawerOpen || NotebookActive) return;
        if(e.Button!=MouseButtons.Left || e.Clicks>1) return;
        var hit=Hit(e.Location);
        if(hit==null) return;
        held=hit; down=e.Location; original=held.Position; var p=Canvas(e.Location);
        grab=new Point(p.X-original.X,p.Y-original.Y); Capture=true;
        StartRecycleHold();
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        if(resizing!=ResizeEdge.None) { TrackResize(PointToScreen(e.Location)); return; }
        if(drawerOpen) { UpdateDrawerHover(Logical(e.Location)); return; }
        if(held!=null) {
            if(!shelfDragging && Math.Abs(e.X-down.X)+Math.Abs(e.Y-down.Y)<SystemInformation.DragSize.Width) return;
            if(ClientRectangle.Contains(e.Location)) {
                bool lift=!shelfDragging;
                shelfDragging=true;
                dragPointer=new PointF(e.X/scale,e.Y/scale);
                if(lift) {
                    motion.Stop(); fading=hover=null;
                    ResetBrandInteraction();
                    menuAlpha=0; menuHover=organizeHover=satelliteHover=false;
                    ShowRecycler();
                }
                TrackRecyclerTarget(e.Location);
                if(lift) Invalidate();
                else QueueMovingItem();
                return;
            }

            // Keep capture inside the shelf, including the toolbar. Hand off to Windows at its boundary.
            StopRecycleHold();
            shelfDragging=recycleHot=false;
            var item=held;
            held=null; exporting=item; returned=false; Capture=false;
            try {
                DragDropEffects effect;
                int result=DragEntry(Handle,item.Path,out effect);

                // A cancelled drag may still carry the last negotiated effect.
                const int DragDropCompleted=0x40100;
                if(!returned) {
                    item.Position=original;
                    if(result<0) Notify("无法拖出，请检查原文件是否仍在原位置。");
                    else if((result==0 || result==DragDropCompleted) && effect!=DragDropEffects.None) RemoveEntry(item);
                }
            } finally { exporting=null; dragging=false; EndRecycleGesture(); Invalidate(); }
            return;
        }
        var resize=ResizeHit(e.Location);
        SetResizeHover(resize);
        var point=Logical(e.Location);
        RefreshNotebookHover();
        bool overMenu=point.Y<Header && point.X>PanelWidth-45;
        bool overSatellite=SatelliteHit(point),overOrganize=OrganizeHit(point);
        bool overBrand=resize==ResizeEdge.None && BrandHit(point);
        var hit=NotebookActive?null:Hit(e.Location);
        bool transition=hover!=hit || overMenu!=menuHover || overBrand!=brandHover;
        if(overBrand!=brandHover) {
            brandHover=overBrand;
            if(!overBrand) brandTaps.Clear();
            if(resize==ResizeEdge.None) Cursor=overBrand?Cursors.Hand:Cursors.Default;
        }
        if(!transition && overSatellite==satelliteHover && overOrganize==organizeHover) return;
        satelliteHover=overSatellite; organizeHover=overOrganize;
        if(transition) {
            menuHover=overMenu; StartTransition(); hover=hit;
        }
        if(hit==null || RecyclerVisible) {
            tip.Hide(this);
            tip.SetToolTip(this,null);
        } else tip.SetToolTip(this,hit.Path);
        Invalidate();
    }
    protected override void OnMouseCaptureChanged(EventArgs e) {
        base.OnMouseCaptureChanged(e);
        if(!Capture && resizing!=ResizeEdge.None) FinishResize(false);
        if(!Capture && held!=null) { held=null; EndRecycleGesture(); Invalidate(); }
    }
    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        if(e.Button==MouseButtons.Left && resizing!=ResizeEdge.None) {
            TrackResize(System.Windows.Forms.Cursor.Position);
            FinishResize(!RecycleEscapeDown());
            return;
        }
        if(e.Button==MouseButtons.Right) {
            if(Logical(e.Location).Y>=Header) FlipNotebook();
            return;
        }
        if(e.Button==MouseButtons.Left && ClickMovingNote(e.Location)) return;
        if(e.Button==MouseButtons.Left && RegisterNoteTap(e.Location)) return;
        bool logoClick=e.Button==MouseButtons.Left && brandPressed;
        bool toolbarClick=e.Button==MouseButtons.Left && toolbarPressed;
        if(e.Button==MouseButtons.Left) brandPressed=toolbarPressed=false;
        if(logoClick) {
            if(!drawerOpen && BrandHit(Logical(e.Location))) {
                if(brandTaps.Register()) RecallAllSatellites();
            } else brandTaps.Clear();
            Invalidate();
            return;
        }
        if(e.Button==MouseButtons.Left && held!=null) {
            var item=held;
            if(shelfDragging && !RecycleEscapeDown() && ClientRectangle.Contains(e.Location)) {
                if(TrackRecyclerTarget(e.Location)) RecycleEntry(item,e.Location);
                else {
                    item.Position=DragPosition(e.Location);
                    if(!Save()) item.Position=original;
                }
            }
            held=null; Capture=false; EndRecycleGesture(); Invalidate();
            return;
        }
        held=null; Capture=false;
        var p=Logical(e.Location);
        if(drawerOpen) { if(e.Button==MouseButtons.Left) DrawerClick(p); else SetDrawer(false); return; }
        if(toolbarClick && OrganizeHit(p)) { tip.Hide(this); OrganizeIcons(); }
        else if(toolbarClick && SatelliteHit(p)) CreateSatellite();
        else if(toolbarClick && p.Y<Header && p.X>PanelWidth-45) SetDrawer(true);
    }
    protected override void OnMouseWheel(MouseEventArgs e) {
        base.OnMouseWheel(e);
        if(NotebookActive) { ScrollNotes(e.Delta); return; }
        if(drawerOpen || resizing!=ResizeEdge.None) return;
        int next=ClampScroll(scroll-e.Delta/3);
        if(next==scroll) return;
        scroll=next;
        Invalidate();
    }
    protected override void OnMouseLeave(EventArgs e) {
        base.OnMouseLeave(e);
        if(resizing==ResizeEdge.None) SetResizeHover(ResizeEdge.None);
        if(brandHover && resizeHover==ResizeEdge.None) Cursor=Cursors.Default;
        brandHover=brandPressed=false;
        brandTaps.Clear();
        satelliteHover=menuHover=organizeHover=false;
        StartTransition(); hover=null; tip.SetToolTip(this,null); Invalidate();
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e) {
        base.OnMouseDoubleClick(e); if(NotebookActive || drawerOpen || resizing!=ResizeEdge.None) return; var i=Hit(e.Location); if(e.Button!=MouseButtons.Left || i==null) return;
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
}
