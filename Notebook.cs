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
    Color NotebookInk { get { return ThemeColor(0xe6edf0,0x2b3740); } }
    Color NotebookCueInk { get { return ThemeColor(0x98a4ae,0x54626e); } }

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
        ResetBrandInteraction();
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
        if(!notebookOpen) {
            var pointer=System.Windows.Forms.Cursor.Position;
            if(WindowFromPoint(pointer)==Handle) {
                var edge=ResizeHit(PointToClient(pointer));
                SetResizeHover(edge);
                if(edge==ResizeEdge.None) Cursor=Cursors.Default;
                System.Windows.Forms.Cursor.Current=Cursor;
            }
        }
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
                notebookFont=SatelliteLook.MakeTitleFont(15.5f*scale);
                notebook.Font=notebookFont;
                if(prior!=null) prior.Dispose();
            }
            notebook.SetInk(NotebookInk,composition);
            notebook.Bounds=PanelPixels(NotebookTextBounds(PanelFace(composition)));
            if(composition) notebook.PrepareLayerSurface();
        }
        if(notebook.Visible!=show) notebook.Visible=show;
    }
    RectangleF NotebookTextBounds(RectangleF face) {
        return RectangleF.FromLTRB(21,Header+13,face.Right-25,face.Bottom-15);
    }
    RectangleF NotebookReturnBox(RectangleF face) {
        return new RectangleF(face.Right-39,HeaderCenter(face.Top)-13,27,26);
    }
    void DrawNotesWordmark(Graphics g,float mid) {
        var state=g.Save();
        g.TranslateTransform(HeaderWordX,mid-HeaderWordHeight/2);
        using(var pen=new Pen(WordmarkInk,2.05f) {
            StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round
        })
        using(var strokes=new GraphicsPath()) {
            g.DrawLines(pen,new[]{new PointF(1.6f,12.35f),new PointF(1.6f,1.65f),
                new PointF(9.7f,12.35f),new PointF(9.7f,1.65f)});
            g.DrawEllipse(pen,14.3f,5.5f,6.45f,6.85f);
            strokes.AddLine(25.6f,2.8f,25.6f,9.45f);
            strokes.AddBezier(25.6f,9.45f,25.6f,11.7f,26.8f,12.45f,29.7f,12.4f);
            g.DrawPath(pen,strokes);
            g.DrawLine(pen,24.05f,5.55f,29.8f,5.55f);
            strokes.Reset();
            strokes.AddBezier(39.25f,11.55f,36.9f,13.6f,32.9f,12.6f,32.9f,9f);
            strokes.AddBezier(32.9f,9f,32.9f,4.6f,39.75f,4.25f,39.75f,8.8f);
            strokes.AddLine(39.75f,8.8f,33.15f,8.8f);
            g.DrawPath(pen,strokes);
            strokes.Reset();
            strokes.AddBezier(49.4f,6.05f,47.15f,4.65f,43.9f,5.65f,44.2f,7.35f);
            strokes.AddBezier(44.2f,7.35f,44.4f,9.2f,49.3f,8.4f,49.3f,10.6f);
            strokes.AddBezier(49.3f,10.6f,49.3f,12.65f,46.1f,13.35f,44f,11.8f);
            g.DrawPath(pen,strokes);
        }
        g.Restore(state);
    }
    void DrawNotebook(Graphics g,RectangleF face,bool composed) {
        float mid=HeaderCenter(face.Top), x=HeaderMarkX+HeaderMarkSize*.5f-6;
        using(var icon=new Pen(Ice,1.25f) { StartCap=LineCap.Round,EndCap=LineCap.Round }) {
            using(var outline=Rounded(new RectangleF(x,mid-7,12,14),2)) g.DrawPath(icon,outline);
            g.DrawLine(icon,x+3,mid-2,x+9,mid-2);
            g.DrawLine(icon,x+3,mid+2,x+8,mid+2);
        }
        DrawNotesWordmark(g,mid);
        var back=NotebookReturnBox(face);
        var center=Center(back);
        if(Cursor==Cursors.Hand) using(var shape=Rounded(back,7))
        using(var fill=new SolidBrush(Color.FromArgb(24,LineColor))) g.FillPath(fill,shape);
        using(var pen=new Pen(Ink,1.3f) { StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round }) {
            g.DrawLine(pen,center.X-4,center.Y,center.X+5,center.Y);
            g.DrawLines(pen,new[]{new PointF(center.X,center.Y-4),new PointF(center.X-4,center.Y),new PointF(center.X,center.Y+4)});
        }
        DrawHeaderDivider(g);
        if(composed && notebook.IsHandleCreated) notebook.PaintNotebook(g,scale);
        if(notebook.IsHandleCreated) DrawNotebookScroll(g,NotebookTextBounds(face));
    }
    void DrawNotebookScroll(Graphics g,RectangleF body) {
        int first,total,page;
        notebook.ReadScroll(out first,out total,out page);
        if(total<=page) return;
        var rail=new RectangleF(body.Right+9,body.Top+1,2,body.Height-2);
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
        const string Cue="写点什么…";
        static readonly Color MaskBackground=Color.Magenta;
        Bitmap printed;
        int[] pixels;
        Color ink;
        bool inline,dirty=true,paintedCaret,composing;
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
        public void SetInk(Color color,bool composed) {
            var background=composed?MaskBackground:shelf.PanelColor;
            if(color==ink && composed==inline && BackColor==background) return;
            ink=color; inline=composed;
            BackColor=background; ForeColor=composed?Color.Black:color;
            dirty=true;
        }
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
            var target=new RectangleF(Left/scale,Top/scale,Width/scale,Height/scale);
            PaintRules(g,target,scale);
            if(TextLength>0 || composing) {
                UpdatePrintedText();
                g.DrawImage(printed,target);
            } else {
                var state=g.Save();
                g.TranslateTransform(target.X,target.Y);
                g.ScaleTransform(1/scale,1/scale);
                using(var brush=new SolidBrush(shelf.NotebookCueInk))
                using(var format=new StringFormat(StringFormatFlags.NoWrap) { LineAlignment=StringAlignment.Center })
                    g.DrawString(Cue,Font,brush,new RectangleF(2,0,ClientSize.Width-2,Font.Height),format);
                g.Restore(state);
            }
            paintedCaret=ShowCaret;
            Point caret;
            if(paintedCaret && GetCaretPos(out caret)) {
                var pixel=Rectangle.Intersect(ClientRectangle,new Rectangle(caret,
                    new Size(Math.Max(1,SystemInformation.CaretWidth),Font.Height)));
                using(var pen=new SolidBrush(ink))
                    g.FillRectangle(pen,target.X+pixel.X/scale,target.Y+pixel.Y/scale,pixel.Width/scale,pixel.Height/scale);
            }
        }
        void MeasureRows(int first,out int top,out int pitch) {
            top=0; pitch=Math.Max(1,(int)Math.Round(Font.GetHeight()));
            int firstChar=GetFirstCharIndexFromLine(first);
            if(firstChar<0 || firstChar>=TextLength) return;
            int nextChar=GetFirstCharIndexFromLine(first+1);
            int firstY=GetPositionFromCharIndex(firstChar).Y;
            if(firstY>=0 && firstY<ClientSize.Height) top=firstY;
            if(nextChar>=0 && nextChar<TextLength) {
                int difference=GetPositionFromCharIndex(nextChar).Y-firstY;
                if(difference>0) pitch=difference;
            }
        }
        void PaintRules(Graphics g,RectangleF body,float zoom) {
            int first=SendMessage(Handle,0x00ce,IntPtr.Zero,IntPtr.Zero).ToInt32();
            int top,pitch;
            MeasureRows(first,out top,out pitch);
            int clearance=Math.Max(2,(int)Math.Round(2.25f*shelf.scale));
            var rule=Color.FromArgb(36,shelf.ThemeColor(0x90acbf,0x617f94));
            var state=g.Save();
            g.SmoothingMode=SmoothingMode.None;
            using(var pen=new Pen(rule,1/zoom)) {
                for(float y=body.Top+(top+pitch-clearance+.5f)/zoom;y<body.Bottom;y+=pitch/zoom)
                    g.DrawLine(pen,body.Left,y,body.Right,y);
            }
            g.Restore(state);
        }
        void UpdatePrintedText() {
            if(printed==null || printed.Size!=ClientSize) {
                if(printed!=null) printed.Dispose();
                printed=new Bitmap(ClientSize.Width,ClientSize.Height,PixelFormat.Format32bppPArgb);
                pixels=new int[printed.Width*printed.Height];
                dirty=true;
            }
            if(!dirty) return;
            using(var local=Graphics.FromImage(printed)) {
                local.Clear(MaskBackground);
                var dc=local.GetHdc();
                try { SendMessage(Handle,0x0318,dc,new IntPtr(0x0c)); }
                finally { local.ReleaseHdc(dc); }
            }
            TintNativeTextMask(printed,pixels,ink);
            dirty=false;
        }
        protected override void OnTextChanged(EventArgs e) {
            base.OnTextChanged(e);
            InvalidateText();
        }
        public void ReadScroll(out int first,out int total,out int page) {
            first=SendMessage(Handle,0x00ce,IntPtr.Zero,IntPtr.Zero).ToInt32();
            total=SendMessage(Handle,0x00ba,IntPtr.Zero,IntPtr.Zero).ToInt32();
            int top,pitch;
            MeasureRows(first,out top,out pitch);
            page=Math.Max(1,ClientSize.Height/pitch);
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
            if(m.Msg!=0x000f || inline || ClientSize.Width<=2) return;
            using(var g=Graphics.FromHwnd(Handle)) {
                PaintRules(g,ClientRectangle,1);
                if(!composing && TextLength==0)
                    TextRenderer.DrawText(g,Cue,Font,new Rectangle(2,0,ClientSize.Width-2,Font.Height),shelf.NotebookCueInk,
                        TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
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
