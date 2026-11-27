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

    static readonly int[] NoteNightFaces={0x354959,0x3d4e46,0x494353,0x4e493e,0x3b4d52};
    static readonly int[] NoteDayFaces={0xeaf3fc,0xeaf6ee,0xf2edfa,0xf9f3e5,0xe9f4f7};
    static readonly int[] NoteNightEdges={0xa0bacf,0xa9c2b3,0xb9accd,0xc9bca1,0xa4bdc7};
    static readonly int[] NoteDayEdges={0x728ba1,0x728f7d,0x8c7c9f,0x998968,0x738e98};

    void PaintNoteCard(Graphics g,NoteEntry note,RectangleF row) {
        var card=new RectangleF(row.Left,row.Top,row.Width,NoteRowHeight+NoteBodyHeight(note)*note.Reveal);
        using(var path=Rounded(card,7))
        using(var fill=new SolidBrush(Color.FromArgb(Blend(156,209),ThemeColor(NoteNightFaces[note.ToneIndex],NoteDayFaces[note.ToneIndex]))))
        using(var border=new Pen(Alpha(note.Expanded?Ice:ThemeColor(NoteNightEdges[note.ToneIndex],NoteDayEdges[note.ToneIndex]),
            note.Expanded?Mix(.35f,.28f,daylight):.28f),1/scale)) {
            g.FillPath(fill,path);
            g.DrawPath(border,path);
        }
        if(note.Reveal>.01f) using(var line=new Pen(Alpha(LineColor,.08f*note.Reveal),1/scale))
            g.DrawLine(line,row.Left+12,row.Bottom,row.Right-12,row.Bottom);
    }
    Bitmap CaptureNotebookChrome() {
        var bitmap=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb);
        using(var g=Graphics.FromImage(bitmap)) {
            DrawPanel(g,true,false,false,true);
        }
        return bitmap;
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
        foreach(var note in notes) {
            if(note.Removing) continue;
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
            if(note.Removing) continue;
            if(new RectangleF(PanelWidth-80,note.Row.Top+6,27,27).Contains(point)) { CopyNote(note); return true; }
            if(new RectangleF(PanelWidth-49,note.Row.Top+6,27,27).Contains(point)) {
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
        DrawSatelliteButtonGlyph(g,HeaderCenter(ShadowInset));
        if(notebookOpen) {
            g.SetClip(NoteViewport);
            foreach(var note in notes) {
                var row=note.Row;
                if(note.Removing) continue;
                if(row.Top>NoteViewport.Bottom || row.Bottom+NoteBodyHeight(note)*note.Reveal<NoteViewport.Top) continue;
                PaintNoteCard(g,note,row);
                var raster=g.Save();
                g.ResetTransform();
                if(note.MotionTitle!=null)
                    g.DrawImageUnscaled(note.MotionTitle,(int)Math.Round(row.Left*scale),(int)Math.Round(row.Top*scale));
                if(note.MotionBody!=null && note.Reveal>0) {
                    var area=NotePixels(new RectangleF(row.Left,row.Bottom,row.Width,NoteBodyHeight(note)*note.Reveal));
                    g.SetClip(area,CombineMode.Intersect);
                    g.DrawImageUnscaled(note.MotionBody,(int)Math.Round(31*scale),(int)Math.Round((row.Bottom+3)*scale));
                }
                g.Restore(raster);
                DrawNoteAction(g,NotePixels(new RectangleF(PanelWidth-80,row.Top+6,27,27)),"copy",false,note.Copied,note.Copy.Enabled);
                DrawNoteAction(g,NotePixels(new RectangleF(PanelWidth-49,row.Top+6,27,27)),"toggle",false,false,true,note.Reveal);
            }
            DrawNotebookEmpty(g);
            g.ResetClip();
            DrawNotebookFooter(g);
        } else DrawContents(g,false);
        return noteMotionLayer.PresentViewport(Handle,ClientSize);
    }
}
