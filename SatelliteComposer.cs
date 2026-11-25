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
    const float CapsuleRail=40;
    const float InputIndent=52;
    Color CapsuleRim { get { return ThemeColor(0x55717a,0xa9c2c9); } }
    Color CapsuleField { get { return ThemeColor(0x1f292f,0xfbfdfe); } }
    Color CapsuleAccent { get { return ThemeColor(0xa7deec,0x216f83); } }
    Color CapsuleAccentInk { get { return ThemeColor(0x122d34,0xffffff); } }
    static readonly Font SatelliteFont=new Font("Microsoft YaHei UI",14,FontStyle.Regular,GraphicsUnit.Pixel);

    struct CapsuleParts
    {
        public readonly RectangleF Face,Left,Middle,Right;
        public CapsuleParts(RectangleF face) {
            Face=face;
            float rail=Math.Min(RailWidth(face.Height),face.Width/2);
            Left=new RectangleF(face.Left,face.Top,rail,face.Height);
            Right=new RectangleF(face.Right-rail,face.Top,rail,face.Height);
            Middle=RectangleF.FromLTRB(Left.Right,face.Top+4,Right.Left,face.Bottom-4);
        }
        public static float RailWidth(float height) { return Math.Max(CapsuleRail,height/2+6); }
    }
    static GraphicsPath SeedHalf(RectangleF box,bool left,float tip) {
        var path=new GraphicsPath();
        float radius=box.Height/2;
        var circle=new RectangleF(box.Right-box.Height,box.Top,box.Height,box.Height);
        double angle=Math.Asin(tip/radius);
        float degrees=(float)(angle*180/Math.PI);
        float rise=radius*(1-(float)Math.Cos(angle));
        float seam=box.Right;
        path.AddArc(circle,90+degrees,180-2*degrees);
        if(tip>0) {
            path.AddBezier(seam-tip,box.Top+rise,seam-tip*.3f,box.Top+rise,
                seam,box.Top+tip*.45f,seam,box.Top+tip);
            path.AddLine(seam,box.Top+tip,seam,box.Bottom-tip);
            path.AddBezier(seam,box.Bottom-tip,seam,box.Bottom-tip*.45f,
                seam-tip*.3f,box.Bottom-rise,seam-tip,box.Bottom-rise);
        }
        path.CloseFigure();
        if(!left) using(var mirror=new Matrix(-1,0,0,1,box.Left+box.Right,0)) path.Transform(mirror);
        return path;
    }
    static Region CapsuleMask(CapsuleParts parts,float zoom) {
        using(var outline=Rounded(parts.Face,Math.Min(parts.Face.Width,parts.Face.Height)/2))
        using(var resize=new Matrix()) {
            resize.Scale(zoom,zoom);
            outline.Transform(resize);
            return new Region(outline);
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
    void PaintEntryLabel(Graphics g,RectangleF field,float opacity,float zoom) {
        TextLine(g,"提醒","Microsoft YaHei UI",11.5f,Alpha(Muted,opacity),
            new RectangleF(field.Left+12,field.Top,28,field.Height),StringAlignment.Near);
        float x=field.Left+41,y=Center(field).Y;
        using(var divider=new Pen(Alpha(CapsuleRim,.65f*opacity),1/zoom))
            g.DrawLine(divider,x,y-7,x,y+7);
    }
    void PaintCapsule(Graphics g,RectangleF face,bool entry,bool focused,float zoom) {
        var middle=entry?CapsuleField:ThemeColor(0x28353d,0xf3f8fa);
        var top=Tint(middle,ThemeColor(0x54717b,0xffffff),.33f);
        var bottom=Tint(middle,ThemeColor(0x152028,0xd3e3e9),.40f);
        using(var outline=Rounded(face,Math.Min(face.Width,face.Height)/2))
        using(var brush=new LinearGradientBrush(face,top,bottom,LinearGradientMode.Vertical))
        using(var rim=new Pen(focused?Alpha(Ice,.86f):CapsuleRim,(focused?1.4f:1)/zoom)) {
            // The native input sits over this flat center band so its edges blend in.
            brush.InterpolationColors=new ColorBlend {
                Positions=new[]{0f,.24f,.76f,1f}, Colors=new[]{top,middle,middle,bottom}
            };
            g.FillPath(brush,outline);
            g.DrawPath(rim,outline);
        }
    }
    void PaintSeed(Graphics g,RectangleF face,float seam,float tint,float zoom) {
        float span=(face.Width-seam)/2;
        var left=new RectangleF(face.Left,face.Top,span,face.Height);
        var right=new RectangleF(face.Right-span,face.Top,span,face.Height);
        var top=Tint(CapsuleField,CapsuleAccent,tint*.72f);
        var bottom=Tint(CapsuleField,CapsuleAccent,tint*.52f);
        float tip=Math.Min(1.7f,seam*.60f);
        using(var a=SeedHalf(left,true,tip))
        using(var b=SeedHalf(right,false,tip))
        using(var fill=new LinearGradientBrush(face,top,bottom,LinearGradientMode.Vertical))
        using(var rim=new Pen(Tint(CapsuleRim,CapsuleAccent,tint*.38f),1/zoom) { LineJoin=LineJoin.Round }) {
            g.FillPath(fill,a); g.FillPath(fill,b);
            g.DrawPath(rim,a); g.DrawPath(rim,b);
        }
    }
    void PaintActionDisc(Graphics g,PointF center,float size,float accent,float state,bool focused) {
        float r=size/2;
        var bounds=new RectangleF(center.X-r,center.Y-r,size,size);
        var fill=accent>0?Alpha(CapsuleAccent,accent):Alpha(LineColor,state);
        using(var brush=new SolidBrush(fill)) g.FillEllipse(brush,bounds);
        if(focused) using(var edge=new Pen(Ice,1.45f)) g.DrawEllipse(edge,bounds);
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

            confirm=new CapButton(this,false) { Text="确认",TabIndex=1,Enabled=false,Bounds=ActionBounds(parts.Right) };
            cancel=new CapButton(this,true) { Text="取消",TabIndex=2,Bounds=ActionBounds(parts.Left) };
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
        Rectangle ActionBounds(RectangleF area) { return Pixels(Centered(new SizeF(34,34),Center(area))); }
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
            PaintBody(g);
            shelf.PaintEntryLabel(g,parts.Middle,1,Zoom);
        }
        void PaintBody(Graphics g) { shelf.PaintCapsule(g,parts.Face,true,input.Focused,Zoom); }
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
                editor.PaintBody(g);
                var center=Center(editor.Cap(left));
                float strength=!left && Enabled?(pressed?.82f:hover?.94f:1):0;
                float response=pressed?.16f:hover?.10f:.045f;
                shelf.PaintActionDisc(g,center,29,strength,response,Focused);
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
            float width=Math.Max(start.Width,end.Width),height=Math.Max(start.Height,end.Height);
            float canvasHeight=reminder==null?height+10*zoom:Satellite.OrbitHeight(width/zoom,height/zoom)*zoom;
            ClientSize=new Size((int)Math.Ceiling(width+(reminder==null?10:36)*zoom),
                (int)Math.Ceiling(canvasHeight));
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
            float opening=Fraction((ms-TravelMs)/OpenMs);
            const float JoinPhase=.20f;
            float expand=launching?Smooth(Fraction((opening-JoinPhase)/(1-JoinPhase))):1;
            float t=Smooth(travel);
            var a=Center(start); var b=Center(end);
            float x=Mix(a.X,b.X,t), y=Mix(a.Y,b.Y,t);
            if(launching) y-=(float)Math.Sin(t*Math.PI)*36*zoom;

            float h=launching?Mix(start.Height/zoom,end.Height/zoom,expand):Mix(start.Height,end.Height,t)/zoom;
            float seam=(start.Width-start.Height)/zoom*(1-Smooth(Fraction(opening/JoinPhase)));
            float w=launching?Mix(start.Height/zoom,end.Width/zoom,expand)+seam:Mix(start.Width,end.Width,t)/zoom;
            var face=Centered(new SizeF(w,h),new PointF(Width/(2*zoom),Height/(2*zoom)));
            var parts=new CapsuleParts(face);
            var g=layer.Graphics;
            g.Clear(Color.Transparent);
            ConfigureCapsuleGraphics(g,zoom);
            if(launching && opening<JoinPhase) {
                shelf.PaintSeed(g,face,seam,1-Fraction(opening/JoinPhase),zoom);
            } else if(launching) {
                float showInput=Smooth(Fraction((expand-.34f)/.66f));
                shelf.PaintCapsule(g,face,true,showInput>.7f,zoom);
                if(showInput>0) {
                    shelf.PaintEntryLabel(g,parts.Middle,showInput,zoom);
                    shelf.PaintActionDisc(g,Center(parts.Left),29,0,.045f*showInput,false);
                    shelf.PaintActionDisc(g,Center(parts.Right),29,0,.045f*showInput,false);
                    PaintClose(g,Center(parts.Left),Alpha(shelf.Muted,showInput));
                    PaintCheck(g,Center(parts.Right),Alpha(shelf.Muted,showInput));
                }
            } else {
                float release=1-Smooth(Fraction((travel-.13f)/.80f));
                reminder.PaintReminder(g,ClientSize,parts,0,release);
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
