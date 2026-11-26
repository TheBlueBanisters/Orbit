using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class Shelf
{
    const int SatelliteLimit=5;
    const int SatellitePassThrough=0x00000020;
    int SatelliteButtonCenter { get { return PanelWidth-66; } }
    const int NormalSatelliteFrameMs=40;
    readonly List<Satellite> satellites=new List<Satellite>();
    readonly List<SatelliteFlight> satelliteFlights=new List<SatelliteFlight>();
    readonly Timer satelliteButtonFrames=new Timer { Interval=NormalSatelliteFrameMs };
    readonly Stopwatch satelliteButtonClock=Stopwatch.StartNew();
    SatelliteComposer composer;
    SatelliteReceiver receiver;
    bool satelliteHalo=true;
    bool satelliteHover;
    int paletteCursor=1;
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    sealed class RecallTaps
    {
        readonly Queue<long> taps=new Queue<long>();
        public void Clear() { taps.Clear(); }
        public bool Register() {
            long now=Stopwatch.GetTimestamp();
            while(taps.Count>0 && now-taps.Peek()>Stopwatch.Frequency*750/1000) taps.Dequeue();
            taps.Enqueue(now);
            if(taps.Count<3) return false;
            taps.Clear(); return true;
        }
    }

    Color NextSatelliteTone() {
        var tones=SatelliteLook.Palette;
        if(satellites.Count==0) return tones[0];
        for(int i=0;i<tones.Length;i++) {
            var tone=tones[(paletteCursor+i)%tones.Length];
            if(!satellites.Exists(item=>item.Tone==tone)) return tone;
        }
        return tones[0];
    }

    bool SatelliteHit(Point p) {
        return p.Y>=0 && p.Y<Header && p.X>=PanelWidth-82 && p.X<PanelWidth-45;
    }
    void InitializeSatelliteButton() {
        satelliteButtonFrames.Tick+=delegate {
            if(recyclerClockRunning || WindowFromPoint(SatelliteOrigin())!=Handle) return;
            if(composition) QueueFrame(true);
            else Invalidate(SatelliteGlyphBounds());
        };
    }
    void UpdateSatelliteButtonTimer() {
        if(!ready) return;
        satelliteButtonFrames.Enabled=Visible && maskVisible==true && SystemInformation.IsMenuAnimationEnabled;
        UpdateRecyclerClock();
    }
    Rectangle SatelliteGlyphBounds() {
        float mid=HeaderCenter(composition?ShadowInset:0);
        var logical=RecyclerVisible?RecyclerBounds(mid):new RectangleF(SatelliteButtonCenter-12,mid-12,24,24);
        return PanelPixels(logical);
    }
    static void PaintSatelliteGlyph(Graphics g,PointF center,double seconds,Color stroke,Color core,float expansion=0) {
        float outer=8+1.7f*expansion,inner=4.3f+.7f*expansion;
        using(var mark=new Pen(stroke,1.35f) { StartCap=LineCap.Round,EndCap=LineCap.Round }) {
            g.DrawArc(mark,center.X-outer,center.Y-outer,2*outer,2*outer,35+(float)(seconds*38%360),270);
            g.DrawArc(mark,center.X-inner,center.Y-inner,2*inner,2*inner,200-(float)(seconds*25%360),270);
        }
        using(var dot=new SolidBrush(core)) g.FillEllipse(dot,center.X-1.15f,center.Y-1.15f,2.3f,2.3f);
    }
    void DrawSatelliteButtonGlyph(Graphics g,float mid) {
        if(RecyclerVisible) { PaintRecycler(g,mid); return; }
        PaintSatelliteGlyph(g,new PointF(SatelliteButtonCenter,mid),
            satelliteButtonFrames.Enabled?satelliteButtonClock.Elapsed.TotalSeconds:0,
            satellites.Count==SatelliteLimit?Muted:Ice,Ice);
    }
    void DrawSatelliteButton(Graphics g,float mid,bool drawGlyph) {
        var c=new PointF(SatelliteButtonCenter,mid);
        if(satelliteHover) {
            using(var shape=Rounded(Centered(new SizeF(31,30),c),9))
            using(var fill=new SolidBrush(Color.FromArgb(21,LineColor))) g.FillPath(fill,shape);
        }
        if(drawGlyph) DrawSatelliteButtonGlyph(g,mid);
    }
    Point SatelliteOrigin() {
        return PointToScreen(new Point((int)Math.Round(SatelliteButtonCenter*scale),
            (int)Math.Round(HeaderCenter(composition?ShadowInset:0)*scale)));
    }
    void CreateSatellite() {
        if(composer!=null) { if(composer.Visible) composer.Activate(); return; }
        if(satellites.Count>=SatelliteLimit) { Notify("最多同时显示 "+SatelliteLimit+" 个游离卫星。"); return; }
        tip.Hide(this);
        var source=SatelliteOrigin();
        var work=Screen.FromPoint(source).WorkingArea;
        var draft=new SatelliteComposer(this,work,scale,NextSatelliteTone());
        composer=draft;
        draft.FormClosed+=delegate { if(composer==draft) composer=null; };
        var face=draft.FaceOnScreen;
        FlySatellite(SatelliteMotion.Launch,draft.Zoom,face,face,source,draft.Tone,null,draft.Open,
            draft.PrepareLaunch(),draft);
    }
    void PublishSatellite(SatelliteComposer draft,string message) {
        var from=draft.FaceOnScreen;
        var work=Screen.FromRectangle(Rectangle.Round(from)).WorkingArea;
        var satellite=new Satellite(this,message,draft.Motion,draft.Tone);
        satellite.Place(work,draft.Zoom,Point.Round(Center(from)));
        if(satellites.Count>0)
            paletteCursor=(Array.IndexOf(SatelliteLook.Palette,draft.Tone)+1)%SatelliteLook.Palette.Length;
        satellites.Add(satellite);
        satellite.FormClosed+=delegate { satellites.Remove(satellite); Invalidate(); };
        FlySatellite(SatelliteMotion.Deploy,draft.Zoom,from,satellite.FaceOnScreen,Point.Empty,draft.Tone,
            satellite,satellite.Land,satellite.PrepareLanding());
        draft.Close();
        Invalidate();
    }
    void RecallComposer(SatelliteComposer draft) {
        var from=draft.FaceOnScreen;
        if(composer==draft) composer=null;
        FlySatellite(SatelliteMotion.Recall,draft.Zoom,from,from,SatelliteOrigin(),draft.Tone,null,
            delegate {},null,draft);
        draft.Close();
    }
    void FlySatellite(SatelliteMotion mode,float zoom,RectangleF from,RectangleF to,Point origin,Color tone,Satellite item,Action finish,
        Form surface=null,SatelliteComposer draft=null) {
        if(!SystemInformation.IsMenuAnimationEnabled || (surface==null && mode!=SatelliteMotion.Recall)) {
            finish(); return;
        }
        var flight=new SatelliteFlight(this,mode,zoom,from,to,origin,tone,item,surface,draft);
        SatelliteReceiver destination=null;
        if(mode==SatelliteMotion.Recall) {
            if(receiver==null || receiver.IsDisposed || receiver.Origin!=origin || receiver.Zoom!=scale) {
                if(receiver!=null) receiver.Dispose();
                receiver=new SatelliteReceiver(origin,scale,PanelColor,Ice,LineColor,satelliteButtonClock);
            }
            destination=receiver;
            destination.WaitForSatellite(tone);
        }
        satelliteFlights.Add(flight);
        flight.Start(delegate(bool reached) {
            satelliteFlights.Remove(flight);
            if(destination!=null && !destination.IsDisposed) destination.Receive(tone,reached);
            finish();
        });
    }
    void RefreshSatellites() {
        if(composer!=null) composer.RefreshAppearance();
        foreach(var satellite in satellites) satellite.RefreshSurface();
    }
    void CloseSatellites() {
        foreach(var flight in satelliteFlights.ToArray()) flight.Dispose();
        satelliteFlights.Clear();
        if(receiver!=null) { receiver.Dispose(); receiver=null; }
        if(composer!=null) composer.Dispose();
        foreach(var satellite in satellites.ToArray()) satellite.Dispose();
        satellites.Clear();
    }
    static RectangleF Centered(SizeF size,PointF center) {
        return new RectangleF(center.X-size.Width/2,center.Y-size.Height/2,size.Width,size.Height);
    }

    sealed class Satellite : Form
    {
        readonly Shelf shelf;
        readonly string message;
        readonly Timer frames=new Timer { Interval=33 };
        readonly Stopwatch orbit=new Stopwatch();
        readonly RecallTaps taps=new RecallTaps();
        readonly ToolTip anchorHelp=new ToolTip();
        Point down,windowStart;
        bool pressed,targetPressed,moved,anchorHover,recalling;
        bool landing;
        float zoom=1,textHeight;
        RectangleF face;
        Rectangle parkedBounds;
        CapsuleLayer layer;
        SatelliteBackdrop backdrop;
        Font titleFont;
        readonly SatelliteFrame startingMotion;
        public Color Tone { get; private set; }
        Rectangle ParkedBounds { get { return parkedBounds; } }

        public Satellite(Shelf shelf,string message,SatelliteFrame startingMotion,Color tone) {
            this.shelf=shelf; this.message=message; this.startingMotion=startingMotion;
            Tone=tone;
            Text="Orbit 游离卫星"; AccessibleName=message; AccessibleDescription=SatelliteLook.StatusText;
            FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false;
            TopMost=true; StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None; DoubleBuffered=true;
            frames.Tick+=delegate { RefreshSurface(); };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams {
            get {
                var cp=base.CreateParams;
                cp.ExStyle|=0x08000080;
                if(layer!=null && layer.Available) cp.ExStyle|=Layered;
                if(landing) cp.ExStyle|=SatellitePassThrough;
                return cp;
            }
        }
        public RectangleF FaceOnScreen {
            get {
                return new RectangleF(parkedBounds.Left+face.Left*zoom,parkedBounds.Top+face.Top*zoom,
                    face.Width*zoom,face.Height*zoom);
            }
        }
        public SatelliteFrame Motion {
            get {
                double elapsed=orbit.Elapsed.TotalSeconds;
                float fade=1-Smooth(Fraction((float)elapsed/.22f));
                return new SatelliteFrame(startingMotion.Seconds+elapsed,
                    startingMotion.CoreAngle+elapsed*SatelliteLook.RotationSpeed,
                    startingMotion.Waiting*fade,startingMotion.Heartbeat*fade);
            }
        }
        public void Place(Rectangle work,float scale,Point center) {
            zoom=SatelliteLook.FitZoom(work,scale);
            float width;
            using(var measure=Graphics.FromHwnd(IntPtr.Zero))
            using(var format=new StringFormat { Trimming=StringTrimming.EllipsisCharacter })
            using(var normal=SatelliteLook.MakeTitleFont(SatelliteLook.TitleSize)) {
                float natural=measure.MeasureString(message,normal).Width+SatelliteLook.TextStart+SatelliteLook.Padding;
                width=Math.Min(SatelliteLook.Width,Math.Max(194,(float)Math.Ceiling(natural)));
                float available=SatelliteLook.TextWidth(width);
                titleFont=SatelliteLook.MakeTitleFont(SatelliteLook.FitTitleSize(measure,message,available,1));
                textHeight=(float)Math.Ceiling(measure.MeasureString(message,titleFont,new SizeF(available,1000),format).Height);
            }
            float height=Math.Max(SatelliteLook.Height,textHeight+SatelliteLook.LineGap+SatelliteLook.StatusLineHeight+14);
            float pad=SatelliteLook.ShadowPad;
            face=new RectangleF(pad,pad,width,height);
            ClientSize=new Size((int)Math.Ceiling((width+2*pad)*zoom),(int)Math.Ceiling((height+2*pad)*zoom));
            Location=FindFreeAnchor(work,center.X-Width/2,center.Y-Height/2-(int)(52*zoom));
            parkedBounds=new Rectangle(Location,ClientSize);
            layer=new CapsuleLayer(ClientSize);
            if(layer.Available) {
                SetWindowLong(Handle,-20,GetWindowLong(Handle,-20)|Layered);
                backdrop=new SatelliteBackdrop(ClientSize,face,zoom,Tone);
            } else UseRegion();
        }
        Point FindFreeAnchor(Rectangle work,int x,int y) {
            int gap=(int)Math.Ceiling(6*zoom);
            var rows=new List<int> { y,work.Top,work.Bottom-Height };
            var columns=new List<int> { x,work.Left,work.Right-Width };
            foreach(var other in shelf.satellites) {
                var bounds=other.ParkedBounds;
                rows.Add(bounds.Top-Height-gap);
                rows.Add(bounds.Bottom+gap);
                columns.Add(bounds.Left-Width-gap);
                columns.Add(bounds.Right+gap);
            }
            rows.Sort((a,b)=>Math.Abs(a-y).CompareTo(Math.Abs(b-y)));
            columns.Sort((a,b)=>Math.Abs(a-x).CompareTo(Math.Abs(b-x)));
            foreach(int left in columns) {
                foreach(int top in rows) {
                    var pick=PositionInside(new Point(left,top),work,ClientSize);
                    var bounds=new Rectangle(pick,Size);
                    if(!shelf.satellites.Exists(other=>other.ParkedBounds.IntersectsWith(bounds))) return pick;
                }
            }
            return PositionInside(new Point(x,y),work,ClientSize);
        }
        void UseRegion() {
            using(var path=Rounded(new RectangleF(face.X*zoom,face.Y*zoom,face.Width*zoom,face.Height*zoom),
                SatelliteLook.Corner(face)*zoom)) Region=new Region(path);
        }
        static Point PositionInside(Point p,Rectangle work,Size size) {
            return new Point(Math.Max(work.Left,Math.Min(work.Right-size.Width,p.X)),
                Math.Max(work.Top,Math.Min(work.Bottom-size.Height,p.Y)));
        }
        void MoveAnchor(Point p) {
            var size=parkedBounds.Size;
            var work=Screen.FromPoint(new Point(p.X+size.Width/2,p.Y+size.Height/2)).WorkingArea;
            var location=PositionInside(p,work,size);
            if(parkedBounds.Location==location) return;
            parkedBounds.Location=location;
            if(!layer.Available) Location=location;
            else if(!layer.Present(Handle,location)) FallbackSurface();
        }
        public Form PrepareLanding() {
            if(!layer.Available) return null;
            landing=true;
            if(SystemInformation.IsMenuAnimationEnabled) orbit.Start();
            Text="Orbit 卫星动效";
            SetWindowLong(Handle,-20,GetWindowLong(Handle,-20)|SatellitePassThrough);
            return this;
        }
        public void Land() {
            if(IsDisposed) return;
            // The last animation frame and the parked frame use the same layered HWND.
            if(layer.Available && !Present(parkedBounds.Location)) FallbackSurface();
            landing=false;
            Text="Orbit 游离卫星";
            SetWindowLong(Handle,-20,GetWindowLong(Handle,-20)&~SatellitePassThrough);
            if(!Visible) Show();
            if(layer.Available && SystemInformation.IsMenuAnimationEnabled) { orbit.Start(); frames.Start(); }
        }
        public bool PresentLanding(float orbitOpen) { return Present(parkedBounds.Location,orbitOpen); }
        PointF Logical(Point p) { return new PointF(p.X/zoom,p.Y/zoom); }
        bool OverFace(Point p) { return SatelliteLook.Contains(face,Logical(p)); }
        bool OverCore(Point p,float radius) { return SatelliteLook.IsOnCore(face,Logical(p),radius); }
        bool OverAnchor(Point p) { return OverCore(p,SatelliteLook.CoreRadius*SatelliteLook.OrbitReach+3); }
        bool OverTarget(Point p) { return OverCore(p,SatelliteLook.TargetRadius+2); }
        protected override void WndProc(ref Message m) {
            if(layer!=null && layer.Available) {
                if(m.Msg==0x000f) { ValidateRect(m.HWnd,IntPtr.Zero); return; }
                if(m.Msg==0x0084 && !pressed) {
                    long packed=m.LParam.ToInt64();
                    var p=new Point((short)(packed&0xffff),(short)((packed>>16)&0xffff));
                    if(landing || !OverFace(PointToClient(p))) { m.Result=new IntPtr(-1); return; }
                }
            }
            base.WndProc(ref m);
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if(e.Button!=MouseButtons.Left || recalling) return;
            if(!OverAnchor(e.Location)) { taps.Clear(); return; }
            down=Cursor.Position; windowStart=parkedBounds.Location; pressed=true; moved=false;
            targetPressed=OverTarget(e.Location); Capture=true;
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if(pressed) {
                var delta=(Size)Cursor.Position-(Size)down;
                if(!moved && Math.Abs(delta.Width)+Math.Abs(delta.Height)<SystemInformation.DragSize.Width) return;
                moved=true; taps.Clear();
                MoveAnchor(windowStart+delta);
                return;
            }
            SetHover(OverAnchor(e.Location));
        }
        void SetHover(bool anchor) {
            if(anchor==anchorHover) return;
            anchorHover=anchor;
            Cursor=anchor?Cursors.SizeAll:Cursors.Default;
            anchorHelp.SetToolTip(this,anchor?"拖动星核移动 · 快速点击同心圆 3 次回收":null);
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHover(false); }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e);
            if(!Capture) pressed=false;
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            if(recalling || e.Button!=MouseButtons.Left || !pressed) return;
            if(moved) MoveAnchor(windowStart+((Size)Cursor.Position-(Size)down));
            pressed=false; Capture=false;
            if(moved || !targetPressed || !OverTarget(e.Location)) { taps.Clear(); return; }
            if(taps.Register()) Recall();
        }
        void Recall() {
            if(recalling) return;
            recalling=true;
            frames.Stop(); anchorHelp.Hide(this);
            var from=FaceOnScreen;
            shelf.FlySatellite(SatelliteMotion.Recall,zoom,from,from,shelf.SatelliteOrigin(),Tone,this,Close);
            if(!IsDisposed) Hide();
        }
        public void PaintContents(Graphics g,RectangleF bounds,float opacity) {
            SatelliteLook.PaintInfo(g,bounds,message,titleFont,Tone,textHeight,opacity,shelf.daylight);
        }
        public void RefreshSurface() {
            if(!Visible || IsDisposed || recalling || landing) return;
            if(!layer.Available) { Invalidate(); return; }
            // UpdateLayeredWindow moves the HWND without keeping WinForms' Location cache in sync.
            if(!Present(parkedBounds.Location)) FallbackSurface();
        }
        bool Present(Point position,float orbitOpen=1) {
            var g=layer.Graphics;
            backdrop.Paint(g,shelf.satelliteHalo,shelf.daylight);
            PaintReminderContents(g,orbitOpen);
            return layer.Present(Handle,position);
        }
        void FallbackSurface() {
            frames.Stop(); layer.Dispose();
            SetWindowLong(Handle,-20,GetWindowLong(Handle,-20)&~Layered);
            Bounds=parkedBounds;
            UseRegion(); Invalidate();
        }
        void PaintReminderContents(Graphics g,float orbitOpen=1) {
            var motion=Motion;
            SatelliteLook.PaintRimSweep(g,face,Tone,shelf.daylight,motion);
            SatelliteLook.PaintCore(g,SatelliteLook.CoreCenter(face),1,Tone,motion,shelf.satelliteHalo,shelf.daylight,orbitOpen);
            PaintContents(g,face,1);
        }
        protected override void OnPaint(PaintEventArgs e) {
            SatelliteLook.Setup(e.Graphics,zoom);
            SatelliteLook.PaintShell(e.Graphics,face,1,shelf.daylight,shelf.satelliteHalo?Tone:(Color?)null,true);
            PaintReminderContents(e.Graphics);
        }
        protected override void Dispose(bool disposing) {
            if(disposing) {
                frames.Dispose(); anchorHelp.Dispose();
                if(layer!=null) layer.Dispose();
                if(backdrop!=null) backdrop.Dispose();
                if(titleFont!=null) titleFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
