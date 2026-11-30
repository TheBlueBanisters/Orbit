using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;


sealed partial class Shelf
{
    GraphicsPath wordmark;
    float wordmarkWidth;
    readonly ImageAttributes brandTint=new ImageAttributes();
    float brandTintDaylight=-1;
    bool IsDay { get { return theme=="day"; } }
    Color PanelColor { get { return ThemeColor(0x22252a,0xf5f8fa); } }
    Color Ink { get { return ThemeColor(0xeff1f5,0x1e2831); } }
    Color Muted { get { return ThemeColor(0xa6acb7,0x43515d); } }
    Color Ice { get { return ThemeColor(0x9eccef,0x21677e); } }
    Color LineColor { get { return ThemeColor(0xffffff,0x000000); } }
    Color WordmarkInk { get { return ThemeColor(0xe1ebf0,0x916d25); } }
    Color HeaderAccent { get { return ThemeColor(0x70dbe9,0xb68a27); } }
    Color HeaderGlow { get { return ThemeColor(0x49d7e6,0xedbd50); } }

    const int Layered=0x80000;
    readonly ToolStripMenuItem themeMenu=new ToolStripMenuItem("颜色模式");
    readonly System.Windows.Forms.Timer motion=new System.Windows.Forms.Timer { Interval=16 };
    readonly Stopwatch elapsed=new Stopwatch();
    readonly System.Windows.Forms.Timer themeMotion=new System.Windows.Forms.Timer { Interval=16 };
    readonly Stopwatch themeElapsed=new Stopwatch();
    float daylight,themeStart;
    string theme="night";
    bool composition,queued,panelDirty,menuHover,ready;
    bool? maskVisible;
    Size maskSize;
    Entry fading;
    float itemAlpha,menuAlpha,oldMenuAlpha,brandLift,oldBrandLift;
    bool brandHover,brandPressed;
    readonly RecallTaps brandTaps=new RecallTaps();
    CapsuleLayer panelLayer;
    Bitmap panelBackdrop;
    Rectangle paintedGlyph,paintedDrag;
    Bitmap panelShadow,drawerShadow;
    Action paintLayeredPanel;
    static int[] textMaskScratch;
    static readonly float[] HeaderStrokeWidths={3.8f,1.35f};
    const int ShadowInset=6;
    const float HeaderMarkX=19, HeaderMarkSize=24, HeaderWordX=47, HeaderWordSize=18, HeaderWordTracking=-.3f;
    float brandCenter;
    float WordmarkWidth { get { return wordmarkWidth; } }

    void InitializeAppearance() {
        paintLayeredPanel=PaintLayeredPanel;
        brandCenter=VisibleVerticalCenter((Bitmap)brandMark);
        wordmark=CreateHeaderWordmark();
        wordmarkWidth=wordmark.GetBounds().Width;
        daylight=IsDay?1:0;
        themeMotion.Tick+=delegate {
            float progress=Math.Min(1,themeElapsed.ElapsedMilliseconds/220f);
            daylight=themeStart+((IsDay?1:0)-themeStart)*progress*progress*(3-2*progress);
            if(progress>=1) { themeMotion.Stop(); RefreshSatellites(); }
            if(notebookOpen) SyncNotebookEditor();
            Invalidate();
        };
        menu.ShowImageMargin=true;
        menu.Renderer=new ToolStripProfessionalRenderer(new MenuColors(this));
        ApplyMenuColors(menu.Items);
        menu.Font=new Font("Microsoft YaHei UI",9);
        menu.Padding=new Padding(4);
        AddTheme("日间","day");
        AddTheme("夜间","night");
        menu.Opening+=delegate { ApplyMenuColors(menu.Items); };

        SetWindowLong(Handle,-20,GetWindowLong(Handle,-20)|Layered);
        composition=(GetWindowLong(Handle,-20)&Layered)!=0;
        motion.Tick+=delegate {
            float t=Math.Min(1,elapsed.ElapsedMilliseconds/140f);
            float eased=1-(1-t)*(1-t);
            itemAlpha=hover!=null?eased:1-eased;
            menuAlpha=oldMenuAlpha+((menuHover?1:0)-oldMenuAlpha)*eased;
            brandLift=Mix(oldBrandLift,brandHover?1:0,eased);
            if(t>=1) { motion.Stop(); fading=null; }
            Invalidate();
        };
        InitializeRecycler();
        InitializeSatelliteButton();
        ready=true;
    }
    static float VisibleVerticalCenter(Bitmap image) {
        int top=image.Height,bottom=-1;
        for(int y=0;y<image.Height;y++) {
            for(int x=0;x<image.Width;x++) {
                if(image.GetPixel(x,y).A<64) continue;
                top=Math.Min(top,y); bottom=y; break;
            }
        }
        return bottom<0?.5f:(top+bottom+1)/(2f*image.Height);
    }
    Color ThemeColor(int night,int day) {
        return Color.FromArgb(Blend((night>>16)&255,(day>>16)&255),
            Blend((night>>8)&255,(day>>8)&255),Blend(night&255,day&255));
    }
    int Blend(int night,int day) { return (int)Math.Round(night+(day-night)*daylight); }
    void AnimateTheme() {
        if(!SystemInformation.IsMenuAnimationEnabled) {
            themeMotion.Stop(); daylight=IsDay?1:0; RefreshSatellites(); Invalidate(); return;
        }
        themeStart=daylight; themeElapsed.Restart(); themeMotion.Start();
    }
    void AddTheme(string label,string value) {
        var option=new ToolStripMenuItem(label);
        option.Click+=delegate { ChooseTheme(value); };
        themeMenu.DropDownOpening+=delegate { option.Checked=theme==value; };
        themeMenu.DropDownItems.Add(option);
    }
    void ApplyMenuColors(ToolStripItemCollection entries) {
        foreach(ToolStripItem entry in entries) {
            entry.BackColor=PanelColor; entry.ForeColor=Ink;
            var item=entry as ToolStripMenuItem;
            if(item!=null && item.HasDropDownItems) ApplyMenuColors(item.DropDownItems);
        }
    }
    sealed class MenuColors : ProfessionalColorTable {
        readonly Shelf shelf;
        public MenuColors(Shelf shelf) { this.shelf=shelf; }
        public override Color ToolStripDropDownBackground { get { return shelf.PanelColor; } }
        public override Color MenuBorder { get { return Color.FromArgb(96,shelf.Muted); } }
        public override Color MenuItemSelected { get { return shelf.IsDay?Color.FromArgb(222,232,237):Color.FromArgb(61,67,75); } }
        public override Color MenuItemBorder { get { return Color.Transparent; } }
        public override Color ImageMarginGradientBegin { get { return shelf.PanelColor; } }
        public override Color ImageMarginGradientMiddle { get { return shelf.PanelColor; } }
        public override Color ImageMarginGradientEnd { get { return shelf.PanelColor; } }
    }

    void StartTransition() {
        if(!ready) return;
        fading=hover; oldMenuAlpha=menuAlpha; oldBrandLift=brandLift;
        if(!SystemInformation.IsMenuAnimationEnabled) {
            motion.Stop(); itemAlpha=1; menuAlpha=menuHover?1:0; brandLift=brandHover?1:0;
            return;
        }
        elapsed.Restart(); motion.Start();
    }
    void ResetBrandInteraction() {
        brandTaps.Clear();
        brandHover=brandPressed=false;
        oldBrandLift=brandLift=0;
        if(Cursor==Cursors.Hand) Cursor=Cursors.Default;
    }
    void DisposeAppearance() {
        ready=false;
        StopRecycleHold();
        recycleHold.Dispose();
        if(recyclerFrames!=null) recyclerFrames.Dispose();
        ClearIntake();
        if(recyclerNebula!=null) recyclerNebula.Dispose();
        if(recyclerDepth!=null) recyclerDepth.Dispose();
        if(recyclerDayDepth!=null) recyclerDayDepth.Dispose();
        satelliteButtonFrames.Dispose();
        CloseSatellites();
        if(drawerOpen) WatchDrawer(IntPtr.Zero);
        drawerTimer.Dispose(); brandMark.Dispose(); wordmark.Dispose(); brandTint.Dispose(); motion.Dispose(); themeMotion.Dispose();
        ReleasePanelSurface();
        if(panelShadow!=null) panelShadow.Dispose();
        if(drawerShadow!=null) drawerShadow.Dispose();
    }
    // Cache a rounded-rectangle distance field, sampled at twice the logical size.
    static Bitmap SoftShadow(int width,int height,RectangleF face,float radius,float offset,float softness,int opacity) {
        var bitmap=new Bitmap(width*2,height*2,PixelFormat.Format32bppPArgb);
        var pixels=new int[bitmap.Width*bitmap.Height];
        float halfWidth=face.Width/2,halfHeight=face.Height/2;
        for(int y=0;y<bitmap.Height;y++) for(int x=0;x<bitmap.Width;x++) {
            float dx=Math.Abs((x+.5f)/2-face.Left-halfWidth)-halfWidth+radius;
            float dy=Math.Abs((y+.5f)/2-face.Top-halfHeight-offset)-halfHeight+radius;
            float a=Math.Max(dx,0),b=Math.Max(dy,0);
            double distance=Math.Sqrt(a*a+b*b)+Math.Min(Math.Max(dx,dy),0)-radius;
            double t=Math.Max(0,Math.Min(1,distance/softness));
            pixels[y*bitmap.Width+x]=(int)Math.Round(opacity*(1-t)*(1-t))<<24;
        }
        var data=bitmap.LockBits(new Rectangle(Point.Empty,bitmap.Size),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
        try { Marshal.Copy(pixels,0,data.Scan0,pixels.Length); }
        finally { bitmap.UnlockBits(data); }
        return bitmap;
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
    void UpdateMask(bool visible) {
        bool unchanged=maskVisible==visible && maskSize==ClientSize;
        maskVisible=visible; maskSize=ClientSize;
        UpdateSatelliteButtonTimer();
        SyncNotebookEditor();
        if(!visible) ReleaseIdleResources(true);
        if(unchanged) return;
        var previous=Region;
        if(!visible) {
            ResetBrandInteraction();
            Region=new Region(Rectangle.Empty);
        }
        else if(composition) Region=null;
        else using(var outline=Rounded(new RectangleF(0,0,Width,Height),8*scale)) Region=new Region(outline);
        if(previous!=null) previous.Dispose();
        Invalidate();
    }
    protected override void OnInvalidated(InvalidateEventArgs e) {
        base.OnInvalidated(e);
        QueueFrame();
    }
    protected override void OnVisibleChanged(EventArgs e) {
        base.OnVisibleChanged(e);
        if(!Visible) {
            ResetBrandInteraction();
            ReleaseIdleResources(true);
        }
        UpdateSatelliteButtonTimer();
        SyncNotebookEditor();
    }
    [DllImport("user32.dll")] static extern bool ValidateRect(IntPtr hwnd,IntPtr rect);
    protected override void WndProc(ref Message m) {
        if(m.Msg==0x0021 && ((m.LParam.ToInt64()>>16)&0xffff)==0x0201 && !drawerOpen) {
            var position=PointToClient(System.Windows.Forms.Cursor.Position);
            var point=Logical(position);
            if(ClientRectangle.Contains(position) && (SatelliteHit(point) || BrandHit(point))) {
                // Satellite controls on the inactive shelf receive the click without activating Explorer.
                m.Result=new IntPtr(3); // MA_NOACTIVATE
                return;
            }
        }
        if(m.Msg==0x020a && NotebookActive && !drawerOpen) {
            ScrollNotes((short)(m.WParam.ToInt64()>>16));
            m.Result=IntPtr.Zero;
            return;
        }
        if(m.Msg==0x8029) { SetDrawer(false); return; }
        if(m.Msg==HotKeyMessage && m.WParam.ToInt32()==ResizeEscapeId) {
            if(resizeEscapeRegistered) FinishResize(false);
            return;
        }
        if(m.Msg==HotKeyMessage && m.WParam.ToInt32()==RecyclerEscapeId) {
            if(recycleEscapeRegistered && held!=null) CancelRecyclePress();
            return;
        }
        // Handle right clicks on mouse-up and keep the Explorer context menu out of the shelf.
        if(m.Msg==0x007b) { m.Result=IntPtr.Zero; return; }
        if(ready && composition && m.Msg==0x000f) {
            ValidateRect(Handle,IntPtr.Zero); QueueFrame(true); return;
        }
        base.WndProc(ref m);
    }
    void QueueFrame(bool effectsOnly=false) {
        if(!ready || !composition || !Visible || !IsHandleCreated) return;
        panelDirty|=!effectsOnly;
        if(queued || panelResizeCommit || resizing!=ResizeEdge.None || notebookMotion.Enabled || noteLayoutMotion.Enabled || panelResizeFrames.Enabled) return;
        queued=true;
        BeginInvoke(paintLayeredPanel);
    }
    void ReleasePanelSurface() {
        if(panelLayer!=null) { panelLayer.Dispose(); panelLayer=null; }
        if(panelBackdrop!=null) { panelBackdrop.Dispose(); panelBackdrop=null; }
        paintedGlyph=paintedDrag=Rectangle.Empty;
    }
    static void ReleaseTextMaskScratch() { textMaskScratch=null; }
    void ReleaseRecyclerTextures() {
        if(RecyclerVisible) return;
        if(recyclerNebula!=null) { recyclerNebula.Dispose(); recyclerNebula=null; }
        if(recyclerDepth!=null) { recyclerDepth.Dispose(); recyclerDepth=null; }
        if(recyclerDayDepth!=null) { recyclerDayDepth.Dispose(); recyclerDayDepth=null; }
    }
    void ReleaseIdleResources(bool includePanel) {
        ReleaseTextMaskScratch();
        if(!notebookOpen || includePanel) {
            ReleaseNotebookFade();
            foreach(var note in notes) {
                note.TitleInput.ReleasePrintedText();
                note.Editor.ReleasePrintedText();
            }
        }
        if(includePanel) {
            ReleasePanelSurface();
            ReleaseRecyclerTextures();
        }
    }
    void UsePanelPaintFallback() {
        ReleasePanelSurface();
        composition=false;
        SetWindowLong(Handle,-20,GetWindowLong(Handle,-20)&~Layered);
        bool docked=DockCorner();
        maskVisible=null;
        UpdateMask(docked && !obstructed);
        if(notebookMotion.Enabled) FinishNotebookFlip();
    }
    Rectangle PanelPixels(RectangleF region) {
        return Rectangle.Intersect(PanelPaintRectangle,Rectangle.FromLTRB(
            (int)Math.Floor(region.Left*scale),(int)Math.Floor(region.Top*scale),
            (int)Math.Ceiling(region.Right*scale),(int)Math.Ceiling(region.Bottom*scale)));
    }
    static Rectangle JoinPaintAreas(Rectangle first,Rectangle second) {
        if(first.IsEmpty) return second;
        if(second.IsEmpty) return first;
        return Rectangle.Union(first,second);
    }
    void RestorePanelArea(Graphics g,Rectangle area) {
        if(!area.IsEmpty) g.DrawImage(panelBackdrop,area,area,GraphicsUnit.Pixel);
    }
    void PaintLayeredPanel() {
        queued=false;
        if(!ready || !composition || IsDisposed || !Visible || maskVisible!=true || Width<=0 || Height<=0 || resizing!=ResizeEdge.None) return;
        if(panelResizeFrames.Enabled && resizeMotionLayer!=null) {
            if(!PresentPanelResizeMotion()) FinishPanelResizeMotion();
            return;
        }
        if(noteLayoutMotion.Enabled && noteMotionLayer!=null) {
            queued=false;
            if(!PresentNoteLayout()) FinishNoteLayout();
            return;
        }
        var paintSize=PanelPaintSize;
        if(panelBackdrop==null || panelBackdrop.Size!=paintSize) {
            ReleasePanelSurface();
            panelLayer=new CapsuleLayer(paintSize);
            if(!panelLayer.Available) { UsePanelPaintFallback(); return; }
            panelBackdrop=new Bitmap(paintSize.Width,paintSize.Height,PixelFormat.Format32bppPArgb);
            panelDirty=true;
        }

        if(notebookMotion.Enabled) {
            panelDirty=true;
            if(notebookFront!=null && notebookFront.Size==ClientSize) {
                if(!PresentNotebookFlip()) UsePanelPaintFallback();
                return;
            }
            FinishNotebookFlip();
        }

        UpdateRecyclerFrame();
        AdvanceNotebookAmbient();
        var glyph=HeaderGlyphBounds();
        var drag=NotebookActive?Rectangle.Empty:MovingItemPixels();
        var g=panelLayer.Graphics;
        g.ResetTransform();
        g.ResetClip();
        g.CompositingMode=CompositingMode.SourceCopy;
        g.InterpolationMode=InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode=PixelOffsetMode.Half;
        Rectangle dirty;
        if(panelDirty) {
            panelDirty=false;
            using(var backdrop=Graphics.FromImage(panelBackdrop)) {
                backdrop.Clear(Color.Transparent);
                DrawPanel(backdrop,true,false,notebookOpen);
            }
            dirty=PanelPaintRectangle;
            g.DrawImageUnscaled(panelBackdrop,Point.Empty);
        } else {
            var glyphArea=JoinPaintAreas(paintedGlyph,glyph);
            var dragArea=JoinPaintAreas(paintedDrag,drag);
            RestorePanelArea(g,glyphArea);
            RestorePanelArea(g,dragArea);
            dirty=JoinPaintAreas(glyphArea,dragArea);
            CollectNotebookEffectAreas(notebookEffectAreas);
            for(int i=0;i<notebookEffectAreas.Count;i++) {
                var area=notebookEffectAreas[i];
                RestorePanelArea(g,area);
                dirty=JoinPaintAreas(dirty,area);
            }
        }
        paintedGlyph=glyph;
        paintedDrag=drag;
        g.CompositingMode=CompositingMode.SourceOver;
        SatelliteLook.Setup(g,scale);
        if(!drag.IsEmpty) {
            var clip=g.Save();
            using(var outline=Rounded(PanelFace(true),8)) g.SetClip(outline);
            DrawMovingItem(g);
            g.Restore(clip);
        }
        if(!glyph.IsEmpty) DrawAnimatedHeaderGlyphs(g,HeaderCenter(ShadowInset));
        if(notebookOpen) {
            if(!drawerOpen) {
                DrawNotebookAmbient(g);
                DrawNotebookFooter(g,1,true,false);
            } else {
                var saved=g.Save();
                var menu=drawerBounds; menu.Offset(DrawerOffset,0); menu.Inflate(10,10);
                g.SetClip(menu,CombineMode.Exclude);
                DrawNotebookFooter(g,.62f,true,false);
                g.Restore(saved);
            }
        }
        if(!PresentPanelFrame(panelLayer,dirty)) UsePanelPaintFallback();
    }
    protected override void OnPaint(PaintEventArgs e) { DrawPanel(e.Graphics,false,true,notebookOpen); }
    static void TextLine(Graphics g,string text,string face,float size,Color color,RectangleF bounds,StringAlignment align) {
        using(var font=new Font(face,size,FontStyle.Regular,GraphicsUnit.Pixel))
        using(var brush=new SolidBrush(color))
        using(var format=new StringFormat(StringFormatFlags.NoWrap) {
            Alignment=align, LineAlignment=StringAlignment.Center, Trimming=StringTrimming.EllipsisCharacter })
            g.DrawString(text,font,brush,bounds,format);
    }
    RectangleF PanelFace(bool composed) {
        var size=PanelPaintSize;
        var face=new RectangleF(0,0,size.Width/scale,size.Height/scale);
        if(composed) face.Inflate(-ShadowInset,-ShadowInset);
        return face;
    }
    void DrawPanelShadow(Graphics g) {
        // The corner falloff is invariant with window size; stretch only its flat spans.
        if(panelShadow==null) panelShadow=SoftShadow(48,48,new RectangleF(6,6,36,36),8,1,5,42);
        var pixels=g.Save();
        g.ResetTransform();
        g.InterpolationMode=InterpolationMode.HighQualityBilinear;
        int edge=(int)Math.Round(20*scale);
        var extent=PanelPaintSize;
        int[] source={0,40,56,96},x={0,edge,extent.Width-edge,extent.Width},y={0,edge,extent.Height-edge,extent.Height};
        using(var sample=new ImageAttributes()) {
            sample.SetWrapMode(WrapMode.TileFlipXY);
            using(var center=new SolidBrush(Color.FromArgb(42,Color.Black))) g.FillRectangle(center,edge,edge,extent.Width-2*edge,extent.Height-2*edge);
            for(int row=0;row<3;row++) for(int column=0;column<3;column++) {
                if(row==1 && column==1) continue;
                g.DrawImage(panelShadow,new Rectangle(x[column],y[row],x[column+1]-x[column],y[row+1]-y[row]),
                    source[column],source[row],source[column+1]-source[column],source[row+1]-source[row],GraphicsUnit.Pixel,sample);
            }
        }
        g.Restore(pixels);
    }
    void DrawPanel(Graphics g,bool composed,bool drawEffects,bool showNotebook,bool headerOnly=false,bool drawDetails=true) {
        g.ScaleTransform(scale,scale); g.SmoothingMode=SmoothingMode.AntiAlias;
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        var face=PanelFace(composed);
        if(composed) DrawPanelShadow(g);
        using(var outline=Rounded(face,8))
        using(var fill=new LinearGradientBrush(face,
            Color.FromArgb(composed?Blend(224,230):255,showNotebook && !composed?PanelColor:ThemeColor(0x282c32,0xf9fbfc)),
            Color.FromArgb(composed?Blend(224,230):255,PanelColor),LinearGradientMode.Vertical))
        using(var border=new Pen(Color.FromArgb(dragging?170:26,dragging?Ice:LineColor),1/scale)) {
            g.FillPath(fill,outline);
            var clipping=g.Save(); g.SetClip(outline);
            PaintNotebookBackdrop(g,face,composed,notebookFace);
            if(drawDetails) DrawHeader(g,HeaderCenter(face.Top),drawEffects);
            if(!headerOnly) {
                if(showNotebook) DrawNotebook(g,face,composed,drawEffects);
                else DrawContents(g,drawEffects);
            }
            if(drawDetails) DrawResizeGrips(g,face);
            if(drawerOpen) DrawDrawer(g);
            g.Restore(clipping);
            g.DrawPath(border,outline);
        }
    }
    static void TintNativeTextMask(Bitmap bitmap,Color ink) {
        var bits=bitmap.LockBits(new Rectangle(Point.Empty,bitmap.Size),ImageLockMode.ReadWrite,PixelFormat.Format32bppPArgb);
        try {
            int count=(bits.Stride/4)*bitmap.Height;
            if(textMaskScratch==null || textMaskScratch.Length<count) textMaskScratch=new int[count];
            var pixels=textMaskScratch;
            Marshal.Copy(bits.Scan0,pixels,0,count);
            for(int i=0;i<count;i++) {
                int pixel=pixels[i];
                if((pixel&0x00ff00)!=0) {
                    // Preserve the native selection palette outside the magenta text mask.
                    pixels[i]=pixel|unchecked((int)0xff000000);
                    continue;
                }
                int red=(pixel>>16)&255,blue=pixel&255;
                int alpha=255-(red+blue+1)/2;
                pixels[i]=(alpha<<24)|((ink.R*alpha/255)<<16)|((ink.G*alpha/255)<<8)|(ink.B*alpha/255);
            }
            Marshal.Copy(pixels,0,bits.Scan0,count);
        } finally { bitmap.UnlockBits(bits); }
    }
    static float HeaderCenter(float top) { return (top+Header)/2f+2; }
    static void HeaderLabel(Graphics g,string text,string family,float size,Color color,float x,float centerY) {
        using(var font=new FontFamily(family))
        using(var path=new GraphicsPath())
        using(var transform=new Matrix())
        using(var brush=new SolidBrush(color)) {
            path.AddString(text,font,(int)FontStyle.Regular,size,PointF.Empty,StringFormat.GenericTypographic);
            var ink=path.GetBounds();
            transform.Translate(x-ink.Left,centerY-ink.Top-ink.Height/2);
            path.Transform(transform); g.FillPath(brush,path);
        }
    }
    void DrawHeaderActionPlate(Graphics g,RectangleF bounds,bool hover,bool pressed=false) {
        if(!hover && !pressed) return;
        using(var shape=Rounded(bounds,9))
        using(var fill=new SolidBrush(Alpha(HeaderAccent,pressed?.16f:.10f))) g.FillPath(fill,shape);
    }
    void DrawOrganizeButton(Graphics g,float mid) {
        float x=PanelWidth-136;
        DrawHeaderActionPlate(g,new RectangleF(x-15.5f,mid-15,31,30),organizeHover);
        foreach(float width in HeaderStrokeWidths)
        using(var mark=new Pen(width>2?Alpha(HeaderGlow,Mix(.17f,.13f,daylight)):HeaderAccent,width) { StartCap=LineCap.Round,EndCap=LineCap.Round }) {
            g.DrawLine(mark,x-7,mid-5,x+7,mid-5);
            g.DrawLine(mark,x-7,mid,x+3,mid);
            g.DrawLine(mark,x-7,mid+5,x-1,mid+5);
        }
    }
    void DrawHeaderDivider(Graphics g) {
        using(var separator=new Pen(Color.FromArgb(23,LineColor),1/scale))
            g.DrawLine(separator,21,Header,PanelWidth-19,Header);
    }
    RectangleF BrandBounds(float mid) {
        return RectangleF.FromLTRB(HeaderMarkX-7,mid-16,HeaderWordX+WordmarkWidth+7,mid+16);
    }
    bool BrandHit(Point p) {
        return BrandBounds(HeaderCenter(composition?ShadowInset:0)).Contains(p);
    }
    static GraphicsPath CreateHeaderWordmark() {
        var outline=new GraphicsPath(FillMode.Winding);
        try {
            using(var font=new Font("Comic Sans MS",HeaderWordSize,FontStyle.Regular,GraphicsUnit.Pixel))
            using(var family=font.FontFamily)
            using(var format=(StringFormat)StringFormat.GenericTypographic.Clone())
            using(var sample=new Bitmap(1,1))
            using(var measure=Graphics.FromImage(sample)) {
                float x=0;
                foreach(char letter in "Orbit") {
                    string glyph=letter.ToString();
                    outline.AddString(glyph,family,(int)FontStyle.Regular,HeaderWordSize,new PointF(x,0),format);
                    x+=measure.MeasureString(glyph,font,PointF.Empty,format).Width+HeaderWordTracking;
                }
            }
            var bounds=outline.GetBounds();
            using(var align=new Matrix()) {
                align.Translate(-bounds.Left,-bounds.Top-bounds.Height*.5f); outline.Transform(align);
            }
            return outline;
        } catch { outline.Dispose(); throw; }
    }
    void DrawBrand(Graphics g,float mid) {
        if(brandLift>0 || brandPressed) {
            var bounds=BrandBounds(mid);
            var plate=new RectangleF(bounds.Left,mid-15,bounds.Width,30);
            float alpha=(brandPressed?.16f:.10f)*(brandPressed?1:brandLift);
            using(var shape=Rounded(plate,9))
            using(var fill=new SolidBrush(Alpha(HeaderAccent,alpha))) g.FillPath(fill,shape);
        }
        if(brandTintDaylight!=daylight) {
            float d=daylight;
            // Retain the original relief and white highlights while shifting blue into amber.
            brandTint.SetColorMatrix(new ColorMatrix(new[] {
                new[]{1-d,.15f*d,.85f*d,0f,0f},
                new[]{.2f*d,1-.15f*d,.15f*d,0f,0f},
                new[]{.8f*d,0f,1-d,0f,0f},
                new[]{0f,0f,0f,1f,0f},new[]{0f,0f,0f,0f,1f}
            }));
            brandTintDaylight=daylight;
        }
        var mark=new RectangleF(HeaderMarkX,mid-HeaderMarkSize*brandCenter,HeaderMarkSize,HeaderMarkSize);
        g.DrawImage(brandMark,new[]{mark.Location,new PointF(mark.Right,mark.Top),new PointF(mark.Left,mark.Bottom)},
            new RectangleF(0,0,brandMark.Width,brandMark.Height),GraphicsUnit.Pixel,brandTint);
        var placement=g.Save(); g.TranslateTransform(HeaderWordX,mid);
        using(var ink=new SolidBrush(WordmarkInk)) g.FillPath(ink,wordmark);
        g.Restore(placement);
    }
    void DrawHeader(Graphics g,float mid,bool drawEffects) {
        DrawBrand(g,mid);
        DrawFlipButton(g,mid,drawEffects);
        DrawOrganizeButton(g,mid);
        DrawSatelliteButton(g,mid,drawEffects);
        if(menuAlpha>0 || drawerOpen) using(var p=Rounded(new RectangleF(PanelWidth-46,mid-15,31,30),9))
        using(var fill=new SolidBrush(Alpha(HeaderAccent,.10f*(drawerOpen?1:menuAlpha)))) g.FillPath(fill,p);
        using(var glow=new SolidBrush(Alpha(HeaderGlow,Mix(.17f,.13f,daylight))))
        using(var brush=new SolidBrush(HeaderAccent)) for(int i=0;i<3;i++) {
            float x=PanelWidth-36+i*5;
            g.FillEllipse(glow,x-2.4f,mid-2.4f,4.8f,4.8f);
            g.FillEllipse(brush,x-1.1f,mid-1.1f,2.2f,2.2f);
        }
        DrawHeaderDivider(g);
    }
    void DrawContents(Graphics g,bool drawEffects) {
        if(items.Count==0 && !drawerOpen) {
            var placeholder=g.Save();
            g.TranslateTransform((PanelWidth-DefaultPanelWidth)*.5f,(PanelHeight-DefaultPanelHeight)*.5f);
            using(var pen=new Pen(dragging?Ice:Muted,1.4f)) {
                pen.LineJoin=LineJoin.Round; pen.StartCap=pen.EndCap=LineCap.Round;
                g.DrawLines(pen,new[]{new PointF(198,111),new PointF(201,104),new PointF(219,104),new PointF(222,111),new PointF(222,119),new PointF(198,119),new PointF(198,111),new PointF(205,111),new PointF(207,114),new PointF(213,114),new PointF(215,111),new PointF(222,111)});
            }
            TextLine(g,dragging?"松开以添加":"拖入文件或文件夹","Microsoft YaHei UI",13,Muted,
                new RectangleF(20,126,DefaultPanelWidth-40,25),StringAlignment.Center);
            g.Restore(placeholder);
        }
        var canvas=g.Save(); g.SetClip(new Rectangle(0,Header+1,PanelWidth,PanelHeight-Header-2),CombineMode.Intersect);
        g.TranslateTransform(0,Header-scroll);
        foreach(var item in items) {
            if((shelfDragging && item==held) || (dragging && item==exporting)) continue;
            var r=Box(item); if(r.Bottom<scroll || r.Top>scroll+PanelHeight-Header) continue;
            DrawItem(g,item,r);
        }
        g.Restore(canvas);
        if(drawEffects) DrawMovingItem(g);
        int overflow=MaxScroll();
        if(overflow>0) {
            float view=PanelHeight-Header-13,extent=view+overflow;
            using(var pen=new Pen(Color.FromArgb(92,Muted),2)) {
                pen.StartCap=pen.EndCap=LineCap.Round;
                g.DrawLine(pen,PanelWidth-10,Header+3+view*scroll/extent,
                    PanelWidth-10,Header+3+view*(scroll+view)/extent);
            }
        }
    }
    void DrawItem(Graphics g,Entry item,Rectangle r) {
        if(item==held || item==hover || item==fading) {
            float alpha=item==held?1:itemAlpha;
            using(var p=Rounded(r,9))
            using(var fill=new SolidBrush(Color.FromArgb((int)(26*alpha),Ice))) g.FillPath(fill,p);
        }
        g.DrawImage(ItemIcon(item.Path),new Rectangle(r.X+20,r.Y+2,32,32));
        TextLine(g,item.Label,"Microsoft YaHei UI",11.5f,Ink,
            new RectangleF(r.X,r.Y+34,TileW,22),StringAlignment.Center);
    }
    Rectangle MovingItemPixels() {
        RectangleF bounds;
        if(shelfDragging && held!=null) bounds=DragIconBounds(dragPointer);
        else if(dragging && exporting!=null && !recycleHot) {
            bounds=Box(exporting);
            bounds.Offset(0,Header-scroll);
        } else return Rectangle.Empty;
        bounds.Inflate(2,2);
        return PanelPixels(bounds);
    }
    void DrawMovingItem(Graphics g) {
        if(shelfDragging && held!=null) { DrawDraggedIcon(g); return; }
        if(!dragging || exporting==null || recycleHot) return;
        var canvas=g.Save();
        g.SetClip(new Rectangle(0,Header+1,PanelWidth,PanelHeight-Header-2),CombineMode.Intersect);
        g.TranslateTransform(0,Header-scroll);
        DrawItem(g,exporting,Box(exporting));
        g.Restore(canvas);
    }
}
