using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Linq;

sealed partial class Shelf
{
    [Flags]
    enum ResizeEdge { None=0, Left=1, Bottom=2 }

    const int MinimumPanelWidth=280, MinimumPanelHeight=194, ResizeEscapeId=2;
    const float GripHitWidth=11;
    Size preferredPanelSize=new Size(DefaultPanelWidth,DefaultPanelHeight);
    Size panelSize=new Size(DefaultPanelWidth,DefaultPanelHeight);
    ResizeEdge resizeHover,resizing;
    ResizeGuide leftGuide,bottomGuide;
    Point resizeDown;
    Rectangle resizeStart,resizeWork;
    Size proposedPanelSize,resizeInitialSize;
    int preferredNotebookHeight=DefaultPanelHeight,savedNotebookHeight,savedNotebookBaseHeight=DefaultPanelHeight;
    bool savedNotebookCompact;
    int RememberedNotebookHeight {
        get { return notebookOpen && noteLayoutMotion.Enabled?(int)Math.Round(noteHeightTo):notebookWindowHeight; }
    }
    bool NotebookSizeDirty {
        get { return RememberedNotebookHeight!=savedNotebookHeight || preferredNotebookHeight!=savedNotebookBaseHeight || notebookCompact!=savedNotebookCompact; }
    }
    bool resizeEscapeRegistered,resizePreviewDirty,resizePreviewFineTimer;
    readonly Timer resizePreviewFrames=new Timer { Interval=15 };

    int PanelWidth { get { return panelSize.Width; } }
    int PanelHeight { get { return panelSize.Height; } }

    void LoadPanelSize(XElement root) {
        int width,height;
        if(!int.TryParse((string)root.Attribute("panelWidth"),out width)) width=DefaultPanelWidth;
        if(!int.TryParse((string)root.Attribute("panelHeight"),out height)) height=DefaultPanelHeight;
        preferredPanelSize=panelSize=new Size(Math.Max(MinimumPanelWidth,width),Math.Max(MinimumPanelHeight,height));
        int notesHeight,notesBase; bool compact;
        notebookWindowHeight=int.TryParse((string)root.Attribute("notebookHeight"),out notesHeight) && notesHeight>=MinimumPanelHeight?notesHeight:0;
        preferredNotebookHeight=int.TryParse((string)root.Attribute("notebookBaseHeight"),out notesBase)?Math.Max(MinimumPanelHeight,notesBase):preferredPanelSize.Height;
        notebookCompact=bool.TryParse((string)root.Attribute("notebookCompact"),out compact) && compact;
        savedNotebookHeight=notebookWindowHeight; savedNotebookBaseHeight=preferredNotebookHeight; savedNotebookCompact=notebookCompact;
    }
    Size FitPanelSize(Size wanted,Rectangle work,int gap) {
        int limitW=Math.Max(MinimumPanelWidth,(int)Math.Floor((work.Width-2*gap)/scale));
        int limitH=Math.Max(MinimumPanelHeight,(int)Math.Floor((work.Height-2*gap)/scale));
        return new Size(Math.Min(limitW,Math.Max(MinimumPanelWidth,wanted.Width)),
            Math.Min(limitH,Math.Max(MinimumPanelHeight,wanted.Height)));
    }
    Rectangle PanelScreenBounds(Size size,int right,int top) {
        int width=(int)Math.Round(size.Width*scale),height=(int)Math.Round(size.Height*scale);
        return new Rectangle(right-width,top,width,height);
    }
    bool MovePanel(Rectangle bounds,IntPtr host) {
        var location=bounds.Location;
        return ScreenToClient(host,ref location) &&
            SetWindowPos(Handle,IntPtr.Zero,location.X,location.Y,bounds.Width,bounds.Height,0x0014);
    }
    void UsePanelSize(Size size) {
        if(panelSize==size) return;
        bool narrower=size.Width<PanelWidth;
        panelSize=size;
        if(narrower) {
            foreach(var item in items)
                if(Box(item).Right>PanelWidth-3) item.Position=FreeSpot(item.Position,item);
        }
        RefreshItemLayout();
    }
    ResizeEdge ResizeHit(Point client) {
        if(!ClientRectangle.Contains(client)) return ResizeEdge.None;
        float x=client.X/scale,y=client.Y/scale;
        var face=PanelFace(composition);
        var edge=ResizeEdge.None;
        if(x<=face.Left+GripHitWidth) edge|=ResizeEdge.Left;
        if(y>=face.Bottom-GripHitWidth) edge|=ResizeEdge.Bottom;
        return edge;
    }
    void SetResizeHover(ResizeEdge edge) {
        if(resizeHover==edge) return;
        resizeHover=edge;
        if(edge==ResizeEdge.None) Cursor=Cursors.Default;
        else if(edge==ResizeEdge.Left) Cursor=Cursors.SizeWE;
        else if(edge==ResizeEdge.Bottom) Cursor=Cursors.SizeNS;
        else Cursor=Cursors.SizeNESW;
        Invalidate();
    }
    bool BeginResize(Point client) {
        var edge=ResizeHit(client);
        if(edge==ResizeEdge.None || shuttingDown || organizing || obstructed || noteLayoutMotion.Enabled || exporting!=null || held!=null)
            return false;
        SetDrawer(false);
        foreach(var flight in noteRestores.ToArray()) flight.Cancel();
        resizing=edge;
        resizeDown=PointToScreen(client);
        resizeStart=RectangleToScreen(ClientRectangle);
        resizeWork=Screen.PrimaryScreen.WorkingArea;
        proposedPanelSize=resizeInitialSize=panelSize;
        toolbarPressed=false;
        ResetBrandInteraction();
        tip.Hide(this);
        tip.SetToolTip(this,null);
        SetResizeHover(edge);
        Capture=true;
        resizeEscapeRegistered=RegisterHotKey(Handle,ResizeEscapeId,HotKeyNoRepeat,(uint)Keys.Escape);
        resizePreviewFineTimer=timeBeginPeriod(1)==0;
        resizePreviewFrames.Start();
        return true;
    }
    void TrackResize(Point pointer) {
        if(RecycleEscapeDown()) { FinishResize(false); return; }
        var next=resizeInitialSize;
        if((resizing&ResizeEdge.Left)!=0) next.Width-=(int)Math.Round((pointer.X-resizeDown.X)/scale);
        if((resizing&ResizeEdge.Bottom)!=0) next.Height+=(int)Math.Round((pointer.Y-resizeDown.Y)/scale);
        next=FitPanelSize(next,resizeWork,resizeWork.Right-resizeStart.Right);
        if(next==proposedPanelSize) return;
        proposedPanelSize=next;
        resizePreviewDirty=true;
    }
    void PresentResizePreview() {
        if(!resizePreviewDirty || resizing==ResizeEdge.None) return;
        resizePreviewDirty=false;
        var host=GetParent(Handle);
        if(host==IntPtr.Zero) { FinishResize(false); return; }
        var face=PanelScreenBounds(proposedPanelSize,resizeStart.Right,resizeStart.Top);
        int inset=composition?(int)Math.Round(ShadowInset*scale):0;
        face.Inflate(-inset,-inset);
        int line=Math.Max(2,(int)Math.Round(scale));
        if((resizing&ResizeEdge.Left)!=0) {
            if(leftGuide==null) leftGuide=new ResizeGuide(host,Ice,new Size(line,resizeWork.Height));
            leftGuide.Place(new Rectangle(face.Left,face.Top,line,face.Height));
        }
        if((resizing&ResizeEdge.Bottom)!=0) {
            if(bottomGuide==null) bottomGuide=new ResizeGuide(host,Ice,new Size(resizeWork.Width,line));
            bottomGuide.Place(new Rectangle(face.Left,face.Bottom-line,face.Width,line));
        }
    }
    void FinishResize(bool apply) {
        if(resizing==ResizeEdge.None) return;
        resizing=ResizeEdge.None;
        resizePreviewFrames.Stop(); resizePreviewDirty=false;
        if(resizePreviewFineTimer) { timeEndPeriod(1); resizePreviewFineTimer=false; }
        if(resizeEscapeRegistered && IsHandleCreated) UnregisterHotKey(Handle,ResizeEscapeId);
        resizeEscapeRegistered=false;
        if(leftGuide!=null) { leftGuide.Dispose(); leftGuide=null; }
        if(bottomGuide!=null) { bottomGuide.Dispose(); bottomGuide=null; }
        Capture=false;
        if(apply && panelSize!=proposedPanelSize) CommitPanelResize();
        SetResizeHover(ResizeHit(PointToClient(System.Windows.Forms.Cursor.Position)));
        if(!shuttingDown) Invalidate();
    }
    void CommitPanelResize() {
        var host=DesktopHost();
        if(host==IntPtr.Zero || GetParent(Handle)!=host || Screen.PrimaryScreen.WorkingArea!=resizeWork) return;
        var target=PanelScreenBounds(proposedPanelSize,resizeStart.Right,resizeStart.Top);
        int blocked;
        int result=CheckCorner(new Edges(target),new Edges(resizeWork),1,out blocked);
        if(result<0 || blocked>0) {
            Notify(result==1?"扩展区域有自动排列的桌面图标，尺寸已保留。":"扩展区域暂时无法腾空，尺寸已保留。");
            return;
        }
        var oldPreferred=preferredPanelSize;
        var oldSize=panelSize;
        int oldNotesBase=preferredNotebookHeight,oldNotesHeight=notebookWindowHeight;
        bool oldCompact=notebookCompact;
        int oldScroll=scroll;
        var oldPositions=items.Select(i=>i.Position).ToArray();
        var transition=PreparePanelResizeMotion();
        bool staged=composition && Visible && maskVisible==true;
        if(!staged && !MovePanel(target,host)) {
            if(transition!=null) transition.Dispose();
            Notify("暂时无法调整 Orbit 尺寸。"); return;
        }
        panelResizeCommit=panelPlacementPending=staged;
        panelPlacementBounds=target;
        try {
            preferredPanelSize=new Size(proposedPanelSize.Width,notebookOpen?oldPreferred.Height:proposedPanelSize.Height);
            if(notebookOpen) {
                notebookWindowHeight=proposedPanelSize.Height;
                if(proposedPanelSize.Height!=oldSize.Height) { preferredNotebookHeight=proposedPanelSize.Height; notebookCompact=false; }
            }
            UsePanelSize(proposedPanelSize);
            List<NoteEntry> collapsedNotes=notebookOpen && proposedPanelSize.Height<oldSize.Height
                ?CollapseOverflowingNotes(proposedPanelSize.Height):null;
            if(!Save()) {
                preferredPanelSize=oldPreferred;
                preferredNotebookHeight=oldNotesBase; notebookWindowHeight=oldNotesHeight; notebookCompact=oldCompact;
                panelSize=oldSize; panelPlacementPending=false;
                if(collapsedNotes!=null) foreach(var note in collapsedNotes) {
                    note.Expanded=true; note.Reveal=1; UpdateNoteAccessibility(note);
                }
                for(int i=0;i<oldPositions.Length;i++) items[i].Position=oldPositions[i];
                if(!staged) MovePanel(resizeStart,host);
                scroll=oldScroll;
                RefreshItemLayout();
                if(transition!=null) { transition.Dispose(); transition=null; }
            } else {
                CancelEmptyNoteRecall();
                if(collapsedNotes!=null && collapsedNotes.Count>0) {
                    notebookDirty=true;
                    FlushNotebook();
                }
            }
            UpdateMask(true);
            var before=transition; transition=null;
            StartPanelResizeMotion(before,target,host);
            // Publish geometry and its first complete frame together, including the no-animation path.
            if(panelPlacementPending) PaintLayeredPanel();
            if(panelPlacementPending) {
                panelPlacementPending=false;
                MovePanel(PanelScreenBounds(panelSize,resizeStart.Right,resizeStart.Top),host);
                ReleasePanelSurface();
            }
        } finally {
            if(transition!=null) transition.Dispose();
            panelResizeCommit=panelPlacementPending=false;
            UpdateMask(!obstructed);
            SyncNotebookEditor();
            Invalidate();
        }
    }
    List<NoteEntry> CollapseOverflowingNotes(int height) {
        if(notebookLoadFailed || notes.Count==0) return null;
        float available=Math.Max(0,height-NoteListTop-NoteBottomInset);
        float total=NotesContentHeight(true);
        if(total<=available) return null;
        List<NoteEntry> collapsed=null;
        for(int i=notes.Count-1;i>=0 && total>available;i--) {
            var note=notes[i];
            if(note.Removing || !note.Expanded) continue;
            note.Expanded=false;
            note.Reveal=0;
            if(note.TitleInput.Focused || note.Editor.Focused) ActiveControl=addNoteButton;
            UpdateNoteAccessibility(note);
            total-=NoteBodyHeight(note);
            if(collapsed==null) collapsed=new List<NoteEntry>();
            collapsed.Add(note);
        }
        if(collapsed!=null) SyncNotebookEditor();
        return collapsed;
    }
    void DrawResizeGrips(Graphics g,RectangleF face) {
        float x=face.Left+3.5f,y=(Header+face.Bottom)*.5f;
        using(var grip=new Pen(Alpha(Muted,(resizeHover&ResizeEdge.Left)!=0?.8f:.32f),1) {
            StartCap=LineCap.Round,EndCap=LineCap.Round
        }) {
            for(int i=-1;i<=1;i++) g.DrawLine(grip,x,y+i*4-1,x,y+i*4+1);
            grip.Color=Alpha(Muted,(resizeHover&ResizeEdge.Bottom)!=0?.8f:.32f);
            x=(face.Left+face.Right)*.5f; y=face.Bottom-3.5f;
            for(int i=-1;i<=1;i++) g.DrawLine(grip,x+i*4-1,y,x+i*4+1,y);
        }
    }

    sealed class ResizeGuide : NativeWindow,IDisposable
    {
        readonly IntPtr desktop;
        CapsuleLayer layer;
        public ResizeGuide(IntPtr desktop,Color stroke,Size capacity) {
            this.desktop=desktop;
            CreateHandle(new CreateParams {
                Parent=desktop,Caption="Orbit 尺寸预览",
                Style=0x48000000,ExStyle=Layered|0x08000020
            });
            layer=new CapsuleLayer(capacity);
            if(layer.Available) layer.Graphics.Clear(Alpha(stroke,.92f));
        }
        public void Place(Rectangle bounds) {
            var location=bounds.Location;
            if(!ScreenToClient(desktop,ref location)) return;
            if(layer==null || !layer.Available) return;
            SetWindowPos(Handle,IntPtr.Zero,location.X,location.Y,bounds.Width,bounds.Height,0x0050);
            layer.PresentViewport(Handle,bounds.Size);
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==0x000f) { ValidateRect(m.HWnd,IntPtr.Zero); return; }
            if(m.Msg==0x0084) { m.Result=new IntPtr(-1); return; }
            base.WndProc(ref m);
        }
        public void Dispose() {
            DestroyHandle();
            if(layer!=null) { layer.Dispose(); layer=null; }
        }
    }
}
