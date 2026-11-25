using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class Shelf
{
    sealed class SatelliteComposer : Form
    {
        readonly TextBox input;
        readonly Button confirm;
        readonly Font inputFont;
        readonly ToolTip hints=new ToolTip();
        readonly Stopwatch orbit=new Stopwatch();
        readonly Timer frames=new Timer { Interval=33 };
        readonly RectangleF face;
        bool submitting;
        public float Zoom { get; private set; }

        public SatelliteComposer(Shelf shelf,Rectangle work,float scale) {
            Zoom=SatelliteLook.FitZoom(work,scale);
            Text="创建游离卫星"; AccessibleName=Text;
            FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true;
            StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None; DoubleBuffered=true;
            BackColor=SatelliteLook.Shell;
            ClientSize=new Size(Px(SatelliteLook.Width),Px(SatelliteLook.Height));
            Location=new Point(work.Left+(work.Width-Width)/2,work.Top+(work.Height-Height)/2);
            face=new RectangleF(.5f/Zoom,.5f/Zoom,(Width-1)/Zoom,(Height-1)/Zoom);
            using(var path=Rounded(new RectangleF(0,0,Width,Height),SatelliteLook.Radius*Zoom)) Region=new Region(path);
            inputFont=new Font(SatelliteLook.TitleFont.FontFamily,SatelliteLook.TitleSize*Zoom,FontStyle.Regular,GraphicsUnit.Pixel);
            input=new TextBox { BorderStyle=BorderStyle.None,MaxLength=60,Font=inputFont,
                AccessibleName="提醒内容",BackColor=SatelliteLook.Shell,ForeColor=SatelliteLook.Ink,TabIndex=0 };
            input.Bounds=new Rectangle(Px(SatelliteLook.TextStart+2),Px(32)-input.PreferredHeight/2,
                Px(SatelliteLook.TextWidth(face.Width)-4),input.PreferredHeight);
            input.HandleCreated+=delegate { SetCue(input.Handle,0x1501,new IntPtr(1),"输入提醒"); };
            input.GotFocus+=delegate { Invalidate(); };
            input.LostFocus+=delegate { Invalidate(); };
            confirm=new ConfirmButton(Zoom) { Text="确认",AccessibleName="确认提醒",TabIndex=1,Enabled=false };
            var center=Center(SatelliteLook.MenuBox(face));
            confirm.Bounds=new Rectangle(Px(center.X-14),Px(center.Y-14),Px(28),Px(28));
            hints.SetToolTip(confirm,"确认 · Enter");
            confirm.Click+=delegate {
                string message=input.Text.Trim();
                if(submitting || message.Length==0) return;
                submitting=true; shelf.PublishSatellite(this,message);
            };
            input.TextChanged+=delegate {
                confirm.Enabled=!string.IsNullOrWhiteSpace(input.Text);
                confirm.Invalidate();
            };
            Controls.AddRange(new Control[]{input,confirm});
            AcceptButton=confirm;
            frames.Tick+=delegate { Invalidate(new Rectangle(0,0,Px(SatelliteLook.TextStart-4),Height)); };
        }
        [DllImport("user32.dll",EntryPoint="SendMessageW",CharSet=CharSet.Unicode)]
        static extern IntPtr SetCue(IntPtr window,int message,IntPtr wParam,string lParam);
        int Px(float value) { return (int)Math.Round(value*Zoom); }
        public double Seconds { get { return orbit.Elapsed.TotalSeconds; } }
        public void Open() {
            if(SystemInformation.IsMenuAnimationEnabled) { orbit.Start(); frames.Start(); }
            ActiveControl=input; Show(); Activate(); input.Focus();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keys) {
            if(keys!=Keys.Escape) return base.ProcessCmdKey(ref msg,keys);
            Close(); return true;
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            SatelliteLook.Setup(g,Zoom);
            var tone=SatelliteLook.Tone(ReminderStatus.Pending);
            SatelliteLook.PaintShell(g,face,1);
            SatelliteLook.PaintCore(g,SatelliteLook.CoreCenter(face),1,tone,Seconds);
            SatelliteLook.PaintStatus(g,SatelliteLook.Label(ReminderStatus.Pending),
                new PointF(SatelliteLook.TextStart+1,Center(face).Y+1),tone,1);
            if(input.Focused) using(var line=new Pen(Alpha(tone,.64f),1/Zoom))
                g.DrawLine(line,SatelliteLook.TextStart+2,47,face.Right-SatelliteLook.MenuWidth-4,47);
        }
        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if(disposing) { frames.Dispose(); hints.Dispose(); if(inputFont!=null) inputFont.Dispose(); }
        }
        sealed class ConfirmButton : Button
        {
            readonly float zoom;
            public ConfirmButton(float zoom) {
                this.zoom=zoom;
                FlatStyle=FlatStyle.Flat; BackColor=SatelliteLook.Shell;
                SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint,true);
            }
            protected override void OnPaint(PaintEventArgs e) {
                var g=e.Graphics;
                g.Clear(SatelliteLook.Shell);
                SatelliteLook.Setup(g,zoom);
                var c=new PointF(Width/(2*zoom),Height/(2*zoom));
                var accent=SatelliteLook.Tone(ReminderStatus.Pending);
                var box=Centered(new SizeF(26,26),c);
                using(var bg=new SolidBrush(Enabled?accent:SatelliteLook.Edge))
                    g.FillEllipse(bg,box);
                if(Focused) using(var border=new Pen(SatelliteLook.Ink,1))
                    g.DrawEllipse(border,box);
                using(var pen=new Pen(Enabled?SatelliteLook.Shell:SatelliteLook.SoftInk,1.65f) {
                    StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round
                }) g.DrawLines(pen,new[]{new PointF(c.X-4,c.Y),new PointF(c.X-1,c.Y+3),new PointF(c.X+5,c.Y-4)});
            }
        }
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

    enum SatelliteMotion { Launch, Deploy, Recall }

    sealed class SatelliteFlight : Form
    {
        const int TravelMs=360,ExpandMs=195,DeployMs=230,CollapseMs=175,ReturnMs=360;
        readonly SatelliteMotion mode;
        readonly RectangleF start,end;
        readonly Point origin;
        readonly Satellite reminder;
        readonly float zoom;
        readonly Timer frames=new Timer { Interval=10 };
        readonly Stopwatch clock=new Stopwatch();
        readonly CapsuleLayer layer;
        Action arrived;
        bool fineTimer;
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint period);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint period);

        public SatelliteFlight(SatelliteMotion mode,float zoom,RectangleF start,RectangleF end,Point origin,Satellite item) {
            this.mode=mode; this.start=start; this.end=end; this.zoom=zoom; this.origin=origin; reminder=item;
            Text="Orbit 卫星动效";
            FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true;
            StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None;
            ClientSize=new Size((int)Math.Ceiling(Math.Max(start.Width,end.Width)+18*zoom),
                (int)Math.Ceiling(Math.Max(start.Height,end.Height)+18*zoom));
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
        PointF CoreAnchor(RectangleF rect) { return new PointF(rect.Left+SatelliteLook.CoreOffset*zoom,Center(rect).Y); }
        PointF Travel(PointF a,PointF b,float t) {
            float k=Smooth(t);
            return new PointF(Mix(a.X,b.X,k),Mix(a.Y,b.Y,k)-(float)Math.Sin(k*Math.PI)*48*zoom);
        }
        void RenderFrame() {
            float ms=(float)clock.Elapsed.TotalMilliseconds;
            float minWidth=SatelliteLook.CoreOffset*2;
            float w=start.Width/zoom,h=start.Height/zoom;
            float coreScale=1,shellAlpha=1,contentAlpha=1;
            PointF anchor;
            bool done;
            switch(mode) {
                case SatelliteMotion.Launch:
                    float fly=Fraction(ms/TravelMs), grow=Smooth(Fraction((ms-TravelMs)/ExpandMs));
                    anchor=Travel(origin,CoreAnchor(end),fly);
                    coreScale=Mix(.36f,1,Smooth(fly));
                    w=Mix(minWidth,end.Width/zoom,grow);
                    shellAlpha=Smooth(Fraction(grow*3));
                    contentAlpha=Smooth(Fraction((grow-.58f)/.42f));
                    done=ms>=TravelMs+ExpandMs;
                    break;
                case SatelliteMotion.Recall:
                    float collapse=Smooth(Fraction(ms/CollapseMs)), back=Fraction((ms-CollapseMs)/ReturnMs);
                    anchor=Travel(CoreAnchor(start),origin,back);
                    w=Mix(start.Width/zoom,minWidth,collapse);
                    h=Mix(start.Height/zoom,SatelliteLook.Height,collapse);
                    contentAlpha=1-Smooth(Fraction(collapse/.58f));
                    shellAlpha=1-Smooth(Fraction((collapse-.45f)/.55f));
                    coreScale=Mix(1,.32f,Smooth(back));
                    done=ms>=CollapseMs+ReturnMs;
                    break;
                default:
                    float settle=Smooth(Fraction(ms/DeployMs));
                    var a=CoreAnchor(start); var b=CoreAnchor(end);
                    anchor=new PointF(Mix(a.X,b.X,settle),Mix(a.Y,b.Y,settle));
                    w=Mix(start.Width,end.Width,settle)/zoom;
                    h=Mix(start.Height,end.Height,settle)/zoom;
                    done=ms>=DeployMs;
                    break;
            }
            float pad=9;
            var face=new RectangleF(pad,(Height/zoom-h)/2,w,h);
            var core=SatelliteLook.CoreCenter(face);
            var g=layer.Graphics;
            g.Clear(Color.Transparent);
            SatelliteLook.Setup(g,zoom);
            var tone=reminder==null?SatelliteLook.Tone(ReminderStatus.Pending):reminder.CurrentTone;
            SatelliteLook.PaintShell(g,face,shellAlpha);
            SatelliteLook.PaintCore(g,core,coreScale,tone,reminder==null?0:reminder.Seconds);
            if(reminder!=null) reminder.PaintContents(g,face,tone,contentAlpha,false);
            else if(contentAlpha>0)
                SatelliteLook.PaintInfo(g,face,"输入提醒",ReminderStatus.Pending,tone,25,contentAlpha,false);
            var position=new Point((int)Math.Round(anchor.X-core.X*zoom),(int)Math.Round(anchor.Y-core.Y*zoom));
            if(!layer.Present(Handle,position) || done) Finish();
        }
        void Finish() {
            frames.Stop();
            var done=arrived; arrived=null;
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
