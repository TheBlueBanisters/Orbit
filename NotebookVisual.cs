using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class Shelf
{
    static readonly int[] NoteNightAccents={0x69caff,0x4bd7ec,0x38ddc7,0x82c7f3,0x5acfe0};
    static readonly int[] NoteDayAccents={0xd7a52b,0xeca044,0xef813b,0xddae45,0xe59a3c};
    static readonly float[] RailPasses={1f,0f};
    readonly List<Rectangle> notebookEffectAreas=new List<Rectangle>();
    NoteEntry hoveredNote;
    double notebookAmbientStamp;
    bool notebookHoverAnimating;

    Color NoteSurface { get { return ThemeColor(0x212a2f,0xfcfbf8); } }
    Color NoteBoard { get { return ThemeColor(0x151e23,0xf5f8fa); } }
    Color NoteFooterAccent { get { return ThemeColor(0x4ec9dc,0xd8a737); } }
    Color NoteAccent(NoteEntry note) { return ThemeColor(NoteNightAccents[note.ToneIndex],NoteDayAccents[note.ToneIndex]); }
    const float NoteEdgeFadeHeight=9;
    Bitmap notebookFadeStrip;
    int[] notebookFadePixels;

    float NotebookEdgeFadeStrength {
        get {
            float beyond=0;
            foreach(var note in notes) if(!note.Removing && !note.Restoring)
                beyond=Math.Max(beyond,NoteCardBounds(note).Bottom-NoteViewport.Bottom);
            return Smooth(Fraction(beyond/8));
        }
    }
    void ReleaseNotebookFade() {
        if(notebookFadeStrip!=null) { notebookFadeStrip.Dispose(); notebookFadeStrip=null; }
        notebookFadePixels=null;
    }
    void DrawNotebookClipped(Graphics g,Action<Graphics> paint) {
        float strength=NotebookEdgeFadeStrength;
        var band=RectangleF.FromLTRB(ShadowInset+1,NoteViewport.Bottom-NoteEdgeFadeHeight,
            PanelWidth-ShadowInset-1,NoteGlowViewport.Bottom);
        if(strength<=0 || !g.IsVisible(band)) { paint(g); return; }
        if(!composition) {
            paint(g);
            PaintNotebookOpaqueFade(g,band,NoteEdgeFadeHeight,strength);
            return;
        }
        var pixels=PanelPixels(band);
        if(pixels.Width<=0 || pixels.Height<=0) { paint(g); return; }
        var saved=g.Save();
        g.SetClip(band,CombineMode.Exclude);
        paint(g);
        g.Restore(saved);
        if(notebookFadeStrip==null || notebookFadeStrip.Width<pixels.Width || notebookFadeStrip.Height<pixels.Height) {
            ReleaseNotebookFade();
            int width=256,height=32;
            while(width<pixels.Width) width*=2;
            while(height<pixels.Height) height*=2;
            notebookFadeStrip=new Bitmap(width,height,PixelFormat.Format32bppPArgb);
            notebookFadePixels=new int[width*height];
        }
        using(var local=Graphics.FromImage(notebookFadeStrip)) {
            local.Clear(Color.Transparent);
            SatelliteLook.Setup(local,scale);
            local.TranslateTransform(-pixels.Left/scale,-pixels.Top/scale);
            local.SetClip(band,CombineMode.Intersect);
            paint(local);
        }
        var data=notebookFadeStrip.LockBits(new Rectangle(Point.Empty,pixels.Size),ImageLockMode.ReadWrite,PixelFormat.Format32bppPArgb);
        try {
            // Keep premultiplied color and alpha together so the desktop material stays translucent.
            int stride=data.Stride/4,count=stride*pixels.Height;
            Marshal.Copy(data.Scan0,notebookFadePixels,0,count);
            for(int y=0;y<pixels.Height;y++) {
                float progress=Fraction(((pixels.Top+y+.5f)/scale-band.Top)/NoteEdgeFadeHeight);
                int keep=255-(int)Math.Round(255*strength*Smooth(progress));
                for(int x=0;x<pixels.Width;x++) {
                    int i=y*stride+x,ink=notebookFadePixels[i];
                    int a=(int)((uint)ink>>24),r=(ink>>16)&255,b=ink&255,green=(ink>>8)&255;
                    notebookFadePixels[i]=((a*keep+127)/255<<24)|((r*keep+127)/255<<16)|
                        ((green*keep+127)/255<<8)|(b*keep+127)/255;
                }
            }
            Marshal.Copy(notebookFadePixels,0,data.Scan0,count);
        } finally { notebookFadeStrip.UnlockBits(data); }
        saved=g.Save();
        g.CompositingMode=CompositingMode.SourceOver;
        g.InterpolationMode=InterpolationMode.NearestNeighbor;
        g.DrawImage(notebookFadeStrip,new RectangleF(pixels.Left/scale,pixels.Top/scale,pixels.Width/scale,pixels.Height/scale),
            new RectangleF(0,0,pixels.Width,pixels.Height),GraphicsUnit.Pixel);
        g.Restore(saved);
    }
    void PaintNativeNotebookFade(Graphics g,Rectangle control) {
        float strength=NotebookEdgeFadeStrength;
        if(composition || strength<=0) return;
        int top=(int)Math.Round((NoteViewport.Bottom-NoteEdgeFadeHeight)*scale)-control.Top;
        int height=Math.Max(1,(int)Math.Round(NoteEdgeFadeHeight*scale));
        var band=new Rectangle(0,top,control.Width,height);
        var visible=Rectangle.Intersect(new Rectangle(Point.Empty,control.Size),band);
        if(visible.IsEmpty) return;
        PaintNotebookOpaqueFade(g,visible,top,height,strength,control.Width);
    }
    void PaintNotebookOpaqueFade(Graphics g,Rectangle visible,int top,int height,float strength,int width) {
        var band=new RectangleF(0,top,width,height);
        var saved=g.Save(); g.SetClip(visible,CombineMode.Intersect);
        PaintNotebookOpaqueFade(g,band,height,strength);
        g.Restore(saved);
    }
    void PaintNotebookOpaqueFade(Graphics g,RectangleF band,float height,float strength) {
        var edge=new RectangleF(band.X,band.Y,band.Width,height);
        using(var fade=new LinearGradientBrush(edge,Alpha(NoteBoard,0),Alpha(NoteBoard,strength),LinearGradientMode.Vertical)) {
            fade.InterpolationColors=new ColorBlend {
                Positions=new[]{0f,.25f,.5f,.75f,1f},
                Colors=new[]{Alpha(NoteBoard,0),Alpha(NoteBoard,.15625f*strength),Alpha(NoteBoard,.5f*strength),
                    Alpha(NoteBoard,.84375f*strength),Alpha(NoteBoard,strength)}
            };
            g.FillRectangle(fade,edge);
        }
        if(band.Height>height) using(var fill=new SolidBrush(Alpha(NoteBoard,strength)))
            g.FillRectangle(fill,band.X,band.Y+height,band.Width,band.Height-height);
    }
    void DrawNotebookRail(Graphics g,float outer,float inner,float y,Color accent,float opacity) {
        float length=Math.Abs(inner-outer);
        if(length<4) return;
        var core=NoteTint(accent,Color.White,Mix(.18f,.05f,daylight));
        foreach(float halo in RailPasses) {
            float alpha=opacity*(halo>0?.16f:1);
            using(var brush=new LinearGradientBrush(new PointF(outer,y),new PointF(inner,y),Color.Transparent,Color.Transparent)) {
                brush.InterpolationColors=new ColorBlend {
                    Positions=new[]{0f,Math.Min(.3f,22/length),.65f,1-Math.Min(.25f,12/length),1f},
                    Colors=new[]{Alpha(core,0),Alpha(core,.42f*alpha),Alpha(core,.66f*alpha),Alpha(core,.70f*alpha),Alpha(core,0)}
                };
                using(var line=new Pen(brush,halo>0?3.2f:1.05f)) g.DrawLine(line,outer,y,inner,y);
            }
        }
    }
    RectangleF NoteAddBounds { get { return new RectangleF(PanelWidth*.5f-18,PanelHeight-42,36,36); } }
    RectangleF NoteGlowViewport {
        get { return RectangleF.FromLTRB(ShadowInset+1,Header+9,PanelWidth-ShadowInset-1,PanelHeight-NoteBottomInset+4); }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsChild(IntPtr parent,IntPtr child);

    static Color NoteTint(Color a,Color b,float t) {
        return Color.FromArgb((int)Mix(a.R,b.R,t),(int)Mix(a.G,b.G,t),(int)Mix(a.B,b.B,t));
    }
    void PaintNotebookBackdrop(Graphics g,RectangleF face,bool composed,float amount) {
        amount*=1-daylight;
        if(amount<=0) return;
        var bounds=RectangleF.FromLTRB(face.Left,Header+1,face.Right,face.Bottom);
        var state=g.Save();
        using(var outline=Rounded(face,8)) g.SetClip(outline,CombineMode.Intersect);
        g.SetClip(bounds,CombineMode.Intersect);
        var source=ThemeColor(0x282c32,0xf9fbfc);
        var atHeader=NoteTint(source,PanelColor,(Header+1-face.Top)/face.Height);
        int alpha=composed?Blend(224,230):255;
        using(var fill=new LinearGradientBrush(bounds,Color.FromArgb(alpha,NoteTint(atHeader,NoteBoard,amount)),
            Color.FromArgb(alpha,NoteTint(PanelColor,NoteBoard,amount)),LinearGradientMode.Vertical)) {
            g.CompositingMode=CompositingMode.SourceCopy;
            g.FillRectangle(fill,bounds);
        }
        g.Restore(state);
    }
    static GraphicsPath NotebookStar(PointF center,float radius) {
        var p=new GraphicsPath();
        float x=center.X,y=center.Y,k=radius*.15f,h=radius*.48f;
        p.AddBezier(x,y-radius,x+k,y-h,x+h,y-k,x+radius,y);
        p.AddBezier(x+radius,y,x+h,y+k,x+k,y+h,x,y+radius);
        p.AddBezier(x,y+radius,x-k,y+h,x-h,y+k,x-radius,y);
        p.AddBezier(x-radius,y,x-h,y-k,x-k,y-h,x,y-radius);
        p.CloseFigure();
        return p;
    }
    static void PaintNotebookStar(Graphics g,PointF center,float radius,Color color,float opacity=1,float glow=0) {
        if(glow>0) using(var halo=new GraphicsPath()) {
            float reach=radius*2.4f;
            halo.AddEllipse(center.X-reach,center.Y-reach,reach*2,reach*2);
            using(var light=new PathGradientBrush(halo) {
                CenterColor=Alpha(color,glow*opacity),SurroundColors=new[]{Alpha(color,0)}
            }) g.FillPath(light,halo);
        }
        using(var star=NotebookStar(center,radius))
        using(var fill=new SolidBrush(Alpha(color,opacity))) g.FillPath(fill,star);
    }
    RectangleF NoteCardBounds(NoteEntry note) {
        return new RectangleF(note.Row.Left,note.Row.Top,note.Row.Width,NoteRowHeight+NoteBodyHeight(note)*note.Reveal);
    }
    void PaintNoteCard(Graphics g,NoteEntry note,RectangleF row) {
        var card=NoteCardBounds(note);
        var accent=NoteAccent(note);
        using(var path=Rounded(card,7))
        using(var fill=new SolidBrush(NoteSurface))
        using(var border=new Pen(Alpha(accent,.73f),1.15f)) {
            g.FillPath(fill,path); g.DrawPath(border,path);
        }
        PaintNotebookStar(g,new PointF(row.Left+NoteStarInset,NoteHeaderCenter(row)),5.7f,accent);
        if(note.Reveal>.01f) using(var line=new Pen(Alpha(LineColor,Mix(.065f,.055f,daylight)*note.Reveal),1/scale))
            g.DrawLine(line,row.Left+12,row.Bottom,row.Right-12,row.Bottom);
    }
    void AttachNoteHover(NoteEntry note) {
        foreach(var control in new Control[]{note.TitleInput,note.Editor,note.Copy,note.Toggle}) {
            control.MouseEnter+=delegate { RefreshNotebookHover(); };
            control.MouseMove+=delegate { RefreshNotebookHover(); };
            control.MouseLeave+=delegate { RefreshNotebookHover(); };
        }
    }
    NoteEntry NotebookPointerNote() {
        if(!notebookOpen || notebookMotion.Enabled || noteLayoutMotion.Enabled || drawerOpen || panelResizeFrames.Enabled || !Visible) return null;
        var point=System.Windows.Forms.Cursor.Position;
        var window=WindowFromPoint(point);
        if(window!=Handle && !IsChild(Handle,window)) return null;
        var local=Logical(PointToClient(point));
        if(!NoteViewport.Contains(local)) return null;
        return notes.Find(note=>!note.Removing && !note.Restoring && NoteCardBounds(note).Contains(local));
    }
    void AdvanceNotebookAmbient() {
        if(shuttingDown || Disposing || IsDisposed) return;
        var target=NotebookPointerNote();
        double now=headerGlyphClock.Elapsed.TotalSeconds;
        float elapsed=(float)Math.Max(0,Math.Min(.1,now-notebookAmbientStamp));
        notebookAmbientStamp=now;
        bool motion=SystemInformation.IsMenuAnimationEnabled;
        float ease=motion?1-(float)Math.Exp(-elapsed/.075f):1;
        hoveredNote=target;
        notebookHoverAnimating=false;
        foreach(var note in notes) {
            float goal=note==target?1:0;
            note.Hover=Mix(note.Hover,goal,ease);
            if(Math.Abs(note.Hover-goal)<.003f) note.Hover=goal;
            else notebookHoverAnimating=true;
        }
        UpdateSatelliteFrameInterval();
    }
    void RefreshNotebookHover() {
        if(shuttingDown || Disposing || IsDisposed) return;
        var old=hoveredNote;
        AdvanceNotebookAmbient();
        if(old==hoveredNote) return;
        if(composition) QueueFrame(true);
        else Invalidate();
    }
    void AddNotebookEffectArea(List<Rectangle> areas,RectangleF logical,Rectangle clip) {
        var pixel=Rectangle.Intersect(PanelPixels(logical),clip);
        if(!pixel.IsEmpty) areas.Add(pixel);
    }
    void CollectNotebookEffectAreas(List<Rectangle> areas) {
        areas.Clear();
        if(!notebookOpen) return;
        var clip=PanelPixels(NoteGlowViewport);
        if(!drawerOpen) {
            for(int i=0;i<notes.Count;i++) {
                var note=notes[i];
                if(note.Removing || note.Restoring) continue;
                var c=NoteCardBounds(note);
                if(c.Bottom<NoteViewport.Top || c.Top>NoteViewport.Bottom) continue;
                AddNotebookEffectArea(areas,new RectangleF(c.Left-6,c.Top-6,c.Width+12,14),clip);
                AddNotebookEffectArea(areas,new RectangleF(c.Left-6,c.Bottom-8,c.Width+12,16),clip);
                AddNotebookEffectArea(areas,new RectangleF(c.Left-6,c.Top+8,14,Math.Max(0,c.Height-16)),clip);
                AddNotebookEffectArea(areas,new RectangleF(c.Right-8,c.Top+8,14,Math.Max(0,c.Height-16)),clip);
                AddNotebookEffectArea(areas,new RectangleF(c.Left+NoteStarInset-16,NoteHeaderCenter(c)-16,32,32),clip);
            }
        }
        var footer=NoteAddBounds; footer.Inflate(7,7);
        var footerPixels=PanelPixels(footer);
        if(!footerPixels.IsEmpty) areas.Add(footerPixels);
    }
    void DrawNotebookAmbient(Graphics g) {
        if(!notebookOpen || drawerOpen) return;
        if(lowMemory) { PaintNotebookAmbient(g); return; }
        DrawNotebookClipped(g,PaintNotebookAmbient);
    }
    void PaintNotebookAmbient(Graphics g) {
        var saved=g.Save();
        g.SetClip(NoteGlowViewport,CombineMode.Intersect);
        for(int i=0;i<notes.Count;i++) {
            var note=notes[i];
            if(note.Removing || note.Restoring) continue;
            var card=NoteCardBounds(note);
            if(card.Bottom<NoteViewport.Top || card.Top>NoteViewport.Bottom) continue;
            var haloBounds=card; haloBounds.Inflate(6,6);
            if(!g.IsVisible(haloBounds)) continue;
            var accent=NoteAccent(note);
            float hover=note.Hover;
            if(note.TitleInput.Focused || note.Editor.Focused) hover=Math.Max(hover,.28f);
            float pulse=SystemInformation.IsMenuAnimationEnabled?
                .5f+.5f*(float)Math.Sin(HeaderAnimationSeconds*Math.PI*2/5.6+note.ToneIndex*.52):.5f;
            using(var path=Rounded(card,7)) {
                float halo=.018f+.022f*pulse+.10f*hover;
                using(var outer=new Pen(Alpha(accent,halo*.38f),8))
                using(var middle=new Pen(Alpha(accent,halo*.72f),5.5f))
                using(var inner=new Pen(Alpha(accent,halo),3.2f))
                using(var rim=new Pen(Alpha(accent,.22f+.22f*pulse+.42f*hover),1.35f+.40f*hover)) {
                    g.DrawPath(outer,path); g.DrawPath(middle,path); g.DrawPath(inner,path); g.DrawPath(rim,path);
                }
            }
            if(hover>.01f) {
                var shadow=card; shadow.Offset(0,2);
                using(var path=Rounded(shadow,8))
                using(var pen=new Pen(Alpha(Color.Black,Mix(.055f,.025f,daylight)*hover),6)) {
                    var clip=g.Save();
                    g.SetClip(card,CombineMode.Exclude); g.DrawPath(pen,path); g.Restore(clip);
                }
            }
            PaintNotebookStar(g,new PointF(card.Left+NoteStarInset,NoteHeaderCenter(card)),5.7f,
                NoteTint(accent,Color.White,.06f*pulse),1,.10f+.08f*hover);
        }
        g.Restore(saved);
    }
    void DrawNotebookFooter(Graphics g,float opacity=1,bool effects=true,bool guide=true) {
        if(!addNoteButton.Enabled) opacity*=.35f;
        if(opacity<=0) return;
        var center=Center(NoteAddBounds);
        var accent=NoteFooterAccent;
        if(guide) {
            DrawNotebookRail(g,18,center.X-18,center.Y,accent,opacity);
            DrawNotebookRail(g,PanelWidth-18,center.X+18,center.Y,accent,opacity);
        }
        if(!effects) return;
        bool lit=addNoteButton.Hover || addNoteButton.FocusVisible;
        float pulse=SystemInformation.IsMenuAnimationEnabled?
            .5f+.5f*(float)Math.Sin(HeaderAnimationSeconds*Math.PI*2/5.6):.5f;
        PaintNotebookStar(g,center,6.9f,accent,opacity,lit?.38f:.19f+.04f*pulse);
        using(var ring=new Pen(Alpha(accent,(lit?.63f:.39f)*opacity),1.05f))
            g.DrawEllipse(ring,center.X-9.2f,center.Y-9.2f,18.4f,18.4f);
        float angle=(float)(HeaderAnimationSeconds*54%360);
        using(var halo=new Pen(Alpha(accent,(lit?.11f:.055f)*opacity),4.2f))
        using(var ring=new Pen(Alpha(accent,(lit?.98f:.87f)*opacity),lit?1.55f:1.3f) {
            StartCap=LineCap.Round,EndCap=LineCap.Round
        }) {
            for(int i=0;i<3;i++) {
                g.DrawArc(halo,center.X-12.5f,center.Y-12.5f,25,25,angle+i*120,94);
                g.DrawArc(ring,center.X-12.5f,center.Y-12.5f,25,25,angle+i*120,94);
            }
        }
        if(addNoteButton.FocusVisible) using(var focus=new Pen(Alpha(accent,.62f*opacity),1/scale)) {
            focus.DashStyle=DashStyle.Dot;
            g.DrawEllipse(focus,center.X-17,center.Y-17,34,34);
        }
    }
}
