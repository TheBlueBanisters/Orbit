using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Xml.Linq;

sealed partial class Shelf
{
    const float NoteRowHeight=38, NoteListTop=64, NoteBottomInset=45, NoteGap=12;
    const float NoteStarInset=16, NoteTitleInset=28;
    readonly List<NoteEntry> notes=new List<NoteEntry>();
    readonly Timer notebookMotion=new Timer { Interval=15 };
    readonly Timer notebookSave=new Timer { Interval=400 };
    readonly Timer noteLayoutMotion=new Timer { Interval=15 };
    readonly Timer noteFeedback=new Timer { Interval=1100 };
    readonly Stopwatch notebookClock=new Stopwatch(),noteLayoutClock=new Stopwatch();
    NotebookAction flipButton,addNoteButton;
    NoteEntry pendingNoteFocus;
    Font notebookFont,noteTitleFont;
    Bitmap notebookFront,notebookBack,flipChrome;
    float notebookScale,notebookFace,flipFrom,noteHeightFrom,noteHeightTo;
    int noteScroll,noteScrollFrom,noteScrollTo,notebookWindowHeight;
    bool notebookCompact,notebookOpen,notebookDirty,notebookFineTimer,arrangingNotes,notebookLoadFailed,notebookRecovered,notebookSyncPending;
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint period);

    string NotebookFile { get { return Path.Combine(Path.GetDirectoryName(file),"notes.xml"); } }
    string LegacyNotebookFile { get { return Path.Combine(Path.GetDirectoryName(file),"notes.txt"); } }
    bool NotebookActive { get { return notebookOpen || notebookMotion.Enabled; } }
    Color NotebookInk { get { return ThemeColor(0xe7f0f4,0x302c26); } }
    Color NotebookCueInk { get { return ThemeColor(0x9bb2bf,0x846f4f); } }
    RectangleF NoteViewport { get { return RectangleF.FromLTRB(18,NoteListTop,PanelWidth-18,PanelHeight-NoteBottomInset); } }

    void InitializeNotebook() {
        InitializePanelResizeMotion();
        flipButton=new NotebookAction(this,"翻转暂存区与 Notes",delegate { FlipNotebook(); }) { TabIndex=0 };
        addNoteButton=new NotebookAction(this,"新建笔记条目",AddNote) { Visible=false,TabIndex=1,AccessibleName="创建新日志" };
        Controls.Add(flipButton); Controls.Add(addNoteButton);
        LoadNotebook();
        notebookSave.Tick+=delegate { FlushNotebook(); };
        notebookMotion.Tick+=delegate { AdvanceNotebookFlip(); };
        noteLayoutMotion.Tick+=delegate { AdvanceNoteLayout(); };
        noteFeedback.Tick+=delegate {
            noteFeedback.Stop();
            foreach(var note in notes) { note.Copied=false; note.Copy.AccessibleDescription=null; }
            Invalidate();
        };
        SyncNotebookEditor();
    }
    void LoadNotebook() {
        try {
            if(File.Exists(NotebookFile)) {
                XElement root;
                try { root=XElement.Load(NotebookFile); }
                catch {
                    if(!File.Exists(NotebookFile+".bak")) throw;
                    root=XElement.Load(NotebookFile+".bak");
                    notebookDirty=notebookRecovered=true;
                    loadError="记事条目已从上次备份恢复。";
                }
                if(root.Name!="notes") throw new InvalidDataException("条目文件格式无效");
                ReadDeletedNote(root);
                foreach(var node in root.Elements("note")) {
                    var entry=new NoteEntry((string)node.Attribute("id")??Guid.NewGuid().ToString("N"),
                        (string)node.Element("title")??"", (string)node.Element("text")??"",
                        (bool?)node.Attribute("expanded")??false,(int?)node.Attribute("tone")??-1);
                    AttachNote(entry);
                }
            } else {
                string legacy=File.Exists(LegacyNotebookFile)?File.ReadAllText(LegacyNotebookFile):"";
                AttachNote(new NoteEntry(Guid.NewGuid().ToString("N"),
                    string.IsNullOrEmpty(legacy)?"":"随手记",legacy,true));
                notebookDirty=true;
            }
            if(notebookDirty) notebookSave.Start();
        } catch(Exception ex) {
            notebookLoadFailed=true;
            loadError="读取记事条目失败："+ex.Message;
            addNoteButton.Enabled=false;
            foreach(var note in notes) { note.TitleInput.ReadOnly=true; note.Editor.ReadOnly=true; }
        }
    }
    static string NoteText(string value) { return value.Replace("\r\n","\n").Replace('\r','\n'); }
    void AttachNote(NoteEntry note) {
        if(note.ToneIndex<0) note.ToneIndex=notes.Count==0?0:(notes[notes.Count-1].ToneIndex+1)%NoteNightAccents.Length;
        else note.ToneIndex%=NoteNightAccents.Length;
        note.TitleInput=new NotebookEditor(this,false) { Text=note.Title,AccessibleName="条目标题",MaxLength=160,Font=noteTitleFont??Font };
        note.Editor=new NotebookEditor(this,true) { Text=NoteText(note.Text).Replace("\n","\r\n"),AccessibleName="条目正文",Font=notebookFont??Font };
        note.Copy=new NotebookAction(this,"复制条目正文",delegate { CopyNote(note); });
        note.Toggle=new NotebookAction(this,note.Expanded?"折叠条目":"展开条目",delegate { ToggleNote(note); });
        note.TitleInput.TextChanged+=delegate {
            ResetNoteTaps();
            note.Title=note.TitleInput.Text;
            UpdateNoteAccessibility(note);
            note.Copy.Enabled=note.Text.Length>0 || note.Title.Length>0;
            MarkNotebookDirty();
        };
        note.Editor.TextChanged+=delegate {
            ResetNoteTaps();
            note.Text=NoteText(note.Editor.Text);
            note.MeasureDirty=true;
            MarkNotebookDirty();
            if(notebookOpen && !notebookMotion.Enabled) RequestNoteLayout();
        };
        note.TitleInput.GotFocus+=delegate { RevealNote(note); };
        note.Editor.GotFocus+=delegate { RevealNote(note); };
        note.Copy.GotFocus+=delegate { RevealNote(note); };
        note.Toggle.GotFocus+=delegate { RevealNote(note); };
        AttachNoteTapGesture(note,note.TitleInput);
        AttachNoteTapGesture(note,note.Editor);
        AttachNoteHover(note);
        UpdateNoteAccessibility(note);
        notes.Add(note);
        Controls.AddRange(new Control[]{note.TitleInput,note.Editor,note.Copy,note.Toggle});
    }
    void MarkNotebookDirty() {
        if(notebookLoadFailed) return;
        notebookDirty=true;
        notebookSave.Stop(); notebookSave.Start();
        Invalidate();
    }
    bool FlushNotebook() {
        notebookSave.Stop();
        if(!notebookDirty || notebookLoadFailed) return true;
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(NotebookFile));
            var root=new XElement("notes",new XAttribute("version",1),
                notes.Where(note=>!note.Removing).Select(NoteElement),
                DeletedNoteElements());
            root.Save(NotebookFile+".tmp");
            if(File.Exists(NotebookFile)) File.Replace(NotebookFile+".tmp",NotebookFile,notebookRecovered?null:NotebookFile+".bak");
            else File.Move(NotebookFile+".tmp",NotebookFile);
            notebookDirty=notebookRecovered=false;
            return true;
        } catch(Exception ex) {
            Notify("保存记事条目失败："+ex.Message);
            return false;
        }
    }
    void AddNote() {
        if(notebookLoadFailed || notebookMotion.Enabled) return;
        ResetNoteTaps();
        var note=new NoteEntry(Guid.NewGuid().ToString("N"),"","",true);
        note.Reveal=0;
        AttachNote(note);
        MarkNotebookDirty();
        pendingNoteFocus=note;
        RequestNoteLayout();
    }
    void CopyNote(NoteEntry note) {
        ResetNoteTaps();
        string value=string.IsNullOrEmpty(note.Text)?note.Title:note.Text;
        if(string.IsNullOrEmpty(value)) return;
        try {
            Clipboard.SetText(value,TextDataFormat.UnicodeText);
            note.Copied=true;
            noteFeedback.Stop(); noteFeedback.Start();
            note.Copy.AccessibleDescription="已复制";
            Invalidate();
        } catch(ExternalException) { Notify("剪贴板正忙，请再试一次。"); }
    }
    void ToggleNote(NoteEntry note) {
        if(notebookMotion.Enabled || note.Removing) return;
        ResetNoteTaps();
        note.Expanded=!note.Expanded;
        UpdateNoteAccessibility(note);
        if(!note.Expanded && note.Editor.Focused) note.Toggle.Focus();
        MarkNotebookDirty();
        RequestNoteLayout();
    }
    float NoteBodyHeight(NoteEntry note) {
        if(note.MeasureDirty) {
            float lines=Math.Max(3,note.Editor.GetLineFromCharIndex(note.Editor.TextLength)+1);
            note.BodyHeight=Math.Min(228,Math.Max(98,lines*note.Editor.Font.GetHeight()/scale+14));
            note.MeasureDirty=false;
        }
        return note.BodyHeight;
    }
    float NotesContentHeight(bool target) {
        float height=0;
        foreach(var note in notes) height+=NoteExtent(note,target);
        return height;
    }
    int NotebookBaseHeight {
        get {
            var area=Screen.PrimaryScreen.WorkingArea;
            int gap=(int)Math.Round(12*GetDpiForWindow(Handle)/96f-(composition?ShadowInset*scale:0));
            return FitPanelSize(new Size(preferredPanelSize.Width,preferredNotebookHeight),area,gap).Height;
        }
    }
    int DesiredNotebookHeight() {
        if(!notebookOpen) {
            var area=Screen.PrimaryScreen.WorkingArea;
            int gap=(int)Math.Round(12*GetDpiForWindow(Handle)/96f-(composition?ShadowInset*scale:0));
            return FitPanelSize(preferredPanelSize,area,gap).Height;
        }
        int baseline=NotebookBaseHeight;
        var screen=Screen.PrimaryScreen.WorkingArea;
        int maximum=(int)Math.Floor((screen.Bottom-RectangleToScreen(ClientRectangle).Top-12*scale)/scale);
        int required=(int)Math.Ceiling(NoteListTop+NotesContentHeight(true)+NoteBottomInset);
        // A returning meteor reserves its row until ReleaseNoteSpace marks it ready.
        if(compactNotebookPending) return Math.Min(PanelHeight,Math.Max(MinimumPanelHeight,required));
        return Math.Max(notebookCompact?MinimumPanelHeight:baseline,Math.Min(maximum,required));
    }
    int NotebookPanelHeight(int baseline) {
        if(notebookMotion.Enabled || noteLayoutMotion.Enabled || panelResizeFrames.Enabled) return PanelHeight;
        if(notebookOpen) return Math.Max(MinimumPanelHeight,notebookWindowHeight>0?notebookWindowHeight:NotebookBaseHeight);
        return baseline;
    }
    void RequestNoteLayout(bool restoreHeight=false) {
        if(panelResizeFrames.Enabled) FinishPanelResizeMotion();
        if(arrangingNotes || notebookMotion.Enabled || resizing!=ResizeEdge.None) return;
        int desired=DesiredNotebookHeight();
        if(restoreHeight && notebookOpen && notebookWindowHeight>0) {
            int room=(int)Math.Floor((Screen.PrimaryScreen.WorkingArea.Bottom-RectangleToScreen(ClientRectangle).Top-12*scale)/scale);
            desired=Math.Max(MinimumPanelHeight,Math.Min(room,notebookWindowHeight));
        }
        if(desired>PanelHeight) {
            var area=RectangleToScreen(ClientRectangle);
            var target=new Rectangle(area.Location,new Size(Width,(int)Math.Round(desired*scale)));
            int blocked;
            if(CheckCorner(new Edges(target),new Edges(Screen.PrimaryScreen.WorkingArea),1,out blocked)<0 || blocked>0)
                desired=PanelHeight;
        }
        if(desired==PanelHeight && notes.All(note=>note.Reveal==(note.Expanded?1:0) && note.Removal==note.RemovalTarget)) {
            StopNoteMotion();
            if(notebookOpen) notebookWindowHeight=PanelHeight;
            SyncNotebookEditor();
            Invalidate();
            return;
        }
        foreach(var note in notes) { note.From=note.Reveal; note.RemovalFrom=note.Removal; }
        noteHeightFrom=PanelHeight; noteHeightTo=desired;
        int scrollLimit=Math.Max(0,(int)Math.Ceiling(NotesContentHeight(true)-Math.Max(1,desired-NoteListTop-NoteBottomInset)));
        noteScrollFrom=noteScroll;
        noteScrollTo=Math.Min(noteScroll,scrollLimit);
        if(!SystemInformation.IsMenuAnimationEnabled || !composition || !Visible || maskVisible!=true || drawerOpen ||
            !CanBufferPanelMotion(PanelWidth,Math.Max(PanelHeight,desired)) || notes.Any(note=>note.Editor.Focused)) {
            FinishNoteLayout();
            return;
        }
        try { PrepareNoteMotion(); }
        catch(OutOfMemoryException) { StopNoteMotion(); }
        catch(ExternalException) { StopNoteMotion(); }
        if(noteMotionLayer==null) { FinishNoteLayout(); return; }
        noteScrollFrom=noteScroll;
        noteScrollTo=Math.Min(noteScrollTo,noteScroll);
        noteLayoutClock.Restart();
        noteLayoutMotion.Start();
        noteLayoutFineTimer=timeBeginPeriod(1)==0;
        HideNoteEditors();
    }
    void AdvanceNoteLayout() {
        float t=Fraction(noteLayoutClock.ElapsedMilliseconds/240f);
        float eased=1-(float)Math.Pow(1-t,3);
        foreach(var note in notes) {
            note.Reveal=Mix(note.From,note.Expanded?1:0,eased);
            note.Removal=Mix(note.RemovalFrom,note.RemovalTarget,eased);
        }
        noteScroll=(int)Math.Round(Mix(noteScrollFrom,noteScrollTo,eased));
        ResizeNotebookWindow((int)Math.Round(Mix(noteHeightFrom,noteHeightTo,eased)));
        UpdateNoteMotionRows();
        PaintLayeredPanel();
        if(t>=1) FinishNoteLayout();
    }
    void FinishNoteLayout() {
        StopNoteMotion();
        noteScroll=noteScrollTo;
        foreach(var note in notes) note.Reveal=note.Expanded?1:0;
        RemoveFinishedNotes();
        ResizeNotebookWindow((int)Math.Round(noteHeightTo));
        SyncNotebookEditor();
        RestoreNoteMotionFocus();
        if(pendingNoteFocus!=null && notebookOpen) {
            var note=pendingNoteFocus;
            pendingNoteFocus=null;
            RevealNote(note);
            note.TitleInput.Focus();
        }
        Invalidate();
        QueueEmptyNoteRecall();
    }
    void ResizeNotebookWindow(int height) {
        if(height<=0) return;
        if(notebookOpen) notebookWindowHeight=height;
        if(PanelHeight==height || !IsHandleCreated) return;
        var current=RectangleToScreen(ClientRectangle);
        var next=new Rectangle(current.Location,new Size(Width,(int)Math.Round(height*scale)));
        if(!MovePanel(next,GetParent(Handle))) return;
        if(noteLayoutMotion.Enabled) panelSize=new Size(PanelWidth,height);
        else {
            UsePanelSize(new Size(PanelWidth,height));
            UpdateMask(!obstructed);
        }
    }
    void ScrollNotes(int delta) {
        if(notebookMotion.Enabled) return;
        if(noteLayoutMotion.Enabled) FinishNoteLayout();
        foreach(var flight in noteRestores.ToArray()) flight.Cancel();
        ResetNoteTaps();
        int page=Math.Max(1,(int)NoteViewport.Height);
        int maximum=Math.Max(0,(int)Math.Ceiling(NotesContentHeight(false))-page);
        int next=Math.Max(0,Math.Min(maximum,noteScroll-delta/3));
        if(noteScroll==next) return;
        var viewport=NotePixels(NoteViewport);
        foreach(var note in notes) {
            var focused=note.Editor.Focused?note.Editor:note.TitleInput.Focused?note.TitleInput:null;
            if(focused==null) continue;
            var target=focused.Bounds;
            target.Offset(0,-(int)Math.Round((next-noteScroll)*scale));
            if(!viewport.IntersectsWith(target)) ActiveControl=addNoteButton;
        }
        noteScroll=next;
        SyncNotebookEditor();
        Invalidate();
    }
    void RevealNote(NoteEntry note) {
        if(arrangingNotes || !notebookOpen || notebookMotion.Enabled) return;
        float top=0;
        foreach(var entry in notes) {
            if(entry==note) break;
            top+=NoteExtent(entry,false);
        }
        float bottom=top+NoteRowHeight+(note.Expanded?Math.Min(NoteBodyHeight(note),NoteViewport.Height-NoteRowHeight):0);
        int prior=noteScroll;
        if(top<noteScroll) noteScroll=(int)top;
        else if(bottom>noteScroll+NoteViewport.Height) noteScroll=(int)Math.Ceiling(bottom-NoteViewport.Height);
        if(prior!=noteScroll) { SyncNotebookEditor(); Invalidate(); }
    }
    void DisposeNotebook() {
        DisposePanelResizeMotion();
        StopNotebookFlip();
        StopNoteMotion();
        ReleaseNotebookFade();
        CancelEmptyNoteRecall();
        foreach(var flight in noteReturns.ToArray()) flight.Dispose();
        noteReturns.Clear();
        foreach(var flight in noteRestores.ToArray()) flight.Dispose();
        noteRestores.Clear();
        notebookMotion.Dispose(); notebookSave.Dispose(); noteLayoutMotion.Dispose(); noteFeedback.Dispose();
        foreach(var note in notes) note.Dispose();
        if(flipButton!=null) flipButton.Dispose();
        if(addNoteButton!=null) addNoteButton.Dispose();
        if(notebookFont!=null) notebookFont.Dispose();
        if(noteTitleFont!=null) noteTitleFont.Dispose();
    }
    void FlipNotebook() {
        FinishPanelResizeMotion();
        if(shuttingDown || resizing!=ResizeEdge.None || held!=null || exporting!=null || dragging) return;
        if(noteLayoutMotion.Enabled) FinishNoteLayout();
        foreach(var flight in noteRestores.ToArray()) flight.Cancel();
        ResetNoteTaps();
        if(notebookOpen) notebookWindowHeight=PanelHeight;
        notebookOpen=!notebookOpen;
        if(!notebookOpen) FlushNotebook();
        SetDrawer(false);
        tip.Hide(this); tip.SetToolTip(this,null);
        if(ContainsFocus) ActiveControl=flipButton;
        Cursor=Cursors.Default; System.Windows.Forms.Cursor.Current=Cursor;
        if(!SystemInformation.IsMenuAnimationEnabled || !composition || !CanBufferPanelMotion()) { FinishNotebookFlip(); return; }
        flipFrom=notebookFace;
        if(!notebookMotion.Enabled) {
            notebookFineTimer=timeBeginPeriod(1)==0;
            notebookMotion.Start();
            SyncNotebookEditor();
            try {
                notebookFront=CaptureNotebookFace(false);
                notebookBack=CaptureNotebookFace(true);
                flipChrome=CaptureNotebookChrome();
            } catch(OutOfMemoryException) { FinishNotebookFlip(); return; }
              catch(ExternalException) { FinishNotebookFlip(); return; }
        }
        notebookClock.Restart();
        AdvanceNotebookFlip();
    }
    Bitmap CaptureNotebookFace(bool back) {
        var image=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb);
        try {
            using(var g=Graphics.FromImage(image)) {
                SatelliteLook.Setup(g,scale);
                g.SetClip(new RectangleF(ShadowInset,Header+1,PanelWidth-2*ShadowInset,PanelHeight-Header-ShadowInset-1));
                if(back) DrawNotebook(g,PanelFace(true),true,false,false);
                else DrawContents(g,false);
            }
            return image;
        } catch { image.Dispose(); throw; }
    }
    void AdvanceNotebookFlip() {
        if(!composition || !Visible || maskVisible!=true || notebookFront==null || notebookFront.Size!=ClientSize) {
            FinishNotebookFlip();
            return;
        }
        float target=notebookOpen?1:0;
        float duration=Mix(150,390,Math.Abs(target-flipFrom));
        float t=Fraction(notebookClock.ElapsedMilliseconds/duration);
        if(t>=1) { FinishNotebookFlip(); return; }
        notebookFace=Mix(flipFrom,target,Smooth(t));
        PaintLayeredPanel();
    }
    bool PresentNotebookFlip() {
        var g=panelLayer.Graphics;
        g.ResetTransform(); g.ResetClip();
        g.CompositingMode=CompositingMode.SourceCopy;
        g.DrawImageUnscaled(flipChrome,Point.Empty);
        g.CompositingMode=CompositingMode.SourceOver;
        SatelliteLook.Setup(g,scale);
        DrawAnimatedHeaderGlyphs(g,HeaderCenter(ShadowInset));
        PaintNotebookBackdrop(g,PanelFace(true),true,notebookFace);
        g.ResetTransform();
        g.InterpolationMode=InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode=PixelOffsetMode.Half;
        var body=PanelPixels(RectangleF.FromLTRB(ShadowInset+1,Header+1,PanelWidth-ShadowInset-1,PanelHeight-ShadowInset-1));
        g.SetClip(body);
        float outgoing=Smooth(Fraction(notebookFace/.58f));
        float incoming=Smooth(Fraction((notebookFace-.32f)/.68f));
        PaintNotebookPlane(g,notebookFront,body,outgoing,1-outgoing,false);
        PaintNotebookPlane(g,notebookBack,body,1-incoming,incoming,true);
        g.ResetClip(); SatelliteLook.Setup(g,scale);
        DrawNotebookFooter(g,incoming);
        return panelLayer.Present(Handle,ClientRectangle);
    }
    static void PaintNotebookPlane(Graphics g,Bitmap image,Rectangle body,float depth,float opacity,bool incoming) {
        if(opacity<=.002f) return;
        float height=body.Height*(.55f+.45f*(float)Math.Cos(depth*1.13f));
        float inset=body.Width*.018f*depth;
        float lean=body.Width*.009f*depth*(incoming?-1:1);
        float top=body.Top+(body.Height-height)*.5f+(incoming?7:-5)*depth;
        using(var attrs=new ImageAttributes()) {
            attrs.SetColorMatrix(new ColorMatrix { Matrix33=opacity });
            g.DrawImage(image,new[]{new PointF(body.Left+inset+lean,top),new PointF(body.Right-inset+lean,top),
                new PointF(body.Left+inset-lean,top+height)},body,GraphicsUnit.Pixel,attrs);
        }
    }
    void StopNotebookFlip() {
        notebookMotion.Stop();
        if(notebookFineTimer) { timeEndPeriod(1); notebookFineTimer=false; }
        if(notebookFront!=null) { notebookFront.Dispose(); notebookFront=null; }
        if(notebookBack!=null) { notebookBack.Dispose(); notebookBack=null; }
        if(flipChrome!=null) { flipChrome.Dispose(); flipChrome=null; }
    }
    void FinishNotebookFlip() {
        StopNotebookFlip();
        notebookFace=notebookOpen?1:0;
        SyncNotebookEditor();
        if(!notebookOpen) ReleaseIdleResources(false);
        Cursor=Cursors.Default;
        if(WindowFromPoint(System.Windows.Forms.Cursor.Position)==Handle) System.Windows.Forms.Cursor.Current=Cursor;
        RequestNoteLayout(notebookOpen);
        Invalidate();
        QueueEmptyNoteRecall();
    }
    RectangleF FlipButtonBounds(float mid) {
        return new RectangleF(PanelWidth-116.5f,mid-15,31,30);
    }
    void SyncNotebookEditor() {
        if(flipButton==null || shuttingDown || Disposing || IsDisposed || flipButton.IsDisposed || noteLayoutMotion.Enabled || panelResizeFrames.Enabled) return;
        if(arrangingNotes) { notebookSyncPending=true; return; }
        arrangingNotes=true;
        SuspendLayout();
        try {
            flipButton.Bounds=PanelPixels(FlipButtonBounds(HeaderCenter(composition?ShadowInset:0)));
            bool visible=Visible && maskVisible==true;
            flipButton.Visible=visible && !panelResizeCommit;
            flipButton.AccessibleDescription=notebookOpen?"当前显示 Notes":"当前显示暂存区";
            bool show=visible && notebookOpen && !notebookMotion.Enabled && !drawerOpen && !panelResizeCommit;
            addNoteButton.Visible=show;
            addNoteButton.Bounds=NotePixels(NoteAddBounds);
            if(notebookScale!=scale || notebookFont==null) {
                var body=notebookFont;
                var title=noteTitleFont;
                notebookScale=scale;
                notebookFont=SatelliteLook.MakeTitleFont(14*scale);
                noteTitleFont=SatelliteLook.MakeStatusFont(13.5f*scale,FontStyle.Bold);
                foreach(var note in notes) { note.TitleInput.Font=noteTitleFont; note.Editor.Font=notebookFont; note.MeasureDirty=true; }
                if(body!=null) body.Dispose();
                if(title!=null) title.Dispose();
            }
            int bodyWidth=(int)Math.Round((PanelWidth-67)*scale);
            foreach(var note in notes) if(note.Editor.Width!=bodyWidth) { note.Editor.Width=bodyWidth; note.MeasureDirty=true; }
            var viewport=PanelPixels(NoteViewport);
            int maximum=Math.Max(0,(int)Math.Ceiling(NotesContentHeight(false)-NoteViewport.Height));
            noteScroll=Math.Max(0,Math.Min(noteScroll,maximum));
            float y=NoteListTop-noteScroll;
            int tab=2;
            foreach(var note in notes) {
                float body=NoteBodyHeight(note);
                note.Row=new RectangleF(18,y,PanelWidth-36,NoteRowHeight);
                int titleHeight=note.TitleInput.PreferredHeight;
                note.TitleInput.Bounds=new Rectangle((int)Math.Round((note.Row.Left+NoteTitleInset)*scale),
                    (int)Math.Round(NoteHeaderCenter(note.Row)*scale)-titleHeight/2,
                    (int)Math.Round((note.Row.Width-NoteTitleInset-75)*scale),titleHeight);
                note.Copy.Bounds=NotePixels(NoteActionBounds(note.Row,true));
                note.Toggle.Bounds=NotePixels(NoteActionBounds(note.Row,false));
                note.Editor.Bounds=NotePixels(new RectangleF(31,y+NoteRowHeight+3,PanelWidth-67,body-14));
                note.TitleInput.SetInk(NotebookInk,composition);
                note.Editor.SetInk(NotebookInk,composition);
                foreach(var control in new Control[]{note.TitleInput,note.Copy,note.Toggle}) {
                    control.TabIndex=tab++;
                    bool active=show && !note.Removing && !note.Restoring && (control!=note.TitleInput || (note.Expanded && note.Reveal>=.995f));
                    SetNoteVisibility(control,active,viewport);
                }
                note.Editor.TabIndex=tab++;
                note.TitleInput.ReadOnly=notebookLoadFailed || !note.Expanded || note.Removing || note.Restoring;
                note.TitleInput.TabStop=note.Expanded && !note.Removing && !note.Restoring;
                note.Editor.SetLayerVisible(show && !note.Removing && !note.Restoring && note.Expanded && note.Reveal>=.995f,viewport);
                note.Copy.Enabled=note.Text.Length>0 || note.Title.Length>0;
                if(!notebookMotion.Enabled && !panelResizeCommit) {
                    if(!show || !NoteCardBounds(note).IntersectsWith(NoteViewport)) {
                        note.TitleInput.ReleasePrintedText(); note.Editor.ReleasePrintedText();
                    } else if(note.Reveal<=0) note.Editor.ReleasePrintedText();
                }
                y+=NoteExtent(note,false);
            }
        } finally {
            ResumeLayout(false);
            arrangingNotes=false;
            if(notebookSyncPending) {
                notebookSyncPending=false;
                if(!shuttingDown && !Disposing && IsHandleCreated)
                    BeginInvoke(new Action(delegate { SyncNotebookEditor(); Invalidate(); }));
            }
        }
    }
    static float NoteHeaderCenter(RectangleF row) { return row.Top+NoteRowHeight*.5f; }
    static RectangleF NoteActionBounds(RectangleF row,bool copy) {
        return new RectangleF(row.Right-(copy?62:31),NoteHeaderCenter(row)-13.5f,27,27);
    }
    Rectangle NotePixels(RectangleF box) {
        return Rectangle.FromLTRB((int)Math.Round(box.Left*scale),(int)Math.Round(box.Top*scale),
            (int)Math.Round(box.Right*scale),(int)Math.Round(box.Bottom*scale));
    }
    static void SetNoteVisibility(Control control,bool show,Rectangle viewport) {
        var intersection=Rectangle.Intersect(control.Bounds,viewport);
        bool visible=show && !intersection.IsEmpty;
        if(visible) {
            intersection.Offset(-control.Left,-control.Top);
            bool clipped=intersection.Size!=control.Size;
            if(clipped || control.Region!=null) {
                var previous=control.Region;
                control.Region=clipped?new Region(intersection):null;
                if(previous!=null) previous.Dispose();
            }
        }
        control.Visible=visible;
    }
    void DrawFlipButton(Graphics g,float mid,bool drawGlyph=true) {
        var box=FlipButtonBounds(mid);
        DrawHeaderActionPlate(g,box,flipButton.Hover || flipButton.FocusVisible,flipButton.Pressed);
        if(drawGlyph) DrawFlipButtonGlyph(g,mid);
        if(flipButton.FocusVisible) DrawNotebookFocus(g,box,HeaderAccent);
    }
    void DrawFlipButtonGlyph(Graphics g,float mid) {
        var state=g.Save();
        var center=Center(FlipButtonBounds(mid));
        g.TranslateTransform(center.X,center.Y);
        float angle=(float)(HeaderAnimationSeconds*22%360);
        g.RotateTransform(angle);
        foreach(float width in HeaderStrokeWidths)
        using(var pen=new Pen(width>2?Alpha(HeaderGlow,Mix(.17f,.13f,daylight)):HeaderAccent,width) {
            StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round
        }) {
            const float radius=7.4f;
            for(int i=0;i<2;i++) {
                var arrow=g.Save();
                g.RotateTransform(180*i);
                g.DrawArc(pen,-radius,-radius,2*radius,2*radius,-135,135);
                g.DrawLine(pen,radius,0,radius+1.35f,-2.0f);
                g.Restore(arrow);
            }
        }
        g.Restore(state);
    }
    void DrawNotebookFocus(Graphics g,RectangleF box,Color? color=null) {
        box.Inflate(-1.2f,-1.2f);
        using(var path=Rounded(box,5))
        using(var rim=new Pen(Alpha(color??Ice,.7f),1)) g.DrawPath(rim,path);
    }
    void DrawNotebookEmpty(Graphics g) {
        if(notebookLoadFailed || notes.Any(note=>!note.Removing)) return;
        float remaining=notes.Count==0?0:notes.Max(note=>note.Removal);
        float opacity=1-Smooth(Fraction(remaining));
        if(opacity<=0) return;
        var center=Center(NoteViewport);
        float x=center.X,y=center.Y-12;
        using(var sheet=new Pen(Alpha(Muted,.67f*opacity),1.3f) {
            StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round
        }) {
            g.DrawLines(sheet,new[]{new PointF(x-11,y-8),new PointF(x-11,y+10),new PointF(x-8,y+13),
                new PointF(x+8,y+13),new PointF(x+11,y+10),new PointF(x+11,y-1)});
            g.DrawLines(sheet,new[]{new PointF(x-11,y-8),new PointF(x-8,y-12),new PointF(x,y-12)});
            g.DrawLine(sheet,x-5,y-1,x+3,y-1); g.DrawLine(sheet,x-5,y+5,x+6,y+5);
        }
        PaintNotebookStar(g,new PointF(x+9,y-9),5.1f,NoteFooterAccent,opacity,.045f);
        using(var font=SatelliteLook.MakeStatusFont(12.5f))
        using(var ink=new SolidBrush(Alpha(NoteTint(Muted,NotebookInk,.22f),.92f*opacity)))
        using(var format=new StringFormat(StringFormatFlags.NoWrap) { Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center })
            g.DrawString("还没有记录",font,ink,new RectangleF(NoteViewport.Left,center.Y+10,NoteViewport.Width,18),format);
    }
    void DrawNotebookRows(Graphics g) {
        var saved=g.Save();
        g.SetClip(NoteViewport,CombineMode.Intersect);
        foreach(var note in notes) {
            var row=note.Row;
            if(note.Removing || note.Restoring) continue;
            if(row.Top>NoteViewport.Bottom || row.Bottom+NoteBodyHeight(note)*note.Reveal<NoteViewport.Top || !g.IsVisible(NoteCardBounds(note))) continue;
            PaintNoteCard(g,note,row);
            note.TitleInput.PaintNotebook(g,scale);
            DrawNoteAction(g,note.Copy.Bounds,"copy",note.Copy.Hover || note.Copy.FocusVisible,note.Copied,note.Copy.Enabled);
            DrawNoteAction(g,note.Toggle.Bounds,"toggle",note.Toggle.Hover || note.Toggle.FocusVisible,false,true,note.Reveal);
            if(note.Reveal>.001f) {
                var clip=g.Save();
                g.SetClip(new RectangleF(row.Left,row.Bottom,row.Width,NoteBodyHeight(note)*note.Reveal),CombineMode.Intersect);
                note.Editor.PaintNotebook(g,scale);
                g.Restore(clip);
            }
            if(note.Copy.FocusVisible) DrawNotebookFocus(g,LogicalBounds(note.Copy.Bounds));
            if(note.Toggle.FocusVisible) DrawNotebookFocus(g,LogicalBounds(note.Toggle.Bounds));
        }
        if(notebookLoadFailed) TextLine(g,"暂时无法读取条目，请检查笔记文件。","Microsoft YaHei UI",12,Muted,
            new RectangleF(25,NoteListTop+12,PanelWidth-50,44),StringAlignment.Near);
        DrawNotebookEmpty(g);
        g.Restore(saved);
    }
    void DrawNotebook(Graphics g,RectangleF face,bool composed,bool effects=true,bool footer=true) {
        if(!composed) DrawNotebookClipped(g,delegate(Graphics layer) {
            DrawNotebookRows(layer);
            if(effects && notebookOpen && !drawerOpen) { AdvanceNotebookAmbient(); PaintNotebookAmbient(layer); }
        });
        else {
            DrawNotebookClipped(g,DrawNotebookRows);
            if(effects) DrawNotebookAmbient(g);
        }
        if(footer) DrawNotebookFooter(g,1,effects);
        float total=NotesContentHeight(false),page=NoteViewport.Height;
        if(total>page) {
            float length=Math.Max(16,page*page/total);
            float top=NoteViewport.Top+(page-length)*noteScroll/(total-page);
            using(var pen=new Pen(Alpha(Muted,.45f),2) { StartCap=LineCap.Round,EndCap=LineCap.Round })
                g.DrawLine(pen,PanelWidth-13,top,PanelWidth-13,top+length);
        }
    }
    RectangleF LogicalBounds(Rectangle pixels) {
        return new RectangleF(pixels.X/scale,pixels.Y/scale,pixels.Width/scale,pixels.Height/scale);
    }
    void DrawNoteAction(Graphics g,Rectangle pixels,string kind,bool hover,bool copied,bool enabled,float reveal=0) {
        var box=LogicalBounds(pixels);
        if(hover) using(var path=Rounded(box,6))
        using(var fill=new SolidBrush(Alpha(Ice,.08f))) g.FillPath(fill,path);
        var center=Center(box);
        using(var pen=new Pen(Alpha(copied?Ice:Muted,enabled?1:.3f),1.25f) {
            StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round
        }) {
            if(copied) g.DrawLines(pen,new[]{new PointF(center.X-4,center.Y),new PointF(center.X-1,center.Y+3),new PointF(center.X+5,center.Y-4)});
            else if(kind=="copy") {
                using(var front=Rounded(new RectangleF(center.X-2.5f,center.Y-3,7,8),1.6f)) g.DrawPath(pen,front);
                using(var back=new GraphicsPath()) {
                    float r=1.6f,left=center.X-5,top=center.Y-5.5f;
                    back.AddLine(center.X+1.5f,top,left+r,top);
                    back.AddArc(left,top,r*2,r*2,270,-90);
                    back.AddLine(left,top+r,left,center.Y+1.5f);
                    g.DrawPath(pen,back);
                }
            } else {
                var state=g.Save();
                g.TranslateTransform(center.X,center.Y); g.RotateTransform(180*reveal);
                g.DrawLines(pen,new[]{new PointF(-3.5f,-1.75f),new PointF(0,1.75f),new PointF(3.5f,-1.75f)});
                g.Restore(state);
            }
        }
    }
}
