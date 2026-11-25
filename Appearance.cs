using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

sealed partial class Shelf
{
    static readonly Color Graphite=Color.FromArgb(34,37,42);
    static readonly Color Ink=Color.FromArgb(239,241,245);
    static readonly Color Muted=Color.FromArgb(166,172,183);
    static readonly Color Ice=Color.FromArgb(158,204,239);
    const int Layered=0x80000;
    readonly ToolStripMenuItem materialMenu=new ToolStripMenuItem("窗口材质");
    readonly System.Windows.Forms.Timer motion=new System.Windows.Forms.Timer { Interval=16 };
    readonly Stopwatch elapsed=new Stopwatch();
    string material="system";
    bool systemGlass,composition,queued,menuHover,ready;
    bool? maskVisible;
    Size maskSize;
    Entry fading;
    float itemAlpha,menuAlpha,oldMenuAlpha;
    Bitmap surface;
    [DllImport("OrbitLayout.dll")] static extern bool PresentSurface(IntPtr hwnd,int w,int h,IntPtr pixels,int stride);

    void InitializeAppearance() {
        menu.ShowImageMargin=true;
        menu.Renderer=new ToolStripProfessionalRenderer(new MenuColors());
        menu.BackColor=Graphite; menu.ForeColor=Ink;
        menu.Font=new Font("Microsoft YaHei UI",9);
        menu.Padding=new Padding(4);
        AddMaterial("跟随系统","system");
        AddMaterial("半透明","glass");
        AddMaterial("纯色","solid");
        ReadPreferences();
        SystemEvents.UserPreferenceChanged+=PreferenceChanged;
        SetWindowLong(Handle,-20,GetWindowLong(Handle,-20)|Layered);
        composition=(GetWindowLong(Handle,-20)&Layered)!=0;
        motion.Tick+=delegate {
            float t=Math.Min(1,elapsed.ElapsedMilliseconds/140f);
            float eased=1-(1-t)*(1-t);
            itemAlpha=hover!=null?eased:1-eased;
            menuAlpha=oldMenuAlpha+((menuHover?1:0)-oldMenuAlpha)*eased;
            if(t>=1) { motion.Stop(); fading=null; }
            Invalidate();
        };
        ready=true;
    }
    void AddMaterial(string label,string value) {
        var option=new ToolStripMenuItem(label) { ForeColor=Ink,BackColor=Graphite };
        option.Click+=delegate {
            var previous=material; material=value;
            if(!Save()) material=previous;
            Invalidate();
        };
        materialMenu.DropDownOpening+=delegate { option.Checked=material==value; };
        materialMenu.DropDownItems.Add(option);
    }
    sealed class MenuColors : ProfessionalColorTable {
        public override Color ToolStripDropDownBackground { get { return Graphite; } }
        public override Color MenuBorder { get { return Color.FromArgb(77,80,88); } }
        public override Color MenuItemSelected { get { return Color.FromArgb(61,67,75); } }
        public override Color MenuItemBorder { get { return Color.Transparent; } }
        public override Color ImageMarginGradientBegin { get { return Graphite; } }
        public override Color ImageMarginGradientMiddle { get { return Graphite; } }
        public override Color ImageMarginGradientEnd { get { return Graphite; } }
    }
    void ReadPreferences() {
        systemGlass=!SystemInformation.HighContrast && Convert.ToInt32(Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","EnableTransparency",1))!=0;
    }
    void PreferenceChanged(object sender,UserPreferenceChangedEventArgs args) {
        if(IsHandleCreated && !IsDisposed) BeginInvoke(new Action(delegate { ReadPreferences(); Invalidate(); }));
    }
    void StartTransition() {
        if(!ready) return;
        fading=hover; oldMenuAlpha=menuAlpha;
        if(!SystemInformation.IsMenuAnimationEnabled) { motion.Stop(); itemAlpha=1; menuAlpha=menuHover?1:0; return; }
        elapsed.Restart(); motion.Start();
    }
    void DisposeAppearance() {
        ready=false; SystemEvents.UserPreferenceChanged-=PreferenceChanged;
        motion.Dispose(); if(surface!=null) surface.Dispose();
    }
    static GraphicsPath Rounded(RectangleF rect,float radius) {
        var path=new GraphicsPath();
        float d=radius*2;
        path.AddArc(rect.Left,rect.Top,d,d,180,90);
        path.AddArc(rect.Right-d,rect.Top,d,d,270,90);
        path.AddArc(rect.Right-d,rect.Bottom-d,d,d,0,90);
        path.AddArc(rect.Left,rect.Bottom-d,d,d,90,90);
        path.CloseFigure(); return path;
    }
    // Only the corner facing the open desktop needs a radius.
    static GraphicsPath DockedOutline(RectangleF r,float radius) {
        var path=new GraphicsPath();
        path.AddLines(new[]{new PointF(r.Left,r.Top),new PointF(r.Right,r.Top),
            new PointF(r.Right,r.Bottom),new PointF(r.Left+radius,r.Bottom)});
        path.AddArc(r.Left,r.Bottom-2*radius,2*radius,2*radius,90,90);
        path.CloseFigure(); return path;
    }
    void UpdateMask(bool visible) {
        if(maskVisible==visible && maskSize==ClientSize) return;
        maskVisible=visible; maskSize=ClientSize;
        if(!visible) Region=new Region(Rectangle.Empty);
        else if(composition) Region=null;
        else using(var outline=DockedOutline(new RectangleF(0,0,Width,Height),8*scale)) Region=new Region(outline);
        Invalidate();
    }
    protected override void OnInvalidated(InvalidateEventArgs e) {
        base.OnInvalidated(e);
        QueueFrame();
    }
    [DllImport("user32.dll")] static extern bool ValidateRect(IntPtr hwnd,IntPtr rect);
    protected override void WndProc(ref Message m) {
        if(ready && composition && m.Msg==0x000f) {
            ValidateRect(Handle,IntPtr.Zero); QueueFrame(); return;
        }
        base.WndProc(ref m);
    }
    void QueueFrame() {
        if(!ready || !composition || queued || !Visible || !IsHandleCreated) return;
        queued=true; BeginInvoke(new Action(delegate {
            queued=false;
            if(!ready || IsDisposed || !Visible || maskVisible!=true || Width<=0 || Height<=0) return;
            if(surface==null || surface.Size!=ClientSize) {
                if(surface!=null) surface.Dispose();
                surface=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb);
            }
            using(var g=Graphics.FromImage(surface)) { g.Clear(Color.Transparent); DrawPanel(g,true); }
            var data=surface.LockBits(ClientRectangle,ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
            bool ok;
            try { ok=PresentSurface(Handle,Width,Height,data.Scan0,data.Stride); }
            finally { surface.UnlockBits(data); }
            if(!ok) {
                composition=false; SetWindowLong(Handle,-20,GetWindowLong(Handle,-20)&~Layered);
                maskVisible=null; UpdateMask(!obstructed);
            }
        }));
    }
    protected override void OnPaint(PaintEventArgs e) { DrawPanel(e.Graphics,false); }
    static void TextLine(Graphics g,string text,string face,float size,Color color,RectangleF bounds,StringAlignment align) {
        using(var font=new Font(face,size,FontStyle.Regular,GraphicsUnit.Pixel))
        using(var brush=new SolidBrush(color))
        using(var format=new StringFormat(StringFormatFlags.NoWrap) {
            Alignment=align, LineAlignment=StringAlignment.Center, Trimming=StringTrimming.EllipsisCharacter })
            g.DrawString(text,font,brush,bounds,format);
    }
    void DrawPanel(Graphics g,bool composed) {
        g.ScaleTransform(scale,scale); g.SmoothingMode=SmoothingMode.AntiAlias;
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        // The shadow falls onto the desktop at the two exposed edges. The surface
        // itself meets the work area's top and right edges.
        float left=composed?4:0;
        var face=RectangleF.FromLTRB(left,-1,ClientSize.Width/scale+1,ClientSize.Height/scale-(composed?5:0));
        if(composed) for(int i=4;i>=1;i--) {
            var shadow=face; shadow.Offset(-i*.45f,i*.75f); shadow.Inflate(i*.6f,i*.6f);
            using(var outline=DockedOutline(shadow,8+i*.5f))
            using(var brush=new SolidBrush(Color.FromArgb(9,0,0,0))) g.FillPath(brush,outline);
        }
        using(var outline=DockedOutline(face,8))
        using(var fill=new SolidBrush(Color.FromArgb(composed && !SystemInformation.HighContrast && (material=="glass" || material=="system" && systemGlass)?219:255,Graphite)))
        using(var border=new Pen(Color.FromArgb(dragging?170:42,dragging?Ice:Color.White),1/scale)) {
            g.FillPath(fill,outline); g.DrawPath(border,outline);
            var clipping=g.Save(); g.SetClip(outline);
            DrawContents(g);
            g.Restore(clipping);
        }
    }
    static void HeaderLabel(Graphics g,string text,string family,float size,Color color,float x,bool rightAlign) {
        using(var font=new FontFamily(family))
        using(var path=new GraphicsPath())
        using(var transform=new Matrix())
        using(var brush=new SolidBrush(color)) {
            path.AddString(text,font,(int)FontStyle.Regular,size,PointF.Empty,StringFormat.GenericTypographic);
            var ink=path.GetBounds();
            transform.Translate(x-(rightAlign?ink.Right:ink.Left),Header/2f-ink.Top-ink.Height/2);
            path.Transform(transform); g.FillPath(brush,path);
        }
    }
    void DrawContents(Graphics g) {
        const float mid=Header/2f;
        using(var line=new Pen(Ice,1.45f)) {
            line.StartCap=line.EndCap=LineCap.Round;
            var state=g.Save(); g.TranslateTransform(31,mid); g.RotateTransform(-35);
            g.DrawEllipse(line,-10,-5,20,10);
            g.Restore(state);
            using(var point=new SolidBrush(Ice)) g.FillEllipse(point,29.3f,mid-1.7f,3.4f,3.4f);
        }
        HeaderLabel(g,"Orbit","Segoe UI Semibold",18,Ink,48,false);
        HeaderLabel(g,items.Count+" 项","Microsoft YaHei UI",10.5f,Muted,W-57,true);
        if(menuAlpha>0) using(var p=Rounded(new RectangleF(W-46,mid-15,31,30),9))
        using(var fill=new SolidBrush(Color.FromArgb((int)(23*menuAlpha),Color.White))) g.FillPath(fill,p);
        using(var brush=new SolidBrush(Ink)) for(int i=0;i<3;i++) g.FillEllipse(brush,W-37+i*5,mid-1,2,2);
        using(var separator=new Pen(Color.FromArgb(23,Color.White),1/scale)) g.DrawLine(separator,21,Header,W-19,Header);
        if(items.Count==0) {
            using(var pen=new Pen(dragging?Ice:Muted,1.4f)) {
                pen.LineJoin=LineJoin.Round; pen.StartCap=pen.EndCap=LineCap.Round;
                g.DrawLines(pen,new[]{new PointF(198,111),new PointF(201,104),new PointF(219,104),new PointF(222,111),new PointF(222,119),new PointF(198,119),new PointF(198,111),new PointF(205,111),new PointF(207,114),new PointF(213,114),new PointF(215,111),new PointF(222,111)});
            }
            TextLine(g,dragging?"松开以添加":"拖入文件或文件夹","Microsoft YaHei UI",13,Muted,new RectangleF(20,126,W-40,25),StringAlignment.Center);
        }
        var canvas=g.Save(); g.SetClip(new Rectangle(0,Header+1,W,H-Header-2),CombineMode.Intersect);
        g.TranslateTransform(0,Header-scroll);
        foreach(var item in items) {
            var r=Box(item); if(r.Bottom<scroll || r.Top>scroll+H-Header) continue;
            if(item==held || item==hover || item==fading) {
                float alpha=item==held?1:itemAlpha;
                using(var p=Rounded(r,9))
                using(var fill=new SolidBrush(Color.FromArgb((int)(26*alpha),Ice))) g.FillPath(fill,p);
            }
            g.DrawImage(ItemIcon(item.Path),new Rectangle(r.X+20,r.Y+2,32,32));
            string name=System.IO.Path.GetFileName(item.Path);
            if(item.Path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)) name=System.IO.Path.GetFileNameWithoutExtension(item.Path);
            TextLine(g,string.IsNullOrEmpty(name)?item.Path:name,"Microsoft YaHei UI",11.5f,Ink,new RectangleF(r.X,r.Y+34,TileW,22),StringAlignment.Center);
        }
        g.Restore(canvas);
        if(MaxScroll()>0) {
            float view=H-Header-13,extent=view+MaxScroll();
            using(var pen=new Pen(Color.FromArgb(92,Muted),2)) {
                pen.StartCap=pen.EndCap=LineCap.Round;
                g.DrawLine(pen,W-6,Header+3+view*scroll/extent,W-6,Header+3+view*(scroll+view)/extent);
            }
        }
    }
}
