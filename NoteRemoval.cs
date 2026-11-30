using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Linq;

sealed partial class Shelf
{
    sealed class DeletedNote
    {
        public string Id,Title,Text;
        public bool Expanded;
        public int Index,ToneIndex;
    }
    const int DeletedNoteLimit=2;
    readonly List<DeletedNote> deletedNotes=new List<DeletedNote>();
    NoteEntry noteTapOwner;
    Point noteTapPoint;
    readonly List<NoteReturnFlight> noteReturns=new List<NoteReturnFlight>();
    readonly List<NoteRestoreFlight> noteRestores=new List<NoteRestoreFlight>();
    readonly Queue<string> emptyNoteRecalls=new Queue<string>();
    bool emptyNotesAfterSatellites,emptyNoteRecallQueued,compactNotebookPending;
    bool CanRestoreNote { get { return deletedNotes.Count>0 && !notebookLoadFailed && !shuttingDown; } }

    static XElement NoteElement(NoteEntry note) {
        return new XElement("note",new XAttribute("id",note.Id),new XAttribute("expanded",note.Expanded),new XAttribute("tone",note.ToneIndex),
            new XElement("title",note.Title),new XElement("text",note.Text));
    }
    IEnumerable<XElement> DeletedNoteElements() {
        for(int index=deletedNotes.Count-1;index>=0;index--) {
            var note=deletedNotes[index];
            yield return new XElement(index==deletedNotes.Count-1?"lastDeleted":"previousDeleted",
                new XAttribute("index",note.Index),new XAttribute("id",note.Id),
                new XAttribute("expanded",note.Expanded),new XAttribute("tone",note.ToneIndex),
                new XElement("title",note.Title),new XElement("text",note.Text));
        }
    }
    void ReadDeletedNote(XElement root) {
        foreach(string name in new[]{"previousDeleted","lastDeleted"}) {
            var node=root.Element(name);
            if(node==null) continue;
            deletedNotes.Add(new DeletedNote {
                Id=(string)node.Attribute("id")??Guid.NewGuid().ToString("N"),
                Index=Math.Max(0,(int?)node.Attribute("index")??0),
                Expanded=(bool?)node.Attribute("expanded")??false,ToneIndex=(int?)node.Attribute("tone")??-1,
                Title=(string)node.Element("title")??"",Text=(string)node.Element("text")??""
            });
        }
    }
    float NoteExtent(NoteEntry note,bool target) {
        float reveal=target?(note.Expanded?1:0):note.Reveal;
        float amount=target?note.RemovalTarget:note.Removal;
        return (NoteRowHeight+NoteGap+NoteBodyHeight(note)*reveal)*amount;
    }
    NoteEntry NoteAt(Point logical) {
        if(!notebookOpen || notebookMotion.Enabled || drawerOpen || !NoteViewport.Contains(logical)) return null;
        return notes.FirstOrDefault(note=>!note.Removing && !note.Restoring &&
            new RectangleF(note.Row.Left,note.Row.Top,note.Row.Width,
                NoteRowHeight+NoteBodyHeight(note)*note.Reveal).Contains(logical));
    }
    void UpdateNoteAccessibility(NoteEntry note) {
        string name=string.IsNullOrWhiteSpace(note.Title)?"新条目":note.Title;
        note.Toggle.AccessibleName=(note.Expanded?"折叠 ":"展开 ")+name;
        note.Toggle.AccessibleDescription="快速点按条目四次可删除";
        note.Copy.AccessibleName="复制 "+name;
    }
    void ResetNoteTaps() {
        if(noteTapOwner!=null) noteTapOwner.DeleteTaps.Clear();
        noteTapOwner=null;
    }
    void BeginNoteTap(Point client) {
        var note=NoteAt(Logical(client));
        if(note==null) { ResetNoteTaps(); return; }
        note.TapDown=PointToScreen(client);
        note.TapDragged=false;
    }
    void AttachNoteTapGesture(NoteEntry note,Control control) {
        control.MouseDown+=delegate(object sender,MouseEventArgs e) {
            if(e.Button!=MouseButtons.Left) return;
            note.TapDown=control.PointToScreen(e.Location);
            note.TapDragged=false;
        };
        control.MouseMove+=delegate(object sender,MouseEventArgs e) {
            if((e.Button&MouseButtons.Left)==0) return;
            var point=control.PointToScreen(e.Location);
            if(Math.Abs(point.X-note.TapDown.X)+Math.Abs(point.Y-note.TapDown.Y)>8*scale) {
                note.TapDragged=true; ResetNoteTaps();
            }
        };
        control.MouseUp+=delegate(object sender,MouseEventArgs e) {
            if(e.Button==MouseButtons.Left && !note.TapDragged)
                RegisterNoteTap(PointToClient(control.PointToScreen(e.Location)));
        };
        control.KeyDown+=delegate { ResetNoteTaps(); };
    }
    bool RegisterNoteTap(Point client) {
        if(!notebookOpen || notebookMotion.Enabled || drawerOpen) return false;
        var point=Logical(client);
        var note=NoteAt(point);
        if(note==null) { ResetNoteTaps(); return false; }
        var screen=PointToScreen(client);
        if(Math.Abs(screen.X-note.TapDown.X)+Math.Abs(screen.Y-note.TapDown.Y)>8*scale) {
            ResetNoteTaps(); return false;
        }
        if(noteTapOwner!=note || Math.Abs(point.X-noteTapPoint.X)+Math.Abs(point.Y-noteTapPoint.Y)>8) {
            ResetNoteTaps();
            note.DeleteTaps.Clear();
        }
        noteTapOwner=note; noteTapPoint=point;
        if(note.DeleteTaps.Register()) {
            ResetNoteTaps();
            DeleteNote(note);
        }
        return true;
    }
    Bitmap SnapshotNote(NoteEntry note,out Rectangle screen) {
        if(composition && (panelDirty || queued || noteLayoutMotion.Enabled)) PaintLayeredPanel();
        var card=new RectangleF(note.Row.Left,note.Row.Top,note.Row.Width,
            NoteRowHeight+NoteBodyHeight(note)*note.Reveal);
        card=RectangleF.Intersect(card,NoteViewport);
        var pixels=PanelPixels(card);
        pixels.Inflate(2,2);
        pixels=Rectangle.Intersect(pixels,ClientRectangle);
        screen=RectangleToScreen(pixels);
        if(pixels.Width<=0 || pixels.Height<=0) return null;
        var layer=noteMotionLayer??panelLayer;
        if(composition && layer!=null && layer.Available) return layer.Snapshot(pixels);
        using(var rendered=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb)) {
            using(var g=Graphics.FromImage(rendered)) DrawPanel(g,false,true,true);
            return rendered.Clone(pixels,PixelFormat.Format32bppPArgb);
        }
    }
    bool DeleteNote(NoteEntry note) {
        if(notebookLoadFailed || note.Removing || note.Restoring || !notes.Contains(note)) return false;
        ResetNoteTaps();
        Rectangle bounds;
        var picture=SnapshotNote(note,out bounds);
        var previous=deletedNotes.ToArray();
        bool wasDirty=notebookDirty;
        deletedNotes.Add(new DeletedNote {
            Id=note.Id,Title=note.Title,Text=note.Text,Expanded=note.Expanded,ToneIndex=note.ToneIndex,
            Index=notes.TakeWhile(item=>item!=note).Count(item=>!item.Removing)
        });
        if(deletedNotes.Count>DeletedNoteLimit) deletedNotes.RemoveAt(0);
        note.Removing=true;
        notebookDirty=true;
        if(!FlushNotebook()) {
            note.Removing=false; deletedNotes.Clear(); deletedNotes.AddRange(previous); notebookDirty=wasDirty;
            if(picture!=null) picture.Dispose();
            return false;
        }
        if(note.TitleInput.Focused || note.Editor.Focused || note.Copy.Focused || note.Toggle.Focused)
            ActiveControl=addNoteButton;
        note.TitleInput.Visible=note.Editor.Visible=note.Copy.Visible=note.Toggle.Visible=false;
        if(pendingNoteFocus==note) pendingNoteFocus=null;
        SyncNotebookEditor();
        Invalidate();
        if(picture!=null) ReturnNote(note,picture,bounds);
        else ReleaseNoteSpace(note);
        return true;
    }
    void RemoveFinishedNotes() {
        foreach(var note in notes.Where(item=>item.Removing && item.RemovalReady).ToArray()) {
            if(noteTapOwner==note) ResetNoteTaps();
            if(pendingNoteFocus==note) pendingNoteFocus=null;
            notes.Remove(note);
            note.Dispose();
        }
    }
    void RestoreLastNote() {
        if(!CanRestoreNote) return;
        CancelEmptyNoteRecall();
        if(noteLayoutMotion.Enabled) FinishNoteLayout();
        ResetNoteTaps();
        var saved=deletedNotes[deletedNotes.Count-1];
        foreach(var placeholder in notes.Where(item=>item.Removing && item.Id==saved.Id).ToArray()) {
            notes.Remove(placeholder); placeholder.Dispose();
        }
        var restored=new NoteEntry(saved.Id,saved.Title,saved.Text,saved.Expanded,saved.ToneIndex);
        AttachNote(restored);
        notes.Remove(restored);
        notes.Insert(Math.Min(saved.Index,notes.Count),restored);
        deletedNotes.RemoveAt(deletedNotes.Count-1);
        bool wasDirty=notebookDirty;
        notebookDirty=true;
        if(!FlushNotebook()) {
            notes.Remove(restored); restored.Dispose();
            deletedNotes.Add(saved); notebookDirty=wasDirty;
            SyncNotebookEditor();
            return;
        }
        foreach(var flight in noteReturns.Where(item=>item.EntryId==saved.Id).ToArray()) flight.Cancel();
        foreach(var flight in noteRestores.ToArray()) flight.Cancel();
        bool animate=notebookOpen && Visible && maskVisible==true && SystemInformation.IsMenuAnimationEnabled && composition;
        if(!animate) {
            RequestNoteLayout();
            RevealNote(restored);
            Invalidate();
            return;
        }
        restored.Restoring=true;
        restored.RestoreExpanded=saved.Expanded;
        restored.Expanded=false;
        restored.Reveal=restored.From=0;
        restored.Removal=restored.RemovalFrom=0;
        UpdateNoteAccessibility(restored);
        float offset=0;
        foreach(var item in notes) {
            if(item==restored) break;
            if(!item.Removing) offset+=NoteExtent(item,true);
        }
        int priorScroll=noteScroll;
        if(offset<noteScroll) noteScroll=(int)offset;
        else if(offset+NoteRowHeight>noteScroll+NoteViewport.Height)
            noteScroll=(int)Math.Ceiling(offset+NoteRowHeight-NoteViewport.Height);
        if(priorScroll!=noteScroll) SyncNotebookEditor();
        var rowLogical=new RectangleF(18,NoteListTop-noteScroll+offset,PanelWidth-36,NoteRowHeight);
        var targetScreen=RectangleToScreen(PanelPixels(rowLogical));
        var accent=NoteAccent(restored);
        var launch=new NoteRestoreFlight(this,restored.Id,SatelliteOrigin(),targetScreen,scale,accent,NoteSurface);
        noteRestores.Add(launch);
        launch.Start(delegate {
            if(!shuttingDown && notes.Contains(restored)) RequestNoteLayout();
        },delegate {
            noteRestores.Remove(launch);
            if(shuttingDown || !notes.Contains(restored)) return;
            restored.Restoring=false;
            restored.Removal=restored.RemovalFrom=1;
            if(restored.RestoreExpanded) {
                restored.RestoreExpanded=false;
                restored.Expanded=true;
                UpdateNoteAccessibility(restored);
                RequestNoteLayout();
            } else {
                SyncNotebookEditor();
                Invalidate();
            }
            RevealNote(restored);
        });
    }
    void ReleaseNoteSpace(NoteEntry note) {
        if(shuttingDown || !note.Removing || note.RemovalReady || !notes.Contains(note)) return;
        note.RemovalReady=true;
        if(compactNotebookPending && NoteListTop+NotesContentHeight(true)+NoteBottomInset<=PanelHeight)
            notebookCompact=true;
        RequestNoteLayout();
    }
    void ReturnNote(NoteEntry note,Bitmap image,Rectangle bounds) {
        var accent=NoteAccent(note);
        var target=SatelliteReception(SatelliteOrigin());
        target.WaitForSatellite();
        if(!SystemInformation.IsMenuAnimationEnabled) {
            image.Dispose();
            if(!target.IsDisposed) target.Receive(accent,true,false,true);
            ReleaseNoteSpace(note);
            QueueEmptyNoteRecall();
            return;
        }
        var flight=new NoteReturnFlight(this,note.Id,image,bounds,SatelliteOrigin(),scale,accent);
        noteReturns.Add(flight);
        flight.Start(delegate(bool reached) {
            noteReturns.Remove(flight);
            if(!target.IsDisposed) target.Receive(accent,reached,false,true);
            QueueEmptyNoteRecall();
        },delegate { ReleaseNoteSpace(note); },QueueEmptyNoteRecall);
    }
    static bool IsEmptyNote(NoteEntry note) {
        return string.IsNullOrWhiteSpace(note.Title) && string.IsNullOrWhiteSpace(note.Text);
    }
    void BeginEmptyNoteRecalls() {
        if(!emptyNotesAfterSatellites || SatelliteCount!=0 || satelliteFlights.Count!=0 || returningSatellites.Count!=0) return;
        emptyNotesAfterSatellites=false;
        if(!notebookOpen) return;
        foreach(var note in notes)
            if(!note.Removing && IsEmptyNote(note) && !emptyNoteRecalls.Contains(note.Id)) emptyNoteRecalls.Enqueue(note.Id);
        if(emptyNoteRecalls.Count>0) {
            notebookWindowHeight=PanelHeight;
            compactNotebookPending=true;
        }
        QueueEmptyNoteRecall();
    }
    void CancelEmptyNoteRecall() {
        emptyNotesAfterSatellites=false;
        compactNotebookPending=false;
        emptyNoteRecalls.Clear();
    }
    void QueueEmptyNoteRecall() {
        if(shuttingDown || (emptyNoteRecalls.Count==0 && !compactNotebookPending) || emptyNoteRecallQueued || !IsHandleCreated) return;
        emptyNoteRecallQueued=true;
        BeginInvoke(new Action(AdvanceEmptyNoteRecalls));
    }
    void AdvanceEmptyNoteRecalls() {
        emptyNoteRecallQueued=false;
        if(shuttingDown || !notebookOpen || SatelliteCount!=0 || satelliteFlights.Count!=0) { CancelEmptyNoteRecall(); return; }
        if(notebookMotion.Enabled || noteLayoutMotion.Enabled || noteReturns.Any(flight=>!flight.HandoffReady)) return;
        if(emptyNoteRecalls.Count==0) {
            if(noteReturns.Count==0 && !notes.Any(note=>note.Removing)) CompactNotebookAfterRecall();
            return;
        }
        while(emptyNoteRecalls.Count>0) {
            var id=emptyNoteRecalls.Dequeue();
            var note=notes.Find(item=>item.Id==id);
            if(note==null || note.Removing || !IsEmptyNote(note)) continue;
            RevealNote(note);
            if(!DeleteNote(note)) CancelEmptyNoteRecall();
            return;
        }
        QueueEmptyNoteRecall();
    }
    void CompactNotebookAfterRecall() {
        if(!compactNotebookPending) return;
        compactNotebookPending=false;
        int required=(int)Math.Ceiling(NoteListTop+NotesContentHeight(true)+NoteBottomInset);
        if(required>PanelHeight) return;
        notebookCompact=true;
        noteScroll=0;
        RequestNoteLayout();
    }
}
