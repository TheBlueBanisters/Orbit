using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class Shelf
{
    const string NotebookTitle="Notes";
    readonly Timer notebookMotion=new Timer { Interval=15 };
    readonly Timer notebookSave=new Timer { Interval=400 };
    readonly Stopwatch notebookClock=new Stopwatch();
    NotebookEditor notebook;
    Font notebookFont;
    Bitmap notebookFront,notebookBack;
    float notebookScale,notebookFace,flipFrom;
    bool notebookOpen,notebookDirty,notebookFineTimer;
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint period);

    string NotebookFile { get { return Path.Combine(Path.GetDirectoryName(file),"notes.txt"); } }
    bool NotebookActive { get { return notebookOpen || notebookMotion.Enabled; } }
    Color NotebookPaper { get { return ThemeColor(0x23282e,0xf3f7fa); } }

    void InitializeNotebook() {
        notebook=new NotebookEditor(this) { Visible=false,AccessibleName=NotebookTitle };
        try { if(File.Exists(NotebookFile)) notebook.Text=File.ReadAllText(NotebookFile); }
        catch(Exception ex) { loadError="读取记事板失败："+ex.Message; }
        notebook.TextChanged+=delegate {
            notebookDirty=true;
            notebookSave.Stop(); notebookSave.Start();
        };
        notebookSave.Tick+=delegate { FlushNotebook(); };
        notebookMotion.Tick+=delegate { AdvanceNotebookFlip(); };
        Controls.Add(notebook);
    }
    bool FlushNotebook() {
        notebookSave.Stop();
        if(!notebookDirty) return true;
        try {
            string path=NotebookFile;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path+".tmp",notebook.Text);
            if(File.Exists(path)) File.Replace(path+".tmp",path,null);
            else File.Move(path+".tmp",path);
            notebookDirty=false;
            return true;
        } catch(Exception ex) { Notify("保存记事板失败："+ex.Message); return false; }
    }
    void DisposeNotebook() {
        StopNotebookFlip();
        notebookMotion.Dispose(); notebookSave.Dispose();
        if(notebook!=null) notebook.Dispose();
        if(notebookFont!=null) notebookFont.Dispose();
    }
    void FlipNotebook() {
        if(shuttingDown || resizing!=ResizeEdge.None || held!=null || exporting!=null || dragging) return;
        notebookOpen=!notebookOpen;
        if(!notebookOpen) FlushNotebook();
        SetDrawer(false);
        motion.Stop();
        toolbarPressed=menuHover=organizeHover=satelliteHover=false;
        menuAlpha=0; fading=hover=null;
        tip.Hide(this);
        tip.SetToolTip(this,null);

        if(!SystemInformation.IsMenuAnimationEnabled || !composition) { FinishNotebookFlip(); return; }
        flipFrom=notebookFace;
        if(!notebookMotion.Enabled) {
            notebookFineTimer=timeBeginPeriod(1)==0;
            notebookMotion.Start();
            SyncNotebookEditor();
            notebookFront=CaptureNotebookFace(false);
            notebookBack=CaptureNotebookFace(true);
            UpdateSatelliteButtonTimer();
        }
        notebookClock.Restart();
        AdvanceNotebookFlip();
    }
    Bitmap CaptureNotebookFace(bool back) {
        var image=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb);
        using(var g=Graphics.FromImage(image)) DrawPanel(g,true,true,back);
        return image;
    }
    void AdvanceNotebookFlip() {
        if(!composition || !Visible || maskVisible!=true || notebookFront==null || notebookFront.Size!=ClientSize) {
            FinishNotebookFlip();
            return;
        }
        float target=notebookOpen?1:0;
        float duration=Mix(155,320,Math.Abs(target-flipFrom));
        float t=Fraction(notebookClock.ElapsedMilliseconds/duration);
        if(t>=1) { FinishNotebookFlip(); return; }
        notebookFace=Mix(flipFrom,target,Mix(t,Smooth(t),.42f));
        PaintLayeredPanel();
    }
    bool PresentNotebookFlip() {
        var g=panelLayer.Graphics;
        g.ResetTransform(); g.ResetClip();
        g.CompositingMode=CompositingMode.SourceCopy;
        g.InterpolationMode=InterpolationMode.Bilinear;
        g.PixelOffsetMode=PixelOffsetMode.Half;
        g.Clear(Color.Transparent);

        var image=notebookFace<.5f?notebookFront:notebookBack;
        float width=Math.Max(1,Width*(float)Math.Abs(Math.Cos(Math.PI*notebookFace)));
        if(width>=Width-.02f) g.DrawImageUnscaled(image,Point.Empty);
        else g.DrawImage(image,new RectangleF((Width-width)*.5f,0,width,Height));
        return panelLayer.Present(Handle,ClientRectangle);
    }
    void StopNotebookFlip() {
        notebookMotion.Stop();
        if(notebookFineTimer) { timeEndPeriod(1); notebookFineTimer=false; }
        if(notebookFront!=null) { notebookFront.Dispose(); notebookFront=null; }
        if(notebookBack!=null) { notebookBack.Dispose(); notebookBack=null; }
    }
    void FinishNotebookFlip() {
        StopNotebookFlip();
        notebookFace=notebookOpen?1:0;
        SyncNotebookEditor();
        UpdateSatelliteButtonTimer();
        Invalidate();
    }
    void SyncNotebookEditor() {
        if(notebook==null || notebook.IsDisposed) return;
        bool show=Visible && maskVisible==true && notebookOpen && !notebookMotion.Enabled;
        if(notebookOpen || notebookMotion.Enabled) {
            if(notebookScale!=scale) {
                var prior=notebookFont;
                notebookScale=scale;
                notebookFont=new Font("Microsoft YaHei UI",14*scale,FontStyle.Regular,GraphicsUnit.Pixel);
                notebook.Font=notebookFont;
                if(prior!=null) prior.Dispose();
            }
            notebook.BackColor=NotebookPaper;
            notebook.ForeColor=Ink;
            notebook.Bounds=PanelPixels(NotebookTextBounds(PanelFace(composition)));
            if(composition) notebook.PrepareLayerSurface();
        }
        if(notebook.Visible!=show) notebook.Visible=show;
    }
    RectangleF NotebookWell(RectangleF face) {
        return RectangleF.FromLTRB(face.Left+14,Header+5,face.Right-14,face.Bottom-13);
    }
    RectangleF NotebookTextBounds(RectangleF face) {
        var paper=NotebookWell(face);
        return RectangleF.FromLTRB(paper.Left+10,paper.Top+9,paper.Right-14,paper.Bottom-8);
    }
    RectangleF NotebookReturnBox(RectangleF face) {
        return new RectangleF(face.Right-39,HeaderCenter(face.Top)-13,27,26);
    }
    void DrawNotebook(Graphics g,RectangleF face,bool composed) {
        float mid=HeaderCenter(face.Top), x=face.Left+19;
        using(var icon=new Pen(Ice,1.25f) { StartCap=LineCap.Round,EndCap=LineCap.Round }) {
            using(var outline=Rounded(new RectangleF(x,mid-7,12,14),2)) g.DrawPath(icon,outline);
            g.DrawLine(icon,x+3,mid-2,x+9,mid-2);
            g.DrawLine(icon,x+3,mid+2,x+8,mid+2);
        }
        HeaderLabel(g,NotebookTitle,"Segoe UI",15,Ink,x+21,mid);
        var back=NotebookReturnBox(face);
        var center=Center(back);
        using(var shape=Rounded(back,7))
        using(var fill=new SolidBrush(Color.FromArgb(Cursor==Cursors.Hand?24:12,LineColor)))
        using(var pen=new Pen(Ink,1.3f) { StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round }) {
            g.FillPath(fill,shape);
            g.DrawLine(pen,center.X-4,center.Y,center.X+5,center.Y);
            g.DrawLines(pen,new[]{new PointF(center.X,center.Y-4),new PointF(center.X-4,center.Y),new PointF(center.X,center.Y+4)});
        }
        var paper=NotebookWell(face);
        using(var shape=Rounded(paper,7))
        using(var fill=new SolidBrush(NotebookPaper))
        using(var edge=new Pen(Color.FromArgb(24,LineColor),1/scale)) {
            g.FillPath(fill,shape);
            g.DrawPath(edge,shape);
        }
        if(composed && notebook.IsHandleCreated) notebook.PaintNotebook(g,scale);
        if(notebook.IsHandleCreated) DrawNotebookScroll(g,paper);
    }
    void DrawNotebookScroll(Graphics g,RectangleF paper) {
        int first,total,page;
        notebook.ReadScroll(out first,out total,out page);
        if(total<=page) return;
        var rail=RectangleF.FromLTRB(paper.Right-7,paper.Top+9,paper.Right-5,paper.Bottom-9);
        float length=Math.Max(12,rail.Height*page/total);
        float offset=(rail.Height-length)*Fraction(first/(float)(total-page));
        using(var track=Rounded(rail,1))
        using(var thumb=Rounded(new RectangleF(rail.Left,rail.Top+offset,rail.Width,length),1))
        using(var baseInk=new SolidBrush(Color.FromArgb(24,Muted)))
        using(var head=new SolidBrush(Color.FromArgb(125,Muted))) {
            g.FillPath(baseInk,track); g.FillPath(head,thumb);
        }
    }
    void NotebookHover(Point p) {
        SetResizeHover(ResizeHit(p));
        if(resizeHover!=ResizeEdge.None) return;
        var cursor=notebookOpen && !notebookMotion.Enabled && NotebookReturnBox(PanelFace(composition)).Contains(Logical(p))
            ? Cursors.Hand:Cursors.Default;
        if(Cursor!=cursor) { Cursor=cursor; Invalidate(); }
    }

    sealed class NotebookEditor : TextBox
    {
        readonly Shelf shelf;
        readonly Timer blink=new Timer { Interval=100 };
        readonly Stopwatch focusClock=new Stopwatch();
        readonly uint blinkPeriod=GetCaretBlinkTime();
        Bitmap printed;
        bool dirty=true,paintedCaret,composing;
        int wheelRemainder;
        [DllImport("user32.dll")] static extern bool GetCaretPos(out Point point);
        [DllImport("user32.dll")] static extern uint GetCaretBlinkTime();
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wparam,IntPtr lparam);

        public NotebookEditor(Shelf shelf) {
            this.shelf=shelf;
            Multiline=true; BorderStyle=BorderStyle.None; WordWrap=true;
            AcceptsReturn=true; MaxLength=0;
            blink.Tick+=delegate { if(paintedCaret!=ShowCaret) shelf.Invalidate(); };
        }
        public void PrepareLayerSurface() { if(!IsHandleCreated) CreateHandle(); }
        bool ShowCaret {
            get {
                return Visible && Focused && SelectionLength==0 && (blinkPeriod==0 || blinkPeriod==uint.MaxValue ||
                    focusClock.ElapsedMilliseconds/blinkPeriod%2==0);
            }
        }
        void InvalidateText() {
            dirty=true;
            focusClock.Restart();
            shelf.Invalidate();
        }
        public void PaintNotebook(Graphics g,float scale) {
            if(ClientSize.Width<=0 || ClientSize.Height<=0) return;
            if(printed==null || printed.Size!=ClientSize) {
                if(printed!=null) printed.Dispose();
                printed=new Bitmap(ClientSize.Width,ClientSize.Height,PixelFormat.Format32bppRgb);
                dirty=true;
            }
            if(dirty) {
                using(var local=Graphics.FromImage(printed)) {
                    local.Clear(BackColor);
                    var dc=local.GetHdc();
                    try { SendMessage(Handle,0x0318,dc,new IntPtr(0x0c)); }
                    finally { local.ReleaseHdc(dc); }
                }
                dirty=false;
            }
            var target=new RectangleF(Left/scale,Top/scale,Width/scale,Height/scale);
            g.DrawImage(printed,target);
            paintedCaret=ShowCaret;
            Point caret;
            if(paintedCaret && GetCaretPos(out caret)) {
                var pixel=Rectangle.Intersect(ClientRectangle,new Rectangle(caret,
                    new Size(Math.Max(1,SystemInformation.CaretWidth),Font.Height)));
                using(var pen=new SolidBrush(ForeColor))
                    g.FillRectangle(pen,target.X+pixel.X/scale,target.Y+pixel.Y/scale,pixel.Width/scale,pixel.Height/scale);
            }
        }
        protected override void OnTextChanged(EventArgs e) {
            base.OnTextChanged(e);
            InvalidateText();
        }
        public void ReadScroll(out int first,out int total,out int page) {
            first=SendMessage(Handle,0x00ce,IntPtr.Zero,IntPtr.Zero).ToInt32();
            total=SendMessage(Handle,0x00ba,IntPtr.Zero,IntPtr.Zero).ToInt32();
            page=Math.Max(1,ClientSize.Height/Font.Height);
        }
        public void ScrollWheel(int delta) {
            wheelRemainder+=delta;
            int steps=wheelRemainder/120;
            wheelRemainder%=120;
            int lines=SystemInformation.MouseWheelScrollLines;
            if(lines<0) lines=Math.Max(1,ClientSize.Height/Font.Height-1);
            if(steps==0 || lines==0) return;
            SendMessage(Handle,0x00b6,IntPtr.Zero,new IntPtr(-steps*lines));
            InvalidateText();
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==0x0205 || (!composing && m.Msg==0x0100 && (Keys)m.WParam.ToInt32()==Keys.Escape)) {
                shelf.FlipNotebook(); return;
            }
            if(m.Msg==0x007b) return;
            if(m.Msg==0x020a) { ScrollWheel((short)(m.WParam.ToInt64()>>16)); return; }
            if(m.Msg==0x010d) composing=true;
            else if(m.Msg==0x010e) composing=false;
            base.WndProc(ref m);
            if(m.Msg==0x0007) blink.Enabled=shelf.composition;
            else if(m.Msg==0x0008) blink.Stop();
            switch(m.Msg) {
                case 0x0007: case 0x0008: case 0x000c: case 0x000f: case 0x0030: case 0x00b1:
                case 0x0100: case 0x0102: case 0x010d: case 0x010e: case 0x010f: case 0x0114:
                case 0x0201: case 0x0202:
                    InvalidateText(); break;
                case 0x0200:
                    if(Capture) InvalidateText();
                    break;
            }
        }
        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if(disposing) {
                blink.Dispose();
                if(printed!=null) printed.Dispose();
            }
        }
    }
}
