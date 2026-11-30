using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

sealed partial class Shelf
{
    readonly Timer panelResizeFrames=new Timer { Interval=15 };
    readonly Stopwatch panelResizeClock=new Stopwatch();
    ResizeLayoutState resizeMotionFrom,resizeMotionTo;
    CapsuleLayer resizeMotionLayer;
    Bitmap resizeMotionSurface;
    Rectangle resizeMotionTarget;
    IntPtr resizeMotionHost;
    Control resizeMotionFocus;
    float resizeMotionDuration,resizeMotionProgress;
    bool resizeMotionFineTimer,panelResizeCommit,panelPlacementPending;
    Rectangle panelPlacementBounds;
    Size PanelPaintSize { get { return panelPlacementPending?panelPlacementBounds.Size:ClientSize; } }
    Rectangle PanelPaintRectangle { get { return new Rectangle(Point.Empty,PanelPaintSize); } }
    bool PresentPanelFrame(CapsuleLayer layer,Rectangle dirty) {
        if(!panelPlacementPending) return layer.Present(Handle,dirty);
        if(!layer.PresentPlacement(Handle,panelPlacementBounds)) return false;
        // Synchronize WinForms after the native layered-window placement.
        UpdateBounds();
        panelPlacementPending=false;
        return true;
    }

    sealed class ResizeNoteImage : IDisposable {
        public NoteEntry Note;
        public RectangleF Row;
        public float Height,Reveal;
        public Bitmap Title,Body;
        public void Dispose() {
            if(Title!=null) Title.Dispose();
            if(Body!=null) Body.Dispose();
        }
    }
    sealed class ResizeLayoutState : IDisposable {
        public Size Size;
        public int Scroll,NoteScroll;
        public readonly List<Point> Items=new List<Point>();
        public readonly List<ResizeNoteImage> Notes=new List<ResizeNoteImage>();
        public void Dispose() { foreach(var note in Notes) note.Dispose(); }
    }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct MemoryStatus {
        public uint Length,Load;
        public ulong TotalPhysical,AvailablePhysical,TotalPageFile,AvailablePageFile,TotalVirtual,AvailableVirtual,AvailableExtendedVirtual;
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll",SetLastError=true)]
    [return:System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    bool lowMemory;
    void UpdateMemoryPressure() {
        const ulong MiB=1024*1024;
        var status=new MemoryStatus { Length=(uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(MemoryStatus)) };
        if(!GlobalMemoryStatusEx(ref status)) return;
        bool constrained=lowMemory
            ?(status.Load>=78 || status.AvailablePhysical<768*MiB)
            :(status.Load>=85 || status.AvailablePhysical<512*MiB);
        if(constrained==lowMemory) return;
        lowMemory=constrained;
        if(lowMemory) {
            ReleaseTextMaskScratch();
            ReleaseRecyclerTextures();
            if(!notebookOpen) ReleaseNotebookFade();
        }
        UpdateSatelliteFrameInterval();
    }
    bool CanBufferPanelMotion(int width=0,int height=0) {
        const ulong MiB=1024*1024;
        ulong pixels=(ulong)Math.Ceiling((width>0?width:PanelWidth)*scale)*(ulong)Math.Ceiling((height>0?height:PanelHeight)*scale);
        ulong estimate=pixels*24;
        if(estimate>32*MiB) return false;
        var status=new MemoryStatus { Length=(uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(MemoryStatus)) };
        if(!GlobalMemoryStatusEx(ref status)) return true;
        return status.AvailablePhysical>=256*MiB+estimate*2 && !(status.Load>=92 && status.AvailablePhysical<768*MiB);
    }
    void InitializePanelResizeMotion() {
        panelResizeFrames.Tick+=delegate { AdvancePanelResizeMotion(); };
        resizePreviewFrames.Tick+=delegate { PresentResizePreview(); };
    }
    ResizeLayoutState CaptureResizeLayout(ResizeLayoutState reuse=null) {
        var state=new ResizeLayoutState { Size=panelSize,Scroll=scroll,NoteScroll=noteScroll };
        try {
            foreach(var item in items) state.Items.Add(item.Position);
            if(!notebookOpen) return state;
            foreach(var note in notes) {
                var cached=new ResizeNoteImage { Note=note,Row=note.Row,Height=NoteBodyHeight(note),Reveal=note.Reveal };
                state.Notes.Add(cached);
                if(!NoteCardBounds(note).IntersectsWith(NoteViewport)) continue;
                ResizeNoteImage previous=null;
                if(reuse!=null && reuse.Size.Width==PanelWidth && reuse.Notes.Count>=state.Notes.Count)
                    previous=reuse.Notes[state.Notes.Count-1];
                if(previous==null || previous.Note!=note || previous.Title==null) {
                    cached.Title=new Bitmap((int)Math.Ceiling(note.Row.Width*scale),(int)Math.Ceiling(NoteRowHeight*scale),
                        PixelFormat.Format32bppPArgb);
                    using(var g=Graphics.FromImage(cached.Title)) {
                        SatelliteLook.Setup(g,scale); g.TranslateTransform(-note.Row.Left,-note.Row.Top);
                        note.TitleInput.PaintNotebook(g,scale);
                    }
                }
                if(note.Reveal<=0 || (previous!=null && previous.Note==note && previous.Body!=null)) continue;
                cached.Body=new Bitmap(Math.Max(1,note.Editor.Width),Math.Max(1,note.Editor.Height),PixelFormat.Format32bppPArgb);
                using(var g=Graphics.FromImage(cached.Body)) {
                    SatelliteLook.Setup(g,scale);
                    g.TranslateTransform(-note.Editor.Left/scale,-note.Editor.Top/scale);
                    note.Editor.PaintNotebook(g,scale);
                }
            }
            return state;
        } catch { state.Dispose(); throw; }
    }
    ResizeLayoutState PreparePanelResizeMotion() {
        if(!composition || !Visible || maskVisible!=true || !SystemInformation.IsMenuAnimationEnabled ||
            notebookMotion.Enabled || noteLayoutMotion.Enabled || notes.Exists(note=>note.Removing) ||
            !CanBufferPanelMotion(Math.Max(PanelWidth,proposedPanelSize.Width),Math.Max(PanelHeight,proposedPanelSize.Height))) return null;
        try { SyncNotebookEditor(); return CaptureResizeLayout(); }
        catch(Exception error) { Debug.WriteLine("Resize snapshot unavailable: "+error.Message); return null; }
    }
    void StartPanelResizeMotion(ResizeLayoutState before,Rectangle target,IntPtr host) {
        if(before==null) return;
        try {
            resizeMotionFrom=before;
            resizeMotionTo=CaptureResizeLayout(before);
            resizeMotionTarget=target; resizeMotionHost=host;
            bool reflow=before.Scroll!=resizeMotionTo.Scroll || before.NoteScroll!=resizeMotionTo.NoteScroll;
            for(int i=0;i<before.Items.Count && i<resizeMotionTo.Items.Count;i++)
                reflow|=before.Items[i]!=resizeMotionTo.Items[i];
            for(int i=0;i<before.Notes.Count && i<resizeMotionTo.Notes.Count;i++)
                reflow|=before.Notes[i].Row!=resizeMotionTo.Notes[i].Row || before.Notes[i].Height!=resizeMotionTo.Notes[i].Height ||
                    before.Notes[i].Reveal!=resizeMotionTo.Notes[i].Reveal;
            if(!reflow) { FinishPanelResizeMotion(); return; }
            ReleasePanelSurface();
            var extent=PanelPaintSize;
            resizeMotionSurface=new Bitmap(extent.Width,extent.Height,PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(resizeMotionSurface)) DrawPanel(g,true,false,false,true,false);
            resizeMotionLayer=new CapsuleLayer(extent);
            if(!resizeMotionLayer.Available) { FinishPanelResizeMotion(); return; }
            resizeMotionFocus=ActiveControl!=null && ActiveControl.Focused?ActiveControl:null;
            float distance=Math.Max(Math.Abs(before.Size.Width-PanelWidth),Math.Abs(before.Size.Height-PanelHeight));
            resizeMotionDuration=Math.Min(260,150+4*(float)Math.Sqrt(distance));
            panelResizeClock.Restart(); panelResizeFrames.Start();
            resizeMotionFineTimer=timeBeginPeriod(1)==0;
            arrangingNotes=true;
            try {
                flipButton.Visible=addNoteButton.Visible=false;
                foreach(var note in notes) {
                    note.TitleInput.Visible=note.Editor.Visible=note.Copy.Visible=note.Toggle.Visible=false;
                }
            } finally { arrangingNotes=false; }
            AdvancePanelResizeMotion();
        } catch(Exception error) {
            Debug.WriteLine("Resize transition unavailable: "+error.Message);
            FinishPanelResizeMotion();
        }
    }
    void ApplyResizeLayout(float progress) {
        var a=resizeMotionFrom; var b=resizeMotionTo;
        // The native bounds are committed once; only cached content reflows here.
        scroll=(int)Math.Round(Mix(a.Scroll,b.Scroll,progress));
        noteScroll=(int)Math.Round(Mix(a.NoteScroll,b.NoteScroll,progress));
        for(int i=0;i<items.Count && i<a.Items.Count && i<b.Items.Count;i++)
            items[i].Position=new Point((int)Math.Round(Mix(a.Items[i].X,b.Items[i].X,progress)),
                (int)Math.Round(Mix(a.Items[i].Y,b.Items[i].Y,progress)));
        for(int i=0;i<a.Notes.Count && i<b.Notes.Count;i++) {
            var from=a.Notes[i]; var to=b.Notes[i];
            if(from.Note!=to.Note) continue;
            to.Note.Row=new RectangleF(Mix(from.Row.Left,to.Row.Left,progress),Mix(from.Row.Top,to.Row.Top,progress),
                to.Row.Width,NoteRowHeight);
            to.Note.BodyHeight=Mix(from.Height,to.Height,progress);
            to.Note.Reveal=Mix(from.Reveal,to.Reveal,progress);
        }
    }
    void AdvancePanelResizeMotion() {
        if(resizeMotionTo==null) return;
        if(shuttingDown || !Visible || Screen.PrimaryScreen.WorkingArea!=resizeWork) { FinishPanelResizeMotion(); return; }
        float phase=Fraction(panelResizeClock.ElapsedMilliseconds/resizeMotionDuration);
        if(phase>=1) { FinishPanelResizeMotion(); return; }
        resizeMotionProgress=1-(float)Math.Pow(1-phase,3);
        ApplyResizeLayout(resizeMotionProgress);
        if(!PresentPanelResizeMotion()) FinishPanelResizeMotion();
    }
    void PaintResizeText(Graphics g,Bitmap image,float x,float y,float opacity) {
        if(image==null || opacity<=.002f) return;
        if(opacity>=.998f) { PaintMovingNotebookBitmap(g,image,x,y); return; }
        using(var tint=new ImageAttributes()) {
            tint.SetColorMatrix(new ColorMatrix { Matrix33=opacity });
            g.DrawImage(image,new[]{new PointF(x,y),new PointF(x+image.Width/scale,y),new PointF(x,y+image.Height/scale)},
                new RectangleF(0,0,image.Width,image.Height),GraphicsUnit.Pixel,tint);
        }
    }
    void PaintResizeNoteRows(Graphics g) {
        var saved=g.Save(); g.SetClip(NoteViewport,CombineMode.Intersect);
        float blend=Smooth(Fraction((resizeMotionProgress-.08f)/.84f));
        for(int i=0;i<resizeMotionTo.Notes.Count;i++) {
            var to=resizeMotionTo.Notes[i]; var from=resizeMotionFrom.Notes[i]; var note=to.Note;
            var row=note.Row;
            if(!NoteCardBounds(note).IntersectsWith(NoteViewport) || !g.IsVisible(NoteCardBounds(note))) continue;
            PaintNoteCard(g,note,row);
            var title=g.Save();
            g.SetClip(new RectangleF(row.Left+NoteTitleInset,row.Top,Math.Max(1,row.Width-NoteTitleInset-75),NoteRowHeight),CombineMode.Intersect);
            PaintResizeText(g,to.Title??from.Title,row.Left,row.Top,1);
            g.Restore(title);
            if(note.Reveal>0) {
                var body=g.Save();
                g.SetClip(new RectangleF(row.Left+13,row.Bottom+1,Math.Max(1,row.Width-31),
                    Math.Max(0,NoteBodyHeight(note)*note.Reveal-5)),CombineMode.Intersect);
                if(to.Body==null) PaintResizeText(g,from.Body,31,row.Bottom+3,1);
                else if(from.Body==null) PaintResizeText(g,to.Body,31,row.Bottom+3,1);
                else {
                    PaintResizeText(g,from.Body,31,row.Bottom+3,1-blend);
                    PaintResizeText(g,to.Body,31,row.Bottom+3,blend);
                }
                g.Restore(body);
            }
            DrawNoteAction(g,NotePixels(NoteActionBounds(row,true)),"copy",false,note.Copied,note.Copy.Enabled);
            DrawNoteAction(g,NotePixels(NoteActionBounds(row,false)),"toggle",false,false,true,note.Reveal);
        }
        DrawNotebookEmpty(g); g.Restore(saved);
    }
    void PaintResizeNotes(Graphics g) {
        DrawNotebookClipped(g,PaintResizeNoteRows);
        DrawNotebookAmbient(g); DrawNotebookFooter(g);
    }
    bool PresentPanelResizeMotion() {
        if(resizeMotionLayer==null || resizeMotionSurface==null) return false;
        var g=resizeMotionLayer.Graphics;
        g.ResetTransform(); g.ResetClip(); g.CompositingMode=CompositingMode.SourceCopy;
        g.Clear(Color.Transparent); g.InterpolationMode=InterpolationMode.NearestNeighbor; g.PixelOffsetMode=PixelOffsetMode.Half;
        g.DrawImageUnscaled(resizeMotionSurface,Point.Empty);
        g.CompositingMode=CompositingMode.SourceOver;
        SatelliteLook.Setup(g,scale);
        g.InterpolationMode=InterpolationMode.NearestNeighbor;
        DrawHeader(g,HeaderCenter(ShadowInset),true);
        if(notebookOpen) PaintResizeNotes(g); else DrawContents(g,false);
        DrawResizeGrips(g,PanelFace(true));
        return PresentPanelFrame(resizeMotionLayer,PanelPaintRectangle);
    }
    void FinishPanelResizeMotion() {
        panelResizeFrames.Stop();
        if(resizeMotionFineTimer) { timeEndPeriod(1); resizeMotionFineTimer=false; }
        bool hadState=resizeMotionTo!=null;
        if(hadState) {
            ApplyResizeLayout(1);
            if(notebookOpen) notebookWindowHeight=PanelHeight;
            if(!panelPlacementPending && IsHandleCreated && GetParent(Handle)==resizeMotionHost && RectangleToScreen(ClientRectangle)!=resizeMotionTarget)
                MovePanel(resizeMotionTarget,resizeMotionHost);
        }
        if(resizeMotionFrom!=null) { resizeMotionFrom.Dispose(); resizeMotionFrom=null; }
        if(resizeMotionTo!=null) { resizeMotionTo.Dispose(); resizeMotionTo=null; }
        if(resizeMotionSurface!=null) { resizeMotionSurface.Dispose(); resizeMotionSurface=null; }
        if(resizeMotionLayer!=null) { resizeMotionLayer.Dispose(); resizeMotionLayer=null; }
        if(hadState && !shuttingDown && !Disposing && !IsDisposed) {
            ReleasePanelSurface(); UpdateMask(!obstructed); SyncNotebookEditor();
            if(resizeMotionFocus!=null && !resizeMotionFocus.IsDisposed && resizeMotionFocus.Visible && ContainsFocus)
                resizeMotionFocus.Focus();
            Invalidate();
        }
        resizeMotionFocus=null;
    }
    void DisposePanelResizeMotion() {
        FinishResize(false); FinishPanelResizeMotion(); panelResizeFrames.Dispose(); resizePreviewFrames.Dispose();
    }
}
