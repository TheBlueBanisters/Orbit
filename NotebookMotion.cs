using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

sealed partial class Shelf
{
    CapsuleLayer noteMotionLayer;
    Bitmap noteMotionChrome;
    bool noteLayoutFineTimer,noteLayoutSuspended;
    Control noteMotionFocus;

    Bitmap CaptureNotebookChrome() {
        var bitmap=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb);
        try {
            using(var g=Graphics.FromImage(bitmap)) DrawPanel(g,true,false,false,true);
            return bitmap;
        } catch { bitmap.Dispose(); throw; }
    }
    void PrepareNoteMotion() {
        StopNoteMotion();
        SyncNotebookEditor();
        int height=(int)Math.Ceiling(Math.Max(noteHeightFrom,noteHeightTo)*scale);
        noteMotionLayer=new CapsuleLayer(new Size(Width,Math.Max(Height,height)));
        if(!noteMotionLayer.Available) { StopNoteMotion(); return; }
        noteMotionChrome=CaptureNotebookChrome();
        SuspendLayout();
        noteLayoutSuspended=true;
        if(!notebookOpen) return;
        float destinationY=NoteListTop-noteScrollTo;
        float visibleBottom=Math.Max(PanelHeight,noteHeightTo)-NoteBottomInset;
        foreach(var note in notes) {
            var current=NoteCardBounds(note);
            float destinationBottom=destinationY+NoteRowHeight+(note.Expanded?NoteBodyHeight(note):0);
            float top=Math.Min(current.Top,destinationY),bottom=Math.Max(current.Bottom,destinationBottom);
            destinationY+=NoteExtent(note,true);
            if(note.Removing || note.Restoring || bottom<NoteListTop || top>visibleBottom) continue;
            note.MotionTitle=new Bitmap((int)Math.Ceiling(note.Row.Width*scale),(int)Math.Ceiling(NoteRowHeight*scale),
                PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(note.MotionTitle)) {
                SatelliteLook.Setup(g,scale);
                g.TranslateTransform(-note.Row.Left,-note.Row.Top);
                note.TitleInput.PaintNotebook(g,scale);
            }
            if(note.Expanded || note.Reveal>0) {
                note.MotionBody=new Bitmap(Math.Max(1,note.Editor.Width),Math.Max(1,note.Editor.Height),PixelFormat.Format32bppPArgb);
                using(var g=Graphics.FromImage(note.MotionBody)) {
                    SatelliteLook.Setup(g,scale);
                    g.TranslateTransform(-note.Editor.Left/scale,-note.Editor.Top/scale);
                    note.Editor.PaintNotebook(g,scale);
                }
            }
        }
    }
    void HideNoteEditors() {
        arrangingNotes=true;
        try {
            noteMotionFocus=ActiveControl!=null && ActiveControl.Focused?ActiveControl:null;
            if(ContainsFocus) ActiveControl=addNoteButton;
            foreach(var note in notes) {
                note.TitleInput.Visible=false; note.Editor.Visible=false;
                note.Copy.Visible=false; note.Toggle.Visible=false;
            }
        } finally { arrangingNotes=false; }
    }
    void StopNoteMotion() {
        noteLayoutMotion.Stop();
        if(noteLayoutSuspended) { noteLayoutSuspended=false; ResumeLayout(false); }
        if(noteLayoutFineTimer) { timeEndPeriod(1); noteLayoutFineTimer=false; }
        if(noteMotionLayer!=null) { noteMotionLayer.Dispose(); noteMotionLayer=null; }
        if(noteMotionChrome!=null) { noteMotionChrome.Dispose(); noteMotionChrome=null; }
        foreach(var note in notes) note.ReleaseMotion();
    }
    void RestoreNoteMotionFocus() {
        var prior=noteMotionFocus;
        noteMotionFocus=null;
        if(prior!=null && !prior.IsDisposed && prior.Visible && notebookOpen && ContainsFocus) prior.Focus();
    }
    void UpdateNoteMotionRows() {
        if(!notebookOpen) return;
        addNoteButton.Bounds=NotePixels(NoteAddBounds);
        float y=NoteListTop-noteScroll;
        foreach(var note in notes) {
            note.Row=new RectangleF(18,y,PanelWidth-36,NoteRowHeight);
            y+=NoteExtent(note,false);
        }
    }
    bool ClickMovingNote(Point client) {
        if(!notebookOpen || !noteLayoutMotion.Enabled || drawerOpen) return false;
        var point=Logical(client);
        if(!NoteViewport.Contains(point)) return false;
        foreach(var note in notes) {
            if(note.Removing || note.Restoring) continue;
            if(NoteActionBounds(note.Row,true).Contains(point)) { CopyNote(note); return true; }
            if(NoteActionBounds(note.Row,false).Contains(point)) {
                ToggleNote(note);
                noteMotionFocus=note.Toggle;
                return true;
            }
        }
        return false;
    }
    void PaintNoteMotionChrome(Graphics g) {
        int bottom=Math.Min(noteMotionChrome.Height/3,(int)Math.Ceiling((ShadowInset+10)*scale));
        int top=Math.Min(noteMotionChrome.Height-bottom-1,(int)Math.Round(NoteListTop*scale));
        int middle=noteMotionChrome.Height-top-bottom;
        g.DrawImage(noteMotionChrome,new Rectangle(0,0,Width,top),new Rectangle(0,0,Width,top),GraphicsUnit.Pixel);
        if(Height>top+bottom)
            g.DrawImage(noteMotionChrome,new Rectangle(0,top,Width,Height-top-bottom),
                new Rectangle(0,top,Width,middle),GraphicsUnit.Pixel);
        g.DrawImage(noteMotionChrome,new Rectangle(0,Height-bottom,Width,bottom),
            new Rectangle(0,noteMotionChrome.Height-bottom,Width,bottom),GraphicsUnit.Pixel);
    }
    void PaintMovingNotebookBitmap(Graphics g,Bitmap image,float x,float y) {
        g.DrawImage(image,new RectangleF((float)System.Math.Round(x*scale)/scale,(float)System.Math.Round(y*scale)/scale,
            image.Width/scale,image.Height/scale),new RectangleF(0,0,image.Width,image.Height),GraphicsUnit.Pixel);
    }
    void DrawMovingNotebookRows(Graphics g) {
        var saved=g.Save();
        g.SetClip(NoteViewport,CombineMode.Intersect);
        foreach(var note in notes) {
            var row=note.Row;
            if(note.Removing || note.Restoring) continue;
            if(row.Top>NoteViewport.Bottom || row.Bottom+NoteBodyHeight(note)*note.Reveal<NoteViewport.Top || !g.IsVisible(NoteCardBounds(note))) continue;
            PaintNoteCard(g,note,row);
            var raster=g.Save();
            g.InterpolationMode=InterpolationMode.NearestNeighbor;
            if(note.MotionTitle!=null) PaintMovingNotebookBitmap(g,note.MotionTitle,row.Left,row.Top);
            if(note.MotionBody!=null && note.Reveal>0) {
                g.SetClip(new RectangleF(row.Left,row.Bottom,row.Width,NoteBodyHeight(note)*note.Reveal),CombineMode.Intersect);
                PaintMovingNotebookBitmap(g,note.MotionBody,31,row.Bottom+3);
            }
            g.Restore(raster);
            DrawNoteAction(g,NotePixels(NoteActionBounds(row,true)),"copy",false,note.Copied,note.Copy.Enabled);
            DrawNoteAction(g,NotePixels(NoteActionBounds(row,false)),"toggle",false,false,true,note.Reveal);
        }
        DrawNotebookEmpty(g);
        g.Restore(saved);
    }
    bool PresentNoteLayout() {
        var g=noteMotionLayer.Graphics;
        g.ResetTransform(); g.ResetClip();
        g.CompositingMode=CompositingMode.SourceCopy;
        g.Clear(Color.Transparent);
        g.InterpolationMode=InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode=PixelOffsetMode.Half;
        PaintNoteMotionChrome(g);
        g.CompositingMode=CompositingMode.SourceOver;
        SatelliteLook.Setup(g,scale);
        DrawAnimatedHeaderGlyphs(g,HeaderCenter(ShadowInset));
        if(notebookOpen) {
            DrawNotebookClipped(g,DrawMovingNotebookRows);
            DrawNotebookAmbient(g);
            DrawNotebookFooter(g);
        } else DrawContents(g,false);
        return noteMotionLayer.PresentViewport(Handle,ClientSize);
    }
}
