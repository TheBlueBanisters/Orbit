using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class Shelf
{
    const float CapsuleSeam=6;
    const float InputIndent=52;
    Color CapsuleRim { get { return ThemeColor(0x55717a,0xa9c2c9); } }
    Color CapsuleField { get { return ThemeColor(0x1f292f,0xfbfdfe); } }
    Color CapsuleAccent { get { return ThemeColor(0xa7deec,0x216f83); } }
    Color CapsuleAccentInk { get { return ThemeColor(0x122d34,0xffffff); } }
    static readonly Font SatelliteFont=new Font("Microsoft YaHei UI",14,FontStyle.Regular,GraphicsUnit.Pixel);

    struct CapsuleParts
    {
        public readonly RectangleF Left,Middle,Right;
        public CapsuleParts(RectangleF face) {
            float r=face.Height/2;
            Left=new RectangleF(face.Left,face.Top,r,face.Height);
            Right=new RectangleF(face.Right-r,face.Top,r,face.Height);
            Middle=RectangleF.FromLTRB(Left.Right+CapsuleSeam,face.Top+4,Right.Left-CapsuleSeam,face.Bottom-4);
        }
    }
    static GraphicsPath HalfCircle(RectangleF box,bool left) {
        var path=new GraphicsPath();
        var circle=new RectangleF(left?box.Left:box.Right-box.Height,box.Top,box.Height,box.Height);
        path.AddArc(circle,left?90:270,180);
        path.CloseFigure();
        return path;
    }
    static Region CapsuleMask(CapsuleParts parts,float zoom) {
        using(var left=HalfCircle(parts.Left,true))
        using(var right=HalfCircle(parts.Right,false))
        using(var middle=Rounded(parts.Middle,11))
        using(var resize=new Matrix()) {
            resize.Scale(zoom,zoom);
            left.AddPath(right,false); left.AddPath(middle,false); left.Transform(resize);
            return new Region(left);
        }
    }
    static PointF Center(RectangleF box) { return new PointF(box.Left+box.Width/2,box.Top+box.Height/2); }
    static float Mix(float a,float b,float t) { return a+(b-a)*t; }
    static float Smooth(float t) { return t*t*(3-2*t); }
    static float Fraction(float value) { return Math.Max(0,Math.Min(1,value)); }
    static Color Tint(Color from,Color to,float t) {
        return Color.FromArgb((int)Math.Round(Mix(from.R,to.R,t)),(int)Math.Round(Mix(from.G,to.G,t)),(int)Math.Round(Mix(from.B,to.B,t)));
    }
    static Color Alpha(Color color,float opacity) { return Color.FromArgb((int)Math.Round(opacity*255),color); }
    static GraphicsPath CapsuleMiddle(RectangleF bounds) { return Rounded(bounds,Math.Min(11,bounds.Height/2)); }
    void PaintEntryLabel(Graphics g,RectangleF field,float opacity,float zoom) {
        TextLine(g,"提醒","Microsoft YaHei UI",11.5f,Alpha(Muted,opacity),
            new RectangleF(field.Left+12,field.Top,28,field.Height),StringAlignment.Near);
        float x=field.Left+41,y=Center(field).Y;
        using(var divider=new Pen(Alpha(CapsuleRim,.65f*opacity),1/zoom))
            g.DrawLine(divider,x,y-7,x,y+7);
    }
    void PaintCap(Graphics g,RectangleF box,bool left,float accent,bool focused,float zoom) {
        var top=Tint(ThemeColor(0x354a51,0xf7fcfd),CapsuleAccent,accent);
        var bottom=Tint(ThemeColor(0x26383f,0xdbe8ed),CapsuleAccent,accent);
        using(var shape=HalfCircle(box,left))
        using(var brush=new LinearGradientBrush(box,top,bottom,LinearGradientMode.Vertical))
        using(var rim=new Pen(accent>.44f?CapsuleAccent:CapsuleRim,1/zoom)) {
            g.FillPath(brush,shape);
            g.DrawPath(rim,shape);
            if(focused) using(var ink=new Pen(Ice,2)) g.DrawPath(ink,shape);
        }
    }
    void PaintMiddle(Graphics g,RectangleF box,bool entry,bool focused,float opacity,float zoom) {
        if(box.Width<=24 || opacity<=0) return;
        var top=entry?CapsuleField:ThemeColor(0x29353c,0xfdfefe);
        var bottom=entry?CapsuleField:ThemeColor(0x212c33,0xf2f7f8);
        using(var shape=CapsuleMiddle(box))
        using(var brush=new LinearGradientBrush(box,Alpha(top,opacity),Alpha(bottom,opacity),LinearGradientMode.Vertical))
        using(var rim=new Pen(Alpha(focused?Ice:CapsuleRim,opacity),focused?1.25f:1/zoom)) {
            g.FillPath(brush,shape); g.DrawPath(rim,shape);
        }
    }
    static void PaintCheck(Graphics g,PointF center,Color ink) {
        using(var pen=new Pen(ink,1.55f)) {
            pen.StartCap=pen.EndCap=LineCap.Round; pen.LineJoin=LineJoin.Round;
            g.DrawLines(pen,new[]{new PointF(center.X-4.2f,center.Y),
                new PointF(center.X-1.4f,center.Y+2.9f),new PointF(center.X+4.9f,center.Y-3.1f)});
        }
    }
    static void PaintClose(Graphics g,PointF center,Color ink) {
        using(var pen=new Pen(ink,1.3f)) {
            pen.StartCap=pen.EndCap=LineCap.Round;
            g.DrawLine(pen,center.X-3,center.Y-3,center.X+3,center.Y+3);
            g.DrawLine(pen,center.X-3,center.Y+3,center.X+3,center.Y-3);
        }
    }

    sealed class SatelliteComposer : Form
    {
        public const int BodyWidth=342,BodyHeight=54;
        readonly Shelf shelf;
        readonly TextBox input;
        readonly CapButton confirm,cancel;
        readonly Font inputFont;
        readonly ToolTip hints=new ToolTip();
        readonly CapsuleParts parts;
        bool submitting;
        public float Zoom { get; private set; }

        public SatelliteComposer(Shelf shelf,Rectangle work,float zoom) {
            this.shelf=shelf;
            Zoom=Math.Min(zoom,(work.Width-24f)/BodyWidth);
            Text="创建游离卫星"; AccessibleName=Text;
            FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true;
            StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None; DoubleBuffered=true;
            ClientSize=new Size(ToPixels(BodyWidth),ToPixels(BodyHeight+2));
            Location=new Point(work.Left+(work.Width-Width)/2,work.Top+(work.Height-Height)/2);
            parts=new CapsuleParts(new RectangleF(1,1,Width/Zoom-2,Height/Zoom-2));
            Region=CapsuleMask(parts,Zoom);
            inputFont=new Font("Microsoft YaHei UI",14*Zoom,FontStyle.Regular,GraphicsUnit.Pixel);
            input=new TextBox {
                BorderStyle=BorderStyle.None,MaxLength=60,Font=inputFont,AccessibleName="提醒内容",TabIndex=0
            };
            int y=ToPixels(Center(parts.Middle).Y)-input.PreferredHeight/2;
            input.Bounds=new Rectangle(ToPixels(parts.Middle.Left+InputIndent),y,
                ToPixels(parts.Middle.Width-InputIndent-13),input.PreferredHeight);
            input.GotFocus+=delegate { Invalidate(); };
            input.LostFocus+=delegate { Invalidate(); };

            confirm=new CapButton(this,false) { Text="确认",TabIndex=1,Enabled=false,Bounds=Pixels(parts.Right) };
            cancel=new CapButton(this,true) { Text="取消",TabIndex=2,Bounds=Pixels(parts.Left) };
            hints.SetToolTip(confirm,"确认 · Enter");
            hints.SetToolTip(cancel,"取消 · Esc");
            input.TextChanged+=delegate { confirm.Enabled=!string.IsNullOrWhiteSpace(input.Text); };
            confirm.Click+=delegate {
                string message=input.Text.Trim();
                if(submitting || message.Length==0) return;
                submitting=true;
                shelf.PublishSatellite(this,message);
            };
            cancel.Click+=delegate { Close(); };
            Controls.AddRange(new Control[]{input,confirm,cancel});
            AcceptButton=confirm; CancelButton=cancel;
            UpdateColors();
        }
        int ToPixels(float value) { return (int)Math.Round(value*Zoom); }
        Rectangle Pixels(RectangleF box) {
            return Rectangle.FromLTRB(ToPixels(box.Left),ToPixels(box.Top),ToPixels(box.Right),ToPixels(box.Bottom));
        }
        RectangleF Cap(bool left) { return left?parts.Left:parts.Right; }
        public RectangleF FaceOnScreen {
            get { return new RectangleF(Left+Zoom,Top+Zoom,Width-2*Zoom,Height-2*Zoom); }
        }
        public void Open() {
            ActiveControl=input; Show(); Activate(); input.Focus();
        }
        public void UpdateColors() {
            BackColor=shelf.CapsuleField;
            input.BackColor=shelf.CapsuleField; input.ForeColor=shelf.Ink;
            confirm.BackColor=cancel.BackColor=BackColor;
            confirm.Invalidate(); cancel.Invalidate(); Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            ConfigureCapsuleGraphics(g,Zoom);
            shelf.PaintMiddle(g,parts.Middle,true,input.Focused,1,Zoom);
            shelf.PaintEntryLabel(g,parts.Middle,1,Zoom);
            shelf.PaintCap(g,parts.Left,true,0,false,Zoom);
            shelf.PaintCap(g,parts.Right,false,confirm.Enabled?.92f:0,false,Zoom);
        }
        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if(disposing) { hints.Dispose(); if(inputFont!=null) inputFont.Dispose(); }
        }
        sealed class CapButton : Button
        {
            readonly SatelliteComposer editor;
            readonly bool left;
            bool hover,pressed;
            public CapButton(SatelliteComposer editor,bool left) {
                this.editor=editor; this.left=left; FlatStyle=FlatStyle.Flat;
                SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint,true);
            }
            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover=true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover=pressed=false; Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); pressed=e.Button==MouseButtons.Left; Invalidate(); }
            protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressed=false; Invalidate(); }
            protected override void OnPaint(PaintEventArgs e) {
                var shelf=editor.shelf;
                var g=e.Graphics;
                ConfigureCapsuleGraphics(g,editor.Zoom);
                g.TranslateTransform(-Left/editor.Zoom,-Top/editor.Zoom);
                var cap=editor.Cap(left);
                float strength=left?(pressed?.29f:hover?.16f:0):Enabled?(pressed?.76f:1):0;
                shelf.PaintCap(g,cap,left,strength,Focused,editor.Zoom);
                var center=Center(cap);
                if(left) PaintClose(g,center,shelf.Muted);
                else PaintCheck(g,center,Enabled?shelf.CapsuleAccentInk:shelf.Muted);
            }
        }
    }

    static void ConfigureCapsuleGraphics(Graphics g,float zoom) {
        g.ResetTransform(); g.ScaleTransform(zoom,zoom);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
    }

    sealed class CapsuleLayer : IDisposable
    {
        [DllImport("OrbitLayout.dll")] static extern IntPtr CreateSatelliteLayer(int width,int height,out IntPtr pixels);
        [DllImport("OrbitLayout.dll")] static extern bool MoveSatelliteLayer(IntPtr layer,IntPtr window,int x,int y);
        [DllImport("OrbitLayout.dll")] static extern void FreeSatelliteLayer(IntPtr layer);
        IntPtr native;
        readonly Bitmap surface;
        public readonly Graphics Graphics;
        public CapsuleLayer(Size size) {
            IntPtr pixels;
            native=CreateSatelliteLayer(size.Width,size.Height,out pixels);
            if(native==IntPtr.Zero) return;
            surface=new Bitmap(size.Width,size.Height,size.Width*4,PixelFormat.Format32bppPArgb,pixels);
            Graphics=Graphics.FromImage(surface);
        }
        public bool Available { get { return native!=IntPtr.Zero; } }
        public bool Present(IntPtr window,Point location) {
            Graphics.Flush(FlushIntention.Sync);
            return MoveSatelliteLayer(native,window,location.X,location.Y);
        }
        public void Dispose() {
            if(native==IntPtr.Zero) return;
            Graphics.Dispose(); surface.Dispose(); FreeSatelliteLayer(native);
            native=IntPtr.Zero;
        }
    }

    sealed class SatelliteFlight : Form
    {
        const int TravelMs=320,OpenMs=205,ConfirmMs=220;
        readonly Shelf shelf;
        readonly RectangleF start,end;
        readonly Satellite reminder;
        readonly float zoom;
        readonly Timer frames=new Timer { Interval=10 };
        readonly Stopwatch clock=new Stopwatch();
        readonly CapsuleLayer layer;
        Action arrived;
        bool fineTimer;
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint period);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint period);

        public SatelliteFlight(Shelf shelf,RectangleF start,RectangleF end,float zoom,Satellite reminder) {
            this.shelf=shelf; this.start=start; this.end=end; this.zoom=zoom; this.reminder=reminder;
            Text="Orbit 卫星动效";
            FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true;
            StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None;
            ClientSize=new Size((int)Math.Ceiling(Math.Max(start.Width,end.Width)+(reminder==null?10:36)*zoom),
                (int)Math.Ceiling(Math.Max(start.Height,end.Height)+(reminder==null?10:88)*zoom));
            layer=new CapsuleLayer(ClientSize);
            frames.Tick+=delegate { RenderFrame(); };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams {
            get { var p=base.CreateParams; p.ExStyle|=Layered|0x080000a0; return p; }
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==0x000f) { ValidateRect(m.HWnd,IntPtr.Zero); return; }
            base.WndProc(ref m);
        }
        public void Start(Action finish) {
            arrived=finish;
            if(!layer.Available) { Finish(); return; }
            RenderFrame();
            if(IsDisposed) return;
            Show();
            fineTimer=timeBeginPeriod(1)==0;
            clock.Start(); frames.Start();
        }
        void RenderFrame() {
            bool launching=reminder==null;
            float ms=(float)clock.Elapsed.TotalMilliseconds;
            float travel=Fraction(ms/(launching?TravelMs:ConfirmMs));
            float expand=launching?Smooth(Fraction((ms-TravelMs)/OpenMs)):1;
            float t=Smooth(travel);
            var a=Center(start); var b=Center(end);
            float x=Mix(a.X,b.X,t), y=Mix(a.Y,b.Y,t);
            if(launching) y-=(float)Math.Sin(t*Math.PI)*36*zoom;

            float h=launching?Mix(start.Height/zoom,end.Height/zoom,expand):Mix(start.Height,end.Height,t)/zoom;
            float w=launching?Mix(start.Width/zoom,end.Width/zoom,expand):Mix(start.Width,end.Width,t)/zoom;
            var face=Centered(new SizeF(w,h),new PointF(Width/(2*zoom),Height/(2*zoom)));
            var parts=new CapsuleParts(face);
            var g=layer.Graphics;
            g.Clear(Color.Transparent);
            ConfigureCapsuleGraphics(g,zoom);
            if(launching) {
                float strength=Mix(.50f,0,expand);
                shelf.PaintCap(g,parts.Left,true,strength,false,zoom);
                shelf.PaintCap(g,parts.Right,false,strength,false,zoom);
                float showInput=Smooth(Fraction((expand-.34f)/.66f));
                shelf.PaintMiddle(g,parts.Middle,true,true,showInput,zoom);
                if(showInput>0) {
                    shelf.PaintEntryLabel(g,parts.Middle,showInput,zoom);
                    PaintClose(g,Center(parts.Left),Alpha(shelf.Muted,showInput));
                    PaintCheck(g,Center(parts.Right),Alpha(shelf.Muted,showInput));
                }
            } else {
                float release=1-Smooth(Fraction((travel-.13f)/.80f));
                reminder.PaintReminder(g,parts,0,release);
            }
            var position=new Point((int)Math.Round(x-Width/2f),(int)Math.Round(y-Height/2f));
            bool shown=layer.Present(Handle,position);
            if(!shown || (launching?ms>=TravelMs+OpenMs:travel>=1)) Finish();
        }
        void Finish() {
            frames.Stop();
            var done=arrived; arrived=null;
            // Show the interactive window before removing the last composited frame.
            if(done!=null) done();
            Dispose();
        }
        protected override void Dispose(bool disposing) {
            if(disposing) {
                frames.Dispose(); layer.Dispose();
                if(fineTimer) { timeEndPeriod(1); fineTimer=false; }
            }
            base.Dispose(disposing);
        }
    }
}
