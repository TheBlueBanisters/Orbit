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
        readonly Shelf shelf;
        readonly TextBox input;
        readonly Button confirm;
        Font inputFont;
        readonly ToolTip hints=new ToolTip();
        readonly Stopwatch orbit=new Stopwatch();
        readonly Timer frames=new Timer { Interval=33 };
        readonly RectangleF face;
        ComposerUnderlay underlay;
        readonly RecallTaps taps=new RecallTaps();
        bool submitting;
        bool dragging,dragMoved,targetPressed;
        Point dragOrigin,windowOrigin;
        float inputSize=SatelliteLook.TitleSize;
        public float Zoom { get; private set; }
        public Color Tone { get; private set; }

        public SatelliteComposer(Shelf shelf,Rectangle work,float scale,Color tone) {
            this.shelf=shelf;
            Zoom=SatelliteLook.FitZoom(work,scale);
            Tone=tone;
            Text="创建游离卫星"; AccessibleName=Text;
            FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true;
            StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None; DoubleBuffered=true;
            BackColor=SatelliteLook.Shell;
            ClientSize=new Size(Px(SatelliteLook.Width),Px(SatelliteLook.Height));
            Location=new Point(work.Left+(work.Width-Width)/2,work.Top+(work.Height-Height)/2);
            face=new RectangleF(.5f/Zoom,.5f/Zoom,(Width-1)/Zoom,(Height-1)/Zoom);
            inputFont=SatelliteLook.MakeTitleFont(SatelliteLook.TitleSize*Zoom);
            input=new TextBox { BorderStyle=BorderStyle.None,MaxLength=60,Font=inputFont,
                AccessibleName="提醒内容",BackColor=SatelliteLook.Shell,ForeColor=SatelliteLook.Ink,TabIndex=0 };
            float titleTop=SatelliteLook.TopOfText(face,SatelliteLook.TitleLineHeight);
            input.Bounds=new Rectangle(Px(SatelliteLook.TextStart+2),
                Px(titleTop+SatelliteLook.TitleLineHeight/2)-input.PreferredHeight/2,
                Px(SatelliteLook.ConfirmBox(face).Left-SatelliteLook.TextStart-9),input.PreferredHeight);
            input.HandleCreated+=delegate { SetCue(input.Handle,0x1501,new IntPtr(1),"输入提醒"); };
            input.GotFocus+=delegate { Invalidate(); };
            input.LostFocus+=delegate { Invalidate(); };
            confirm=new ConfirmButton(Zoom,Tone) { Text="确认",AccessibleName="确认提醒",TabIndex=1,Enabled=false };
            var center=Center(SatelliteLook.ConfirmBox(face));
            confirm.Bounds=new Rectangle(Px(center.X-14),Px(center.Y-14),Px(28),Px(28));
            hints.SetToolTip(confirm,"确认 · Enter");
            confirm.Click+=delegate {
                string message=input.Text.Trim();
                if(submitting || message.Length==0) return;
                submitting=true; shelf.PublishSatellite(this,message);
            };
            input.TextChanged+=delegate {
                taps.Clear();
                confirm.Enabled=!string.IsNullOrWhiteSpace(input.Text);
                confirm.Invalidate();
                FitInput();
            };
            input.MouseDown+=delegate { taps.Clear(); };
            Controls.AddRange(new Control[]{input,confirm});
            AcceptButton=confirm;
            frames.Tick+=delegate {
                MoveStar();
                if(underlay==null) Invalidate(new Rectangle(0,0,Px(SatelliteLook.TextStart-4),Height));
                else if(!underlay.Present(Seconds)) UseFallback();
            };
        }
        [DllImport("user32.dll",EntryPoint="SendMessageW",CharSet=CharSet.Unicode)]
        static extern IntPtr SetCue(IntPtr window,int message,IntPtr wParam,string lParam);
        int Px(float value) { return (int)Math.Round(value*Zoom); }
        void FitInput() {
            float size;
            using(var measure=input.CreateGraphics())
                size=SatelliteLook.FitTitleSize(measure,input.Text,input.ClientSize.Width-3,Zoom);
            if(size==inputSize) return;
            var previous=inputFont;
            int start=input.SelectionStart,length=input.SelectionLength;
            inputSize=size;
            inputFont=SatelliteLook.MakeTitleFont(size*Zoom);
            input.Font=inputFont;
            float titleCenter=SatelliteLook.TopOfText(face,SatelliteLook.TitleLineHeight)+SatelliteLook.TitleLineHeight/2;
            input.Top=Px(titleCenter)-input.PreferredHeight/2;
            input.Select(start,length);
            previous.Dispose();
        }
        public double Seconds { get { return orbit.Elapsed.TotalSeconds; } }
        public void Open() {
            underlay=new ComposerUnderlay(this,face);
            if(underlay.Present(0)) {
                underlay.Show();
                // Native controls cover only interior pixels. The layered shell owns the antialiased edges.
                var mask=new Region(Rectangle.FromLTRB(Px(SatelliteLook.TextStart-2),Px(12),input.Right+Px(4),Height-Px(12)));
                mask.Union(confirm.Bounds);
                Region=mask;
            } else UseFallback();
            if(SystemInformation.IsMenuAnimationEnabled) { orbit.Start(); frames.Start(); }
            ActiveControl=input; Show(); Activate(); input.Focus();
        }
        void UseFallback() {
            if(underlay!=null) { underlay.Dispose(); underlay=null; }
            var old=Region;
            using(var path=Rounded(new RectangleF(0,0,Width,Height),SatelliteLook.Radius*Zoom))
                Region=new Region(path);
            if(old!=null) old.Dispose();
            Invalidate();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keys) {
            if(keys!=Keys.Escape) return base.ProcessCmdKey(ref msg,keys);
            Close(); return true;
        }
        bool IsDragPoint(RectangleF bounds,Point p) {
            return SatelliteLook.IsOnCore(bounds,new PointF(p.X/Zoom,p.Y/Zoom),
                SatelliteLook.CoreRadius*SatelliteLook.OrbitReach+3);
        }
        bool IsTarget(RectangleF bounds,Point p) {
            return SatelliteLook.IsOnCore(bounds,new PointF(p.X/Zoom,p.Y/Zoom),SatelliteLook.TargetRadius+2);
        }
        void StartDrag(bool onTarget) {
            dragMoved=false; targetPressed=onTarget;
            if(!onTarget) taps.Clear();
            dragging=true; dragOrigin=Cursor.Position; windowOrigin=Location;
            frames.Start();
        }
        void EndDrag(bool onTarget) {
            if(!dragging) return;
            MoveStar();
            bool recall=!dragMoved && targetPressed && onTarget && taps.Register();
            if(dragMoved || !onTarget) taps.Clear();
            StopDrag();
            if(recall) { submitting=true; shelf.RecallComposer(this,input.Text.Trim(),inputSize); }
        }
        void StopDrag() {
            if(!dragging) return;
            dragging=false;
            if(!orbit.IsRunning) frames.Stop();
            if(Visible && !submitting) { Activate(); input.Focus(); }
        }
        void MoveStar() {
            if(!dragging || submitting) return;
            var delta=(Size)Cursor.Position-(Size)dragOrigin;
            if(!dragMoved) {
                if(Math.Abs(delta.Width)+Math.Abs(delta.Height)<SystemInformation.DragSize.Width) return;
                dragMoved=true; taps.Clear();
            }
            var p=windowOrigin+delta;
            var work=Screen.FromPoint(new Point(p.X+Width/2,p.Y+Height/2)).WorkingArea;
            var target=new Point(Math.Max(work.Left,Math.Min(work.Right-Width,p.X)),
                Math.Max(work.Top,Math.Min(work.Bottom-Height,p.Y)));
            if(target==Location) return;
            Location=target;
            if(underlay!=null) underlay.ShowAt(target);
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if(underlay==null && e.Button==MouseButtons.Left && IsDragPoint(face,e.Location)) {
                StartDrag(IsTarget(face,e.Location)); Capture=true;
            } else if(e.Button==MouseButtons.Left) {
                taps.Clear();
            }
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if(underlay==null) {
                Cursor=IsDragPoint(face,e.Location)?Cursors.SizeAll:Cursors.Default;
                MoveStar();
            }
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            if(underlay==null && e.Button==MouseButtons.Left) {
                EndDrag(IsTarget(face,e.Location)); if(!IsDisposed) Capture=false;
            }
        }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e);
            if(!Capture && underlay==null) StopDrag();
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            SatelliteLook.Setup(g,Zoom);
            if(underlay==null) {
                SatelliteLook.PaintShell(g,face,1);
                SatelliteLook.PaintCore(g,SatelliteLook.CoreCenter(face),1,Tone,Seconds);
            }
            float underline=SatelliteLook.TopOfText(face,SatelliteLook.TitleLineHeight)+SatelliteLook.TitleLineHeight;
            SatelliteLook.PaintStatus(g,new PointF(SatelliteLook.TextStart+1,underline+SatelliteLook.LineGap),Tone,1);
            if(input.Focused) using(var line=new Pen(Alpha(Tone,.48f),1/Zoom))
                g.DrawLine(line,SatelliteLook.TextStart+2,underline,SatelliteLook.ConfirmBox(face).Left-8,underline);
        }
        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if(disposing) {
                frames.Dispose(); hints.Dispose();
                if(underlay!=null) underlay.Dispose();
                if(inputFont!=null) inputFont.Dispose();
            }
        }
        sealed class ComposerUnderlay : Form
        {
            readonly CapsuleLayer layer;
            readonly Bitmap backdrop;
            readonly RectangleF face;
            readonly float zoom;
            readonly Color tone;
            readonly SatelliteComposer owner;
            readonly int pad;
            Point surfacePosition;

            public ComposerUnderlay(SatelliteComposer owner,RectangleF face) {
                this.owner=owner;
                zoom=owner.Zoom; tone=owner.Tone;
                pad=(int)Math.Ceiling(SatelliteLook.ShadowPad*zoom);
                face.Offset(pad/zoom,pad/zoom);
                this.face=face;
                FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true;
                StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None;
                var bounds=owner.Bounds;
                bounds.Inflate(pad,pad);
                Bounds=bounds;
                surfacePosition=bounds.Location;
                layer=new CapsuleLayer(ClientSize);
                if(layer.Available) backdrop=SatelliteLook.CreateBackdrop(ClientSize,face,zoom);
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams {
                get { var p=base.CreateParams; p.ExStyle|=Layered|0x08000080; return p; }
            }
            protected override void WndProc(ref Message m) {
                if(m.Msg==0x000f) { ValidateRect(m.HWnd,IntPtr.Zero); return; }
                if(m.Msg==0x0021) { m.Result=new IntPtr(3); return; } // MA_NOACTIVATE
                if(m.Msg==0x0084 && !Capture) {
                    long packed=m.LParam.ToInt64();
                    var pointer=new Point((short)(packed&0xffff),(short)((packed>>16)&0xffff));
                    if(!owner.IsDragPoint(face,PointToClient(pointer))) { m.Result=new IntPtr(-1); return; }
                }
                base.WndProc(ref m);
            }
            protected override void OnMouseDown(MouseEventArgs e) {
                base.OnMouseDown(e);
                if(e.Button==MouseButtons.Left && owner.IsDragPoint(face,e.Location)) {
                    owner.StartDrag(owner.IsTarget(face,e.Location)); Capture=true;
                }
            }
            protected override void OnMouseMove(MouseEventArgs e) {
                base.OnMouseMove(e);
                Cursor=Cursors.SizeAll;
                if(Capture) owner.MoveStar();
            }
            protected override void OnMouseUp(MouseEventArgs e) {
                base.OnMouseUp(e);
                if(e.Button!=MouseButtons.Left || !Capture) return;
                owner.EndDrag(owner.IsTarget(face,e.Location));
                if(!IsDisposed) Capture=false;
            }
            protected override void OnMouseCaptureChanged(EventArgs e) {
                base.OnMouseCaptureChanged(e);
                if(!Capture) owner.StopDrag();
            }
            public void ShowAt(Point editorLocation) {
                surfacePosition=new Point(editorLocation.X-pad,editorLocation.Y-pad);
                if(!layer.Present(Handle,surfacePosition)) owner.UseFallback();
            }
            public bool Present(double seconds) {
                if(!layer.Available) return false;
                var g=layer.Graphics;
                g.Clear(Color.Transparent); g.ResetTransform();
                g.DrawImageUnscaled(backdrop,Point.Empty);
                SatelliteLook.Setup(g,zoom);
                SatelliteLook.PaintCore(g,SatelliteLook.CoreCenter(face),1,tone,seconds);
                return layer.Present(Handle,surfacePosition);
            }
            protected override void Dispose(bool disposing) {
                if(disposing) {
                    layer.Dispose();
                    if(backdrop!=null) backdrop.Dispose();
                }
                base.Dispose(disposing);
            }
        }
        sealed class ConfirmButton : Button
        {
            readonly float zoom;
            readonly Color accent;
            public ConfirmButton(float zoom,Color accent) {
                this.zoom=zoom; this.accent=accent;
                FlatStyle=FlatStyle.Flat; BackColor=SatelliteLook.Shell;
                SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint,true);
            }
            protected override void OnPaint(PaintEventArgs e) {
                var g=e.Graphics;
                g.Clear(SatelliteLook.Shell);
                SatelliteLook.Setup(g,zoom);
                var c=new PointF(Width/(2*zoom),Height/(2*zoom));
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
        const int LaunchFoldMs=125,TravelMs=510,ExpandMs=225;
        const int DeployFoldMs=100,DeployMs=220,DeployOpenMs=168,CollapseMs=190,ReturnMs=690;
        const float MeteorReach=390, MeteorHistory=.65f;
        readonly SatelliteMotion mode;
        readonly RectangleF start,end;
        readonly Point origin;
        readonly Satellite reminder;
        readonly float zoom;
        readonly float padLeft,padTop,bodyHeight;
        readonly Color tone;
        readonly double draftSeconds;
        readonly string draftText;
        readonly Font draftFont;
        readonly Timer frames=new Timer { Interval=10 };
        readonly Stopwatch clock=new Stopwatch();
        readonly CapsuleLayer layer;
        Action arrived;
        bool fineTimer;
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint period);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint period);

        public SatelliteFlight(SatelliteMotion mode,float zoom,RectangleF start,RectangleF end,Point origin,Color tone,Satellite item,
            double draftSeconds,string draftText,float draftSize) {
            this.mode=mode; this.start=start; this.end=end; this.zoom=zoom; this.origin=origin; this.tone=tone; reminder=item;
            this.draftSeconds=draftSeconds;
            this.draftText=string.IsNullOrWhiteSpace(draftText)?"输入提醒":draftText;
            if(item==null) draftFont=SatelliteLook.MakeTitleFont(draftSize);
            Text="Orbit 卫星动效";
            FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true;
            StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None;
            bodyHeight=Math.Max(start.Height,end.Height)/zoom;
            padLeft=padTop=16;
            float padRight=16,padBottom=16;
            if(mode!=SatelliteMotion.Deploy) {
                var a=mode==SatelliteMotion.Launch?origin:CoreAnchor(start);
                var b=mode==SatelliteMotion.Launch?CoreAnchor(end):origin;
                float dx=(b.X-a.X)/zoom,dy=(b.Y-a.Y)/zoom;
                float horizontal=Math.Min(MeteorReach,Math.Abs(dx)),vertical=Math.Min(MeteorReach,Math.Abs(dy));
                // The long wake stays behind the direction of flight. Reserve extra vertical room for the curve.
                if(dx>=0) padLeft+=horizontal; else padRight+=horizontal;
                if(dy>=0) padTop+=vertical; else padBottom+=vertical;
                padTop+=53; padBottom+=53;
            }
            ClientSize=new Size((int)Math.Ceiling(Math.Max(start.Width,end.Width)+(padLeft+padRight)*zoom),
                (int)Math.Ceiling((bodyHeight+padTop+padBottom)*zoom));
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
            float coreScale=1,shellAlpha=1,contentAlpha=1,orbitOpen=1;
            float travel=0;
            PointF flightFrom=PointF.Empty,flightTo=PointF.Empty;
            PointF anchor;
            bool done;
            switch(mode) {
                case SatelliteMotion.Launch:
                    float leave=ms-LaunchFoldMs, landed=leave-TravelMs;
                    travel=Fraction(leave/TravelMs);
                    float grow=Smooth(Fraction(landed/ExpandMs));
                    orbitOpen=leave<0?1-Smooth(Fraction(ms/LaunchFoldMs)):Smooth(Fraction((landed-24)/185));
                    flightFrom=origin; flightTo=CoreAnchor(end);
                    anchor=Travel(flightFrom,flightTo,travel);
                    coreScale=Mix(.36f,1,Smooth(travel));
                    w=Mix(minWidth,end.Width/zoom,grow);
                    shellAlpha=Smooth(Fraction(grow*3));
                    contentAlpha=Smooth(Fraction((grow-.58f)/.42f));
                    done=landed>=ExpandMs;
                    break;
                case SatelliteMotion.Recall:
                    float collapse=Smooth(Fraction(ms/CollapseMs));
                    orbitOpen=1-Smooth(Fraction(ms/(CollapseMs-22)));
                    travel=Fraction((ms-CollapseMs)/ReturnMs);
                    flightFrom=CoreAnchor(start); flightTo=origin;
                    anchor=Travel(flightFrom,flightTo,travel);
                    w=Mix(start.Width/zoom,minWidth,collapse);
                    h=Mix(start.Height/zoom,SatelliteLook.Height,collapse);
                    contentAlpha=1-Smooth(Fraction(collapse/.58f));
                    shellAlpha=1-Smooth(Fraction((collapse-.45f)/.55f));
                    coreScale=Mix(1,.32f,Smooth(travel));
                    done=ms>=CollapseMs+ReturnMs;
                    break;
                default:
                    float shift=ms-DeployFoldMs;
                    float settle=Smooth(Fraction(shift/DeployMs));
                    orbitOpen=shift<0?1-Smooth(Fraction(ms/DeployFoldMs)):Smooth(Fraction((shift-DeployMs)/DeployOpenMs));
                    var a=CoreAnchor(start); var b=CoreAnchor(end);
                    anchor=new PointF(Mix(a.X,b.X,settle),Mix(a.Y,b.Y,settle));
                    w=Mix(start.Width,end.Width,settle)/zoom;
                    h=Mix(start.Height,end.Height,settle)/zoom;
                    done=shift>=DeployMs+DeployOpenMs;
                    break;
            }
            var face=new RectangleF(padLeft,padTop+(bodyHeight-h)/2,w,h);
            var core=SatelliteLook.CoreCenter(face);
            var g=layer.Graphics;
            g.Clear(Color.Transparent);
            SatelliteLook.Setup(g,zoom);
            SatelliteLook.PaintShell(g,face,shellAlpha);
            if(travel>0 && travel<1) PaintMeteor(g,core,anchor,flightFrom,flightTo,travel);
            SatelliteLook.PaintCore(g,core,coreScale,tone,reminder==null?draftSeconds:reminder.Seconds,orbitOpen);
            if(reminder!=null) reminder.PaintContents(g,face,contentAlpha);
            else if(contentAlpha>0)
                SatelliteLook.PaintInfo(g,face,draftText,draftFont,tone,SatelliteLook.TitleLineHeight,contentAlpha);
            var position=new Point((int)Math.Round(anchor.X-core.X*zoom),(int)Math.Round(anchor.Y-core.Y*zoom));
            if(!layer.Present(Handle,position) || done) Finish();
        }
        void PaintMeteor(Graphics g,PointF core,PointF anchor,PointF from,PointF to,float progress) {
            const int segments=16;
            var points=new PointF[segments+1];
            points[0]=core;
            float oldest=Math.Max(0,progress-MeteorHistory),recent=progress;
            // Keep the tail on the actual curve, including on long flights across the desktop.
            float limit=MeteorReach*zoom;
            var earliest=Travel(from,to,oldest);
            float sx=earliest.X-anchor.X,sy=earliest.Y-anchor.Y;
            float tailStart=oldest;
            if(sx*sx+sy*sy>limit*limit) {
                for(int i=0;i<9;i++) {
                    float sample=(oldest+recent)/2;
                    var p=Travel(from,to,sample);
                    float x=p.X-anchor.X,y=p.Y-anchor.Y;
                    if(x*x+y*y>limit*limit) oldest=sample;
                    else recent=sample;
                }
                tailStart=recent;
            }
            for(int i=1;i<=segments;i++) {
                var earlier=Travel(from,to,Mix(progress,tailStart,i/(float)segments));
                float x=(earlier.X-anchor.X)/zoom,y=(earlier.Y-anchor.Y)/zoom;
                points[i]=new PointF(core.X+x,core.Y+y);
            }
            var tail=points[segments];
            float dx=core.X-tail.X,dy=core.Y-tail.Y;
            float reach=(float)Math.Sqrt(dx*dx+dy*dy);
            if(reach<1) return;
            float strength=Smooth(Fraction(progress/.055f))*(1-Smooth(Fraction((progress-.92f)/.08f)));
            float nx=-dy/reach,ny=dx/reach;
            var flame=SatelliteLook.OrbitColor(tone);
            var hot=Color.FromArgb((flame.R+3*255)/4,(flame.G+3*255)/4,(flame.B+3*255)/4);
            PaintStreak(g,points,nx,ny,32,Alpha(flame,.075f*strength));
            PaintStreak(g,points,nx,ny,23,Alpha(flame,.14f*strength));
            PaintStreak(g,points,nx,ny,15,Alpha(flame,.30f*strength));
            PaintStreak(g,points,nx,ny,9,Alpha(flame,.98f*strength));
            PaintStreak(g,points,nx,ny,3.9f,Alpha(hot,strength));
            PaintSparks(g,points,nx,ny,flame,strength);
            using(var orb=new GraphicsPath()) {
                orb.AddEllipse(core.X-42,core.Y-42,84,84);
                using(var flare=new PathGradientBrush(orb) {
                    CenterColor=Alpha(flame,.85f*strength),SurroundColors=new[]{Alpha(flame,0)}
                }) g.FillPath(flare,orb);
            }
        }
        static void PaintSparks(Graphics g,PointF[] spine,float nx,float ny,Color color,float strength) {
            for(int i=2;i<spine.Length-2;i+=2) {
                float progress=i/(float)(spine.Length-1);
                float opacity=(1-progress)*strength;
                float separation=(i%4==0?-1:1)*Mix(13,28,progress);
                var p=spine[i]; var q=spine[i+1];
                using(var ink=new Pen(Alpha(color,.85f*opacity),Mix(2,1,progress)) { StartCap=LineCap.Round,EndCap=LineCap.Round })
                    g.DrawLine(ink,p.X+nx*separation,p.Y+ny*separation,
                        Mix(p.X,q.X,.68f)+nx*separation,Mix(p.Y,q.Y,.68f)+ny*separation);
            }
        }
        static void PaintStreak(Graphics g,PointF[] spine,float nx,float ny,float width,Color ink) {
            int last=spine.Length-1;
            var ribbon=new PointF[spine.Length*2];
            for(int i=0;i<=last;i++) {
                float half=width*(1-i/(float)last);
                var p=spine[i];
                ribbon[i]=new PointF(p.X+nx*half,p.Y+ny*half);
                ribbon[ribbon.Length-1-i]=new PointF(p.X-nx*half,p.Y-ny*half);
            }
            float dx=spine[last].X-spine[0].X,dy=spine[last].Y-spine[0].Y;
            float length=(float)Math.Sqrt(dx*dx+dy*dy);
            using(var fade=new LinearGradientBrush(new RectangleF(0,-1,length,2),ink,Alpha(ink,0),LinearGradientMode.Horizontal)) {
                fade.RotateTransform((float)(Math.Atan2(dy,dx)*180/Math.PI));
                fade.TranslateTransform(spine[0].X,spine[0].Y,MatrixOrder.Append);
                fade.WrapMode=WrapMode.TileFlipX;
                fade.InterpolationColors=new ColorBlend {
                    Positions=new[]{0f,.25f,.55f,.83f,1f},
                    Colors=new[]{ink,Alpha(ink,ink.A/255f*.96f),Alpha(ink,ink.A/255f*.73f),Alpha(ink,ink.A/255f*.26f),Alpha(ink,0)}
                };
                g.FillPolygon(fade,ribbon);
            }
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
                if(draftFont!=null) draftFont.Dispose();
                if(fineTimer) { timeEndPeriod(1); fineTimer=false; }
            }
            base.Dispose(disposing);
        }
    }
}
