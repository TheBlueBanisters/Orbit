using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class Shelf
{
    sealed class NoteEntry : IDisposable
    {
        public readonly string Id;
        public string Title,Text;
        public bool Expanded,Copied,Removing,RemovalReady,Restoring,RestoreExpanded,TapDragged;
        public int ToneIndex;
        public Point TapDown;
        public readonly RecallTaps DeleteTaps=new RecallTaps(4,1000);
        public float Removal=1,RemovalFrom=1;
        public float RemovalTarget { get { return Removing && RemovalReady?0:1; } }
        public float Reveal,From,BodyHeight=98,Hover;
        public bool MeasureDirty=true;
        public Bitmap MotionTitle,MotionBody;
        public RectangleF Row;
        public NotebookEditor TitleInput,Editor;
        public NotebookAction Copy,Toggle;
        public NoteEntry(string id,string title,string text,bool expanded,int tone=-1) {
            Id=id; Title=title; Text=text; Expanded=expanded; ToneIndex=tone;
            Reveal=From=expanded?1:0;
        }
        public void ReleaseMotion() {
            if(MotionTitle!=null) { MotionTitle.Dispose(); MotionTitle=null; }
            if(MotionBody!=null) { MotionBody.Dispose(); MotionBody=null; }
        }
        public void Dispose() {
            ReleaseMotion();
            TitleInput.Dispose(); Editor.Dispose(); Copy.Dispose(); Toggle.Dispose();
        }
    }

    sealed class NotebookAction : Button
    {
        readonly Shelf shelf;
        public bool Hover { get; private set; }
        public bool Pressed { get; private set; }
        bool pointerFocused;
        public bool FocusVisible { get { return Focused && ShowFocusCues && !pointerFocused; } }
        public NotebookAction(Shelf shelf,string name,Action activate) {
            this.shelf=shelf;
            AccessibleName=name; Text=name; Cursor=Cursors.Hand;
            FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
            Click+=delegate { activate(); };
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Hover=true; shelf.Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover=false; shelf.Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); shelf.Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { pointerFocused=false; base.OnLostFocus(e); shelf.Invalidate(); }
        protected override void OnKeyDown(KeyEventArgs e) {
            pointerFocused=false; base.OnKeyDown(e); shelf.Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            if(e.Button==MouseButtons.Left) Pressed=true;
            base.OnMouseDown(e); shelf.Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            Pressed=false; base.OnMouseUp(e); shelf.Invalidate();
        }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            Pressed=false; base.OnMouseCaptureChanged(e); shelf.Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e) {
            if(shelf.composition) return;
            e.Graphics.Clear(this==shelf.addNoteButton?shelf.NoteBoard:shelf.PanelColor);
            SatelliteLook.Setup(e.Graphics,shelf.scale);
            e.Graphics.TranslateTransform(-Left/shelf.scale,-Top/shelf.scale);
            if(this==shelf.flipButton) shelf.DrawFlipButton(e.Graphics,HeaderCenter(0));
            else shelf.DrawNotebook(e.Graphics,shelf.PanelFace(false),false);
        }
        protected override void WndProc(ref Message message) {
            if(message.Msg==0x0201 || message.Msg==0x0203) pointerFocused=true;
            if(message.Msg==0x007b) return;
            if(message.Msg==0x0021 && this==shelf.flipButton) { message.Result=new IntPtr(3); return; }
            base.WndProc(ref message);
        }
    }

    sealed class NotebookEditor : TextBox
    {
        readonly Shelf shelf;
        readonly Timer blink=new Timer { Interval=100 };
        readonly Stopwatch focusClock=new Stopwatch();
        readonly uint blinkPeriod=GetCaretBlinkTime();
        readonly string cue;
        readonly bool ruled;
        static readonly Color MaskBackground=Color.Magenta;
        Bitmap printed;
        Color ink;
        bool inline,dirty=true,paintedCaret,composing;
        int wheelRemainder;
        [DllImport("user32.dll")] static extern bool GetCaretPos(out Point point);
        [DllImport("user32.dll")] static extern uint GetCaretBlinkTime();
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wparam,IntPtr lparam);

        public NotebookEditor(Shelf shelf,bool multiline) {
            this.shelf=shelf;
            ruled=multiline;
            cue=multiline?"写点什么…":"新条目";
            Multiline=multiline; BorderStyle=BorderStyle.None; WordWrap=multiline;
            AcceptsReturn=multiline; MaxLength=0;
            Visible=false;
            GotFocus+=delegate { if(!inline) Invalidate(); shelf.Invalidate(); };
            LostFocus+=delegate { if(!inline) Invalidate(); shelf.Invalidate(); };
            blink.Tick+=delegate { if(paintedCaret!=ShowCaret) shelf.Invalidate(); };
        }
        Color CueColor {
            get {
                if(ruled) return shelf.NotebookCueInk;
                return Focused?NoteTint(shelf.NotebookCueInk,shelf.NoteSurface,.24f):shelf.NotebookInk;
            }
        }
        public void SetLayerVisible(bool show,Rectangle viewport) {
            SetNoteVisibility(this,show,viewport);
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
            if(ruled) PaintRules(g,target,scale);
            if(!IsHandleCreated) CreateHandle();
            if(TextLength>0 || composing) {
                UpdatePrintedText();
                g.DrawImage(printed,target);
            } else {
                var state=g.Save();
                g.TranslateTransform(target.X,target.Y);
                g.ScaleTransform(1/scale,1/scale);
                using(var brush=new SolidBrush(CueColor))
                using(var format=new StringFormat(StringFormatFlags.NoWrap) { LineAlignment=StringAlignment.Center })
                    g.DrawString(cue,Font,brush,new RectangleF(2,0,ClientSize.Width-2,Font.Height),format);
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
            var rule=Color.FromArgb(22,shelf.ThemeColor(0x96b5c2,0x9b885f));
            var state=g.Save();
            g.SmoothingMode=SmoothingMode.None;
            using(var pen=new Pen(rule,1/zoom)) {
                for(float y=body.Top+(top+pitch-clearance+.5f)/zoom;y<body.Bottom;y+=pitch/zoom)
                    g.DrawLine(pen,body.Left,y,body.Right,y);
            }
            g.Restore(state);
        }
        public void ReleasePrintedText() {
            if(printed!=null) { printed.Dispose(); printed=null; }
            dirty=true;
        }
        void UpdatePrintedText() {
            if(printed==null || printed.Size!=ClientSize) {
                if(printed!=null) printed.Dispose();
                printed=new Bitmap(ClientSize.Width,ClientSize.Height,PixelFormat.Format32bppPArgb);
                dirty=true;
            }
            if(!dirty) return;
            using(var local=Graphics.FromImage(printed)) {
                local.Clear(MaskBackground);
                var dc=local.GetHdc();
                try { SendMessage(Handle,0x0318,dc,new IntPtr(0x0c)); }
                finally { local.ReleaseHdc(dc); }
            }
            TintNativeTextMask(printed,ink);
            if(shelf.lowMemory) ReleaseTextMaskScratch();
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
            if(!composing && m.Msg==0x0100 && (Keys)m.WParam.ToInt32()==Keys.Escape) {
                shelf.FlipNotebook(); return;
            }
            if(m.Msg==0x0205 || m.Msg==0x007b) return;
            if(m.Msg==0x020a) {
                int first,total,page;
                ReadScroll(out first,out total,out page);
                if(ruled && total>page) ScrollWheel((short)(m.WParam.ToInt64()>>16));
                else shelf.ScrollNotes((short)(m.WParam.ToInt64()>>16));
                return;
            }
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
                if(ruled) PaintRules(g,ClientRectangle,1);
                if(!composing && TextLength==0)
                    TextRenderer.DrawText(g,cue,Font,new Rectangle(2,0,ClientSize.Width-2,Font.Height),CueColor,
                        TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
                shelf.PaintNativeNotebookFade(g,Bounds);
            }
        }
        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if(disposing) {
                blink.Dispose();
                ReleasePrintedText();
            }
        }
    }
}
